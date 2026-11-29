#!/usr/bin/env python3
"""Static design template and representative binding regression tests."""
import sys
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'renderers'))
from design_templates import TemplateExpander, apply_design_values, objects


CARD = '''<interface><object class="GtkAdjustment" id="adjustment"><property name="upper">100</property></object>
<template class="ExampleCard" parent="GtkBox"><child><object class="GtkEntry" id="entry"><property name="text">Sample</property></object></child>
<child><object class="GtkLabel" id="label"><property name="label" bind-source="entry" bind-property="text" bind-flags="sync-create"/></object></child>
<child><object class="GtkSpinButton" id="spin"><property name="adjustment">adjustment</property></object></child>
<child><object class="GtkLabel" id="literal"><property name="label">entry</property></object></child>
<child><object class="ExampleBadge" id="badge"/></child></template></interface>'''
BADGE = '<interface><template class="ExampleBadge" parent="GtkBox"><child><object class="GtkLabel" id="badge_text"><property name="label">Badge</property></object></child></template></interface>'
MAIN = '<interface><requires lib="gtk" version="4.0"/><object class="GtkBox" id="host"><child><object class="ExampleCard" id="first"/></child><child><object class="ExampleCard" id="second"/></child></object></interface>'


def expand(source=MAIN, definitions=(CARD, BADGE), native=()):
    return TemplateExpander([{'path': str(i), 'xml': xml} for i, xml in enumerate(definitions)], lambda name: name.startswith('Gtk') or name in native, lambda *_: False).prepare(source)


class DesignTemplateTests(unittest.TestCase):
    def test_instances_and_source_keys(self):
        root, keys, expanded, warnings = expand()
        self.assertEqual([(n.get('id'), k) for n, k in keys.items()], [('host', 'n0'), ('first', 'n1'), ('second', 'n2')])
        ids = [o.get('id') for o in objects(root)]
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(len(expanded), 4)
        self.assertEqual(len(warnings), 4)
        self.assertEqual(root[0].tag, 'requires')
        for item in root.findall('.//object[@class="GtkSpinButton"]'):
            ref = item.find('property').text
            self.assertTrue(any(o.get('id') == ref and o.get('class') == 'GtkAdjustment' for o in objects(root)))
        self.assertEqual([p.text for p in root.findall('.//property[@name="label"]') if p.text == 'entry'], ['entry', 'entry'])
        apply_design_values(root, {}, True, warnings)
        self.assertEqual(len([p for p in root.findall('.//property[@name="label"]') if p.text == 'Sample']), 2)
        self.assertFalse(root.findall('.//property[@bind-source]'))

    def test_template_root_and_override(self):
        source = '<interface><template class="Top" parent="ExampleBadge"><property name="spacing">12</property></template></interface>'
        root, keys, _, _ = expand(source)
        node = next(iter(keys))
        self.assertEqual(node.tag, 'object')
        self.assertEqual(node.get('class'), 'GtkBox')
        self.assertEqual(node.find('property[@name="spacing"]').text, '12')
        self.assertEqual(len(keys), 1)
        self.assertEqual(len(node.findall('.//object')), 1)

    def test_native_precedence(self):
        root, keys, expanded, _ = expand(native=('ExampleCard',))
        self.assertEqual(len(expanded), 0)
        self.assertEqual(len(objects(root)), 3)
        self.assertEqual(len(keys), 3)

    def test_cycles_and_duplicate_definitions(self):
        cycle = '<interface><template class="ExampleBadge" parent="GtkBox"><child><object class="ExampleCard"/></child></template></interface>'
        with self.assertRaisesRegex(ValueError, 'Recursive template'):
            expand(definitions=(CARD, cycle))
        with self.assertRaisesRegex(ValueError, 'Ambiguous template'):
            expand(definitions=(CARD, CARD))

    def test_child_conflict(self):
        source = '<interface><object class="ExampleCard"><child><object class="GtkLabel"/></child></object></interface>'
        with self.assertRaisesRegex(ValueError, 'conflict'):
            expand(source)

    def test_sample_and_chain(self):
        root = ET.fromstring('''<interface><object class="GtkLabel" id="third"><property name="label" bind-source="second" bind-property="label"/></object>
            <object class="GtkLabel" id="second"><binding name="label"><lookup name="text">first</lookup></binding></object>
            <object class="GtkEntry" id="first"><property name="text">Original</property></object></interface>''')
        warnings = []
        apply_design_values(root, {'first': {'text': 'Representative'}}, True, warnings)
        self.assertEqual([node.find('property').text for node in root], ['Representative'] * 3)
        self.assertEqual(warnings, [])

    def test_safe_unresolved_and_override(self):
        source = '''<interface><object class="GtkLabel" id="label"><binding name="label"><closure type="gchararray" function="execute"/></binding></object>
        <object class="GtkLabel" id="cycle"><property name="label" bind-source="cycle"/></object></interface>'''
        root = ET.fromstring(source)
        warnings = []
        apply_design_values(root, {'label': {'label': 'Static'}}, True, warnings)
        self.assertIsNone(root.find('.//closure'))
        self.assertIn('unresolved', warnings[0])
        self.assertEqual(root[0].find('property').text, 'Static')
        with self.assertRaisesRegex(ValueError, 'unsupported scalar'):
            apply_design_values(root, {'label': {'action-name': 'app.delete'}}, True, [])
        self.assertIn('closure', source)

    def test_xml_and_id_guards(self):
        for source in ('<!DOCTYPE interface><interface/>', '<interface><object class="GtkLabel" id="x"/><object class="GtkLabel" id="x"/></interface>'):
            with self.assertRaises(ValueError):
                expand(source)

    def test_sample_disabled(self):
        root, _, _, warnings = expand()
        apply_design_values(root, {}, False, warnings)
        self.assertEqual(len(root.findall('.//property[@bind-source]')), 2)


if __name__ == '__main__':
    unittest.main()
