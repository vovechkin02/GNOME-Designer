#!/usr/bin/env python3
"""Validate representative rename output using GTK3 C ABI, not the C# engine."""
import ctypes as c
import ctypes.util
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]


class NativeIdentityTests(unittest.TestCase):
    def test_renamed_builder_references(self):
        library = ctypes.util.find_library('gtk-3')
        if not library:
            self.skipTest('GTK3 unavailable')
        gtk = c.CDLL(library)
        gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        p, s, i = c.c_void_p, c.c_char_p, c.c_int
        for name, result, args in [('gtk_init_check', i, [p,p]), ('gtk_builder_new', p, []), ('gtk_builder_add_from_string', c.c_uint, [p,s,c.c_ssize_t,c.POINTER(p)]), ('gtk_builder_get_object', p,[p,s]), ('gtk_spin_button_get_adjustment', p,[p]), ('gtk_label_get_mnemonic_widget', p,[p]), ('gtk_label_get_text',s,[p]), ('gtk_size_group_get_widgets',p,[p]), ('gtk_widget_destroy',None,[p])]:
            method = getattr(gtk,name)
            method.restype = result
            method.argtypes = args
        gobject.g_object_unref.argtypes = [p]
        if not gtk.gtk_init_check(None,None):
            self.skipTest('X display required')
        text = (ROOT / 'samples/document-editing/identity-gtk3.ui').read_text()
        text = text.replace("id = 'shared_adjustment'", "id = 'new_adjustment'").replace("name='adjustment'>shared_adjustment", "name='adjustment'>new_adjustment")
        text = text.replace("id='number'", "id='new_number'").replace("name='mnemonic-widget'>number", "name='mnemonic-widget'>new_number").replace("widget name='number'", "widget name='new_number'")
        text = text.replace("id='label'", "id='new_label'").replace("bind-source='label'", "bind-source='new_label'").replace("widget name='label'", "widget name='new_label'")
        data = text.encode()
        builder = gtk.gtk_builder_new()
        try:
            error = p()
            self.assertTrue(gtk.gtk_builder_add_from_string(builder,data,len(data),c.byref(error)))
            self.assertFalse(error.value)
            def obj(name):
                value = gtk.gtk_builder_get_object(builder,name.encode())
                self.assertTrue(value,name)
                return value
            self.assertEqual(gtk.gtk_spin_button_get_adjustment(obj('new_number')),obj('new_adjustment'))
            self.assertEqual(gtk.gtk_label_get_mnemonic_widget(obj('new_label')),obj('new_number'))
            self.assertEqual(gtk.gtk_label_get_text(obj('new_label')),b'shared_adjustment')
            self.assertEqual(gtk.gtk_label_get_text(obj('mirror')),b'shared_adjustment')
            self.assertFalse(gtk.gtk_builder_get_object(builder,b'number'))
            class ListNode(c.Structure):
                pass
            ListNode._fields_ = [('data',p),('next',c.POINTER(ListNode))]
            node = c.cast(gtk.gtk_size_group_get_widgets(obj('group')),c.POINTER(ListNode))
            members = []
            while node:
                members.append(node.contents.data)
                node = node.contents.next
            self.assertEqual(set(members),{obj('new_number'),obj('new_label')})
            gtk.gtk_widget_destroy(obj('host'))
        finally:
            gobject.g_object_unref(builder)


if __name__ == '__main__':
    unittest.main()
