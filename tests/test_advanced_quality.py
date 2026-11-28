#!/usr/bin/env python3
"""Regression coverage for native-evidence gates and rendered-pixel diagnostics."""
import base64
import json
import os
import shutil
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
from types import SimpleNamespace

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / 'renderers'), str(ROOT / 'tools')]
from atspi_inspector import collect
from fractional_suite import validate_capture
from pixel_quality import contrast, measure_focus
from visual_suite import quality_checks, load_cases


class FakeAccessible:
    def __init__(self, name, children=()):
        self.name, self.children = name, children

    def get_name(self): return self.name
    def get_description(self): return 'Description'
    def get_role_name(self): return 'button'
    def get_accessible_id(self): return 'save'
    def get_state_set(self): return SimpleNamespace(get_states=lambda: [SimpleNamespace(value_nick='focused')])
    def get_relation_set(self): return []
    def get_component_iface(self): return SimpleNamespace(get_extents=lambda coord: SimpleNamespace(x=1, y=2, width=10, height=20))
    def get_action_iface(self): return SimpleNamespace(get_n_actions=lambda: 1, get_action_name=lambda index: 'click')
    def get_child_count(self): return len(self.children)
    def get_child_at_index(self, index): return self.children[index]


class AdvancedQualityTests(unittest.TestCase):
    def test_accessible_tree(self):
        atspi = SimpleNamespace(CoordType=SimpleNamespace(SCREEN=0))
        report = collect(FakeAccessible('Root', [FakeAccessible('Save')]), atspi)
        self.assertEqual(report['status'], 'ok')
        self.assertEqual(report['nodes'][1]['path'], '0/0')
        self.assertEqual(report['nodes'][1]['name'], 'Save')
        self.assertEqual(report['nodes'][1]['states'], ['focused'])
        self.assertEqual(report['nodes'][1]['actions'], ['click'])
        self.assertEqual(report['nodes'][1]['bounds']['width'], 10)

    def test_bounded_and_partial_tree(self):
        atspi = SimpleNamespace(CoordType=SimpleNamespace(SCREEN=0))
        root = FakeAccessible('Root', [FakeAccessible('Save')])
        self.assertEqual(collect(root, atspi, limit=1)['status'], 'partial')
        with patch.object(root, 'get_name', side_effect=RuntimeError('D-Bus error')):
            report = collect(root, atspi)
        self.assertEqual(report['status'], 'partial')
        self.assertTrue(report['errors'])

    def test_srgb_contrast(self):
        self.assertAlmostEqual(contrast((0, 0, 0), (255, 255, 255)), 21)
        self.assertAlmostEqual(contrast((255, 255, 255), (255, 255, 255)), 1)
        self.assertGreater(contrast((118, 118, 118), (255, 255, 255)), 4.5)
        self.assertLess(contrast((119, 119, 119), (255, 255, 255)), 4.5)

    def frame(self, focused, draw=None):
        command = ['convert', '-size', '64x64', 'xc:white']
        if draw:
            command += ['-fill', 'black', '-draw', draw]
        png = subprocess.check_output(command + ['png:-'])
        return {'png': base64.b64encode(png).decode(), 'width': 64, 'height': 64,
                'quality': {'focusKey': focused, 'scale': 1},
                'widgets': [{'key': 'n1', 'x': 16, 'y': 16, 'width': 32, 'height': 32}]}

    def test_actual_focus_pixels(self):
        before = self.frame('n0')
        after = self.frame('n1', 'rectangle 16,16 47,19 rectangle 16,44 47,47 rectangle 16,20 19,43 rectangle 44,20 47,43')
        report = measure_focus(before, after)
        self.assertEqual(report['status'], 'measured')
        self.assertEqual(report['contrastPixels'], 448)
        self.assertAlmostEqual(report['peakContrast'], 21)
        self.assertTrue(report['meetsAreaReference'])
        self.assertFalse(measure_focus(before, self.frame('n1'))['meetsAreaReference'])

    def test_interior_ignored_and_unknown(self):
        before = self.frame('n0')
        after = self.frame('n1', 'rectangle 28,28 35,35')
        self.assertEqual(measure_focus(before, after)['changedPixels'], 0)
        self.assertEqual(measure_focus(after, after)['status'], 'unknown')
        after['widgets'][0]['x'] = 17
        self.assertEqual(measure_focus(before, after)['status'], 'unknown')

    def test_fractional_evidence(self):
        png = b'\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR' + struct.pack('>II', 800, 600)
        result = {'width': 640, 'height': 480, 'png': base64.b64encode(png).decode(), 'widgets': [{}],
                  'fractional': {'backend': 'wayland', 'surfaceScale': 1.25, 'fullscreen': True, 'bufferScale': 2}}
        output = {'scale': 1.25, 'active': True, 'rect': {'width': 640, 'height': 480}, 'current_mode': {'width': 800, 'height': 600}}
        self.assertEqual(validate_capture(result, output, 1.25), [])
        result['fractional']['surfaceScale'] = 2
        self.assertTrue(validate_capture(result, output, 1.25))
        result['fractional'] = None
        self.assertTrue(validate_capture(result, output, 1.25))

    def test_quality_gates_require_native_evidence(self):
        case = {'requireAtspi': True, 'requiredAtspiNames': ['Save'], 'focusSteps': 1, 'requireFocusIndicator': True}
        result = {'width': 100, 'height': 100, 'quality': {'scale': 1, 'pixelWidth': 100, 'pixelHeight': 100, 'textScale': 100, 'highContrast': False},
                  'widgets': [], 'focusTrace': ['n0', 'n1']}
        self.assertTrue(quality_checks(case, result, (100, 100)))
        result['atspi'] = {'status': 'ok', 'nodes': [{'name': 'Save'}]}
        result['focusMeasurements'] = [{'status': 'measured', 'meetsAreaReference': True}]
        self.assertEqual(quality_checks(case, result, (100, 100)), [])
        result['atspi']['status'] = 'partial'
        self.assertTrue(quality_checks(case, result, (100, 100)))

    @unittest.skipUnless(shutil.which('dbus-daemon'), 'D-Bus required')
    def test_private_protocol_session(self):
        env = dict(os.environ, DBUS_SESSION_BUS_ADDRESS='unix:path=/invalid-host-bus', AT_SPI_BUS_ADDRESS='unix:path=/invalid-accessibility-bus')
        command = [sys.executable, str(ROOT / 'renderers/private_session.py'), sys.executable, '-c',
                   "import os,json; print(json.dumps({'bus':os.environ['DBUS_SESSION_BUS_ADDRESS'],'atspi':os.environ.get('AT_SPI_BUS_ADDRESS')}))"]
        result = subprocess.run(command, env=env, capture_output=True, text=True, timeout=10, check=True)
        data = json.loads(result.stdout)
        self.assertTrue(data['bus'].startswith('unix:'))
        self.assertNotEqual(data['bus'], env['DBUS_SESSION_BUS_ADDRESS'])
        self.assertIsNone(data['atspi'])

    def test_advanced_manifest(self):
        self.assertEqual(len(load_cases(ROOT / 'samples/advanced-quality-suite.json')), 2)


if __name__ == '__main__':
    unittest.main()
