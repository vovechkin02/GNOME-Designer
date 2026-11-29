"""Populate only explicitly requested, disposable native control gallery scenes."""


def sample_items(request):
    """Bound model size, reject malformed data and retain intentionally empty models."""
    items = request.get('galleryItems', [])
    if not isinstance(items, list) or len(items) > 24 or any(not isinstance(item, str) or len(item) > 512 for item in items):
        raise ValueError('Gallery items must be up to 24 strings of at most 512 characters.')
    return items


def populate(Gtk, Adw, gtk4, widget, items):
    """Fill controls whose builder fixture deliberately has no application model."""
    kind = widget.__gtype__.name
    if kind == 'GtkTextView':
        widget.get_buffer().set_text('\n'.join(items))
    elif kind in ('GtkListBox', 'GtkFlowBox'):
        for text in items:
            label = Gtk.Label(label=text, xalign=0, wrap=True)
            label.set_margin_start(8)
            label.set_margin_end(8)
            label.set_margin_top(4)
            label.set_margin_bottom(4)
            if gtk4:
                widget.append(label)
            else:
                widget.add(label)
    elif gtk4 and kind in ('GtkDropDown', 'AdwComboRow'):
        widget.set_model(Gtk.StringList.new(items))
    elif gtk4 and kind in ('GtkListView', 'GtkGridView', 'GtkColumnView'):
        model = Gtk.StringList.new(items)
        widget.set_model(Gtk.SingleSelection.new(model))
        factory = Gtk.SignalListItemFactory()
        factory.connect('setup', lambda _factory, item: item.set_child(Gtk.Label(xalign=0, wrap=True)))
        factory.connect('bind', lambda _factory, item: item.get_child().set_label(item.get_item().get_string()))
        if kind == 'GtkColumnView':
            widget.append_column(Gtk.ColumnViewColumn.new('Name', factory))
        else:
            widget.set_factory(factory)
    elif not gtk4 and kind == 'GtkComboBoxText':
        for text in items:
            widget.append_text(text)
        if items:
            widget.set_active(0)
    elif not gtk4 and kind in ('GtkTreeView', 'GtkIconView'):
        model = Gtk.ListStore(str)
        for text in items:
            model.append([text])
        widget.set_model(model)
        if kind == 'GtkTreeView':
            widget.append_column(Gtk.TreeViewColumn('Name', Gtk.CellRendererText(), text=0))
        else:
            widget.set_text_column(0)
    elif kind == 'GtkDialog':
        content = widget.get_content_area()
        label = Gtk.Label(label='\n'.join(items), wrap=True)
        if gtk4:
            content.append(label)
        else:
            content.add(label)
        widget.add_button('Cancel', Gtk.ResponseType.CANCEL)
        widget.add_button('OK', Gtk.ResponseType.OK)
    elif gtk4 and kind == 'AdwAlertDialog':
        widget.add_response('cancel', 'Cancel')
        widget.add_response('confirm', 'Confirm')
        # No response handlers: only native visual behavior is previewed.
        widget.set_default_response('confirm')
        widget.set_close_response('cancel')
        widget.set_response_appearance('confirm', Adw.ResponseAppearance.SUGGESTED)
    else:
        return False
    return True


def install_menu_actions(Gio, window):
    """Enable synthetic menu items without connecting to application services."""
    group = Gio.SimpleActionGroup()
    for name in ('open', 'save', 'unavailable'):
        action = Gio.SimpleAction.new(name, None)
        action.set_enabled(name != 'unavailable')
        group.add_action(action)
    window.insert_action_group('gallery', group)
