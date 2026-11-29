#!/usr/bin/env python3
"""Real GTK3/ATK ABI checks for source metadata, focus, and native device scale."""
import ctypes as c
import ctypes.util
import os
import pathlib
import time
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]


def signature(lib, name, restype, *argtypes):
    fn = getattr(lib, name)
    fn.restype = restype
    fn.argtypes = argtypes
    return fn


class Gtk3AccessibilityTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not ctypes.util.find_library('gtk-3'):
            raise unittest.SkipTest('GTK3 unavailable')
        cls.gtk = c.CDLL(ctypes.util.find_library('gtk-3'))
        cls.atk = c.CDLL(ctypes.util.find_library('atk-1.0'))
        cls.gdk = c.CDLL(ctypes.util.find_library('gdk-3'))
        cls.gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        cls.x11 = c.CDLL(ctypes.util.find_library('X11'))
        cls.xid = signature(cls.gdk, 'gdk_x11_window_get_xid', c.c_ulong, c.c_void_p)
        cls.display = signature(cls.gdk, 'gdk_x11_get_default_xdisplay', c.c_void_p)
        cls.set_focus = signature(cls.x11, 'XSetInputFocus', c.c_int, c.c_void_p, c.c_ulong, c.c_int, c.c_ulong)
        cls.flush = signature(cls.x11, 'XSync', c.c_int, c.c_void_p, c.c_int)
        cls.geometry = signature(cls.x11, 'XGetGeometry', c.c_int, c.c_void_p, c.c_ulong, c.POINTER(c.c_ulong), c.POINTER(c.c_int), c.POINTER(c.c_int), c.POINTER(c.c_uint), c.POINTER(c.c_uint), c.POINTER(c.c_uint), c.POINTER(c.c_uint))
        cls.settings = signature(cls.gtk, 'gtk_settings_get_default', c.c_void_p)
        cls.set_property = signature(cls.gobject, 'g_object_set', None, c.c_void_p, c.c_char_p)
        cls.pango_context = signature(cls.gtk, 'gtk_widget_get_pango_context', c.c_void_p, c.c_void_p)
        cls.pangocairo = c.CDLL(ctypes.util.find_library('pangocairo-1.0'))
        cls.resolution = signature(cls.pangocairo, 'pango_cairo_context_get_resolution', c.c_double, c.c_void_p)
        # This fixture uses X11 handles and measures the Xvfb window in device pixels.
        signature(cls.gdk, 'gdk_set_allowed_backends', None, c.c_char_p)(b'x11')
        if not signature(cls.gtk, 'gtk_init_check', c.c_int, c.c_void_p, c.c_void_p)(None, None):
            raise unittest.SkipTest('No display; use xvfb-run')
        cls.new = signature(cls.gtk, 'gtk_builder_new', c.c_void_p)
        cls.add = signature(cls.gtk, 'gtk_builder_add_from_file', c.c_uint, c.c_void_p, c.c_char_p, c.POINTER(c.c_void_p))
        cls.get = signature(cls.gtk, 'gtk_builder_get_object', c.c_void_p, c.c_void_p, c.c_char_p)
        cls.accessible = signature(cls.gtk, 'gtk_widget_get_accessible', c.c_void_p, c.c_void_p)
        cls.name = signature(cls.atk, 'atk_object_get_name', c.c_char_p, c.c_void_p)
        cls.description = signature(cls.atk, 'atk_object_get_description', c.c_char_p, c.c_void_p)
        cls.role = signature(cls.atk, 'atk_object_get_role', c.c_int, c.c_void_p)
        cls.show = signature(cls.gtk, 'gtk_widget_show_all', None, c.c_void_p)
        cls.destroy = signature(cls.gtk, 'gtk_widget_destroy', None, c.c_void_p)
        cls.unref = signature(cls.gobject, 'g_object_unref', None, c.c_void_p)
        cls.grab = signature(cls.gtk, 'gtk_widget_grab_focus', None, c.c_void_p)
        cls.focus = signature(cls.gtk, 'gtk_window_get_focus', c.c_void_p, c.c_void_p)
        cls.emit = signature(cls.gobject, 'g_signal_emit_by_name', None, c.c_void_p, c.c_char_p)
        cls.pending = signature(cls.gtk, 'gtk_events_pending', c.c_int)
        cls.iterate = signature(cls.gtk, 'gtk_main_iteration_do', c.c_int, c.c_int)
        cls.scale = signature(cls.gtk, 'gtk_widget_get_scale_factor', c.c_int, c.c_void_p)
        cls.window = signature(cls.gtk, 'gtk_widget_get_window', c.c_void_p, c.c_void_p)
        cls.width = signature(cls.gdk, 'gdk_window_get_width', c.c_int, c.c_void_p)
        cls.height = signature(cls.gdk, 'gdk_window_get_height', c.c_int, c.c_void_p)
        cls.set_size = signature(cls.gtk, 'gtk_window_set_default_size', None, c.c_void_p, c.c_int, c.c_int)

    def test_native_accessibility_and_scale(self):
        builder = self.new()
        window = None
        try:
            error = c.c_void_p()
            self.assertTrue(self.add(builder, str(ROOT / 'samples/accessibility-gtk3.ui').encode(), c.byref(error)), 'GTK3 rejected fixture')
            self.assertFalse(error.value)
            window = self.get(builder, b'window')
            save = self.get(builder, b'save')
            entry = self.get(builder, b'entry')
            self.assertEqual(self.name(self.accessible(save)), b'Save document')
            self.assertEqual(self.description(self.accessible(save)), b'Save the sample document')
            self.assertEqual(self.name(self.accessible(entry)), b'Document name')
            self.assertNotEqual(self.role(self.accessible(save)), self.role(self.accessible(entry)))
            self.set_size(window, 480, 320)
            self.show(window)
            self.set_focus(self.display(), self.xid(self.window(window)), 2, 0)
            self.flush(self.display(), 0)
            for _ in range(10):
                while self.pending():
                    self.iterate(0)
                time.sleep(.01)
            self.grab(save)
            self.assertEqual(self.focus(window), save)
            self.emit(window, b'move-focus', c.c_int(0))  # GTK_DIR_TAB_FORWARD
            self.assertEqual(self.focus(window), entry)
            self.assertEqual(self.scale(window), int(os.environ.get('GDK_SCALE', '1')))
            self.assertEqual(self.width(self.window(window)), 480)
            self.assertEqual(self.height(self.window(window)), 320)
            root = c.c_ulong()
            x, y = c.c_int(), c.c_int()
            width, height, border, depth = (c.c_uint() for _ in range(4))
            self.assertTrue(self.geometry(self.display(), self.xid(self.window(window)), c.byref(root), c.byref(x), c.byref(y), c.byref(width), c.byref(height), c.byref(border), c.byref(depth)))
            self.assertEqual((width.value, height.value), (480 * self.scale(window), 320 * self.scale(window)))
            # Text DPI is independent of native device scale. Confirm the Pango context changes.
            status = self.get(builder, b'status')
            self.set_property(self.settings(), b'gtk-xft-dpi', c.c_int(96 * 1024), c.c_void_p())
            for _ in range(10):
                while self.pending(): self.iterate(0)
                time.sleep(.01)
            before = self.resolution(self.pango_context(status))
            self.set_property(self.settings(), b'gtk-xft-dpi', c.c_int(192 * 1024), c.c_void_p())
            for _ in range(10):
                while self.pending(): self.iterate(0)
                time.sleep(.01)
            after = self.resolution(self.pango_context(status))
            self.assertGreater(before, 0)
            self.assertAlmostEqual(after / before, 2, delta=.05)
        finally:
            if window:
                self.destroy(window)
            self.unref(builder)


if __name__ == '__main__':
    unittest.main()
