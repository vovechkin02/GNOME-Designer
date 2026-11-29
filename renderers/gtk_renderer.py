#!/usr/bin/env python3
"""Isolated native GTK preview worker; stdin/stdout carry newline-delimited JSON."""
import argparse
import base64
import json
import os
import re
import shutil
import uuid
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

import gi
from theme_project import ThemeStager, theme_names
from design_templates import TemplateExpander, apply_design_values, objects as builder_objects
from project_assets import PreviewAssets
from native_controls import sample_pixels
from gallery_samples import sample_items, populate as populate_gallery, install_menu_actions
from layout_metadata import grid_evidence, child_metadata
from widget_catalog import WidgetCatalog
from native_style_inspector import NativeStyleInspector
from renderer_protocol import RendererProtocol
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
# Keep generated native themes inside this worker; preserve installed user and system lookup paths.
ORIGINAL_DATA_HOME = os.environ.get('XDG_DATA_HOME', str(Path.home() / '.local/share'))
ORIGINAL_DATA_DIRS = os.environ.get('XDG_DATA_DIRS', '/usr/local/share:/usr/share').split(':')
THEME_DATA = tempfile.TemporaryDirectory(prefix='gnome-designer-theme-')
os.environ['XDG_DATA_HOME'] = THEME_DATA.name
os.environ['XDG_DATA_DIRS'] = ':'.join(dict.fromkeys([ORIGINAL_DATA_HOME, *ORIGINAL_DATA_DIRS]))
os.environ.pop('GTK_THEME', None)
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
        self.preview_popup = None
        self.popup_anchor = None
        self.builder = None
        self.providers = []
        self.css_source_paths = {}
        self.theme_generation = None
        self.style_generation = None
        self.resources = []
        self.project_assets = PreviewAssets()
        self.parent_keys = {}
        self.source_types = {}
        self.explicit_layout = set()
        self.adapters = {}
        self.objects = {}
        self.warnings = []
        self.width = 800
        self.height = 600
        self.workdir = tempfile.TemporaryDirectory(prefix='gnome-designer-')
        self.widget_catalog = WidgetCatalog(gi, GObject, Gtk, int(args.gtk),
                                            adw=Adw if GTK4 else None, atk=Atk if not GTK4 else None)
        self.style_inspector = NativeStyleInspector(Gtk, int(args.gtk))
        self.accessible_source = {}
        self.text_scale = 100
        self.requested_width = 800
        self.requested_height = 600
        self.base_theme = Gtk.Settings.get_default().get_property('gtk-theme-name')
        self.base_dpi = Gtk.Settings.get_default().get_property('gtk-xft-dpi')
        if self.base_dpi <= 0:
            self.base_dpi = 96 * 1024

    def clear(self):
        if self.preview_popup is not None:
            popup, self.preview_popup = self.preview_popup, None
            if isinstance(popup, Gtk.Popover):
                popup.popdown()
                if self.popup_anchor is not None:
                    self.popup_anchor.set_popover(None)
            elif GTK4:
                popup.force_close()
        self.popup_anchor = None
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
        Gtk.Settings.get_default().set_property('gtk-theme-name', self.base_theme)
        if self.theme_generation is not None:
            shutil.rmtree(self.theme_generation, ignore_errors=True)
            self.theme_generation = None
        if self.style_generation is not None:
            shutil.rmtree(self.style_generation, ignore_errors=True)
            self.style_generation = None

    def apply_css(self, request):
        settings = Gtk.Settings.get_default()
        settings.set_property('gtk-xft-dpi', round(self.base_dpi * self.text_scale / 100))
        settings.set_property('gtk-application-prefer-dark-theme', bool(request.get('dark')))
        if GTK4:
            Adw.StyleManager.get_default().set_color_scheme(Adw.ColorScheme.FORCE_DARK if request.get('dark') else Adw.ColorScheme.FORCE_LIGHT)
        entries = request.get('styles', [])
        requested_theme = request.get('themeName') or self.base_theme
        if not isinstance(requested_theme, str) or not re.fullmatch(r'[\w .+\-]+', requested_theme) or requested_theme in ('.', '..'):
            raise ValueError('Invalid GTK theme name.')
        if request.get('highContrast') and not GTK4:
            requested_theme = 'HighContrast'
        self.style_generation = Path(self.workdir.name) / ('styles-' + uuid.uuid4().hex)
        base_count = sum(bool(entry.get('nativeBase')) for entry in entries)
        if base_count > 1:
            raise ValueError('Only one native base theme entry may be active.')
        if requested_theme != self.base_theme and requested_theme not in self.themes({}):
            raise ValueError('Installed GTK theme not found: ' + requested_theme)
        settings.set_property('gtk-theme-name', requested_theme)
        for index, entry in enumerate(entries):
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
            css = entry.get('text', '')
            source_path = entry.get('path', '')
            source = self.linux_path(source_path) if source_path else None
            stager = ThemeStager(self.style_generation / str(index), entry.get('drafts'), self.linux_path)
            label = entry.get('sourcePath') or source_path or f'Unsaved provider {index + 1}'
            if entry.get('sassRoot'):
                css = stager.compile_sass(source, self.linux_path(entry['sassRoot']), css)
                label += ' (compiled Sass; no exact source mapping)'
            if entry.get('nativeBase') and not request.get('highContrast'):
                name = 'Designer-' + uuid.uuid4().hex
                self.theme_generation = Path(THEME_DATA.name) / 'themes' / name
                target = self.theme_generation / f'gtk-{args.gtk}.0' / 'gtk.css'
                stager.stage(css, source, label, target=target)
                # GTK selects gtk-dark.css in dark mode; the profile already selected the variant.
                dark_target = target.with_name('gtk-dark.css')
                shutil.copyfile(target, dark_target)
                self.css_source_paths.update(stager.source_paths)
                self.css_source_paths[str(dark_target)] = label
                try:
                    provider.load_from_path(str(target))
                except GLib.Error as error:
                    self.warnings.append(str(error))
                settings.set_property('gtk-theme-name', name)
                if GTK4:
                    self.warnings.append('Native GTK4 theme selected; libadwaita may supply its own stylesheet layers.')
                continue
            if entry.get('nativeBase'):
                self.warnings.append('Native base theme suppressed by high-contrast preview.')
                continue
            target = stager.stage(css, source, label)
            self.css_source_paths.update(stager.source_paths)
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

    def prepare_xml(self, source, request=None):
        request = request or {}
        expander = TemplateExpander(request.get('templates', []), lambda name: name in self.widget_catalog.types, self.widget_catalog.object_reference)
        root, keys, expanded, warnings = expander.prepare(source)
        self.warnings.extend(warnings)
        apply_design_values(root, request.get('designValues', {}), request.get('simulateBindings', False), self.warnings)
        objects = builder_objects(root)
        parents = {child: parent for parent in root.iter() for child in parent}
        for node in objects:
            key = keys.get(node)
            parent = parents.get(node)
            while parent is not None and parent.tag not in ('object', 'template'):
                parent = parents.get(parent)
            kind = node.get('class')
            if key is not None:
                self.objects[key] = node.get('id')
                source_parent = parent
                while source_parent is not None and source_parent not in keys:
                    source_parent = parents.get(source_parent)
                self.parent_keys[key] = keys.get(source_parent)
                self.source_types[key] = expander.source_types[node]
                if node.find('layout/property') is not None:
                    self.explicit_layout.add(key)
            if node in expanded and kind in self.widget_catalog.types:
                known = self.widget_catalog.properties(self.widget_catalog.types[kind])
                for prop in node.findall('property'):
                    if prop.get('name') not in known:
                        if len(prop):
                            raise ValueError(f'Template {kind}: custom object property {prop.get("name")} needs a native adapter.')
                        node.remove(prop)
                        self.warnings.append(f'Template {kind}: custom property {prop.get("name")} omitted after sample binding resolution.')
            if kind not in self.widget_catalog.types and kind in self.adapters:
                replacement = self.adapters[kind]
                cls = self.widget_catalog.types.get(replacement)
                if cls is None or not self.widget_catalog.is_widget(cls):
                    raise ValueError(f'Invalid visual adapter for {kind}: {replacement}')
                known = self.widget_catalog.properties(cls)
                for prop in node.findall('property'):
                    if prop.get('name') not in known:
                        node.remove(prop)
                node.set('class', replacement)
                self.warnings.append(f'Preview adapter: {kind} → {replacement}; custom drawing is not represented.')
                kind = replacement
            if kind not in self.widget_catalog.types:
                raise ValueError(f'{kind} is not available in this GTK runtime. A design-time adapter is required.')
            cls = self.widget_catalog.types[kind]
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
                                and self.widget_catalog.types.get(parent.get('class')) is not None
                                and self.widget_catalog.is_widget(self.widget_catalog.types[parent.get('class')]))
            # Layout managers are visual-only GObjects. Permit concrete known or explicitly
            # registered manager types only as a widget's layout-manager property.
            wrapper = parents.get(node)
            layout_manager = (GTK4 and wrapper is not None and wrapper.tag == 'property'
                              and wrapper.get('name') == 'layout-manager' and parent is not None
                              and self.widget_catalog.types.get(parent.get('class')) is not None
                              and self.widget_catalog.is_widget(self.widget_catalog.types[parent.get('class')])
                              and GObject.type_is_a(self.widget_catalog.gtype(cls), Gtk.LayoutManager.__gtype__)
                              and not GObject.type_test_flags(self.widget_catalog.gtype(cls), GObject.TypeFlags.ABSTRACT)
                              and (kind in ('GtkBoxLayout', 'GtkBinLayout', 'GtkCenterLayout', 'GtkGridLayout', 'GtkFixedLayout', 'GtkOverlayLayout', 'GtkConstraintLayout', 'AdwClampLayout', 'AdwWrapLayout') or kind in self.widget_catalog.native_types))
            if not self.widget_catalog.is_widget(cls) and kind not in safe and not accessible_child and not layout_manager:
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
                if child.tag in ('signal', 'binding', 'lookup', 'closure') or (child.tag == 'property' and (any(k.startswith('bind-') for k in child.attrib) or any(e.tag in ('lookup', 'closure', 'binding') for e in child))):
                    parent.remove(child)
                elif child.tag == 'property' and child.get('name') in ('application', 'action-name', 'action-target'):
                    parent.remove(child)
        roots = [node for node in root if node in keys and node.tag == 'object' and self.widget_catalog.is_widget(self.widget_catalog.types[node.get('class')])]
        if not roots:
            raise ValueError('No top-level widget to preview.')
        return ET.tostring(root, encoding='unicode'), roots

    def render(self, request):
        self.clear()
        self.warnings = []
        self.text_scale = request.get('textScale', 100)
        validate_scale(int(os.environ.get('GDK_SCALE', '1')), self.text_scale, request.get('highContrast', False))
        self.width = max(100, min(1800, int(request.get('width', 800))))
        self.height = max(100, min(980, int(request.get('height', 600))))
        self.requested_width, self.requested_height = self.width, self.height
        self.adapters = request.get('adapters', {})
        self.widget_catalog.configure_native_types(request.get('nativeControls', self.widget_catalog.native_configuration or []))
        for path in request.get('resources', []):
            resource = Gio.Resource.load(self.linux_path(path))
            Gio.resources_register(resource)
            self.resources.append(resource)
        self.project_assets.apply(Gtk, Gdk, GTK4, request, self.linux_path, PangoCairo)
        self.apply_css(request)
        source, roots = self.prepare_xml(request['xml'], request)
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
        elif isinstance(widget, Gtk.Popover) or (GTK4 and hasattr(Adw, 'Dialog') and isinstance(widget, Adw.Dialog)):
            if WAYLAND_QUALIFICATION:
                raise ValueError('Standalone popup scenes are not supported in fractional qualification.')
            self.window = Gtk.Window()
            anchor = Gtk.MenuButton(label='Preview anchor') if isinstance(widget, Gtk.Popover) else Gtk.Button(label='Preview anchor')
            anchor.set_halign(Gtk.Align.CENTER)
            anchor.set_valign(Gtk.Align.CENTER)
            if GTK4:
                self.window.set_child(anchor)
            else:
                self.window.add(anchor)
            self.preview_popup = widget
            if isinstance(widget, Gtk.Popover):
                if (GTK4 and widget.get_parent() is not None) or (not GTK4 and widget.get_relative_to() is not None):
                    raise ValueError('This popover is attached to another widget. Preview its owning window and use Interact or Show selected popup.')
                anchor.set_popover(widget)
                self.popup_anchor = anchor
            self.warnings.append('Standalone popup/dialog uses a disposable preview host; separate popup surfaces may be clipped or have no source selection bounds.')
        else:
            self.window = Gtk.Window()
            if GTK4:
                self.window.set_child(widget)
            else:
                self.window.add(widget)
        self.window.set_default_size(self.width, self.height)
        if request.get('gallery') or request.get('matrix'):
            self.configure_samples(gallery_request=request)
            if request.get('galleryScene') == 'menu':
                install_menu_actions(Gio, self.window)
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
        if self.preview_popup is None and request.get('popupKey'):
            popup = self.builder.get_object(self.objects.get(request['popupKey'], ''))
            if isinstance(popup, Gtk.Popover):
                anchor = popup.get_parent() if GTK4 else popup.get_relative_to()
                if anchor is None or not anchor.get_mapped():
                    raise ValueError('The selected popover needs a mapped owning widget in the current preview.')
                self.preview_popup = popup
            elif GTK4 and hasattr(Adw, 'Dialog') and isinstance(popup, Adw.Dialog):
                self.preview_popup = popup
            else:
                raise ValueError('Select a GtkPopover or AdwDialog to preview.')
        if self.preview_popup is not None:
            if isinstance(self.preview_popup, Gtk.Popover):
                self.preview_popup.popup()
            else:
                self.preview_popup.present(self.window)
        if request.get('rtl'):
            self.window.set_direction(Gtk.TextDirection.RTL)
            for identifier in self.objects.values():
                target = self.builder.get_object(identifier)
                if isinstance(target, Gtk.Widget):
                    target.set_direction(Gtk.TextDirection.RTL)
        if request.get('gallery') or request.get('matrix'):
            self.apply_states(request)
            if request.get('galleryScene') == 'menu' and request.get('galleryOpenMenu'):
                menu = self.builder.get_object('sample')
                if isinstance(menu, Gtk.MenuButton) and menu.get_sensitive():
                    if GTK4:
                        menu.popup()
                    else:
                        menu.set_active(True)
        return None

    def configure_samples(self, native_only=False, gallery_request=None):
        """Supply models only for disposable gallery objects; never touch application data."""
        items = sample_items(gallery_request) if gallery_request is not None and 'galleryItems' in gallery_request else None
        for identifier in self.objects.values():
            widget = self.builder.get_object(identifier)
            kind = widget.__gtype__.name if isinstance(widget, Gtk.Widget) else ''
            if native_only:
                if kind not in self.widget_catalog.native_types:
                    continue
            elif identifier != 'sample' and not identifier.startswith('sample_'):
                continue
            if GTK4 and kind == 'ImageKitView' and kind in self.widget_catalog.native_types:
                texture = Gdk.MemoryTexture.new(160, 96, Gdk.MemoryFormat.R8G8B8A8,
                                                GLib.Bytes.new(sample_pixels()), 160 * 4)
                widget.set_texture(texture)
            elif GTK4 and kind in ('MajorisUiToolbar', 'MajorisUiToolbarGroup') and kind in self.widget_catalog.native_types:
                if widget.get_first_child() is None:
                    for label in ('Open', 'Save'):
                        button = Gtk.Button(label=label)
                        button.add_css_class('majoris-toolbar-control')
                        button.set_valign(Gtk.Align.CENTER)
                        widget.append(button)
            elif native_only:
                continue
            elif items is not None and populate_gallery(Gtk, Adw if GTK4 else None, GTK4, widget, items):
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

    def accessibility(self, widget, key):
        """Collect public native metadata and explicitly labeled GTK4 source hints."""
        source = self.accessible_source.get(key, {})
        name, description = source.get('name', ''), source.get('description', '')
        origin = 'source hint' if name else 'unknown'
        role = ''
        if GTK4:
            role = self.widget_catalog.scalar(widget.get_accessible_role())
            if not name and hasattr(widget, 'get_label'):
                label = widget.get_label()
                if isinstance(label, str) and label.strip():
                    name, origin = label, 'widget label hint'
            if not name and widget.get_tooltip_text():
                name, origin = widget.get_tooltip_text(), 'tooltip hint'
        else:
            accessible = widget.get_accessible()
            if accessible is not None:
                role = self.widget_catalog.scalar(accessible.get_role())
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
        if GTK4 and hasattr(widget, 'get_current_breakpoint'):
            try:
                breakpoint = widget.get_current_breakpoint()
                result['current-breakpoint'] = ('none' if breakpoint is None else next((key for key, identifier in self.objects.items() if self.builder.get_object(identifier) == breakpoint), 'active (expanded template)'))
            except (AttributeError, TypeError, RuntimeError):
                pass
        if widget.__gtype__.name not in self.widget_catalog.native_types:

            return result
        for name in names.get(widget.__gtype__.name, ()):
            try:
                value = widget.get_property(name)
                result[name] = ('none' if value is None else 'attached') if name == 'session' else self.widget_catalog.scalar(value)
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
                        layout = child_metadata(GObject, manager, child, self.widget_catalog.scalar)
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
        css_nodes = {}  # Never share state-dependent evidence between frames.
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
                ancestry = self.style_inspector.css_ancestry(widget, cache=css_nodes)
                bounds.append({'gridEvidence': grid, 'layoutEvidence': layout, 'key': key, 'type': widget.__gtype__.name, 'x': x, 'y': y, 'width': w, 'height': h, 'classes': classes, 'foreground': color.to_string(), 'font': description.to_string() if description else '', 'state': state, 'cssName': ancestry[0]['name'], 'ancestry': ancestry, 'computedStyle': self.style_inspector.computed_style(widget), 'parentKey': self.parent_keys.get(key), 'orientation': self.widget_catalog.scalar(widget.get_orientation()) if hasattr(widget, 'get_orientation') else '', 'accessibility': self.safe_accessibility(widget, key), 'nativeOrigin': self.widget_catalog.native_types.get(widget.__gtype__.name, ''), 'nativeValues': self.native_values(widget)})
            except (TypeError, AttributeError, RuntimeError):
                continue
        high_contrast = Adw.StyleManager.get_default().get_high_contrast() if GTK4 else Gtk.Settings.get_default().get_property('gtk-theme-name') == 'HighContrast'
        return {'png': base64.b64encode(png).decode(), 'width': width, 'height': height, 'widgets': bounds, 'warnings': self.warnings, 'fractional': fractional,
                'quality': {'scale': scale, 'pixelWidth': pixel_width, 'pixelHeight': pixel_height, 'textScale': self.text_scale,
                            'highContrast': high_contrast, 'requestedWidth': self.requested_width, 'requestedHeight': self.requested_height,
                            'focusKey': self.focused_key(), 'gtkVersion': int(args.gtk), 'dpi': Gtk.Settings.get_default().get_property('gtk-xft-dpi') / 1024, 'baseDpi': self.base_dpi / 1024}}

    def catalog(self, request):
        """Return available widget metadata after trusted registration."""
        self.widget_catalog.configure_native_types(request.get('nativeControls', self.widget_catalog.native_configuration or []))
        return self.widget_catalog.catalog()

    def icons(self, request):
        """Enumerate icons in an isolated project resource context."""
        self.clear()
        for path in request.get('resources', []):
            resource = Gio.Resource.load(self.linux_path(path))
            Gio.resources_register(resource)
            self.resources.append(resource)
        self.project_assets.apply(Gtk, Gdk, GTK4, request, self.linux_path, PangoCairo)
        return self.project_assets.icons(Gtk, Gdk, GTK4)

    def themes(self, _request):
        return sorted(set(theme_names(args.gtk, [ORIGINAL_DATA_HOME, *ORIGINAL_DATA_DIRS], Path.home()) + [self.base_theme]), key=str.casefold)

    def inspect_css(self, request):
        """Resolve the selected widget and delegate read-only style inspection."""
        identifier = self.objects.get(request.get('key'))
        widget = self.builder.get_object(identifier) if identifier and self.builder else None
        return self.style_inspector.inspect_css(widget, request, self.css_source_paths)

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



def main():
    """Run one disposable native rendering session."""
    renderer = Renderer()
    loop = GLib.MainLoop()
    protocol = RendererProtocol(renderer, GLib.timeout_add, loop.quit, sys.stdin, sys.stdout,
                                wayland=WAYLAND_QUALIFICATION)
    GLib.io_add_watch(sys.stdin, GLib.IO_IN | GLib.IO_HUP, protocol.on_input)
    try:
        loop.run()
    finally:
        try:
            protocol.close()
        finally:
            renderer.clear()


if __name__ == '__main__':
    main()
