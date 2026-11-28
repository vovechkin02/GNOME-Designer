"""Collect conservative layout evidence from mapped, direct native children."""


def grid_evidence(gtk, gtk4, parent, widget):
    """Grid coordinates and fill evidence, not guessed track allocations."""
    if not isinstance(parent, gtk.Grid) or widget.get_parent() != parent:
        return None
    if gtk4:
        column, row, columns, rows = parent.query_child(widget)
    else:
        column, row, columns, rows = (parent.child_get_property(widget, name)
                                      for name in ('left-attach', 'top-attach', 'width', 'height'))
    return {'cell': {'column': column, 'row': row, 'columnSpan': columns, 'rowSpan': rows},
            'fillX': widget.get_halign() == gtk.Align.FILL and not (widget.get_margin_start() or widget.get_margin_end()),
            'fillY': widget.get_valign() == gtk.Align.FILL and not (widget.get_margin_top() or widget.get_margin_bottom()),
            'rtl': parent.get_direction() == gtk.TextDirection.RTL,
            'columnHomogeneous': parent.get_column_homogeneous(), 'rowHomogeneous': parent.get_row_homogeneous(),
            'columnSpacing': parent.get_column_spacing(), 'rowSpacing': parent.get_row_spacing()}


def child_metadata(gobject, manager, child, scalar):
    """Expose scalar layout-child specs and observed values, not arbitrary object references."""
    fields = []
    for spec in gobject.list_properties(child.__gtype__):
        if spec.name in ('layout-manager', 'child-widget'):
            continue
        typ = spec.value_type.name
        try:
            choices = [item.value_nick for item in getattr(spec.value_type.pytype, '__enum_values__', {}).values()]
        except (TypeError, AttributeError):
            choices = []
        if typ not in ('gboolean', 'gint', 'guint', 'glong', 'gulong', 'gint64', 'guint64', 'gfloat', 'gdouble', 'gchararray') and not choices:
            continue
        if not spec.flags & gobject.ParamFlags.READABLE:
            continue
        value = child.get_property(spec.name)
        fields.append({'name': spec.name, 'type': typ, 'default': scalar(getattr(spec, 'default_value', None)),
                       'description': spec.blurb or '', 'choices': choices,
                       'writable': bool(spec.flags & gobject.ParamFlags.WRITABLE) and not bool(spec.flags & gobject.ParamFlags.CONSTRUCT_ONLY),
                       'constructOnly': bool(spec.flags & gobject.ParamFlags.CONSTRUCT_ONLY),
                       'minimum': scalar(getattr(spec, 'minimum', None)), 'maximum': scalar(getattr(spec, 'maximum', None)),
                       'observed': scalar(value)})
    return {'managerType': manager.__gtype__.name, 'childType': child.__gtype__.name, 'properties': fields}
