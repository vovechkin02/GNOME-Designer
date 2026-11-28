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

    def test_specialized_fixture(self):
        gtk = self.gtk
        for name in ('gtk_frame_get_label_widget', 'gtk_expander_get_label_widget', 'gtk_bin_get_child'):
            getattr(gtk, name).argtypes = [c.c_void_p]
            getattr(gtk, name).restype = c.c_void_p
        gtk.gtk_notebook_get_action_widget.argtypes = [c.c_void_p, c.c_int]
        gtk.gtk_notebook_get_action_widget.restype = c.c_void_p
        gtk.gtk_assistant_get_n_pages.argtypes = [c.c_void_p]
        gtk.gtk_assistant_get_n_pages.restype = c.c_int
        gtk.gtk_assistant_get_page_title.argtypes = [c.c_void_p, c.c_void_p]
        gtk.gtk_assistant_get_page_title.restype = c.c_char_p
        gtk.gtk_assistant_get_page_complete.argtypes = [c.c_void_p, c.c_void_p]
        gtk.gtk_assistant_get_page_complete.restype = c.c_int
        builder = gtk.gtk_builder_new()
        error = c.c_void_p()
        try:
            self.assertTrue(gtk.gtk_builder_add_from_file(builder, str(ROOT / 'samples/special-layout-gtk3.ui').encode(), c.byref(error)))
            self.assertFalse(error.value)
            def obj(name):
                return gtk.gtk_builder_get_object(builder, name.encode())
            self.assertEqual(gtk.gtk_frame_get_label_widget(obj('frame')), obj('frame_label'))
            self.assertEqual(gtk.gtk_bin_get_child(obj('frame')), obj('frame_content'))
            self.assertEqual(gtk.gtk_expander_get_label_widget(obj('expander')), obj('expander_label'))
            self.assertEqual(gtk.gtk_bin_get_child(obj('expander')), obj('expander_content'))
            self.assertEqual(gtk.gtk_notebook_get_action_widget(obj('notebook'), 1), obj('action'))
            self.assertEqual(gtk.gtk_notebook_get_n_pages(obj('notebook')), 1)
            self.assertEqual(gtk.gtk_assistant_get_n_pages(obj('assistant')), 2)
            self.assertEqual(gtk.gtk_assistant_get_page_title(obj('assistant'), obj('assistant_page')), b'Introduction')
            self.assertTrue(gtk.gtk_assistant_get_page_complete(obj('assistant'), obj('assistant_page')))
            self.assertFalse(gtk.gtk_assistant_get_page_complete(obj('assistant'), obj('assistant_next')))
            # Native logical allocations: unequal tracks, an empty intersection and RTL.
            gtk.gtk_widget_show_all.argtypes = [c.c_void_p]
            gtk.gtk_widget_get_allocated_width.argtypes = [c.c_void_p]
            gtk.gtk_widget_get_allocated_width.restype = c.c_int
            gtk.gtk_widget_translate_coordinates.argtypes = [c.c_void_p, c.c_void_p, c.c_int, c.c_int, c.POINTER(c.c_int), c.POINTER(c.c_int)]
            gtk.gtk_widget_translate_coordinates.restype = c.c_int
            gtk.gtk_widget_set_direction.argtypes = [c.c_void_p, c.c_int]
            gtk.gtk_events_pending.restype = c.c_int
            gtk.gtk_main_iteration_do.argtypes = [c.c_int]
            import time
            def flush():
                for _ in range(20):
                    while gtk.gtk_events_pending():
                        gtk.gtk_main_iteration_do(0)
                    time.sleep(.005)
            def position(name):
                x, y = c.c_int(), c.c_int()
                self.assertTrue(gtk.gtk_widget_translate_coordinates(obj(name), obj('grid'), 0, 0, c.byref(x), c.byref(y)))
                return x.value, y.value
            gtk.gtk_widget_show_all(obj('special_window'))
            flush()
            self.assertGreater(gtk.gtk_widget_get_allocated_width(obj('wide')), gtk.gtk_widget_get_allocated_width(obj('narrow')))
            self.assertLess(position('wide')[0], position('narrow')[0])
            self.assertGreater(position('lower')[1], position('wide')[1])
            self.assertEqual(position('narrow')[0] - position('wide')[0] - gtk.gtk_widget_get_allocated_width(obj('wide')), 6)
            gtk.gtk_widget_set_direction(obj('grid'), 2)  # GTK_TEXT_DIR_RTL
            flush()
            self.assertGreater(position('wide')[0], position('narrow')[0])
            gtk.gtk_widget_destroy(obj('special_window'))
            gtk.gtk_widget_destroy(obj('assistant'))
        finally:
            self.gobject.g_object_unref(builder)


if __name__ == '__main__':
    unittest.main()
