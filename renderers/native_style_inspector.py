"""Read-only native CSS inspection; no preview document or process ownership."""
import re
from pathlib import Path

from css_nodes import parse_nodes


class NativeStyleInspector:
    """Inspect native CSS nodes, values and supported source provenance."""

    def __init__(self, gtk, toolkit):
        self.gtk = gtk
        self.gtk4 = toolkit == 4

    def css_node(self, widget):
        context = widget.get_style_context()
        if self.gtk4:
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
                  if flags & getattr(self.gtk.StateFlags, flag, 0)]
        return {'name': name, 'id': widget.get_name(), 'classes': classes, 'states': states, 'extendedStates': hasattr(self.gtk.StateFlags, 'FOCUS_VISIBLE') and hasattr(self.gtk.StateFlags, 'FOCUS_WITHIN')}

    def css_ancestry(self, widget, siblings=False, cache=None):
        """A caller-owned, single-frame cache avoids repeating shared ancestor queries."""
        result = []
        while widget is not None:
            if cache is not None and not siblings:
                if widget not in cache:
                    cache[widget] = self.css_node(widget)
                node = cache[widget]
            else:
                node = self.css_node(widget)
            parent = widget.get_parent()
            if siblings:
                # Widget siblings approximate CSS node order; GTK may introduce internal nodes.
                children = []
                if self.gtk4 and parent is not None:
                    child = parent.get_first_child()
                    while child is not None:
                        children.append(child)
                        child = child.get_next_sibling()
                elif parent is not None and isinstance(parent, self.gtk.Container):
                    children = list(parent.get_children())
                elif parent is None:
                    children = [widget]
                if widget in children and len(children) <= 512:
                    position = children.index(widget)
                    node.update(position=position + 1, siblingCount=len(children),
                                previousSiblings=[dict(self.css_node(c), position=i + 1, siblingCount=len(children))
                                                  for i, c in enumerate(children[:position])])
            result.append(node)
            widget = parent
        return result

    def computed_style(self, widget):
        context = widget.get_style_context()
        flags = widget.get_state_flags()
        result = {}
        for name in ('margin', 'padding', 'border'):
            try:
                method = getattr(context, 'get_' + name)
                box = method() if self.gtk4 else method(flags)
                for side in ('top', 'right', 'bottom', 'left'):
                    result[f'{name}-{side}' + ('-width' if name == 'border' else '')] = str(getattr(box, side)) + 'px'
            except (AttributeError, TypeError, RuntimeError):
                continue
        if not self.gtk4:
            try:
                result['background-color'] = context.get_background_color(flags).to_string()
            except (AttributeError, TypeError, RuntimeError):
                pass
        return result

    def inspect_css(self, widget, request, source_paths):
        """Return native values plus a guarded, node-only diagnostic tree snapshot."""
        if not isinstance(widget, self.gtk.Widget):
            raise ValueError('Select a rendered widget first.')
        context = widget.get_style_context()
        flags = self.gtk.StyleContextPrintFlags.SHOW_STYLE
        if request.get('recursive', True):
            flags |= self.gtk.StyleContextPrintFlags.RECURSE
        provenance = []
        source_lines = {}
        if not self.gtk4:
            # GTK3 publicly exposes the section of a computed longhand. self.gtk4 does not.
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
                    mapped = source_paths.get(path)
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
        computed['color'] = (context.get_color() if self.gtk4 else context.get_color(widget.get_state_flags())).to_string()
        description = widget.get_pango_context().get_font_description()
        computed['font (Pango context)'] = description.to_string() if description else ''
        root = widget
        while root.get_parent() is not None:
            root = root.get_parent()
        nodes, node_warning = [], ''
        try:
            raw = root.get_style_context().to_string(self.gtk.StyleContextPrintFlags.RECURSE)
            nodes = parse_nodes(raw, 4 if self.gtk4 else 3)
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
                'gtkMinor': self.gtk.get_minor_version(),
                'ancestry': self.css_ancestry(widget, siblings=True),
                'computed': computed, 'gtkVersion': 4 if self.gtk4 else 3}

