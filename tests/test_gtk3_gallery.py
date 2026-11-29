#!/usr/bin/env python3
"""Validate packaged GTK3 fixtures against actual GtkBuilder, independently of .NET."""
import ctypes as c
import ctypes.util
import json
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET

CATALOG = Path(__file__).resolve().parents[1] / 'samples/gallery/catalog.json'


def fixture_xml(entry, variant='Default'):
    root = ET.fromstring(entry['xml'])
    values = {'{{label}}': 'Über & < sample', '{{detail}}': 'تفاصيل', '{{placeholder}}': '検索', '{{value}}': '60', '{{fraction}}': '0.6'}
    for node in root.iter():
        if node.text in values:
            node.text = values[node.text]
    sample = root.find(".//object[@id='sample']")
    if variant != 'Default':
        style = sample.find('style')
        if style is None:
            style = ET.SubElement(sample, 'style')
        ET.SubElement(style, 'class', name=variant)
    return ET.tostring(root, encoding='utf-8')


class GalleryBuilderTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        gtk = cls.gtk = c.CDLL(ctypes.util.find_library('gtk-3'))
        cls.gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        cls.glib = c.CDLL(ctypes.util.find_library('glib-2.0'))
        gtk.gtk_init_check.argtypes = [c.c_void_p, c.c_void_p]
        gtk.gtk_init_check.restype = c.c_int
        if not gtk.gtk_init_check(None, None):
            raise unittest.SkipTest('Display unavailable')
        gtk.gtk_builder_new.restype = c.c_void_p
        gtk.gtk_builder_add_from_string.argtypes = [c.c_void_p, c.c_char_p, c.c_ssize_t, c.POINTER(c.c_void_p)]
        gtk.gtk_builder_add_from_string.restype = c.c_uint
        gtk.gtk_builder_get_object.argtypes = [c.c_void_p, c.c_char_p]
        gtk.gtk_builder_get_object.restype = c.c_void_p
        gtk.gtk_widget_destroy.argtypes = [c.c_void_p]
        gtk.gtk_widget_get_style_context.argtypes = [c.c_void_p]
        gtk.gtk_widget_get_style_context.restype = c.c_void_p
        gtk.gtk_style_context_has_class.argtypes = [c.c_void_p, c.c_char_p]
        gtk.gtk_style_context_has_class.restype = c.c_int
        cls.gobject.g_object_unref.argtypes = [c.c_void_p]
        cls.glib.g_error_free.argtypes = [c.c_void_p]

    def test_all_gtk3_fixtures_and_variants(self):
        entries = [entry for entry in json.loads(CATALOG.read_text()) if entry['toolkit'] == 3]
        self.assertGreaterEqual(len(entries), 35)
        for entry in entries:
            for variant in entry['variants']:
                with self.subTest(fixture=entry['id'], variant=variant):
                    data = fixture_xml(entry, variant)
                    builder = self.gtk.gtk_builder_new()
                    error = c.c_void_p()
                    try:
                        success = self.gtk.gtk_builder_add_from_string(builder, data, len(data), c.byref(error))
                        if error.value:
                            class GError(c.Structure):
                                _fields_ = [('domain', c.c_uint), ('code', c.c_int), ('message', c.c_char_p)]
                            self.fail(c.cast(error, c.POINTER(GError)).contents.message.decode())
                        self.assertTrue(success)
                        widget = self.gtk.gtk_builder_get_object(builder, b'sample')
                        self.assertTrue(widget)
                        if variant != 'Default':
                            context = self.gtk.gtk_widget_get_style_context(widget)
                            self.assertTrue(self.gtk.gtk_style_context_has_class(context, variant.encode()))
                        self.gtk.gtk_widget_destroy(widget)
                    finally:
                        self.gobject.g_object_unref(builder)
                        if error.value:
                            self.glib.g_error_free(error)


if __name__ == '__main__':
    unittest.main()
