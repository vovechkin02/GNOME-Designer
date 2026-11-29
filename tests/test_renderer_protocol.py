#!/usr/bin/env python3
"""Verify renderer command routing and completion without importing GTK."""
import io
import json
import sys
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'renderers'))
from renderer_protocol import RendererProtocol
from widget_catalog import WidgetCatalog
from native_style_inspector import NativeStyleInspector


class ProtocolTests(unittest.TestCase):
    def setUp(self):
        self.renderer = Mock()
        self.renderer.capture.return_value = {'png': 'sample'}
        self.renderer.catalog.return_value = [{'name': 'GtkButton'}]
        self.renderer.icons.return_value = ['save-symbolic']
        self.renderer.inspect_css.return_value = {'computed': {}}
        self.renderer.window = None
        self.input = io.StringIO()
        self.output = io.StringIO()
        self.queue = []
        self.quit = Mock()
        self.protocol = RendererProtocol(self.renderer, lambda delay, callback: self.queue.append((delay, callback)),
                                         self.quit, self.input, self.output)

    def send(self, payload):
        self.input.seek(0)
        self.input.truncate()
        self.input.write(json.dumps(payload) + '\n')
        self.input.seek(0)
        return self.protocol.on_input(None, None)

    def responses(self):
        return [json.loads(line) for line in self.output.getvalue().splitlines()]

    def test_immediate_commands(self):
        for method in ('catalog', 'icons', 'capture', 'inspect-css'):
            self.assertTrue(self.send({'method': method}))
        self.assertEqual(self.responses(), [{'result': [{'name': 'GtkButton'}]}, {'result': ['save-symbolic']},
                                             {'result': {'png': 'sample'}}, {'result': {'computed': {}}}])
        self.renderer.catalog.assert_called_once_with({'method': 'catalog'})
        self.assertEqual(self.queue, [])

    def test_render_and_input_are_deferred(self):
        for method, delay in (('render', 180), ('input', 100)):
            payload = {'method': method, 'width': 100}
            self.send(payload)
            getattr(self.renderer, method).assert_called_once_with(payload)
            self.assertEqual(self.queue[0][0], delay)
            self.assertFalse(self.queue.pop()[1]())
        self.assertEqual(len(self.responses()), 2)

    def test_wayland_waits_for_fullscreen(self):
        self.protocol.wayland = True
        self.renderer.window = Mock()
        self.renderer.window.is_fullscreen.side_effect = [False, True]
        self.send({'method': 'render'})
        delay, callback = self.queue.pop()
        self.assertEqual(delay, 700)
        self.assertTrue(callback())
        self.assertEqual(self.responses(), [])
        self.assertFalse(callback())
        self.assertEqual(len(self.responses()), 1)

    def test_focus_measurement(self):
        with patch('renderer_protocol.measure_focus', return_value={'changed': 2}):
            self.send({'method': 'probe-focus', 'includeBefore': True})
            self.renderer.input.assert_called_once_with({'kind': 'focus-step', 'backwards': False})
            self.assertFalse(self.queue.pop()[1]())
        self.assertEqual(self.responses()[0]['result']['beforePng'], 'sample')
        self.assertEqual(self.responses()[0]['result']['measurement'], {'changed': 2})

    def test_errors_do_not_poison_subsequent_commands(self):
        self.send([])
        self.send({'method': 'bad'})
        self.send({'method': 'inspect-accessibility'})
        self.renderer.capture.side_effect = RuntimeError('capture error')
        self.send({'method': 'render'})
        self.assertFalse(self.queue.pop()[1]())
        self.renderer.capture.side_effect = None
        self.send({'method': 'capture'})
        self.assertTrue(all('error' in r for r in self.responses()[:4]))
        self.assertEqual(self.responses()[-1], {'result': {'png': 'sample'}})

    def test_close_reaps_pending_accessibility_helper(self):
        self.renderer.window = Mock()
        worker = Mock()
        worker.poll.return_value = None
        with patch('renderer_protocol.subprocess.Popen', return_value=worker):
            self.send({'method': 'inspect-accessibility'})
        spool = self.protocol.accessibility_jobs[worker]
        self.protocol.close()
        self.protocol.close()
        worker.kill.assert_called_once_with()
        worker.wait.assert_called_once_with(timeout=3)
        self.assertTrue(spool.closed)
        self.assertFalse(self.protocol.accessibility_jobs)
        self.assertFalse(self.queue.pop()[1]())
        self.assertEqual(self.responses(), [])

    def test_close_cancels_deferred_capture(self):
        self.send({'method': 'render'})
        self.protocol.close()
        self.assertFalse(self.queue.pop()[1]())
        self.renderer.capture.assert_not_called()
        self.assertEqual(self.responses(), [])

    def test_eof_quits(self):
        self.assertFalse(self.protocol.on_input(None, None))
        self.quit.assert_called_once_with()
        self.assertEqual(self.responses(), [])


class ServiceTests(unittest.TestCase):
    def test_catalog_registration_is_once_per_configuration(self):
        class Object:
            pass

        class Button(Object):
            __gtype__ = 'button'

        gobject = Mock(Object=Object)
        gtk = Mock(spec=[])
        gtk.Button = Button
        catalog = WidgetCatalog(None, gobject, gtk, 4, adw=Mock(spec=[]))
        catalog.native_registry = Mock()
        catalog.native_registry.register.return_value = {'Custom': ('custom', 'trusted')}
        catalog.configure_native_types([])
        catalog.configure_native_types([])
        catalog.native_registry.register.assert_called_once_with([])
        self.assertEqual(catalog.native_types, {'Custom': 'trusted'})
        self.assertEqual(catalog.gtype(Button), 'button')
        self.assertEqual(catalog.scalar(True), 'true')
        self.assertEqual(catalog.scalar(object()), '')
        with self.assertRaisesRegex(ValueError, 'restart'):
            catalog.configure_native_types([{}])

    def test_style_inspection_does_not_own_preview(self):
        gtk = Mock()
        gtk.StateFlags = type('Flags', (), {})
        widget = Mock()
        widget.get_css_name.return_value = 'button'
        widget.get_css_classes.return_value = ['primary']
        widget.get_state_flags.return_value = 0
        widget.get_name.return_value = 'save'
        widget.get_parent.return_value = None
        box = Mock(top=1, right=2, bottom=3, left=4)
        widget.get_style_context.return_value.get_padding.return_value = box
        inspector = NativeStyleInspector(gtk, 4)
        self.assertEqual(inspector.css_node(widget)['classes'], ['primary'])
        self.assertEqual(inspector.css_ancestry(widget)[0]['name'], 'button')
        self.assertEqual(inspector.computed_style(widget)['padding-left'], '4px')


if __name__ == '__main__':
    unittest.main()
