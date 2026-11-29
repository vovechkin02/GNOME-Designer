#!/usr/bin/env python3
"""Check representative generated visual-editor CSS against the actual GTK3 parser."""
import ctypes as c
import ctypes.util
import unittest


class VisualPropertiesTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        library = ctypes.util.find_library('gtk-3')
        if not library:
            raise unittest.SkipTest('GTK3 unavailable')
        cls.gtk = c.CDLL(library)
        cls.gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        cls.glib = c.CDLL(ctypes.util.find_library('glib-2.0'))
        cls.gtk.gtk_init_check.argtypes = [c.c_void_p, c.c_void_p]
        cls.gtk.gtk_init_check.restype = c.c_int
        if not cls.gtk.gtk_init_check(None, None):
            raise unittest.SkipTest('Display unavailable')
        cls.gtk.gtk_css_provider_new.restype = c.c_void_p
        cls.gtk.gtk_css_provider_load_from_data.argtypes = [c.c_void_p, c.c_char_p, c.c_ssize_t, c.POINTER(c.c_void_p)]
        cls.gtk.gtk_css_provider_load_from_data.restype = c.c_int
        cls.gobject.g_object_unref.argtypes = [c.c_void_p]
        cls.glib.g_error_free.argtypes = [c.c_void_p]

    def parse(self, css):
        provider = self.gtk.gtk_css_provider_new()
        self.assertTrue(provider)
        error = c.c_void_p()
        data = css.encode()
        try:
            result = self.gtk.gtk_css_provider_load_from_data(provider, data, len(data), c.byref(error))
            self.assertTrue(result and not error.value, css)
        finally:
            if error.value:
                self.glib.g_error_free(error)
            self.gobject.g_object_unref(provider)

    def test_gradients(self):
        self.parse('button { background-image: linear-gradient(90deg, #6366F1 0%, rgba(255,255,255,0.5) 60%, #FFFFFF 100%); }')
        self.parse('button { background-image: radial-gradient(circle at center, #FFFFFF 0%, #6366F1 100%); }')

    def test_box_model(self):
        self.parse('button { margin: 4px 8px 16px 2px; padding: 8px 16px 8px 16px; border: 1px solid #6366F1; border-radius: 8px 4px 8px 4px / 4px 8px 4px 8px; outline: 2px dashed #6366F1; }')

    def test_shadows(self):
        self.parse('button { box-shadow: 0 4px 8px 0 rgba(0,0,0,0.25), 0 1px 2px 0 #6366F1 inset; text-shadow: 0 1px 2px rgba(0,0,0,0.25); }')

    def test_typography_and_motion(self):
        self.parse('button { font-family: "Plus Jakarta Sans", sans-serif; font-size: 11pt; font-weight: 600; letter-spacing: 1px; transition-duration: 128ms, 256ms; transition-timing-function: cubic-bezier(0.25, 0.1, 0.25, 1), steps(4, end); }')
        self.parse('button { transition: color 128ms ease-in 10ms, opacity 256ms cubic-bezier(0.2, 0, 0.8, 1) 0s; animation: designer-fade 256ms ease 0ms 2 alternate both; animation-play-state: paused; transition-delay: -10ms; }')
        self.parse('@keyframes designer-fade { from { opacity: 0; } 50% { opacity: 0.5; } to { opacity: 1; } } #designer-value-sample { animation-name: designer-fade; animation-duration: 256ms; animation-delay: -128ms; animation-timing-function: linear; animation-iteration-count: 1; animation-fill-mode: both; animation-play-state: paused; }')


if __name__ == '__main__':
    unittest.main()
