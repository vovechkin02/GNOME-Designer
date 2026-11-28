#!/usr/bin/env python3
"""Test logical/device scaling and quality gates independently of GTK bindings."""
import base64
import json
import pathlib
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'renderers'))
sys.path.insert(0, str(ROOT / 'tools'))
from preview_quality import validate_scale, physical_size, physical_point, png_dimensions
from visual_suite import load_cases, quality_checks, run


class PreviewQualityTest(unittest.TestCase):
    def test_scales(self):
        for scale in (1, 2):
            validate_scale(scale, 150, True)
        for invalid in ((True, 100, False), (3, 100, False), (2, 0, False), (1, 100, 1), (1, 200.0, False)):
            with self.assertRaises(ValueError):
                validate_scale(*invalid)
        self.assertEqual(physical_size(480, 320, 2), (960, 640))
        self.assertEqual(physical_point(123, 45, 2, 480, 320), (246, 90))
        self.assertEqual(physical_point(-3, 999, 2, 480, 320), (0, 639))
        with self.assertRaises(ValueError):
            physical_size(0, 320, 2)

    def test_png_header(self):
        self.assertEqual(png_dimensions(b'\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR' + struct.pack('>II', 960, 640)), (960, 640))
        with self.assertRaises(ValueError):
            png_dimensions(b'not png')

    def test_quality_gates(self):
        case = {'scale': 2, 'textScale': 150, 'highContrast': True, 'width': 480, 'height': 320,
                'requireViewport': True, 'requireMetadata': True, 'requiredNameKeys': ['n2'],
                'rejectEllipsized': True, 'focusSteps': 2, 'expectedFocusKeys': ['n2', 'n3']}
        result = {'width': 480, 'height': 320,
                  'quality': {'scale': 2, 'pixelWidth': 960, 'pixelHeight': 640, 'textScale': 150, 'highContrast': True},
                  'widgets': [{'key': 'n2', 'accessibility': {'name': 'Save', 'nameOrigin': 'native ATK'}},
                              {'key': 'n3', 'accessibility': {'nameOrigin': 'source hint'}}], 'focusTrace': ['n2', 'n3', 'n2']}
        self.assertEqual(quality_checks(case, result, (960, 640)), [])
        self.assertTrue(quality_checks(case, {}, (960, 640)))
        result['quality']['highContrast'] = False
        result['widgets'][0]['accessibility'] = {'nameOrigin': 'unavailable: test', 'ellipsized': True}
        result['focusTrace'] = ['n2']
        self.assertEqual(len(quality_checks(case, result, (480, 320))), 7)

    def test_manifest(self):
        self.assertEqual(len(load_cases(ROOT / 'samples/quality-suite.json')), 6)
        with tempfile.TemporaryDirectory() as temp:
            folder = pathlib.Path(temp)
            (folder / 'sample.ui').write_text('<interface/>')
            path = folder / 'cases.json'
            case = {'name': 'quality', 'toolkit': 4, 'ui': 'sample.ui'}
            for extra in ({'scale': 1.5}, {'textScale': True}, {'highContrast': 1}, {'focusSteps': 41}, {'requiredNameKeys': ['../bad']}, {'expectedFocusKeys': ['n0']}):
                path.write_text(json.dumps({'cases': [dict(case, **extra)]}))
                with self.assertRaises(ValueError):
                    load_cases(path)

    @unittest.skipUnless(shutil.which('convert'), 'ImageMagick required')
    def test_failed_quality_does_not_replace_baseline(self):
        with tempfile.TemporaryDirectory() as temp:
            folder = pathlib.Path(temp)
            (folder / 'sample.ui').write_text('<interface/>')
            path = folder / 'cases.json'
            path.write_text(json.dumps({'cases': [{'name': 'quality', 'toolkit': 4, 'ui': 'sample.ui', 'scale': 2}]}))
            png = folder / 'actual.png'
            subprocess.run(['convert', '-size', '10x10', 'xc:white', str(png)], check=True)
            baseline = folder / 'baselines'
            baseline.mkdir()
            saved = baseline / 'quality.png'
            saved.write_bytes(b'original')
            result = {'png': base64.b64encode(png.read_bytes()).decode(), 'warnings': [], 'width': 10, 'height': 10,
                      'quality': {'scale': 1, 'textScale': 100, 'highContrast': False, 'pixelWidth': 10, 'pixelHeight': 10}}
            with patch('visual_suite.render_case', return_value=result):
                self.assertEqual(run(path, baseline, folder / 'output', update=True), 1)
            self.assertEqual(saved.read_bytes(), b'original')
            report = json.loads((folder / 'output/report.json').read_text())
            self.assertEqual(report[0]['status'], 'fail')
            self.assertIn('Native scale', report[0]['qualityFailures'][0])


if __name__ == '__main__':
    unittest.main()
