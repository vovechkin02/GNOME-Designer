#!/usr/bin/env python3
"""Independent diagnostic decoder tests and native GTK3 CSS node snapshots."""
import ctypes as c
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'renderers'))
from css_nodes import parse_nodes
from test_gtk3_css_cascade import Gtk3CascadeTest


class CssNodeDecoderTest(unittest.TestCase):
    def test_internal_nodes_and_hidden_siblings(self):
        nodes = parse_nodes('scale.horizontal:dir(ltr)\n  trough\n    highlight\n    [fill]\n    slider:hover:focus-visible\n', 4)
        self.assertEqual([n['parent'] for n in nodes], [-1, 0, 1, 1, 1])
        self.assertFalse(nodes[3]['visible'])
        self.assertEqual(nodes[4]['node']['states'], ['hover', 'focus-visible'])
        self.assertEqual(nodes[0]['node']['classes'], ['horizontal'])

    def test_unsupported_dumps_rejected(self):
        for text in ('window\n   button', 'window\n    button', 'window\nwindow',
                     'window\n  button:new-state', 'window\n  color: rgb(0,0,0)',
                     'window\n  button#first#second', 'window\n  [button'):
            with self.subTest(text=text), self.assertRaises(ValueError):
                parse_nodes(text, 4)


# Reuse the native fixture without discovering/importing its base test cases twice.
class Gtk3NodeTest(Gtk3CascadeTest):
    def test_native_node_tree_and_negation(self):
        p = c.c_void_p
        self.gtk.gtk_style_context_to_string.argtypes = [p, c.c_int]
        self.gtk.gtk_style_context_to_string.restype = p
        self.gtk.gtk_label_new.argtypes = [c.c_char_p]
        self.gtk.gtk_label_new.restype = p
        self.gtk.gtk_widget_hide.argtypes = [p]
        hidden = self.gtk.gtk_label_new(b'Hidden')
        self.gtk.gtk_container_add(self.box, hidden)
        self.provider('node.css', 'button:not(#other) {color: #ff0000;} button.text-button {color: #0000ff;}', 900)
        self.assertEqual(self.color(), (1, 0, 0))
        self.gtk.gtk_widget_hide(hidden)
        self.drain()
        raw = self.gtk.gtk_style_context_to_string(self.gtk.gtk_widget_get_style_context(self.window), 1)
        try:
            nodes = parse_nodes(c.string_at(raw).decode(), 3)
        finally:
            self.glib.g_free(raw)
        button = next(i for i, node in enumerate(nodes) if node['node']['id'] == 'target')
        self.assertTrue(any(node['parent'] == button and node['node']['name'] == 'label' for node in nodes))
        self.assertTrue(any(not node['visible'] and node['node']['name'] == 'label' for node in nodes))

    def test_native_named_color_border_and_source_position(self):
        from test_gtk3_css_cascade import RGBA
        class Border(c.Structure):
            _fields_ = [(side, c.c_int16) for side in ('left', 'right', 'top', 'bottom')]
        p = c.c_void_p
        self.gtk.gtk_style_context_lookup_color.argtypes = [p, c.c_char_p, c.POINTER(RGBA)]
        self.gtk.gtk_style_context_lookup_color.restype = c.c_int
        self.gtk.gtk_style_context_get_border.argtypes = [p, c.c_int, c.POINTER(Border)]
        self.gtk.gtk_style_context_get_border.restype = None
        self.gtk.gtk_css_section_get_start_position.argtypes = [p]
        self.gtk.gtk_css_section_get_start_position.restype = c.c_uint
        self.gtk.gtk_css_section_get_end_position.argtypes = [p]
        self.gtk.gtk_css_section_get_end_position.restype = c.c_uint
        self.provider('colors.css', '@define-color accent #ff0000;\nbutton {border: 2px solid @accent; border-left-width: 5px;}', 900)
        line = '/* café */ button { color: @accent; }'
        self.provider('override.css', '@define-color accent #0000ff;\n' + line, 950)
        self.assertEqual(self.color(), (0, 0, 1))
        context = self.gtk.gtk_widget_get_style_context(self.button)
        color = RGBA()
        self.assertTrue(self.gtk.gtk_style_context_lookup_color(context, b'accent', c.byref(color)))
        self.assertEqual(color.blue, 1)
        border = Border()
        self.gtk.gtk_style_context_get_border(context, 0, c.byref(border))
        self.assertEqual((border.left, border.right, border.top, border.bottom), (5, 2, 2, 2))
        section = self.gtk.gtk_style_context_get_section(context, b'color')
        if not section:
            self.skipTest('GTK build does not expose section tracking')
        self.assertEqual(self.gtk.gtk_css_section_get_start_line(section), 1)
        start = self.gtk.gtk_css_section_get_start_position(section)
        end = self.gtk.gtk_css_section_get_end_position(section)
        self.assertIn(b'@accent', line.encode()[start:end])


if __name__ == '__main__':
    suite = unittest.defaultTestLoader.loadTestsFromTestCase(CssNodeDecoderTest)
    for name in ('test_native_node_tree_and_negation', 'test_native_named_color_border_and_source_position'):
        suite.addTest(Gtk3NodeTest(name))
    result = unittest.TextTestRunner(verbosity=2).run(suite)
    sys.exit(not result.wasSuccessful())
