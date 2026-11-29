#!/usr/bin/env python3
"""Target-runtime native gallery smoke tests through the actual preview protocol."""
import base64
import json
from pathlib import Path
import subprocess
import unittest
from test_gtk3_gallery import fixture_xml

ROOT = Path(__file__).resolve().parents[1]
FIXTURES = json.loads((ROOT / 'samples/gallery/catalog.json').read_text())


class GalleryRendererTests(unittest.TestCase):
    def exercise(self, toolkit):
        worker = subprocess.Popen(['xvfb-run', '-a', '-s', '-screen 0 1920x1080x24 -nolisten tcp',
                                   'env', 'GDK_BACKEND=x11', '/usr/bin/python3', str(ROOT / 'renderers/private_session.py'),
                                   '/usr/bin/python3', str(ROOT / 'renderers/gtk_renderer.py'), '--gtk', str(toolkit)],
                                  stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
        try:
            def request(payload):
                worker.stdin.write(json.dumps(payload) + '\n')
                worker.stdin.flush()
                reply = json.loads(worker.stdout.readline())
                self.assertNotIn('error', reply)
                return reply['result']

            catalog = {entry['name'] for entry in request({'method': 'catalog', 'nativeControls': []})}
            kinds = ['GtkButton', 'GtkLabel', 'GtkTextView', 'GtkListBox', 'GtkSpinButton', 'GtkProgressBar', 'GtkMenuButton', 'GtkDialog', 'GtkPopover']
            kinds += ['GtkTreeView', 'GtkComboBoxText'] if toolkit == 3 else ['GtkDropDown', 'GtkListView', 'GtkGridView', 'GtkColumnView', 'AdwComboRow', 'AdwAlertDialog']
            for kind in kinds:
                with self.subTest(toolkit=toolkit, kind=kind):
                    self.assertIn(kind, catalog)
                    entry = next(f for f in FIXTURES if f['type'] == kind and f['toolkit'] == toolkit)
                    variant = 'suggested-action' if kind == 'GtkButton' else 'Default'
                    frame = request({'method': 'render', 'xml': fixture_xml(entry, variant).decode(), 'gallery': True,
                                     'galleryItems': ['日本語', 'Documents', 'تفاصيل'], 'galleryScene': entry['scene'],
                                     'galleryOpenMenu': True, 'state': 'disabled' if kind == 'GtkButton' else 'normal',
                                     'dark': True, 'rtl': True, 'width': 640, 'height': 480, 'nativeControls': []})
                    self.assertTrue(base64.b64decode(frame['png']).startswith(b'\x89PNG'))
                    self.assertEqual(frame['quality']['gtkVersion'], toolkit)
                    if kind == 'GtkButton':
                        sample = next(w for w in frame['widgets'] if w['type'] == kind)
                        self.assertIn('suggested-action', sample['classes'])
                        self.assertFalse(sample['accessibility']['enabled'])
                    if kind == 'GtkLabel':
                        sample = next(w for w in frame['widgets'] if w['type'] == kind)
                        self.assertEqual(sample['accessibility']['text'], 'Über & < sample')
            # An empty model is a valid localization/stress sample, not a request for defaults.
            entry = next(f for f in FIXTURES if f['type'] == 'GtkListBox' and f['toolkit'] == toolkit)
            frame = request({'method': 'render', 'xml': fixture_xml(entry).decode(), 'gallery': True,
                             'galleryItems': [], 'width': 320, 'height': 240, 'nativeControls': []})
            self.assertTrue(base64.b64decode(frame['png']).startswith(b'\x89PNG'))
        finally:
            worker.stdin.close()
            try:
                worker.wait(timeout=10)
            except subprocess.TimeoutExpired:
                worker.kill()
                worker.wait()
            worker.stdout.close()

    def test_gtk3(self):
        self.exercise(3)

    def test_gtk4(self):
        self.exercise(4)


if __name__ == '__main__':
    unittest.main()
