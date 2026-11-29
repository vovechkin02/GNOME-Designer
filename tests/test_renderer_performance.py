#!/usr/bin/env python3
"""Deterministic query-count checks for the native metadata hot paths."""
import sys
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'renderers'))
from native_style_inspector import NativeStyleInspector
from widget_catalog import WidgetCatalog


class RendererPerformanceTests(unittest.TestCase):
    def test_properties_reused_per_gtype_and_registration(self):
        class Object:
            pass

        class Button(Object):
            __gtype__ = 'button'

        gobject = Mock(Object=Object)
        gobject.list_properties.return_value = [SimpleNamespace(name='label'), SimpleNamespace(name='child')]
        gtk = Mock(spec=[])
        gtk.Button = Button
        catalog = WidgetCatalog(None, gobject, gtk, 4, adw=Mock(spec=[]))
        catalog.native_registry = Mock()
        catalog.native_registry.register.return_value = {}
        for _ in range(100):
            self.assertIn('label', catalog.properties(Button))
            self.assertIn('child', catalog.properties('button'))
        gobject.list_properties.assert_called_once_with('button')
        catalog.configure_native_types([])
        self.assertIn('label', catalog.properties(Button))
        catalog.configure_native_types([])
        self.assertIn('child', catalog.properties(Button))
        self.assertEqual(gobject.list_properties.call_count, 2)

    def test_css_node_queries_reused_within_frame_only(self):
        inspector = NativeStyleInspector(Mock(), 4)
        root = Mock()
        root.get_parent.return_value = None
        group = Mock()
        group.get_parent.return_value = root
        widgets = [Mock() for _ in range(60)]
        for widget in widgets:
            widget.get_parent.return_value = group
        inspector.css_node = Mock(side_effect=lambda widget: {'name': str(id(widget))})
        old = [inspector.css_ancestry(widget) for widget in widgets]
        self.assertEqual(inspector.css_node.call_count, 180)
        inspector.css_node.reset_mock()
        cache = {}
        new = [inspector.css_ancestry(widget, cache=cache) for widget in widgets]
        self.assertEqual(old, new)
        self.assertEqual(inspector.css_node.call_count, 62)
        inspector.css_node.reset_mock()
        inspector.css_node.side_effect = lambda widget: {'name': 'changed'}
        self.assertEqual(inspector.css_ancestry(widgets[0], cache={})[0]['name'], 'changed')
        self.assertEqual(inspector.css_node.call_count, 3)

    def test_catalog_serialization_reuses_metadata(self):
        class Object:
            pass

        class Button(Object):
            __gtype__ = 'button'

        gobject = Mock(Object=Object)
        gobject.type_is_a.return_value = True
        gobject.type_test_flags.return_value = False
        gobject.list_properties.return_value = []
        gobject.type_parent.return_value.name = 'GtkWidget'
        gtk = Mock(spec=[])
        gtk.Button = Button
        gtk.Widget = Button
        catalog = WidgetCatalog(None, gobject, gtk, 4, adw=Mock(spec=[]))
        catalog.native_registry = Mock()
        catalog.native_registry.register.return_value = {}
        catalog.configure_native_types([])
        first = catalog.catalog()
        self.assertTrue(first)
        for _ in range(10):
            self.assertEqual(first, catalog.catalog())
        self.assertEqual(gobject.list_properties.call_count, 1)
        self.assertEqual(gobject.type_parent.call_count, len(first))


if __name__ == '__main__':
    unittest.main()
