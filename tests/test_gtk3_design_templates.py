#!/usr/bin/env python3
"""Qualify expanded template XML against GTK3's real GtkBuilder C ABI."""
import ctypes as c
import ctypes.util
import sys
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'renderers'))
from design_templates import TemplateExpander, apply_design_values
from test_design_templates import CARD, BADGE, MAIN


class NativeTemplateTest(unittest.TestCase):
    def test_native_instance_values(self):
        lib = ctypes.util.find_library('gtk-3')
        if not lib:
            self.skipTest('GTK3 shared library unavailable')
        gtk = c.CDLL(lib)
        gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        p, i, s = c.c_void_p, c.c_int, c.c_char_p
        for name, result, args in [('gtk_init_check', i, [p, p]), ('gtk_builder_new', p, []), ('gtk_builder_add_from_string', c.c_uint, [p, s, c.c_ssize_t, c.POINTER(p)]), ('gtk_builder_get_object', p, [p, s]), ('gtk_label_get_text', s, [p]), ('gtk_spin_button_get_adjustment', p, [p]), ('gtk_widget_destroy', None, [p])]:
            function = getattr(gtk, name); function.restype = result; function.argtypes = args
        gobject.g_object_unref.argtypes = [p]
        if not gtk.gtk_init_check(None, None):
            self.skipTest('No GTK3 display; run under Xvfb')
        source = MAIN.replace('lib="gtk" version="4.0"', 'lib="gtk+" version="3.24"')
        root, keys, _, warnings = TemplateExpander([{'xml': CARD}, {'xml': BADGE}], lambda name: name.startswith('Gtk'), lambda *_: False).prepare(source)
        apply_design_values(root, {}, True, warnings)
        builder = gtk.gtk_builder_new()
        try:
            error = p()
            data = ET.tostring(root)
            self.assertTrue(gtk.gtk_builder_add_from_string(builder, data, len(data), c.byref(error)), 'Native GTK3 Builder rejected expanded templates')
            self.assertFalse(error.value)
            def obj(name):
                value = gtk.gtk_builder_get_object(builder, name.encode()); self.assertTrue(value, name); return value
            labels = [node for node in root.findall('.//object[@class="GtkLabel"]') if node.find('property[@name="label"]').text == 'Sample']
            self.assertEqual(len(labels), 2)
            for node in labels:
                self.assertEqual(gtk.gtk_label_get_text(obj(node.get('id'))), b'Sample')
            spins = root.findall('.//object[@class="GtkSpinButton"]')
            self.assertEqual(len(spins), 2)
            self.assertNotEqual(gtk.gtk_spin_button_get_adjustment(obj(spins[0].get('id'))), gtk.gtk_spin_button_get_adjustment(obj(spins[1].get('id'))))
            gtk.gtk_widget_destroy(obj('host'))
        finally:
            gobject.g_object_unref(builder)


if __name__ == '__main__':
    unittest.main()
