"""Native type catalog and registration; independent of preview window state."""
from native_controls import NativeRegistry


class WidgetCatalog:
    """Discover toolkit types and register trusted custom types once per process."""

    def __init__(self, gi, gobject, gtk, toolkit, adw=None, atk=None):
        self.gobject = gobject
        self.gtk = gtk
        self.toolkit = toolkit
        self.adw = adw
        self.atk = atk
        self.types = self.discover_types()
        self.native_types = {}
        self.native_registry = NativeRegistry(gi, gobject, gtk, toolkit)
        self.native_configuration = None
        self._properties = {}
        self._catalog = None

    def discover_types(self):
        types = {}
        modules = [('Gtk', self.gtk)] + ([('Adw', self.adw)] if self.toolkit == 4 else [])
        for prefix, module in modules:
            for name in dir(module):
                try:
                    cls = getattr(module, name)
                    if isinstance(cls, type) and issubclass(cls, self.gobject.Object):
                        types[prefix + name] = cls
                except (TypeError, AttributeError, RuntimeError):
                    continue
        if self.toolkit == 3:
            types['AtkObject'] = self.atk.Object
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
            probe = self.gtk.Builder.new_from_string(f'<interface><object class="{name}" id="probe"/></interface>', -1)
            if not probe.get_object('probe').has_css_class(marker):
                raise ValueError(f'{name} is not GtkBuilder-ready. Apply the documented Toolbar constructor fix and rebuild.')
        for name, (gtype, origin) in registered.items():
            self.types[name] = gtype
            self.native_types[name] = origin
        self.native_configuration = configuration
        self._properties.clear()
        self._catalog = None

    @staticmethod
    def gtype(cls):
        return getattr(cls, '__gtype__', cls)

    def is_widget(self, value):
        return self.gobject.type_is_a(self.gtype(value), self.gtk.Widget.__gtype__)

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

    def properties(self, cls):
        """Index immutable GType property specifications once per registration generation."""
        gtype = self.gtype(cls)
        if gtype not in self._properties:
            self._properties[gtype] = {spec.name: spec for spec in self.gobject.list_properties(gtype)}
        return self._properties[gtype]

    def catalog(self):
        if self._catalog is not None:
            return self._catalog
        result = []
        for name, cls in sorted(self.types.items()):
            try:
                if not self.is_widget(cls) or self.gobject.type_test_flags(self.gtype(cls), self.gobject.TypeFlags.ABSTRACT):
                    continue
                properties = []
                for spec in self.properties(cls).values():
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
                                       'writable': bool(spec.flags & self.gobject.ParamFlags.WRITABLE) and not bool(spec.flags & self.gobject.ParamFlags.CONSTRUCT_ONLY),
                                       'choices': choices,
                                       'minimum': self.scalar(getattr(spec, 'minimum', None)),
                                       'maximum': self.scalar(getattr(spec, 'maximum', None)),
                                       'constructOnly': bool(spec.flags & self.gobject.ParamFlags.CONSTRUCT_ONLY),
                                       'isFlags': bool(self.gobject.type_is_a(spec.value_type, self.gobject.TYPE_FLAGS)),
                                       'deprecated': bool(spec.flags & getattr(self.gobject.ParamFlags, 'DEPRECATED', 0))})
                parent = self.gobject.type_parent(self.gtype(cls)).name
                result.append({'name': name, 'parent': parent, 'properties': properties, 'nativeOrigin': self.native_types.get(name, '')})
            except (AttributeError, TypeError, RuntimeError, ValueError):
                continue
        self._catalog = result
        return result

    def object_reference(self, kind, name):
        cls = self.types.get(kind)
        if cls is None:
            return False
        spec = self.properties(cls).get(name)
        return spec is not None and (self.gobject.type_is_a(spec.value_type, self.gobject.Object.__gtype__)
                                     or self.gobject.type_is_a(spec.value_type, self.gobject.TYPE_INTERFACE))

