#!/usr/bin/env python3
"""Independent native profile validation and qualification gates; no GTK installation needed."""
import base64
import json
import pathlib
import sys
import tempfile
import unittest
from types import SimpleNamespace
from unittest.mock import Mock, patch

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / 'renderers'), str(ROOT / 'tools')]
from native_controls import NativeRegistry, sample_pixels, validate_manifest
from qualify_controls import control_checks, run, CATALOG_PROPERTIES, PROFILES


def manifest():
    return json.loads((ROOT / 'samples/majoris-controls/native-controls.json').read_text())


def evidence(profile):
    namespace, values = PROFILES[profile]
    return {'widgets': [{'key': f'n{index}', 'type': kind, 'width': 100, 'height': 50,
                         'nativeOrigin': namespace + '.Fixture', 'nativeValues': properties.copy()}
                        for index, (kind, properties) in enumerate(values.items())],
            'nativeCatalog': [{'name': kind, 'nativeOrigin': namespace + '.Fixture',
                               'properties': [{'name': name, 'writable': writable}
                                              for name, writable in CATALOG_PROPERTIES[kind].items()]}
                              for kind in values], 'warnings': []}


class NativeControlTest(unittest.TestCase):
    def test_builtin_profiles(self):
        entries = manifest()
        validate_manifest(entries)
        self.assertEqual(len(entries), 3)
        self.assertEqual(entries[2]['backend'], 'toolbar-abi')

    def test_reject_invalid_manifest(self):
        entries = manifest()
        for invalid in (None, {}, [None], [dict(entries[0], toolkit=True)], [dict(entries[0], namespace='../bad')],
                        [dict(entries[0], version='latest')], [dict(entries[0], classes=[])],
                        [dict(entries[0], classes=['ImageView', 'ImageView'])], [dict(entries[0], backend='arbitrary')],
                        [dict(entries[2], classes=['Internal'])], [dict(entries[2], toolkit=3)],
                        [entries[0], dict(entries[0], version='1.0')], [entries[0], entries[0]]):
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                validate_manifest(invalid)

    def test_gi_registers_exact_type_and_skips_other_toolkit(self):
        gi = Mock()
        widget_type = object()
        gobject = Mock()
        gobject.type_is_a.return_value = True
        gobject.type_test_flags.return_value = False
        gobject.TypeFlags.ABSTRACT = 1
        actual = SimpleNamespace(name='ImageKitView')
        module = SimpleNamespace(ImageView=SimpleNamespace(__gtype__=actual))
        registry = NativeRegistry(gi, gobject, SimpleNamespace(Widget=SimpleNamespace(__gtype__=widget_type)), 4)
        with patch('native_controls.importlib.import_module', return_value=module) as load:
            result = registry.register([manifest()[0], {'namespace': 'Gtk', 'version': '3.0', 'classes': ['Button'], 'toolkit': 3}])
        self.assertEqual(result, {'ImageKitView': (actual, 'ImageKitGtk.ImageView (gi)')})
        load.assert_called_once_with('gi.repository.ImageKitGtk')
        gi.require_version.assert_called_once_with('ImageKitGtk', '2.0')
        gobject.type_is_a.assert_called_once_with(actual, widget_type)
        actual.name = 'WrongWidget'
        with patch('native_controls.importlib.import_module', return_value=module), self.assertRaisesRegex(ValueError, 'Expected ImageKitView'):
            registry.register([manifest()[0]])

    def test_only_trusted_gtk4_layout_manager_types_are_accepted(self):
        gobject = Mock()
        widget_type, manager_type = object(), object()
        manager = SimpleNamespace(name='ExampleLayout')
        gobject.type_is_a.side_effect = lambda gtype, target: target is manager_type
        gobject.type_test_flags.return_value = False
        gobject.TypeFlags.ABSTRACT = 1
        gtk = SimpleNamespace(Widget=SimpleNamespace(__gtype__=widget_type), LayoutManager=SimpleNamespace(__gtype__=manager_type))
        registry = NativeRegistry(Mock(), gobject, gtk, 4)
        registered = {}
        registry.add(registered, manager, 'Example', 'Layout', 'gi')
        self.assertIn('ExampleLayout', registered)
        with self.assertRaises(ValueError):
            NativeRegistry(Mock(), gobject, gtk, 3).add({}, manager, 'Example', 'Layout', 'gi')
        with self.assertRaises(ValueError):
            registry.add({}, manager, 'Example', 'Layout', 'toolbar-abi')
        gobject.type_test_flags.return_value = True
        with self.assertRaises(ValueError):
            registry.add({}, manager, 'Example', 'Layout', 'gi')

    def test_toolbar_fixed_abi_registration(self):
        gobject = Mock()
        gobject.type_is_a.return_value = True
        gobject.type_test_flags.return_value = False
        gobject.type_from_name.side_effect = lambda name: SimpleNamespace(name=name)
        registry = NativeRegistry(Mock(), gobject, SimpleNamespace(Widget=SimpleNamespace(__gtype__=object())), 4)
        library = Mock()
        library.majoris_ui_toolbar_get_type.return_value = 1
        library.majoris_ui_toolbar_group_get_type.return_value = 2
        with patch('native_controls.ctypes.CDLL', return_value=library) as load:
            result = registry.register([manifest()[2]])
        load.assert_called_once_with('libmajoris-ui-gtk4.so.0')
        self.assertEqual(set(result), {'MajorisUiToolbar', 'MajorisUiToolbarGroup'})
        self.assertEqual(registry.libraries, [library])
        registry.gobject.type_test_flags.return_value = True
        with patch('native_controls.ctypes.CDLL', return_value=library), self.assertRaisesRegex(ValueError, 'not a concrete GTK widget'):
            registry.register([manifest()[2]])

    def test_color_chart_is_deterministic_and_opaque(self):
        chart = sample_pixels()
        self.assertEqual(len(chart), 160 * 96 * 4)
        self.assertEqual(chart, sample_pixels())
        self.assertEqual(chart[:4], bytes([99, 102, 241, 255]))
        self.assertTrue(all(alpha == 255 for alpha in chart[3::4]))
        self.assertGreater(len(set(zip(chart[::4], chart[1::4], chart[2::4]))), 4)

    def test_native_evidence_rejects_substitution_and_missing_properties(self):
        for profile in PROFILES:
            result = evidence(profile)
            self.assertEqual(control_checks(profile, result), [])
            result['widgets'][0]['nativeOrigin'] = ''
            result['widgets'][0]['nativeValues'] = {}
            result['nativeCatalog'][0]['properties'] = []
            result['warnings'] = ['Preview adapter: fake → GtkBox']
            errors = control_checks(profile, result)
            self.assertTrue(any('provenance' in error for error in errors))
            self.assertTrue(any('property metadata' in error for error in errors))
            self.assertTrue(any('substitution' in error for error in errors))

    def test_qualification_continues_after_missing_library_and_refuses_overwrite(self):
        with tempfile.TemporaryDirectory() as temp:
            output = pathlib.Path(temp) / 'report'
            with patch('qualify_controls.render_case', side_effect=RuntimeError('Missing native dependency')) as capture:
                self.assertEqual(run(output, ['image', 'media', 'toolbar']), 1)
            self.assertEqual(capture.call_count, 9)
            rows = json.loads((output / 'report.json').read_text())['cases']
            self.assertEqual(len(rows), 9)
            self.assertTrue(all(row['status'] == 'error' for row in rows))
            with self.assertRaises(FileExistsError):
                run(output, ['image'])

    def test_qualification_pass_requires_native_scale_and_metadata(self):
        # Minimal IHDR data suffices for this independent report gate test.
        import struct
        with tempfile.TemporaryDirectory() as temp:
            output = pathlib.Path(temp) / 'report'
            def capture(case, folder):
                self.assertTrue(case['requireNativeCatalog'])
                self.assertEqual(len(case['nativeControls']), 1)
                scale = case['scale']
                png = b'\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR' + struct.pack('>II', 640 * scale, 360 * scale)
                result = evidence('image')
                result.update(png=base64.b64encode(png).decode(), width=640, height=360,
                              quality={'scale': scale, 'textScale': 100, 'highContrast': False, 'pixelWidth': 640 * scale, 'pixelHeight': 360 * scale})
                return result
            with patch('qualify_controls.render_case', side_effect=capture):
                self.assertEqual(run(output, ['image']), 0)
            self.assertEqual(len(list(output.glob('*.png'))), 3)


if __name__ == '__main__':
    unittest.main()
