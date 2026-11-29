#!/usr/bin/env python3
"""Independent tests for the Shell stylesheet staging and supervisor protocol."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import MagicMock, patch

SPEC = importlib.util.spec_from_file_location('shell_session', Path(__file__).resolve().parents[1] / 'renderers/shell-preview/session.py')
SESSION = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(SESSION)


class ShellSessionTests(unittest.TestCase):
    def test_relative_references(self):
        source = Path('/tmp/majoris theme/gnome-shell.css')
        result = SESSION.relocate_css('''@import "sub/base.css"; .panel { background-image: url('images/test icon.svg'); image: url(../icons/a.svg#item); }''', source)
        self.assertIn('url("file:///tmp/majoris%20theme/sub/base.css")', result)
        self.assertIn('url("file:///tmp/majoris%20theme/images/test%20icon.svg")', result)
        self.assertIn('url("file:///tmp/icons/a.svg#item")', result)

    def test_preserves_nonrelative_and_literals(self):
        text = '''/* url(test.svg) */ .panel { image: url(resource:///x); image: url("/tmp/x"); image: url("file:///tmp/x"); image: url(#paint); content: "url(stay.svg)"; }'''
        self.assertEqual(SESSION.relocate_css(text, Path('/tmp/theme.css')), text)

    def test_atomic_json_replacement(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'frame.json'
            SESSION.atomic_json(path, {'revision': 1})
            SESSION.atomic_json(path, {'revision': 2, 'text': 'é'})
            self.assertEqual(SESSION.read_json(path), {'revision': 2, 'text': 'é'})
            self.assertEqual(list(Path(directory).iterdir()), [path])

    def test_trusted_extension_is_copied_not_installed_in_source(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / 'extension'
            target = root / 'private'
            source.mkdir()
            target.mkdir()
            SESSION.atomic_json(source / 'metadata.json', {'uuid': 'sample@majoris.local', 'shell-version': ['48']})
            (source / 'extension.js').write_text('// trusted fixture')
            with patch.object(SESSION.subprocess, 'check_output', return_value=str(source)):
                enabled = SESSION.install_extensions(['C:/fixture'], target)
                self.assertEqual(enabled, ['preview@gnome-designer.local', 'sample@majoris.local'])
                self.assertEqual((target / 'sample@majoris.local/extension.js').read_text(), '// trusted fixture')
                with self.assertRaises(ValueError):
                    SESSION.install_extensions(['C:/fixture', 'C:/fixture'], root / 'duplicate')
            self.assertEqual((source / 'extension.js').read_text(), '// trusted fixture')

    def test_extension_rejects_wrong_version_and_symlinks(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / 'extension'
            source.mkdir()
            (source / 'extension.js').write_text('// fixture')
            SESSION.atomic_json(source / 'metadata.json', {'uuid': 'sample@majoris.local', 'shell-version': ['49']})
            with patch.object(SESSION.subprocess, 'check_output', return_value=str(source)):
                with self.assertRaisesRegex(ValueError, '48 compatibility'):
                    SESSION.install_extensions(['C:/fixture'], root / 'private')
                SESSION.atomic_json(source / 'metadata.json', {'uuid': 'sample@majoris.local', 'shell-version': ['48']})
                (source / 'link').symlink_to(source / 'extension.js')
                with self.assertRaisesRegex(ValueError, 'symlink'):
                    SESSION.install_extensions(['C:/fixture'], root / 'private')

    def test_transport_cleanup_only_marked_session(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            unmarked = root / 'unmarked'
            unmarked.mkdir()
            (unmarked / 'frame.json').write_text('preserve')
            SESSION.cleanup_transport(unmarked)
            self.assertTrue((unmarked / 'frame.json').exists())
            marked = root / ('gnome-designer-shell-' + 'a' * 32)
            marked.mkdir()
            (marked / 'owner').write_text(marked.name)
            (marked / 'frame.json').write_text('temporary')
            (marked / 'style.json').write_text('temporary')
            SESSION.cleanup_transport(marked)
            self.assertFalse(marked.exists())

    def test_desktop_layout_cleanup_is_scoped(self):
        with tempfile.TemporaryDirectory() as directory:
            marked = Path(directory) / ('gnome-designer-shell-' + 'b' * 32)
            marked.mkdir()
            (marked / 'owner').write_text(marked.name)
            (marked / 'desktop-layout-request-demo@majoris.local.json').touch()
            (marked / 'desktop-layout-status-demo@majoris.local.json').touch()
            (marked / 'desktop-layout-unrelated.json').write_text('keep')
            SESSION.cleanup_transport(marked)
            self.assertEqual([file.name for file in marked.iterdir()], ['desktop-layout-unrelated.json'])

    def test_supervisor_stages_unsaved_css_and_terminates(self):
        self.check_staging('overlay')

    def test_supervisor_stages_base_css(self):
        self.check_staging('base')

    def check_staging(self, mode):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / 'theme.css'
            source.write_text('/* original */', encoding='utf-8')
            session = root / 'transport'
            session.mkdir()
            profile = root / 'profile'
            profile.mkdir()
            (session / 'heartbeat').touch()
            SESSION.atomic_json(session / 'style.json', {'revision': 1, 'text': '.panel { color: red; }', 'mode': mode})
            shell = MagicMock()
            shell.poll.return_value = None
            shell.pid = 4321
            def next_iteration(_delay):
                (session / 'stop').touch()
            with patch.dict(SESSION.os.environ, {'WAYLAND_DISPLAY': 'parent', 'GNOME_DESIGNER_BASE': str(profile)}), \
                 patch.object(SESSION.os, 'geteuid', return_value=1000), \
                 patch.object(SESSION.shutil, 'which', return_value='/usr/bin/gnome-shell'), \
                 patch.object(SESSION.subprocess, 'check_output', return_value='GNOME Shell 48.4'), \
                 patch.object(SESSION.subprocess, 'run') as settings, \
                 patch.object(SESSION.subprocess, 'Popen', return_value=shell) as launch, \
                 patch.object(SESSION.signal, 'signal'), \
                 patch.object(SESSION.os, 'killpg') as kill, \
                 patch.object(SESSION.time, 'sleep', side_effect=next_iteration):
                self.assertEqual(SESSION.run(source, session), 0)
                self.assertEqual(settings.call_count, 2)
                self.assertIn('--nested', launch.call_args.args[0])
                self.assertEqual(launch.call_args.kwargs['env']['GNOME_DESIGNER_SESSION'], str(session))
                kill.assert_called_once_with(4321, SESSION.signal.SIGTERM)
            extension = profile / 'data/gnome-shell/extensions/preview@gnome-designer.local'
            self.assertEqual(SESSION.read_json(extension / 'style-ready.json'), {'revision': 1, 'filename': 'style-1.css', 'mode': mode})
            self.assertEqual((extension / 'style-1.css').read_text(), '.panel { color: red; }')
            self.assertEqual(source.read_text(), '/* original */')


if __name__ == '__main__':
    unittest.main()
