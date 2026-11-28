#!/usr/bin/env python3
"""Native GTK3 cascade and source-section qualification through the installed C ABI."""
import ctypes as c
import ctypes.util
import os
import pathlib
import tempfile
import unittest


class RGBA(c.Structure):
    _fields_ = [(name, c.c_double) for name in ('red', 'green', 'blue', 'alpha')]


class Gtk3CascadeTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        # GTK3 source-section retention is explicitly enabled before GTK initialization.
        os.environ['GTK_CSS_DEBUG'] = '1'
        library = ctypes.util.find_library('gtk-3')
        if not library:
            raise unittest.SkipTest('GTK3 shared library unavailable')
        cls.gtk = c.CDLL(library)
        cls.gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        cls.gio = c.CDLL(ctypes.util.find_library('gio-2.0'))
        cls.glib = c.CDLL(ctypes.util.find_library('glib-2.0'))
        p, i, s = c.c_void_p, c.c_int, c.c_char_p
        def bind(lib, name, result, *args):
            fn = getattr(lib, name)
            fn.restype = result
            fn.argtypes = list(args)
        for name, result, args in [
            ('gtk_init_check', i, [p, p]), ('gtk_window_new', p, [i]),
            ('gtk_box_new', p, [i, i]), ('gtk_button_new_with_label', p, [s]),
            ('gtk_container_add', None, [p, p]), ('gtk_widget_set_name', None, [p, s]),
            ('gtk_widget_show_all', None, [p]), ('gtk_widget_destroy', None, [p]),
            ('gtk_widget_get_style_context', p, [p]), ('gtk_widget_get_screen', p, [p]),
            ('gtk_style_context_add_provider_for_screen', None, [p, p, c.c_uint]),
            ('gtk_style_context_remove_provider_for_screen', None, [p, p]),
            ('gtk_css_provider_new', p, []), ('gtk_css_provider_load_from_path', i, [p, s, p]),
            ('gtk_style_context_get_color', None, [p, i, c.POINTER(RGBA)]),
            ('gtk_style_context_get_section', p, [p, s]), ('gtk_css_section_get_file', p, [p]),
            ('gtk_css_section_get_start_line', c.c_uint, [p]),
            ('gtk_events_pending', i, []), ('gtk_main_iteration', i, [])
        ]:
            bind(cls.gtk, name, result, *args)
        bind(cls.gobject, 'g_object_unref', None, p)
        bind(cls.gio, 'g_file_get_path', p, p)
        bind(cls.glib, 'g_free', None, p)
        if not cls.gtk.gtk_init_check(None, None):
            raise unittest.SkipTest('No GTK3 display; use xvfb-run -a')

    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.window = self.gtk.gtk_window_new(0)
        self.box = self.gtk.gtk_box_new(1, 0)
        self.button = self.gtk.gtk_button_new_with_label(b'Preview')
        self.gtk.gtk_widget_set_name(self.button, b'target')
        self.gtk.gtk_container_add(self.window, self.box)
        self.gtk.gtk_container_add(self.box, self.button)
        self.screen = self.gtk.gtk_widget_get_screen(self.window)
        self.providers = []
        self.addCleanup(self.release)

    def release(self):
        for provider in self.providers:
            self.gtk.gtk_style_context_remove_provider_for_screen(self.screen, provider)
            self.gobject.g_object_unref(provider)
        self.gtk.gtk_widget_destroy(self.window)
        self.drain()

    def drain(self):
        for _ in range(100):
            if not self.gtk.gtk_events_pending():
                break
            self.gtk.gtk_main_iteration()

    def provider(self, name, text, priority):
        path = pathlib.Path(self.directory.name, name)
        path.write_text(text)
        provider = self.gtk.gtk_css_provider_new()
        self.assertTrue(self.gtk.gtk_css_provider_load_from_path(provider, os.fsencode(path), None))
        self.gtk.gtk_style_context_add_provider_for_screen(self.screen, provider, priority)
        self.providers.append(provider)
        return path

    def color(self):
        self.gtk.gtk_widget_show_all(self.window)
        self.drain()
        color = RGBA()
        self.gtk.gtk_style_context_get_color(self.gtk.gtk_widget_get_style_context(self.button), 0, c.byref(color))
        return tuple(round(getattr(color, name), 3) for name in ('red', 'green', 'blue'))

    def test_specificity_and_source_order(self):
        self.provider('one.css', 'button#target {color: #ff0000;}\nbutton {color: #00ff00;}\n#target {color: #0000ff;}', 900)
        self.assertEqual(self.color(), (1, 0, 0))

    def test_equal_provider_priority_later_registration(self):
        self.provider('one.css', 'button#target {color: #ff0000;}', 900)
        self.provider('two.css', 'button {color: #0000ff;}', 900)
        self.assertEqual(self.color(), (0, 0, 1))

    def test_priority_beats_registration_and_specificity(self):
        self.provider('one.css', 'button {color: #0000ff;}', 950)
        self.provider('two.css', 'button#target {color: #ff0000;}', 900)
        self.assertEqual(self.color(), (0, 0, 1))

    def test_import_provenance(self):
        imported = pathlib.Path(self.directory.name, 'import.css')
        imported.write_text('/* first line */\nbutton#target {color: #ff0000;}\n')
        self.provider('root.css', '@import "import.css";\nbutton {color: #00ff00;}', 900)
        self.assertEqual(self.color(), (1, 0, 0))
        context = self.gtk.gtk_widget_get_style_context(self.button)
        section = self.gtk.gtk_style_context_get_section(context, b'color')
        if not section:
            self.skipTest('This GTK build did not retain source sections')
        file = self.gtk.gtk_css_section_get_file(section)
        path = self.gio.g_file_get_path(file)
        try:
            self.assertEqual(os.fsdecode(c.string_at(path)), str(imported))
            self.assertEqual(self.gtk.gtk_css_section_get_start_line(section), 1)
        finally:
            self.glib.g_free(path)


if __name__ == '__main__':
    unittest.main()
