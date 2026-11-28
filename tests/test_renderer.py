#!/usr/bin/env python3
"""Native renderer smoke tests; run on Debian with tools/install-renderers.sh installed."""
import base64
import json
import pathlib
import subprocess
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]


class RendererTest(unittest.TestCase):
    def exercise(self, toolkit):
        command = ['xvfb-run', '-a', '-s', '-screen 0 1920x1080x24 -nolisten tcp',
                   'env', 'GDK_BACKEND=x11', '/usr/bin/python3', str(ROOT / 'renderers/gtk_renderer.py'), '--gtk', str(toolkit)]
        worker = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
        try:
            def request(payload):
                worker.stdin.write(json.dumps(payload) + '\n')
                worker.stdin.flush()
                result = json.loads(worker.stdout.readline())
                self.assertNotIn('error', result)
                return result['result']

            catalog = request({'method': 'catalog'})
            button = next(item for item in catalog if item['name'] == 'GtkButton')
            self.assertTrue(any(p['name'] == 'label' for p in button['properties']))
            xml = '<interface><object class="GtkWindow" id="window"><child><object class="GtkButton" id="button"><property name="label">Preview</property><signal name="clicked" handler="not_a_real_handler"/></object></child></object></interface>'
            result = request({'method': 'render', 'xml': xml, 'width': 320, 'height': 240,
                              'styles': [{'path': '', 'text': 'button {color: #6366f1;}'}]})
            self.assertTrue(base64.b64decode(result['png']).startswith(b'\x89PNG'))
            self.assertTrue(any(widget['key'] == 'n1' for widget in result['widgets']))
            request({'method': 'input', 'kind': 'click', 'x': 100, 'y': 100})
        finally:
            worker.stdin.close()
            try:
                worker.wait(timeout=10)
            except subprocess.TimeoutExpired:
                worker.kill()
                worker.wait()
            worker.stdout.close()

    def test_gtk4(self):
        self.exercise(4)

    def test_gtk3(self):
        self.exercise(3)


if __name__ == '__main__':
    unittest.main()
