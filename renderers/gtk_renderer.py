#!/usr/bin/env python3
"""Isolated native GTK preview worker; stdin/stdout carry newline-delimited JSON."""
import argparse
import base64
import json
import os
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

import gi
from css_staging import stage_css
from css_nodes import parse_nodes
from native_controls import NativeRegistry, sample_pixels
from layout_metadata import grid_evidence, child_metadata
from pixel_quality import measure_focus
from preview_quality import validate_scale, physical_size, physical_point, png_dimensions

parser = argparse.ArgumentParser()
parser.add_argument('--gtk', choices=['3', '4'], default='4')
args = parser.parse_args()
GTK4 = args.gtk == '4'
WAYLAND_QUALIFICATION = os.environ.get('GNOME_DESIGNER_WAYLAND_QUALIFICATION') == '1'
if WAYLAND_QUALIFICATION and not GTK4:
    raise ValueError('Fractional qualification requires GTK4.')
if not GTK4:
    # Retain GtkCssSection data for the disposable GTK3 design worker.
    os.environ.setdefault('GTK_CSS_DEBUG', '1')
gi.require_version('Gtk', '4.0' if GTK4 else '3.0')
gi.require_version('GdkX11', '4.0' if GTK4 else '3.0')
gi.require_version('Pango', '1.0')
gi.require_version('PangoCairo', '1.0')
from gi.repository import Gtk, Gdk, GdkX11, GObject, GLib, Gio, Pango, PangoCairo
if GTK4:
    gi.require_version('Adw', '1')
    from gi.repository import Adw
    Adw.init()
else:
    gi.require_version('Atk', '1.0')
    from gi.repository import Atk
    Gtk.init([])


class Renderer:
    """Owns a disposable preview window, stylesheet providers and widget geometry."""

    def __init__(self):
        self.window = None
        self.builder = None
        self.providers = []
        self.css_source_paths = {}
        self.resources = []
        self.parent_keys = {}
        self.source_types = {}
        self.explicit_layout = set()
        self.adapters = {}
        self.objects = {}
        self.warnings = []
        self.width = 800
        self.height = 600
        self.workdir = tempfile.TemporaryDirectory(prefix='gnome-designer-')
        self.types = self.discover_types()
        self.native_types = {}
        self.native_registry = NativeRegistry(gi, GObject, Gtk, int(args.gtk))
        self.native_configuration = None
        self.accessible_source = {}
        self.text_scale = 100
        self.requested_width = 800
        self.requested_height = 600
        self.base_theme = Gtk.Settings.get_default().get_property('gtk-theme-name')
        self.base_dpi = Gtk.Settings.get_default().get_property('gtk-xft-dpi')
        if self.base_dpi <= 0:
            self.base_dpi = 96 * 1024

    def discover_types(self):
        types = {}
        modules = [('Gtk', Gtk)] + ([('Adw', Adw)] if GTK4 else [])
        for prefix, module in modules:
            for name in dir(module):
                try:
                    cls = getattr(module, name)
                    if isinstance(cls, type) and issubclass(cls, GObject.Object):
                        types[prefix + name] = cls
                except (TypeError, AttributeError, RuntimeError):
                    continue
        if not GTK4:
            types['AtkObject'] = Atk.Object
        return types

    def configure_native_types(self, configuration):
        """Register explicitly trusted introspected widget types once per worker."""
        if self.native_configuration is not None:
            if configuration != self.native_configuration:
                raise ValueError('Native control configuration changed; restart the preview worker.')
            return
        registered = self.native_registry.register(configuration)
        for name, (gtype, origin) in registered.items():
            if name in self.types and self.gtype(self.types[name]) != gtype:
                raise ValueError(f'Duplicate GType {name}.')
        # A Vala creation method is not necessarily run by g_object_new/GtkBuilder.
        # Test empty instances before accepting any document containing children.
        for name, marker in {'MajorisUiToolbar': 'majoris-toolbar', 'MajorisUiToolbarGroup': 'majoris-toolbar-native-group'}.items():
            if name not in registered:
                continue
            probe = Gtk.Builder.new_from_string(f'<interface><object class="{name}" id="probe"/></interface>', -1)
            if not probe.get_object('probe').has_css_class(marker):
                raise ValueError(f'{name} is not GtkBuilder-ready. Apply the documented Toolbar constructor fix and rebuild.')
        for name, (gtype, origin) in registered.items():
            self.types[name] = gtype
            self.native_types[name] = origin
        self.native_configuration = configuration

    @staticmethod
    def gtype(cls):
        return getattr(cls, '__gtype__', cls)

    @classmethod
    def is_widget(cls, value):
        return GObject.type_is_a(cls.gtype(value), Gtk.Widget.__gtype__)

    @staticmethod
    def scalar(value):
        if value is None:
            return ''
        if isinstance(value, bool):
            return str(value).lower()
        if hasattr(value, 'value_nick'):
            return value.value_nick
        if isinstance(value, (str, int, float)):
            return str(value)
        return ''

    def catalog(self):
        result = []
        for name, cls in sorted(self.types.items()):
            try:
                if not self.is_widget(cls) or GObject.type_test_flags(self.gtype(cls), GObject.TypeFlags.ABSTRACT):
                    continue
                properties = []
                for spec in GObject.list_properties(self.gtype(cls)):
                    typ = spec.value_type.name
                    choices = []
                    try:
                        pytype = spec.value_type.pytype
                        choices = [item.value_nick for item in getattr(pytype, '__enum_values__', {}).values()]
                        if not choices:
                            choices = sorted({nick for item in getattr(pytype, '__flags_values__', {}).values() for nick in item.value_nicks})
                    except (AttributeError, TypeError):
                        pass
                    properties.append({'name': spec.name, 'type': typ,
                                       'default': self.scalar(getattr(spec, 'default_value', None)),
                                       'description': spec.blurb or '',
                                       'writable': bool(spec.flags & GObject.ParamFlags.WRITABLE) and not bool(spec.flags & GObject.ParamFlags.CONSTRUCT_ONLY),
                                       'choices': choices,
                                       'minimum': self.scalar(getattr(spec, 'minimum', None)),
                                       'maximum': self.scalar(getattr(spec, 'maximum', None)),
                                       'constructOnly': bool(spec.flags & GObject.ParamFlags.CONSTRUCT_ONLY)})
                parent = GObject.type_parent(self.gtype(cls)).name
                result.append({'name': name, 'parent': parent, 'properties': properties, 'nativeOrigin': self.native_types.get(name, '')})
            except (AttributeError, TypeError, RuntimeError, ValueError):
                continue
        return result

    def clear(self):
        if self.window:
            self.window.destroy()
        self.window = None
        self.builder = None
        self.objects.clear()
        self.parent_keys.clear()
        self.source_types.clear()
        self.explicit_layout.clear()
        self.accessible_source.clear()
        for resource in self.resources:
            Gio.resources_unregister(resource)
        self.resources.clear()
        for provider in self.providers:
            if GTK4:
                Gtk.StyleContext.remove_provider_for_display(Gdk.Display.get_default(), provider)
            else:
                Gtk.StyleContext.remove_provider_for_screen(Gdk.Screen.get_default(), provider)
        self.providers.clear()
        self.css_source_paths.clear()

    def apply_css(self, request):
        settings = Gtk.Settings.get_default()
        settings.set_property('gtk-xft-dpi', round(self.base_dpi * self.text_scale / 100))
        settings.set_property('gtk-application-prefer-dark-theme', bool(request.get('dark')))
        if GTK4:
            Adw.StyleManager.get_default().set_color_scheme(Adw.ColorScheme.FORCE_DARK if request.get('dark') else Adw.ColorScheme.FORCE_LIGHT)
        for index, entry in enumerate(request.get('styles', [])):
            priority = entry.get('priority', Gtk.STYLE_PROVIDER_PRIORITY_USER)
            if not isinstance(priority, int) or priority < 1 or priority > 1000:
                raise ValueError('Invalid preview CSS provider priority.')
            provider = Gtk.CssProvider()
            def on_error(_provider, section, error, path=entry.get('sourcePath') or entry.get('path', '')):
                location = path
                try:
                    if section is not None:
                        file = section.get_file()
                        if file is not None:
                            native_path = file.get_path()
                            location = self.css_source_paths.get(native_path) or native_path or file.get_uri()
                        line = section.get_start_location().lines if GTK4 else section.get_start_line()
                        location += f':{line + 1}'
                except (AttributeError, TypeError, RuntimeError):
                    pass
                self.warnings.append(f"CSS {location}: {error.message}")
            provider.connect('parsing-error', on_error)
            # Preserve relative imports by staging a temporary CSS file next to source
            # only when reading a saved file; unsaved sources use rewritten absolute URLs.
            css = entry.get('text', '')
            source_path = entry.get('path', '')
            if source_path:
                folder = Path(self.linux_path(source_path)).parent
                css = stage_css(css, folder)
            target = Path(self.workdir.name) / f'style-{index}.css'
            target.write_text(css, encoding='utf-8')
            self.css_source_paths[str(target)] = entry.get('sourcePath') or source_path or f'Unsaved provider {index + 1}'
            try:
                provider.load_from_path(str(target))
            except GLib.Error as error:
                self.warnings.append(str(error))
            if GTK4:
                Gtk.StyleContext.add_provider_for_display(Gdk.Display.get_default(), provider, priority)
            else:
                Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), provider, priority)
            self.providers.append(provider)

    @staticmethod
    def linux_path(path):
        if path.startswith('/'):
            return path
        if path.lower().startswith(('\\\\wsl.localhost\\', '\\\\wsl$\\')):
            parts = path.split('\\', 4)
            return '/' + parts[-1].replace('\\', '/')
        return subprocess.check_output(['wslpath', '-a', path], text=True).strip()

    def prepare_xml(self, source):
        if '<!DOCTYPE' in source.upper() or '<!ENTITY' in source.upper():
            raise ValueError('DTD and entities are not allowed in previews.')
        root = ET.fromstring(source)
        if root.tag != 'interface':
            raise ValueError('Expected GTK Builder interface.')
        objects = [node for node in root.iter() if node.tag in ('object', 'template')]
        ids = {node.get('id') for node in objects if node.get('id')}
        parents = {child: parent for parent in root.iter() for child in parent}
        keys = {node: f'n{i}' for i, node in enumerate(objects)}
        for i, node in enumerate(objects):
            key = f'n{i}'
            if node.tag == 'template':
                node.tag = 'object'
                node.set('class', node.attrib.pop('parent'))
            if not node.get('id'):
                identifier = f'__gnome_designer_{i}'
                while identifier in ids:
                    identifier += '_'
                node.set('id', identifier)
                ids.add(identifier)
            self.objects[key] = node.get('id')
            parent = parents.get(node)
            while parent is not None and parent not in keys:
                parent = parents.get(parent)
            self.parent_keys[key] = keys.get(parent)
            kind = node.get('class')
            self.source_types[key] = kind
            if node.find('layout/property') is not None:
                self.explicit_layout.add(key)
            if kind not in self.types and kind in self.adapters:
                replacement = self.adapters[kind]
                cls = self.types.get(replacement)
                if cls is None or not self.is_widget(cls):
                    raise ValueError(f'Invalid visual adapter for {kind}: {replacement}')
                known = {spec.name for spec in GObject.list_properties(self.gtype(cls))}
                for prop in node.findall('property'):
                    if prop.get('name') not in known:
                        node.remove(prop)
                node.set('class', replacement)
                self.warnings.append(f'Preview adapter: {kind} → {replacement}; custom drawing is not represented.')
                kind = replacement
            if kind not in self.types:
                raise ValueError(f'{kind} is not available in this GTK runtime. A design-time adapter is required.')
            cls = self.types[kind]
            if kind in ('MediaKitView', 'MediaKitControls'):
                for prop in node.findall('property'):
                    if prop.get('name') == 'session':
                        node.remove(prop)
                        self.warnings.append(f'{kind}: production session omitted from visual preview.')
            # Disallow arbitrary GtkBuilder-instantiated nonvisual services.
            safe = {'GtkAdjustment', 'GtkStringList', 'GtkListStore', 'GtkTreeStore', 'GtkTextBuffer', 'GtkEntryBuffer', 'GtkSizeGroup', 'GtkSingleSelection', 'GtkMultiSelection', 'GtkNoSelection', 'GtkSignalListItemFactory', 'GtkListItemFactory', 'GtkFilterListModel', 'GtkSortListModel', 'GtkTreeListModel', 'GtkSelectionFilterModel', 'GtkCustomFilter', 'GtkCustomSorter', 'GtkStackPage', 'GtkAssistantPage', 'GtkNotebookPage', 'GtkColumnViewColumn', 'GtkBuilderListItemFactory', 'GtkShortcutController', 'GtkEventControllerMotion', 'GtkEventControllerKey', 'GtkGestureClick', 'AdwTabPage', 'AdwViewStackPage', 'AdwComboRow', 'AdwBreakpoint', 'AdwBreakpointBin', 'GtkFileFilter'}
            # ATK properties are permitted only on an existing widget's accessible internal child.
            accessible_child = (not GTK4 and kind == 'AtkObject' and parent is not None
                                and parents.get(node) is not None
                                and parents[node].get('internal-child') == 'accessible'
                                and self.types.get(parent.get('class')) is not None
                                and self.is_widget(self.types[parent.get('class')]))
            # Layout managers are visual-only GObjects. Permit concrete known or explicitly
            # registered manager types only as a widget's layout-manager property.
            wrapper = parents.get(node)
            layout_manager = (GTK4 and wrapper is not None and wrapper.tag == 'property'
                              and wrapper.get('name') == 'layout-manager' and parent is not None
                              and self.types.get(parent.get('class')) is not None
                              and self.is_widget(self.types[parent.get('class')])
                              and GObject.type_is_a(self.gtype(cls), Gtk.LayoutManager.__gtype__)
                              and not GObject.type_test_flags(self.gtype(cls), GObject.TypeFlags.ABSTRACT)
                              and (kind in ('GtkBoxLayout', 'GtkBinLayout', 'GtkCenterLayout', 'GtkGridLayout', 'GtkFixedLayout', 'GtkOverlayLayout', 'GtkConstraintLayout', 'AdwClampLayout', 'AdwWrapLayout') or kind in self.native_types))
            if not self.is_widget(cls) and kind not in safe and not accessible_child and not layout_manager:
                raise ValueError(f'Nonvisual type {kind} is not supported by the preview allowlist.')
            for attr in ('constructor', 'type-func'):
                if attr in node.attrib:
                    raise ValueError(f'Unsupported GtkBuilder attribute {attr}.')
        for node, key in keys.items():
            block = node.find('accessibility')
            props = {} if block is None else {p.get('name'): p.text or '' for p in block.findall('property')}
            relations = [] if block is None else [r.get('name') or r.get('type') or '' for r in block.findall('relation')]
            self.accessible_source[key] = {'name': props.get('label', ''), 'description': props.get('description', ''), 'relations': relations}
        # Mnemonic targets are a source hint, not an AT-SPI name assertion.
        id_keys = {identifier: key for key, identifier in self.objects.items()}
        for node in keys:
            target = next((p.text for p in node.findall('property') if p.get('name') == 'mnemonic-widget'), None)
            if target in id_keys:
                self.accessible_source[id_keys[target]]['relations'].append('mnemonic-widget')
        for parent in root.iter():
            for child in list(parent):
                if child.tag in ('signal', 'binding', 'lookup', 'closure') or (child.tag == 'property' and any(k.startswith('bind-') for k in child.attrib)):
                    parent.remove(child)
                elif child.tag == 'property' and child.get('name') in ('application', 'action-name', 'action-target'):
                    parent.remove(child)
        roots = [node for node in root if node.tag == 'object' and self.is_widget(self.types[node.get('class')])]
        if not roots:
            raise ValueError('No top-level widget to preview.')
        return ET.tostring(root, encoding='unicode'), roots

    def render(self, request):
        self.clear()
        self.warnings = []
        self.text_scale = request.get('textScale', 100)
        validate_scale(int(os.environ.get('GDK_SCALE', '1')), self.text_scale, request.get('highContrast', False))
        if not GTK4:
            Gtk.Settings.get_default().set_property('gtk-theme-name', 'HighContrast' if request.get('highContrast', False) else self.base_theme)
        self.width = max(100, min(1800, int(request.get('width', 800))))
        self.height = max(100, min(980, int(request.get('height', 600))))
        self.requested_width, self.requested_height = self.width, self.height
        self.adapters = request.get('adapters', {})
        self.configure_native_types(request.get('nativeControls', self.native_configuration or []))
        for path in request.get('resources', []):
            resource = Gio.Resource.load(self.linux_path(path))
            Gio.resources_register(resource)
            self.resources.append(resource)
        self.apply_css(request)
        source, roots = self.prepare_xml(request['xml'])
        self.builder = Gtk.Builder.new_from_string(source, -1)
        for identifier in self.objects.values():
            candidate = self.builder.get_object(identifier)
            if not isinstance(candidate, Gtk.Widget):
                continue
            kind = candidate.__gtype__.name
            marker = {'MajorisUiToolbar': 'majoris-toolbar', 'MajorisUiToolbarGroup': 'majoris-toolbar-native-group'}.get(kind)
            if marker and not candidate.has_css_class(marker):
                raise ValueError(f'{kind} is not GtkBuilder-ready. Apply the documented upstream constructor fix and rebuild the Toolbar library.')
        root_id = self.objects.get(request.get('rootKey')) or request.get('rootId')
        selected = next((node for node in roots if node.get('id') == root_id), roots[0])
        widget = self.builder.get_object(selected.get('id'))
        if isinstance(widget, Gtk.Window):
            self.window = widget
        else:
            self.window = Gtk.Window()
            if GTK4:
                self.window.set_child(widget)
            else:
                self.window.add(widget)
        self.window.set_default_size(self.width, self.height)
        if request.get('gallery') or request.get('matrix'):
            self.configure_samples()
        elif request.get('nativeSamples'):
            self.configure_samples(native_only=True)
        if GTK4:
            if WAYLAND_QUALIFICATION:
                self.window.fullscreen()
            self.window.present()
        else:
            self.window.show_all()
            # show_all is needed for legacy files with implicit design-time visibility.
            parsed = ET.fromstring(source)
            for element in parsed.iter('object'):
                visible = next((p for p in element.findall('property') if p.get('name') == 'visible'), None)
                if visible is not None and (visible.text or '').lower() in ('false', '0', 'no'):
                    target = self.builder.get_object(element.get('id'))
                    if isinstance(target, Gtk.Widget) and target is not self.window:
                        target.hide()
        if request.get('rtl'):
            self.window.set_direction(Gtk.TextDirection.RTL)
            for identifier in self.objects.values():
                target = self.builder.get_object(identifier)
                if isinstance(target, Gtk.Widget):
                    target.set_direction(Gtk.TextDirection.RTL)
        if request.get('gallery') or request.get('matrix'):
            self.apply_states(request)
        return None

    def configure_samples(self, native_only=False):
        """Supply models only for disposable gallery objects; never touch application data."""
        for identifier in self.objects.values():
            widget = self.builder.get_object(identifier)
            kind = widget.__gtype__.name if isinstance(widget, Gtk.Widget) else ''
            if native_only:
                if kind not in self.native_types:
                    continue
            elif identifier != 'sample' and not identifier.startswith('sample_'):
                continue
            if GTK4 and kind == 'ImageKitView' and kind in self.native_types:
                texture = Gdk.MemoryTexture.new(160, 96, Gdk.MemoryFormat.R8G8B8A8,
                                                GLib.Bytes.new(sample_pixels()), 160 * 4)
                widget.set_texture(texture)
            elif GTK4 and kind in ('MajorisUiToolbar', 'MajorisUiToolbarGroup') and kind in self.native_types:
                if widget.get_first_child() is None:
                    for label in ('Open', 'Save'):
                        button = Gtk.Button(label=label)
                        button.add_css_class('majoris-toolbar-control')
                        button.set_valign(Gtk.Align.CENTER)
                        widget.append(button)
            elif native_only:
                continue
            elif GTK4 and isinstance(widget, Gtk.DropDown) and widget.get_model() is None:
                widget.set_model(Gtk.StringList.new(['First option', 'Second option', 'Third option']))
            elif GTK4 and isinstance(widget, (Gtk.ListView, Gtk.GridView, Gtk.ColumnView)) and widget.get_model() is None:
                model = Gtk.StringList.new(['Sample one', 'Sample two', 'Sample three'])
                widget.set_model(Gtk.SingleSelection.new(model))
                factory = Gtk.SignalListItemFactory()
                factory.connect('setup', lambda _factory, item: item.set_child(Gtk.Label()))
                factory.connect('bind', lambda _factory, item: item.get_child().set_label(item.get_item().get_string()))
                if isinstance(widget, Gtk.ColumnView):
                    widget.append_column(Gtk.ColumnViewColumn.new('Name', factory))
                else:
                    widget.set_factory(factory)
            elif not GTK4 and isinstance(widget, Gtk.ComboBoxText):
                widget.append_text('First option')
                widget.append_text('Second option')
                widget.set_active(0)

    def apply_states(self, request):
        flags = {'hover': Gtk.StateFlags.PRELIGHT, 'active': Gtk.StateFlags.ACTIVE,
                 'focused': Gtk.StateFlags.FOCUSED, 'checked': Gtk.StateFlags.CHECKED,
                 'selected': Gtk.StateFlags.SELECTED, 'backdrop': Gtk.StateFlags.BACKDROP}
        for identifier in self.objects.values():
            widget = self.builder.get_object(identifier)
            if not isinstance(widget, Gtk.Widget):
                continue
            if request.get('matrix'):
                if not identifier.startswith('sample_'):
                    continue
                state = identifier.removeprefix('sample_')
            elif identifier == 'sample':
                state = request.get('state', 'normal')
            else:
                continue
            if state == 'disabled':
                widget.set_sensitive(False)
            elif state in flags:
                if state == 'checked' and hasattr(widget, 'set_active'):
                    try:
                        widget.set_active(True)
                    except (TypeError, ValueError):
                        pass
                widget.set_state_flags(flags[state], False)

    def xid(self):
        if GTK4:
            return GdkX11.X11Surface.get_xid(self.window.get_surface())
        return GdkX11.X11Window.get_xid(self.window.get_window())

    @staticmethod
    def css_node(widget):
        context = widget.get_style_context()
        if GTK4:
            name = widget.get_css_name()
            classes = list(widget.get_css_classes())
        else:
            path = context.get_path()
            name = path.iter_get_object_name(path.length() - 1) or ''
            classes = list(context.list_classes())
        flags = widget.get_state_flags()
        states = [pseudo for flag, pseudo in [('PRELIGHT', 'hover'), ('ACTIVE', 'active'),
                  ('FOCUSED', 'focus'), ('INSENSITIVE', 'disabled'), ('CHECKED', 'checked'),
                  ('SELECTED', 'selected'), ('BACKDROP', 'backdrop'), ('LINK', 'link'),
                  ('VISITED', 'visited'), ('INCONSISTENT', 'indeterminate'),
                  ('FOCUS_VISIBLE', 'focus-visible'), ('FOCUS_WITHIN', 'focus-within'),
                  ('DIR_LTR', 'dir(ltr)'), ('DIR_RTL', 'dir(rtl)'), ('DROP_ACTIVE', 'drop(active)')]
                  if flags & getattr(Gtk.StateFlags, flag, 0)]
        return {'name': name, 'id': widget.get_name(), 'classes': classes, 'states': states, 'extendedStates': hasattr(Gtk.StateFlags, 'FOCUS_VISIBLE') and hasattr(Gtk.StateFlags, 'FOCUS_WITHIN')}

    @classmethod
    def css_ancestry(cls, widget, siblings=False):
        result = []
        while widget is not None:
            node = cls.css_node(widget)
            parent = widget.get_parent()
            if siblings:
                # Widget siblings approximate CSS node order; GTK may introduce internal nodes.
                children = []
                if GTK4 and parent is not None:
                    child = parent.get_first_child()
                    while child is not None:
                        children.append(child)
                        child = child.get_next_sibling()
                elif parent is not None and isinstance(parent, Gtk.Container):
                    children = list(parent.get_children())
                elif parent is None:
                    children = [widget]
                if widget in children and len(children) <= 512:
                    position = children.index(widget)
                    node.update(position=position + 1, siblingCount=len(children),
                                previousSiblings=[dict(cls.css_node(c), position=i + 1, siblingCount=len(children))
                                                  for i, c in enumerate(children[:position])])
            result.append(node)
            widget = parent
        return result

    @staticmethod
    def computed_style(widget):
        context = widget.get_style_context()
        flags = widget.get_state_flags()
        result = {}
        for name in ('margin', 'padding', 'border'):
            try:
                method = getattr(context, 'get_' + name)
                box = method() if GTK4 else method(flags)
                for side in ('top', 'right', 'bottom', 'left'):
                    result[f'{name}-{side}' + ('-width' if name == 'border' else '')] = str(getattr(box, side)) + 'px'
            except (AttributeError, TypeError, RuntimeError):
                continue
        if not GTK4:
            try:
                result['background-color'] = context.get_background_color(flags).to_string()
            except (AttributeError, TypeError, RuntimeError):
                pass
        return result

    def accessibility(self, widget, key):
        """Collect public native metadata and explicitly labeled GTK4 source hints."""
        source = self.accessible_source.get(key, {})
        name, description = source.get('name', ''), source.get('description', '')
        origin = 'source hint' if name else 'unknown'
        role = ''
        if GTK4:
            role = self.scalar(widget.get_accessible_role())
            if not name and hasattr(widget, 'get_label'):
                label = widget.get_label()
                if isinstance(label, str) and label.strip():
                    name, origin = label, 'widget label hint'
            if not name and widget.get_tooltip_text():
                name, origin = widget.get_tooltip_text(), 'tooltip hint'
        else:
            accessible = widget.get_accessible()
            if accessible is not None:
                role = self.scalar(accessible.get_role())
                name = accessible.get_name() or ''
                description = accessible.get_description() or ''
                origin = 'native ATK'
                relations = accessible.ref_relation_set()
                if relations is not None and relations.contains(Atk.RelationType.LABELLED_BY):
                    source = dict(source, relations=[*source.get('relations', []), 'native labelled-by'])
        # Buttons commonly draw text using an internal GtkLabel. Report that label's
        # actual layout where available, rather than the enclosing button allocation.
        label = widget if isinstance(widget, Gtk.Label) else None
        if label is None and isinstance(widget, Gtk.Button) and hasattr(widget, 'get_child'):
            child = widget.get_child()
            if isinstance(child, Gtk.Label):
                label = child
        text, ellipsized, clipped = '', False, False
        foreground = ''
        font_pixels, font_weight = 0.0, 0
        if label is not None and label.get_mapped():
            text = label.get_text()
            layout = label.get_layout()
            ellipsized = layout.is_ellipsized()
            ink, logical = layout.get_pixel_extents()
            clipped = (logical.width > label.get_allocated_width() + 1 or
                       logical.height > label.get_allocated_height() + 1)
            context = label.get_style_context()
            foreground = (context.get_color() if GTK4 else context.get_color(label.get_state_flags())).to_string()
            font = layout.get_font_description() or label.get_pango_context().get_font_description()
            if font is not None:
                font_pixels = font.get_size() / Pango.SCALE
                if not font.get_size_is_absolute():
                    dpi = PangoCairo.context_get_resolution(label.get_pango_context())
                    font_pixels *= (dpi if dpi > 0 else 96) / 72
                font_weight = int(font.get_weight())
        return {'role': role, 'name': name, 'description': description, 'nameOrigin': origin,
                'relations': source.get('relations', []), 'focusable': widget.get_focusable() if GTK4 else widget.get_can_focus(),
                'focused': widget.has_focus(), 'enabled': widget.is_sensitive(), 'text': text,
                'ellipsized': ellipsized, 'clipped': clipped, 'textForeground': foreground,
                'fontPixels': font_pixels, 'fontWeight': font_weight}

    def safe_accessibility(self, widget, key):
        try:
            return self.accessibility(widget, key)
        except (AttributeError, TypeError, RuntimeError, ValueError, ImportError) as error:
            return {'nameOrigin': 'unavailable: ' + str(error)}

    def focused_key(self):
        widget = self.window.get_focus()
        while widget is not None:
            for key, identifier in self.objects.items():
                if self.builder.get_object(identifier) == widget:
                    return key
            widget = widget.get_parent()
        return None

    def native_values(self, widget):
        """Read only visual evidence; never invoke application methods or sessions."""
        names = {'ImageKitView': ('state', 'image-width', 'image-height', 'fit-mode'),
                 'MediaKitView': ('session',), 'MediaKitControls': ('session',),
                 'MajorisUiToolbar': ('compact', 'divider'), 'MajorisUiToolbarGroup': ('visible',)}
        result = {}
        if widget.__gtype__.name not in self.native_types:
            return result
        for name in names.get(widget.__gtype__.name, ()):
            try:
                value = widget.get_property(name)
                result[name] = ('none' if value is None else 'attached') if name == 'session' else self.scalar(value)
            except (AttributeError, TypeError, RuntimeError):
                continue
        return result

    def layout_evidence(self, widget, key):
        """Only trust direct native parent relationships, not substitutions or internal wrappers."""
        parent_key = self.parent_keys.get(key)
        if parent_key is None or self.source_types.get(key) != widget.__gtype__.name:
            return None, None
        parent = self.builder.get_object(self.objects[parent_key])
        if (not isinstance(parent, Gtk.Widget) or widget.get_parent() != parent
                or self.source_types.get(parent_key) != parent.__gtype__.name):
            return None, None
        grid, layout = None, None
        try:
            grid = grid_evidence(Gtk, GTK4, parent, widget)
            # GTK emits critical diagnostics if get_layout_child is used on a manager
            # without a child type. Request only when Builder already accepted explicit
            # per-child layout properties; standard grid/fixed/overlay have static adapters.
            if GTK4 and key in self.explicit_layout and not isinstance(parent, (Gtk.Grid, Gtk.Fixed, Gtk.Overlay)):
                manager = parent.get_layout_manager()
                if manager is not None:
                    child = manager.get_layout_child(widget)
                    if child is not None:
                        layout = child_metadata(GObject, manager, child, self.scalar)
                        layout['parentKey'] = parent_key
        except (AttributeError, TypeError, RuntimeError, ValueError, OverflowError):
            pass
        return grid, layout

    def capture(self):
        if not self.window:
            raise ValueError('Render a widget first.')
        surface = self.window.get_surface() if GTK4 else self.window.get_window()
        width = surface.get_width()
        height = surface.get_height()
        scale = self.window.get_scale_factor()
        fractional = None
        if WAYLAND_QUALIFICATION:
            if not hasattr(surface, 'get_scale'):
                raise ValueError('GTK 4.12 or later is required for fractional surface evidence.')
            png = subprocess.check_output(['grim', '-o', 'HEADLESS-1', '-s', str(surface.get_scale()), '-'], timeout=10)
            pixel_width, pixel_height = png_dimensions(png)
            fractional = {'surfaceScale': surface.get_scale(), 'bufferScale': scale,
                          'backend': 'wayland', 'fullscreen': self.window.is_fullscreen()}
        else:
            xid = self.xid()
            subprocess.run(['xdotool', 'windowmove', str(xid), '0', '0'], check=False, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            pixel_width, pixel_height = physical_size(width, height, scale)
            png = subprocess.check_output(['import', '-window', 'root', '-crop', f'{pixel_width}x{pixel_height}+0+0', '+repage', 'png:-'], timeout=10)
            if png_dimensions(png) != (pixel_width, pixel_height):
                raise ValueError('The preview exceeds the Xvfb capture surface; reduce logical size.')
        bounds = []
        for key, identifier in self.objects.items():
            widget = self.builder.get_object(identifier)
            if not isinstance(widget, Gtk.Widget) or not widget.get_mapped():
                continue
            try:
                if GTK4:
                    ok, rect = widget.compute_bounds(self.window)
                    if not ok:
                        continue
                    x, y, w, h = rect.get_x(), rect.get_y(), rect.get_width(), rect.get_height()
                    classes = list(widget.get_css_classes())
                else:
                    coords = widget.translate_coordinates(self.window, 0, 0)
                    if coords is None:
                        continue
                    x, y = coords[-2:]
                    w, h = widget.get_allocated_width(), widget.get_allocated_height()
                    classes = list(widget.get_style_context().list_classes())
                context = widget.get_style_context()
                color = context.get_color() if GTK4 else context.get_color(widget.get_state_flags())
                description = widget.get_pango_context().get_font_description()
                state = str(widget.get_state_flags())
                grid, layout = self.layout_evidence(widget, key)
                bounds.append({'gridEvidence': grid, 'layoutEvidence': layout, 'key': key, 'type': widget.__gtype__.name, 'x': x, 'y': y, 'width': w, 'height': h, 'classes': classes, 'foreground': color.to_string(), 'font': description.to_string() if description else '', 'state': state, 'cssName': self.css_node(widget)['name'], 'ancestry': self.css_ancestry(widget), 'computedStyle': self.computed_style(widget), 'parentKey': self.parent_keys.get(key), 'orientation': self.scalar(widget.get_orientation()) if hasattr(widget, 'get_orientation') else '', 'accessibility': self.safe_accessibility(widget, key), 'nativeOrigin': self.native_types.get(widget.__gtype__.name, ''), 'nativeValues': self.native_values(widget)})
            except (TypeError, AttributeError, RuntimeError):
                continue
        high_contrast = Adw.StyleManager.get_default().get_high_contrast() if GTK4 else Gtk.Settings.get_default().get_property('gtk-theme-name') == 'HighContrast'
        return {'png': base64.b64encode(png).decode(), 'width': width, 'height': height, 'widgets': bounds, 'warnings': self.warnings, 'fractional': fractional,
                'quality': {'scale': scale, 'pixelWidth': pixel_width, 'pixelHeight': pixel_height, 'textScale': self.text_scale,
                            'highContrast': high_contrast, 'requestedWidth': self.requested_width, 'requestedHeight': self.requested_height,
                            'focusKey': self.focused_key(), 'gtkVersion': int(args.gtk), 'dpi': Gtk.Settings.get_default().get_property('gtk-xft-dpi') / 1024, 'baseDpi': self.base_dpi / 1024}}

    def inspect_css(self, request):
        """Return native values plus a guarded, node-only diagnostic tree snapshot."""
        identifier = self.objects.get(request.get('key'))
        widget = self.builder.get_object(identifier) if identifier and self.builder else None
        if not isinstance(widget, Gtk.Widget):
            raise ValueError('Select a rendered widget first.')
        context = widget.get_style_context()
        flags = Gtk.StyleContextPrintFlags.SHOW_STYLE
        if request.get('recursive', True):
            flags |= Gtk.StyleContextPrintFlags.RECURSE
        provenance = []
        source_lines = {}
        if not GTK4:
            # GTK3 publicly exposes the section of a computed longhand. GTK4 does not.
            properties = ['color', 'background-color', 'background-image', 'opacity', 'font-family',
                          'font-size', 'font-weight', 'font-style', 'min-width', 'min-height',
                          'outline-color', 'outline-width', 'outline-style', 'box-shadow', 'text-shadow',
                          'background-repeat', 'background-position', 'background-size', 'background-clip', 'background-origin',
                          'border-image-source', 'border-image-slice', 'border-image-width', 'border-image-repeat',
                          'text-decoration-line', 'text-decoration-style', 'text-decoration-color',
                          'transition-property', 'transition-duration', 'transition-delay', 'transition-timing-function']
            properties += ['border-' + corner + '-radius' for corner in ('top-left', 'top-right', 'bottom-right', 'bottom-left')]
            properties += [f'{name}-{side}' for name in ('margin', 'padding')
                           for side in ('top', 'right', 'bottom', 'left')]
            properties += [f'border-{side}-{name}' for side in ('top', 'right', 'bottom', 'left')
                           for name in ('color', 'style', 'width')]
            for name in properties:
                try:
                    section = context.get_section(name)
                    if section is None:
                        continue
                    file = section.get_file()
                    path = file.get_path() if file is not None else None
                    uri = file.get_uri() if file is not None else ''
                    mapped = self.css_source_paths.get(path)
                    line_text = end_text = None
                    end_line = section.get_end_line() + 1
                    end_column = section.get_end_position() + 1
                    if path:
                        try:
                            if path not in source_lines:
                                source_lines[path] = Path(path).read_text(encoding='utf-8').split('\n') if Path(path).stat().st_size <= 4 * 1024 * 1024 else []
                            lines = source_lines[path]
                            line_text = lines[section.get_start_line()]
                            end_text = lines[end_line - 1]
                        except (OSError, UnicodeError, IndexError):
                            pass
                    provenance.append({'property': name, 'path': mapped or path or uri,
                                       'endLine': end_line, 'endColumn': end_column,
                                       'lineText': line_text, 'endLineText': end_text,
                                       'line': section.get_start_line() + 1,
                                       'column': section.get_start_position() + 1,
                                       'staged': mapped is not None})
                except (AttributeError, TypeError, RuntimeError):
                    continue
        computed = self.computed_style(widget)
        computed['color'] = (context.get_color() if GTK4 else context.get_color(widget.get_state_flags())).to_string()
        description = widget.get_pango_context().get_font_description()
        computed['font (Pango context)'] = description.to_string() if description else ''
        root = widget
        while root.get_parent() is not None:
            root = root.get_parent()
        nodes, node_warning = [], ''
        try:
            raw = root.get_style_context().to_string(Gtk.StyleContextPrintFlags.RECURSE)
            nodes = parse_nodes(raw, 4 if GTK4 else 3)
        except (ValueError, RuntimeError, TypeError, AttributeError) as error:
            node_warning = str(error)
        # Read native named colors from the selected widget's context, not from a guessed provider.
        colors = {}
        for name in request.get('colorNames', [])[:512]:
            if not isinstance(name, str) or not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_-]*', name):
                continue
            try:
                found, rgba = context.lookup_color(name)
                if found:
                    colors[name] = rgba.to_string()
            except (AttributeError, TypeError, RuntimeError):
                continue
        return {'text': context.to_string(flags), 'provenance': provenance,
                'nodes': nodes, 'nodeWarning': node_warning, 'namedColors': colors,
                'gtkMinor': Gtk.get_minor_version(),
                'ancestry': self.css_ancestry(widget, siblings=True),
                'computed': computed, 'gtkVersion': 4 if GTK4 else 3}

    def input(self, request):
        if not self.window:
            raise ValueError('Render a widget first.')
        if WAYLAND_QUALIFICATION:
            raise ValueError('Wayland qualification is capture-only.')
        kind = request.get('kind')
        if kind in ('move', 'click', 'down', 'up', 'scroll'):
            surface = self.window.get_surface() if GTK4 else self.window.get_window()
            x, y = physical_point(request.get('x', 0), request.get('y', 0), self.window.get_scale_factor(), surface.get_width(), surface.get_height())
            commands = ['xdotool', 'mousemove', str(x), str(y)]
            if kind != 'move':
                action = {'click': 'click', 'down': 'mousedown', 'up': 'mouseup', 'scroll': 'click'}[kind]
                commands += [action, str(max(1, min(5, int(request.get('button', 1)))))]
        elif kind == 'focus-step':
            commands = ['xdotool', 'windowfocus', '--sync', str(self.xid()), 'key', 'shift+Tab' if request.get('backwards') else 'Tab']
        elif kind == 'key':
            key = str(request.get('key', ''))
            if not re.fullmatch(r'[A-Za-z0-9_+\-]+', key):
                raise ValueError('Invalid key name.')
            commands = ['xdotool', 'key', '--', key]
        elif kind == 'text':
            commands = ['xdotool', 'type', '--', str(request.get('text', ''))]
        else:
            raise ValueError('Unknown input kind.')
        subprocess.run(commands, check=True, timeout=5)


renderer = Renderer()
loop = GLib.MainLoop()


def respond(result=None, error=None):
    print(json.dumps({'error': str(error)} if error is not None else {'result': result}, ensure_ascii=True), flush=True)


def finish_capture():
    try:
        respond(renderer.capture())
    except Exception as error:
        respond(error=error)
    return False


def inspect_accessibility():
    if not renderer.window:
        raise ValueError('Render a widget first.')
    output = tempfile.TemporaryFile()
    try:
        worker = subprocess.Popen([sys.executable, str(Path(__file__).with_name('atspi_inspector.py')), str(os.getpid())],
                                  stdout=output, stderr=subprocess.DEVNULL)
    except Exception:
        output.close()
        raise
    import time
    deadline = time.monotonic() + 15

    def poll():
        if worker.poll() is None and time.monotonic() < deadline:
            return True
        try:
            if worker.poll() is None:
                worker.kill()
                worker.wait()
                raise TimeoutError('AT-SPI reader timed out.')
            output.seek(0)
            if worker.returncode:
                raise RuntimeError('AT-SPI reader exited unsuccessfully.')
            result = json.loads(output.read(4 * 1024 * 1024))
            from collections import Counter
            ids = {identifier: key for key, identifier in renderer.objects.items()}
            nodes = result.get('nodes', [])
            counts = Counter(node.get('accessibleId') for node in nodes)
            for node in nodes:
                identifier = node.get('accessibleId')
                node['widgetKey'] = ids.get(identifier) if identifier and counts[identifier] == 1 else None
            respond(result)
        except Exception as error:
            respond(error=error)
        finally:
            output.close()
        return False

    GLib.timeout_add(50, poll)


def probe_focus(include_before=False):
    before = renderer.capture()
    renderer.input({'kind': 'focus-step', 'backwards': False})

    def finish():
        try:
            after = renderer.capture()
            result = {'frame': after, 'measurement': measure_focus(before, after)}
            if include_before:
                result['beforePng'] = before['png']
            respond(result)
        except Exception as error:
            respond(error=error)
        return False

    GLib.timeout_add(350, finish)


def on_input(_source, _condition):
    line = sys.stdin.readline()
    if not line:
        loop.quit()
        return False
    try:
        request = json.loads(line)
        method = request.get('method')
        if method == 'catalog':
            renderer.configure_native_types(request.get('nativeControls', renderer.native_configuration or []))
            respond(renderer.catalog())
        elif method == 'render':
            renderer.render(request)
            if WAYLAND_QUALIFICATION:
                import time
                deadline = time.monotonic() + 5

                def wait_fullscreen():
                    if renderer.window.is_fullscreen() or time.monotonic() >= deadline:
                        return finish_capture()
                    return True

                GLib.timeout_add(700, wait_fullscreen)
            else:
                GLib.timeout_add(180, finish_capture)
        elif method == 'input':
            renderer.input(request)
            GLib.timeout_add(100, finish_capture)
        elif method == 'capture':
            respond(renderer.capture())
        elif method == 'inspect-accessibility':
            inspect_accessibility()
        elif method == 'probe-focus':
            probe_focus(request.get('includeBefore') is True)
        elif method == 'inspect-css':
            respond(renderer.inspect_css(request))
        else:
            raise ValueError('Unknown request method.')
    except Exception as error:
        respond(error=error)
    return True


GLib.io_add_watch(sys.stdin, GLib.IO_IN | GLib.IO_HUP, on_input)
loop.run()
renderer.clear()
