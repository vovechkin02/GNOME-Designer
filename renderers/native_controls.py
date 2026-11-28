"""Opt-in GType registration and deterministic visual samples for trusted libraries."""
import ctypes
import importlib
import re

TOOLBAR = {'Toolbar': 'MajorisUiToolbar', 'ToolbarGroup': 'MajorisUiToolbarGroup'}
EXPECTED = {('ImageKitGtk', '2.0', 'ImageView'): 'ImageKitView',
            ('MediaKitGtk', '1.0', 'MediaView'): 'MediaKitView',
            ('MediaKitGtk', '1.0', 'MediaControls'): 'MediaKitControls'}


def validate_manifest(entries):
    """Reject unsupported ABI entry points and conflicting GI versions before loading."""
    if not isinstance(entries, list) or len(entries) > 64:
        raise ValueError('Native controls must be a list of at most 64 entries.')
    versions = {}
    seen = set()
    for entry in entries:
        if not isinstance(entry, dict):
            raise ValueError('Invalid native control entry.')
        toolkit = entry.get('toolkit', 4)
        namespace = entry.get('namespace', '')
        version = entry.get('version', '')
        classes = entry.get('classes')
        backend = entry.get('backend') or 'gi'
        if (type(toolkit) is not int or toolkit not in (3, 4)
                or not isinstance(namespace, str) or not re.fullmatch(r'[A-Za-z][A-Za-z0-9]*', namespace)
                or not isinstance(version, str) or not re.fullmatch(r'[0-9]+(?:\.[0-9]+)*', version)
                or not isinstance(classes, list) or not 0 < len(classes) <= 128
                or any(not isinstance(name, str) or not re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*', name) for name in classes)):
            raise ValueError('Invalid native control namespace, version, toolkit or class list.')
        if backend == 'toolbar-abi':
            if (toolkit, namespace, version) != (4, 'MajorisUi', '0') or not set(classes) <= TOOLBAR.keys():
                raise ValueError('Toolbar ABI allows only MajorisUi 0 GTK4 Toolbar and ToolbarGroup.')
        elif backend != 'gi':
            raise ValueError('Unknown native control backend.')
        key = (toolkit, namespace)
        if key in versions and versions[key] != (version, backend):
            raise ValueError(f'Conflicting native versions for {namespace}.')
        versions[key] = (version, backend)
        for name in classes:
            identity = (*key, name)
            if identity in seen:
                raise ValueError(f'Duplicate native class {namespace}.{name}.')
            seen.add(identity)


class NativeRegistry:
    """Retain loaded libraries for the complete lifetime of registered GTypes."""

    def __init__(self, gi, gobject, gtk, toolkit):
        self.gi = gi
        self.gobject = gobject
        self.gtk = gtk
        self.toolkit = toolkit
        self.libraries = []

    def register(self, entries):
        validate_manifest(entries)
        result = {}
        for entry in entries:
            if entry.get('toolkit', 4) != self.toolkit:
                continue
            namespace, version = entry['namespace'], entry['version']
            try:
                if entry.get('backend') == 'toolbar-abi':
                    library = ctypes.CDLL('libmajoris-ui-gtk4.so.0')
                    self.libraries.append(library)
                    for name in entry['classes']:
                        symbol = {'Toolbar': 'majoris_ui_toolbar_get_type',
                                  'ToolbarGroup': 'majoris_ui_toolbar_group_get_type'}[name]
                        function = getattr(library, symbol)
                        function.argtypes = []
                        function.restype = ctypes.c_size_t
                        if not function():
                            raise ValueError(f'{symbol} returned an invalid GType.')
                        self.add(result, self.gobject.type_from_name(TOOLBAR[name]), namespace, name, 'toolbar-abi')
                else:
                    self.gi.require_version(namespace, version)
                    module = importlib.import_module('gi.repository.' + namespace)
                    for name in entry['classes']:
                        gtype = getattr(module, name).__gtype__
                        expected = EXPECTED.get((namespace, version, name))
                        if expected and gtype.name != expected:
                            raise ValueError(f'Expected {expected}, found {gtype.name}.')
                        self.add(result, gtype, namespace, name, 'gi')
            except Exception as error:
                raise ValueError(f'{namespace}-{version}: {error}. Install the matching trusted GTK library and typelib (GI only), then restart the worker.') from error
        return result

    def add(self, result, gtype, namespace, name, backend):
        widget = self.gobject.type_is_a(gtype, self.gtk.Widget.__gtype__)
        layout_type = getattr(self.gtk, 'LayoutManager', None) if self.toolkit == 4 else None
        manager = not widget and backend == 'gi' and layout_type is not None and self.gobject.type_is_a(gtype, layout_type.__gtype__)
        if (not widget and not manager) or self.gobject.type_test_flags(gtype, self.gobject.TypeFlags.ABSTRACT):
            raise ValueError(f'{namespace}.{name} is not a concrete GTK widget or trusted GTK4 layout manager.')
        if gtype.name in result:
            raise ValueError(f'Duplicate native GType {gtype.name}.')
        result[gtype.name] = (gtype, f'{namespace}.{name} ({backend})')


def sample_pixels(width=160, height=96):
    """Generate a fixed opaque RGBA color chart without loading files or services."""
    colors = ((99, 102, 241), (36, 156, 111), (241, 172, 54), (219, 75, 85))
    result = bytearray()
    for y in range(height):
        for x in range(width):
            color = colors[min(3, x * 4 // width)]
            if y >= height * 3 // 4:
                color = (35, 39, 48) if (x // 8 + y // 8) % 2 else (230, 232, 238)
            result.extend((*color, 255))
    return bytes(result)
