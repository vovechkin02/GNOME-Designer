#!/usr/bin/env python3
"""Validate representative layout markup using the real GTK3 Builder via its C ABI.

Run under xvfb-run (or a graphical session). No PyGObject dependency is needed.
This verifies the fixture, not the uncompiled .NET editor.
"""
import ctypes as c
import ctypes.util
import pathlib
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]


class Gtk3LayoutBuilderTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        library = ctypes.util.find_library('gtk-3')
        if not library:
            raise unittest.SkipTest('GTK3 shared library unavailable')
        cls.gtk = c.CDLL(library)
        cls.gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        cls.gtk.gtk_init_check.argtypes = [c.c_void_p, c.c_void_p]
        cls.gtk.gtk_init_check.restype = c.c_int
        if not cls.gtk.gtk_init_check(None, None):
            raise unittest.SkipTest('No GTK3 display; use xvfb-run -a')
        cls.gtk.gtk_builder_new.restype = c.c_void_p
        cls.gtk.gtk_builder_add_from_file.argtypes = [c.c_void_p, c.c_char_p, c.POINTER(c.c_void_p)]
        cls.gtk.gtk_builder_add_from_file.restype = c.c_uint
        cls.gtk.gtk_builder_get_object.argtypes = [c.c_void_p, c.c_char_p]
        cls.gtk.gtk_builder_get_object.restype = c.c_void_p
        cls.gtk.gtk_container_child_get.argtypes = [c.c_void_p, c.c_void_p, c.c_char_p]
        cls.gtk.gtk_container_child_get.restype = None
        cls.gtk.gtk_stack_get_child_by_name.argtypes = [c.c_void_p, c.c_char_p]
        cls.gtk.gtk_stack_get_child_by_name.restype = c.c_void_p
        cls.gtk.gtk_notebook_get_n_pages.argtypes = [c.c_void_p]
        cls.gtk.gtk_notebook_get_n_pages.restype = c.c_int
        cls.gtk.gtk_notebook_get_tab_label.argtypes = [c.c_void_p, c.c_void_p]
        cls.gtk.gtk_notebook_get_tab_label.restype = c.c_void_p
        cls.gtk.gtk_widget_destroy.argtypes = [c.c_void_p]
        cls.gobject.g_object_unref.argtypes = [c.c_void_p]

    def test_fixture(self):
        builder = self.gtk.gtk_builder_new()
        error = c.c_void_p()
        try:
            result = self.gtk.gtk_builder_add_from_file(builder, str(ROOT / 'samples/layout-gtk3.ui').encode(), c.byref(error))
            self.assertTrue(result, 'GTK3 Builder rejected the fixture')
            self.assertFalse(error.value)

            def obj(name):
                value = self.gtk.gtk_builder_get_object(builder, name.encode())
                self.assertTrue(value, name)
                return value

            def child_int(parent, child, name):
                value = c.c_int()
                self.gtk.gtk_container_child_get(obj(parent), obj(child), name.encode(), c.byref(value), c.c_void_p())
                return value.value

            self.assertEqual(child_int('grid', 'grid_button', 'width'), 2)
            self.assertEqual(child_int('grid', 'grid_label', 'top-attach'), 1)
            self.assertEqual(child_int('fixed', 'fixed_button', 'x'), 32)
            self.assertEqual(child_int('fixed', 'fixed_button', 'y'), 24)
            self.assertEqual(child_int('header', 'end_button', 'pack-type'), 1)
            self.assertEqual(self.gtk.gtk_stack_get_child_by_name(obj('stack'), b'page-1'), obj('stack_page'))
            self.assertEqual(self.gtk.gtk_notebook_get_n_pages(obj('notebook')), 1)
            self.assertEqual(self.gtk.gtk_notebook_get_tab_label(obj('notebook'), obj('notebook_page')), obj('notebook_tab'))
            self.gtk.gtk_widget_destroy(obj('layout_window'))
        finally:
            self.gobject.g_object_unref(builder)


if __name__ == '__main__':
    unittest.main()
