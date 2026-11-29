#!/usr/bin/env python3
"""Native GTK3 verifies theme discovery/selection and staged import colors via C ABI."""
import ctypes as c
import os
import pathlib
import sys
import tempfile
import unittest

import test_gtk3_css_cascade as fixture
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'renderers'))
from theme_project import ThemeStager


class NativeThemeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.home = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.home.cleanup)
        os.environ['XDG_DATA_HOME'] = cls.home.name
        os.environ.pop('GTK_THEME', None)
        fixture.Gtk3CascadeTest.setUpClass()
        cls.gtk = fixture.Gtk3CascadeTest.gtk
        cls.gobject = fixture.Gtk3CascadeTest.gobject
        cls.gtk.gtk_settings_get_default.argtypes = []
        cls.gtk.gtk_settings_get_default.restype = c.c_void_p
        cls.gobject.g_object_set.argtypes = [c.c_void_p, c.c_char_p]
        cls.gobject.g_object_set.restype = None

    def setUp(self):
        self.native = fixture.Gtk3CascadeTest('test_import_provenance')
        self.native.setUp()
        self.addCleanup(self.native.doCleanups)

    def set_theme(self, name):
        self.gobject.g_object_set(self.gtk.gtk_settings_get_default(), b'gtk-theme-name', c.c_char_p(name.encode()), c.c_void_p())
        self.native.drain()

    def test_native_base_selection_and_restore(self):
        root = pathlib.Path(self.home.name)
        original = root / 'source.css'
        imported = root / 'tokens.css'
        imported.write_text('button { color: #ff0000; }')
        name = 'Designer-NativeFixture'
        target = root / 'themes' / name / 'gtk-3.0' / 'gtk.css'
        ThemeStager(root / 'preview', {str(imported): 'button {color: #0000ff;}'}).stage('@import "tokens.css";', original, target=target)
        self.set_theme(name)
        self.assertEqual(self.native.color(), (0, 0, 1))
        self.set_theme('Adwaita')
        self.native = fixture.Gtk3CascadeTest('test_import_provenance')
        self.native.setUp()
        self.addCleanup(self.native.doCleanups)
        self.assertNotEqual(self.native.color(), (0, 0, 1))
        self.assertEqual(imported.read_text(), 'button { color: #ff0000; }')

    def test_overlay_import_native_provenance(self):
        root = pathlib.Path(self.native.directory.name)
        source = root / 'root.css'
        imported = root / 'child.css'
        imported.write_text('button {color: #ff0000;}')
        stager = ThemeStager(root / 'preview', {str(imported): '/* line */\nbutton {color: #00ff00;}'})
        target = stager.stage('@import url("child.css");', source)
        provider = self.gtk.gtk_css_provider_new()
        self.assertTrue(self.gtk.gtk_css_provider_load_from_path(provider, os.fsencode(target), None))
        self.gtk.gtk_style_context_add_provider_for_screen(self.native.screen, provider, 900)
        self.native.providers.append(provider)
        self.assertEqual(self.native.color(), (0, 1, 0))
        section = self.gtk.gtk_style_context_get_section(self.gtk.gtk_widget_get_style_context(self.native.button), b'color')
        path = self.native.gio.g_file_get_path(self.gtk.gtk_css_section_get_file(section))
        try:
            self.assertEqual(stager.source_paths[os.fsdecode(c.string_at(path))], str(imported))
            self.assertEqual(self.gtk.gtk_css_section_get_start_line(section), 1)
        finally:
            self.native.glib.g_free(path)


if __name__ == '__main__':
    unittest.main()
