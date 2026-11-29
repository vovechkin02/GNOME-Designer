#!/usr/bin/env python3
"""Native renderer smoke tests; run on Debian with tools/install-renderers.sh installed."""
import base64
import json
import pathlib
import subprocess
import tempfile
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

            catalog = request({'method': 'catalog', 'nativeControls': [{'namespace': 'Gtk', 'version': f'{toolkit}.0', 'classes': ['Button'], 'toolkit': toolkit}]})
            button = next(item for item in catalog if item['name'] == 'GtkButton')
            self.assertTrue(any(p['name'] == 'label' for p in button['properties']))
            xml = '<interface><object class="GtkWindow" id="window"><child><object class="GtkButton" id="button"><property name="label">Preview</property><signal name="clicked" handler="not_a_real_handler"/></object></child></object></interface>'
            result = request({'method': 'render', 'xml': xml, 'width': 320, 'height': 240,
                              'styles': [{'path': '', 'text': '@define-color designer_accent #6366f1; button {color: @designer_accent;}'}]})
            self.assertTrue(base64.b64decode(result['png']).startswith(b'\x89PNG'))
            self.assertTrue(any(widget['key'] == 'n1' for widget in result['widgets']))
            button_bounds = next(w for w in result['widgets'] if w['key'] == 'n1')
            self.assertEqual(button_bounds['parentKey'], 'n0')
            self.assertEqual(button_bounds['ancestry'][0]['name'], 'button')
            self.assertIn('padding-top', button_bounds['computedStyle'])
            dump = request({'method': 'inspect-css', 'key': 'n1', 'recursive': True, 'colorNames': ['designer_accent']})
            self.assertIn('button', dump['text'])
            self.assertEqual(dump['gtkVersion'], toolkit)
            self.assertEqual(dump['ancestry'][0]['name'], 'button')
            self.assertIn('color', dump['computed'])
            self.assertIn('provenance', dump)
            self.assertIn('gtkMinor', dump)
            self.assertTrue(any(node['node']['name'] == 'button' for node in dump['nodes']), dump.get('nodeWarning'))
            self.assertIn('designer_accent', dump['namedColors'])
            if toolkit == 3:
                self.assertTrue(any(item['property'] == 'color' and item['staged'] for item in dump['provenance']))
            result = request({'method': 'render', 'xml': xml, 'width': 320, 'height': 240,
                              'styles': [{'path': '', 'sourcePath': 'first.css', 'priority': 950, 'text': 'button {color: #ff0000;}'},
                                         {'path': '', 'sourcePath': 'second.css', 'priority': 900, 'text': 'button {color: #0000ff;}'}]})
            button_bounds = next(w for w in result['widgets'] if w['key'] == 'n1')
            self.assertIn(button_bounds['foreground'].replace(' ', ''), ('rgb(255,0,0)', 'rgba(255,0,0,1)'))
            self.assertIn('Adwaita', request({'method': 'themes'}))
            with tempfile.TemporaryDirectory() as folder:
                source = pathlib.Path(folder) / 'gtk.css'
                child = pathlib.Path(folder) / 'tokens.css'
                child.write_text('button {color: #ff0000;}')
                entry = {'path': str(source), 'text': '@import "tokens.css";', 'priority': 900,
                         'drafts': {str(child): 'button {color: #00ff00;}'}}
                result = request({'method': 'render', 'xml': xml, 'width': 320, 'height': 240, 'styles': [entry]})
                self.assertIn(next(w for w in result['widgets'] if w['key'] == 'n1')['foreground'].replace(' ', ''), ('rgb(0,255,0)', 'rgba(0,255,0,1)'))
                if toolkit == 3:
                    entry.update(nativeBase=True, priority=200)
                    result = request({'method': 'render', 'xml': xml, 'width': 320, 'height': 240, 'styles': [entry]})
                    self.assertIn(next(w for w in result['widgets'] if w['key'] == 'n1')['foreground'].replace(' ', ''), ('rgb(0,255,0)', 'rgba(0,255,0,1)'))
                self.assertIn('#ff0000', child.read_text())
            request({'method': 'input', 'kind': 'click', 'x': 100, 'y': 100})
            layout = (ROOT / 'samples' / f'layout-gtk{toolkit}.ui').read_text()
            result = request({'method': 'render', 'xml': layout, 'width': 640, 'height': 480})
            import xml.etree.ElementTree as ET
            keys = {element.get('id'): f'n{index}' for index, element in enumerate(ET.fromstring(layout).iter('object'))}
            geometry = {widget['key']: widget for widget in result['widgets']}
            fixed = geometry[keys['fixed']]
            child = geometry[keys['fixed_button']]
            self.assertAlmostEqual(child['x'] - fixed['x'], 32, delta=3)
            self.assertAlmostEqual(child['y'] - fixed['y'], 24, delta=3)
            self.assertIn(keys['grid_button'], geometry)
            self.assertIn(keys['notebook_page'], geometry)
            specialized = (ROOT / 'samples' / f'special-layout-gtk{toolkit}.ui').read_text()
            result = request({'method': 'render', 'xml': specialized, 'width': 640, 'height': 480})
            keys = {element.get('id'): f'n{index}' for index, element in enumerate(ET.fromstring(specialized).iter('object'))}
            geometry = {widget['key']: widget for widget in result['widgets']}
            wide = geometry[keys['wide']]
            narrow = geometry[keys['narrow']]
            self.assertEqual(wide['gridEvidence']['cell']['column'], 0)
            self.assertEqual(narrow['gridEvidence']['cell']['column'], 1)
            self.assertEqual(narrow['gridEvidence']['columnSpacing'], 6)
            self.assertGreater(wide['width'], narrow['width'])
            result = request({'method': 'render', 'xml': specialized, 'width': 640, 'height': 480, 'rtl': True})
            geometry = {widget['key']: widget for widget in result['widgets']}
            self.assertTrue(geometry[keys['wide']]['gridEvidence']['rtl'])
            self.assertGreater(geometry[keys['wide']]['x'], geometry[keys['narrow']]['x'])

            # Expanded source instance keys remain aligned with the source document.
            templates = [{'xml': '<interface><template class="ExampleCard" parent="GtkBox"><child><object class="GtkLabel" id="caption"><property name="label">Sample</property></object></child></template></interface>', 'path': 'card.ui'}]
            composed = '<interface><object class="GtkWindow" id="window"><child><object class="GtkBox" id="host"><child><object class="ExampleCard" id="first"/></child><child><object class="ExampleCard" id="second"/></child></object></child></object></interface>'
            result = request({'method': 'render', 'xml': composed, 'templates': templates, 'width': 320, 'height': 240})
            geometry = {widget['key']: widget for widget in result['widgets']}
            self.assertEqual(geometry['n2']['type'], 'GtkBox')
            self.assertEqual(geometry['n3']['type'], 'GtkBox')
            self.assertEqual(len(geometry), 4)
            self.assertTrue(any('expanded card.ui' in warning for warning in result['warnings']))
            binding = '<interface><object class="GtkBox" id="host"><child><object class="GtkEntry" id="entry"/></child><child><object class="GtkLabel" id="label"><property name="label" bind-source="entry" bind-property="text"/></object></child></object></interface>'
            result = request({'method': 'render', 'xml': binding, 'designValues': {'entry': {'text': 'Preview data'}}, 'simulateBindings': True, 'width': 320, 'height': 240})
            geometry = {widget['key']: widget for widget in result['widgets']}
            self.assertEqual(geometry['n2']['accessibility']['text'], 'Preview data')
            popup = '<interface><object class="GtkPopover" id="popup"><child><object class="GtkLabel" id="label"><property name="label">Popup preview</property></object></child></object></interface>'
            result = request({'method': 'render', 'xml': popup, 'width': 320, 'height': 240})
            self.assertTrue(any('disposable preview host' in warning for warning in result['warnings']))
            self.assertTrue(base64.b64decode(result['png']).startswith(b'\x89PNG'))
            if toolkit == 4:
                adaptive = (ROOT / 'samples/template-project/responsive.ui').read_text()
                for width, expected in [(800, 'Wide layout'), (400, 'Narrow layout')]:
                    result = request({'method': 'render', 'xml': adaptive, 'width': width, 'height': 360})
                    label = next(w for w in result['widgets'] if w['key'] == 'n3')
                    self.assertEqual(label['accessibility']['text'], expected)

            adapted = '<interface><object class="ExampleCustomButton" id="sample"><property name="label">Adapter</property><property name="custom-value">42</property></object></interface>'
            result = request({'method': 'render', 'xml': adapted, 'gallery': True, 'state': 'disabled', 'rtl': True,
                              'adapters': {'ExampleCustomButton': 'GtkButton'}, 'width': 320, 'height': 240})
            self.assertTrue(any('Preview adapter:' in warning for warning in result['warnings']))
            self.assertTrue(any(w['type'] == 'GtkButton' for w in result['widgets']))
            self.assertTrue(any('INSENSITIVE' in w['state'].upper() for w in result['widgets']))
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
