"""Process-local preview font and icon search paths (no host configuration writes)."""
import ctypes
import ctypes.util
from pathlib import Path


class PreviewAssets:
    def __init__(self):
        self.fonts = None
        self.original_icon_paths = None
        self.original_theme = None
        self.signature = None
        self.original_resource_paths = None
        self.added_resource_paths = set()

    def apply(self, gtk, gdk, gtk4, request, linux_path, pango_cairo):
        fonts = tuple(request.get('fonts', []))
        paths = tuple(request.get('iconPaths', []))
        theme_name = request.get('iconTheme', '')
        resource_paths = tuple(request.get('resourceIconPaths', []))
        signature = (fonts, paths, resource_paths, theme_name, request.get('assetRevision', 0))
        if signature == self.signature or (self.signature is None and not (fonts or paths or resource_paths or theme_name)):
            return
        if fonts or self.fonts is not None:
            if self.fonts is None:
                library = ctypes.util.find_library('fontconfig')
                if not library:
                    raise RuntimeError('Fontconfig is required for project fonts.')
                self.fonts = ctypes.CDLL(library)
                self.fonts.FcConfigGetCurrent.restype = ctypes.c_void_p
                self.fonts.FcConfigAppFontClear.argtypes = [ctypes.c_void_p]
                self.fonts.FcConfigAppFontClear.restype = None
                self.fonts.FcConfigAppFontAddFile.argtypes = [ctypes.c_void_p, ctypes.c_char_p]
                self.fonts.FcConfigAppFontAddFile.restype = ctypes.c_int
                self.fonts.FcConfigBuildFonts.argtypes = [ctypes.c_void_p]
            config = self.fonts.FcConfigGetCurrent()
            self.fonts.FcConfigAppFontClear(config)
            for filename in fonts:
                path = Path(linux_path(filename))
                if not path.is_file() or not self.fonts.FcConfigAppFontAddFile(config, str(path).encode()):
                    raise ValueError(f'Could not register project font: {filename}')
            self.fonts.FcConfigBuildFonts(config)
            font_map = pango_cairo.FontMap.get_default()
            if hasattr(font_map, 'changed'):
                font_map.changed()
        theme = gtk.IconTheme.get_for_display(gdk.Display.get_default()) if gtk4 else gtk.IconTheme.get_default()
        settings = gtk.Settings.get_default()
        if self.original_icon_paths is None:
            self.original_icon_paths = list(theme.get_search_path())
            self.original_theme = settings.get_property('gtk-icon-theme-name')
        theme.set_search_path(list(dict.fromkeys([linux_path(p) for p in paths] + self.original_icon_paths)))
        if gtk4:
            if self.original_resource_paths is None:
                self.original_resource_paths = list(theme.get_resource_path())
            theme.set_resource_path(list(dict.fromkeys(list(resource_paths) + self.original_resource_paths)))
        else:
            for resource in resource_paths:
                if resource not in self.added_resource_paths:
                    theme.add_resource_path(resource)
                    self.added_resource_paths.add(resource)
        settings.set_property('gtk-icon-theme-name', theme_name or self.original_theme)
        if not gtk4:
            theme.rescan_if_needed()
        self.signature = signature

    @staticmethod
    def icons(gtk, gdk, gtk4):
        theme = gtk.IconTheme.get_for_display(gdk.Display.get_default()) if gtk4 else gtk.IconTheme.get_default()
        return sorted(set(theme.get_icon_names() if gtk4 else theme.list_icons(None)))
