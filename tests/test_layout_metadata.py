#!/usr/bin/env python3
"""Exercise layout evidence collection independently of unavailable GTK bindings."""
import pathlib
import sys
import unittest
from types import SimpleNamespace as NS

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'renderers'))
from layout_metadata import grid_evidence, child_metadata


class Grid:
    def query_child(self, widget):
        return -2, 3, 2, 1

    def child_get_property(self, widget, name):
        return dict(zip(('left-attach', 'top-attach', 'width', 'height'), (-2, 3, 2, 1)))[name]

    def get_direction(self): return 'rtl'
    def get_column_homogeneous(self): return True
    def get_row_homogeneous(self): return False
    def get_column_spacing(self): return 6
    def get_row_spacing(self): return 4


class LayoutMetadataTests(unittest.TestCase):
    def test_grid_dialects_and_fill(self):
        parent = Grid()
        widget = NS(get_parent=lambda: parent, get_halign=lambda: 'fill', get_valign=lambda: 'fill',
                    get_margin_start=lambda: 0, get_margin_end=lambda: 0,
                    get_margin_top=lambda: 4, get_margin_bottom=lambda: 0)
        gtk = NS(Grid=Grid, Align=NS(FILL='fill'), TextDirection=NS(RTL='rtl'))
        for gtk4 in (True, False):
            evidence = grid_evidence(gtk, gtk4, parent, widget)
            self.assertEqual(evidence['cell'], dict(column=-2, row=3, columnSpan=2, rowSpan=1))
            self.assertTrue(evidence['fillX'])
            self.assertFalse(evidence['fillY'])
            self.assertTrue(evidence['rtl'])
            self.assertTrue(evidence['columnHomogeneous'])
            self.assertEqual(evidence['columnSpacing'], 6)
        self.assertIsNone(grid_evidence(gtk, True, Grid(), widget))
        self.assertIsNone(grid_evidence(gtk, True, object(), widget))

    def test_metadata_filters_and_ranges(self):
        flags = NS(READABLE=1, WRITABLE=2, CONSTRUCT_ONLY=4)
        def spec(name, typ, value, mask=3, **kwargs):
            return NS(name=name, value_type=NS(name=typ, pytype=None), default_value=value, flags=mask, blurb=name, **kwargs)
        specs = [spec('offset', 'gint', 0, minimum=-20, maximum=20), spec('layout-manager', 'gchararray', ''),
                 spec('internal', 'guint', 0, 7), spec('object', 'GObject', None), spec('hidden', 'gint', 1, 2)]
        gobject = NS(list_properties=lambda _: specs, ParamFlags=flags)
        child = NS(__gtype__=NS(name='CustomChild'), get_property=lambda name: {'offset': 5, 'internal': 7}[name])
        manager = NS(__gtype__=NS(name='CustomLayout'))
        result = child_metadata(gobject, manager, child, lambda value: '' if value is None else str(value))
        self.assertEqual(result['managerType'], 'CustomLayout')
        self.assertEqual(result['childType'], 'CustomChild')
        self.assertEqual([p['name'] for p in result['properties']], ['offset', 'internal'])
        self.assertEqual(result['properties'][0]['observed'], '5')
        self.assertEqual(result['properties'][0]['minimum'], '-20')
        self.assertFalse(result['properties'][1]['writable'])


if __name__ == '__main__':
    unittest.main()
