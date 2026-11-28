#!/usr/bin/env python3
"""Test the screenshot suite independently of GTK with known images and mocked frames."""
import base64
import json
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'tools'))
import visual_suite


class VisualSuiteTest(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.folder = pathlib.Path(self.temp.name)
        (self.folder / 'test.ui').write_text('<interface/>')
        self.manifest = self.folder / 'cases.json'
        self.case = {'name': 'sample', 'toolkit': 4, 'ui': 'test.ui'}
        self.write_manifest([self.case])

    def tearDown(self):
        self.temp.cleanup()

    def write_manifest(self, cases):
        self.manifest.write_text(json.dumps({'cases': cases}))

    def test_validation(self):
        self.assertEqual(visual_suite.load_cases(self.manifest), [self.case])
        for invalid in [[self.case, self.case], [dict(self.case, name='../unsafe')], [dict(self.case, toolkit=5)], [dict(self.case, width=10)], [dict(self.case, maxChangedPercent=-1)]]:
            self.write_manifest(invalid)
            with self.assertRaises(ValueError):
                visual_suite.load_cases(self.manifest)

    @unittest.skipUnless(shutil.which('compare') and shutil.which('convert'), 'ImageMagick is required')
    def test_compare_and_baseline_workflow(self):
        first = self.folder / 'first.png'
        second = self.folder / 'second.png'
        subprocess.run(['convert', '-size', '10x10', 'xc:white', str(first)], check=True)
        subprocess.run(['convert', str(first), '-fill', 'black', '-draw', 'point 0,0', str(second)], check=True)
        self.assertEqual(visual_suite.png_size(first), (10, 10))
        self.assertEqual(visual_suite.compare_images(first, first, self.folder / 'same.png', 0), 0)
        self.assertEqual(visual_suite.compare_images(first, second, self.folder / 'diff.png', 0), 1)
        baseline, output = self.folder / 'baseline', self.folder / 'output'
        with patch.object(visual_suite, 'render_case', return_value={'png': base64.b64encode(first.read_bytes()).decode(), 'warnings': []}):
            self.assertEqual(visual_suite.run(self.manifest, baseline, output), 1)
            self.assertFalse(baseline.exists())
            self.assertEqual(visual_suite.run(self.manifest, baseline, output, update=True), 0)
            self.assertEqual(visual_suite.run(self.manifest, baseline, output), 0)
        with patch.object(visual_suite, 'render_case', return_value={'png': base64.b64encode(second.read_bytes()).decode(), 'warnings': []}):
            self.assertEqual(visual_suite.run(self.manifest, baseline, output), 1)
            self.assertEqual((baseline / 'sample.png').read_bytes(), first.read_bytes())


if __name__ == '__main__':
    unittest.main()
