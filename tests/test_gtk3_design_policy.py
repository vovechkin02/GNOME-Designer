#!/usr/bin/env python3
"""Native GTK3 evidence for the policy sample; does not exercise the .NET audit engine."""
import ctypes as c
import ctypes.util
import pathlib
import time
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1] / 'samples' / 'design-system'


class Gtk3DesignPolicyTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        library = ctypes.util.find_library('gtk-3')
        if not library:
            raise unittest.SkipTest('GTK3 unavailable')
        cls.gtk = c.CDLL(library)
        cls.gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        cls.glib = c.CDLL(ctypes.util.find_library('glib-2.0'))
        gtk = cls.gtk
        gtk.gtk_init_check.argtypes = [c.c_void_p, c.c_void_p]
        gtk.gtk_init_check.restype = c.c_int
        if not gtk.gtk_init_check(None, None):
            raise unittest.SkipTest('Display unavailable')
        gtk.gtk_builder_new.restype = c.c_void_p
        gtk.gtk_builder_add_from_file.argtypes = [c.c_void_p, c.c_char_p, c.POINTER(c.c_void_p)]
        gtk.gtk_builder_add_from_file.restype = c.c_uint
        gtk.gtk_builder_get_object.argtypes = [c.c_void_p, c.c_char_p]
        gtk.gtk_builder_get_object.restype = c.c_void_p
        gtk.gtk_widget_show_all.argtypes = [c.c_void_p]
        gtk.gtk_widget_destroy.argtypes = [c.c_void_p]
        gtk.gtk_widget_get_allocated_height.argtypes = [c.c_void_p]
        gtk.gtk_widget_get_allocated_height.restype = c.c_int
        gtk.gtk_box_get_spacing.argtypes = [c.c_void_p]
        gtk.gtk_box_get_spacing.restype = c.c_int
        gtk.gtk_header_bar_get_decoration_layout.argtypes = [c.c_void_p]
        gtk.gtk_header_bar_get_decoration_layout.restype = c.c_char_p
        gtk.gtk_css_provider_new.restype = c.c_void_p
        gtk.gtk_css_provider_load_from_data.argtypes = [c.c_void_p, c.c_char_p, c.c_ssize_t, c.POINTER(c.c_void_p)]
        gtk.gtk_css_provider_load_from_data.restype = c.c_int
        gtk.gtk_widget_get_style_context.argtypes = [c.c_void_p]
        gtk.gtk_widget_get_style_context.restype = c.c_void_p
        gtk.gtk_style_context_add_provider.argtypes = [c.c_void_p, c.c_void_p, c.c_uint]
        gtk.gtk_events_pending.restype = c.c_int
        gtk.gtk_main_iteration_do.argtypes = [c.c_int]
        cls.gobject.g_object_unref.argtypes = [c.c_void_p]
        cls.glib.g_error_free.argtypes = [c.c_void_p]

    def test_source_and_native_geometry(self):
        gtk = self.gtk
        builder = gtk.gtk_builder_new()
        error = c.c_void_p()
        window = None
        provider = gtk.gtk_css_provider_new()
        try:
            self.assertTrue(gtk.gtk_builder_add_from_file(builder, str(ROOT / 'app-a/window.ui').encode(), c.byref(error)))
            self.assertFalse(error.value)
            window = gtk.gtk_builder_get_object(builder, b'window')
            header = gtk.gtk_builder_get_object(builder, b'header')
            content = gtk.gtk_builder_get_object(builder, b'content')
            self.assertTrue(window and header and content)
            self.assertEqual(gtk.gtk_box_get_spacing(content), 13)
            self.assertEqual(gtk.gtk_header_bar_get_decoration_layout(header), b'close:minimize,maximize')
            data = (ROOT / 'app-a/style.css').read_bytes()
            self.assertTrue(gtk.gtk_css_provider_load_from_data(provider, data, len(data), c.byref(error)))
            gtk.gtk_style_context_add_provider(gtk.gtk_widget_get_style_context(header), provider, 800)
            gtk.gtk_widget_show_all(window)
            for _ in range(20):
                while gtk.gtk_events_pending():
                    gtk.gtk_main_iteration_do(0)
                time.sleep(.005)
            self.assertGreaterEqual(gtk.gtk_widget_get_allocated_height(header), 60)
        finally:
            if window:
                gtk.gtk_widget_destroy(window)
            self.gobject.g_object_unref(provider)
            self.gobject.g_object_unref(builder)
            if error.value:
                self.glib.g_error_free(error)

    def test_corrected_literal_stylesheet(self):
        source = (ROOT / 'app-a/style.css').read_text()
        # Expected representative output of the literal-correction workflow.
        data = source.replace('#565656', '#6366F1').replace('13px 3px', '16px 2px').replace('border-radius: 5px', 'border-radius: 8px').replace('170ms', '128ms').encode()
        provider = self.gtk.gtk_css_provider_new()
        error = c.c_void_p()
        try:
            self.assertTrue(self.gtk.gtk_css_provider_load_from_data(provider, data, len(data), c.byref(error)))
            self.assertFalse(error.value)
        finally:
            self.gobject.g_object_unref(provider)
            if error.value:
                self.glib.g_error_free(error)


if __name__ == '__main__':
    unittest.main()
