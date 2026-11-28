#!/usr/bin/env python3
"""Independent native Boolean geometry tests, including rendered result masks."""
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

from test_svg_preview import render, CLI, LIB, CAIRO, GOBJECT

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'renderers'))
from svg_boolean import combine, SVG


def source(a='M0 0 H50 V50 H0 Z', b='M25 25 H75 V75 H25 Z', transform=''):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">'
            f'<path id="operand-a" d="{a}" fill-rule="nonzero"/>'
            f'<path id="operand-b" d="{b}" fill-rule="nonzero" transform="{transform}"/></svg>')


class BooleanInputTests(unittest.TestCase):
    def test_rejects_external_content(self):
        with self.assertRaises(ValueError):
            combine(source().replace('id="operand-a"', 'id="operand-a" href="file:///secret"'), 'union')
        with self.assertRaises(ValueError):
            combine(source().replace('</svg>', '<image href="a.png"/></svg>'), 'union')
        with self.assertRaises(ValueError):
            combine(source(), 'bad-action')


@unittest.skipUnless(shutil.which('inkscape') and shutil.which('convert') and
                     (CLI or (LIB and CAIRO and GOBJECT)), 'native Inkscape/librsvg/ImageMagick required')
class NativeBooleanTests(unittest.TestCase):
    def mask(self, result):
        root = ET.fromstring(result)
        self.assertTrue(all(n.tag == SVG + 'path' and set(n.attrib) <= {'d', 'transform', 'fill-rule'} for n in root))
        root.set('width', '100')
        root.set('height', '100')
        with tempfile.TemporaryDirectory() as folder:
            svg = Path(folder) / 'result.svg'
            png = Path(folder) / 'result.png'
            svg.write_text(ET.tostring(root, encoding='unicode'))
            render(svg, png, 100, 100)
            data = subprocess.check_output(['convert', str(png), '-depth', '8', 'rgba:-'])
            self.assertEqual(len(data), 40000)
        return lambda x, y: data[(y * 100 + x) * 4 + 3] > 127

    def test_four_boolean_masks(self):
        for operation, expected in {'union': (True, True, True), 'difference': (True, False, False),
                                    'intersection': (False, True, False), 'exclusion': (True, False, True)}.items():
            with self.subTest(operation=operation):
                mask = self.mask(combine(source(), operation))
                self.assertEqual((mask(10, 10), mask(35, 35), mask(60, 60)), expected)
                self.assertFalse(mask(95, 95))

    def test_empty_result(self):
        result = combine(source(b='M75 75 H90 V90 H75 Z'), 'intersection')
        self.assertEqual(len(ET.fromstring(result)), 0)

    def test_operand_transform(self):
        mask = self.mask(combine(source(b='M0 0 H50 V50 H0 Z', transform='translate(25 25)'), 'intersection'))
        self.assertTrue(mask(35, 35))
        self.assertFalse(mask(10, 10))
        self.assertFalse(mask(60, 60))

    def test_curved_result(self):
        result = combine(source(a='M10 50 C10 0 90 0 90 50 C90 100 10 100 10 50 Z',
                                b='M50 0 H100 V100 H50 Z'), 'intersection')
        path = ET.fromstring(result)[0]
        self.assertIn('C', path.get('d').upper())
        mask = self.mask(result)
        self.assertTrue(mask(65, 50))
        self.assertFalse(mask(25, 50))

    def test_subtracted_hole(self):
        mask = self.mask(combine(source(b='M15 15 H35 V35 H15 Z'), 'difference'))
        self.assertTrue(mask(5, 5))
        self.assertFalse(mask(25, 25))


if __name__ == '__main__':
    unittest.main(verbosity=2)
