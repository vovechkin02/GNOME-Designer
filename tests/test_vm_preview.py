#!/usr/bin/env python3
"""Exercise guest transactions and VM transport without a hypervisor or root operations."""
import base64
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'renderers/vm-preview'))
import bridge
import guest

DOMAIN = '12345678-1234-1234-1234-123456789abc'


class ThemeTransactionTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.target = self.root / 'theme.css'
        self.target.write_bytes(b'.base { color: red; }')
        self.target.chmod(0o644)
        self.state = self.root / 'state'
        self.state.mkdir()
        self.transaction = guest.ThemeTransaction(self.target, self.state, 'append', [])

    def tearDown(self):
        self.temp.cleanup()

    def test_revisions_do_not_accumulate_and_restore_original(self):
        original = self.target.read_bytes()
        first = self.transaction.apply(b'.panel { color: blue; }', 900)
        self.assertEqual(first['original'], guest.digest(original))
        self.assertIn(b'blue', self.target.read_bytes())
        self.transaction.apply(b'.panel { color: green; }', 900)
        self.assertNotIn(b'blue', self.target.read_bytes())
        self.assertEqual(self.transaction.backup.read_bytes(), original)
        self.assertEqual(self.target.stat().st_mode & 0o777, 0o644)
        self.assertTrue(self.transaction.restore())
        self.assertEqual(self.target.read_bytes(), original)
        self.assertEqual(self.target.stat().st_mode & 0o777, 0o644)
        self.assertFalse(self.transaction.restore())

    def test_replace_and_conflict_detection(self):
        self.transaction.mode = 'replace'
        self.transaction.apply(b'.preview {}', 900)
        self.assertEqual(self.target.read_bytes(), b'.preview {}')
        self.target.write_bytes(b'outside edit')
        with self.assertRaisesRegex(RuntimeError, 'outside designer'):
            self.transaction.restore()
        with self.assertRaisesRegex(RuntimeError, 'outside designer'):
            self.transaction.apply(b'.new {}', 900)
        self.assertEqual(self.target.read_bytes(), b'outside edit')
        self.assertTrue(self.transaction.backup.exists())

    def test_invalid_payload_keeps_target_unchanged(self):
        original = self.target.read_bytes()
        for css in (b'', b'\x00', b'\xff', b'x' * (guest.LIMIT + 1)):
            with self.assertRaises(ValueError):
                self.transaction.apply(css, 900)
        self.assertEqual(self.target.read_bytes(), original)
        self.assertIsNone(self.transaction.info())

    def test_interrupted_replacement_is_recoverable(self):
        original = self.target.read_bytes()
        atomic = guest.atomic
        def fail_target(path, data, metadata=None):
            if path == self.target:
                raise OSError('interrupted replacement')
            atomic(path, data, metadata)
        with patch.object(guest, 'atomic', side_effect=fail_target):
            with self.assertRaises(OSError):
                self.transaction.apply(b'.new {}', 900)
        self.assertTrue(self.transaction.restore())
        self.assertEqual(self.target.read_bytes(), original)

    def test_expiry_and_identity_guard(self):
        config = {'domainUuid': DOMAIN, 'mode': 'append'}
        with patch.object(guest, 'configuration', return_value=(config, self.target, [])), patch.object(guest, 'STATE', self.state), patch.object(guest.os, 'geteuid', return_value=0):
            if os.getuid() != 0:
                self.skipTest('Private state owner check requires root for this fixture')
            self.state.chmod(0o700)
            original = self.target.read_bytes()
            self.transaction.apply(b'.preview {}', -1)
            with self.assertRaisesRegex(ValueError, 'UUID'):
                guest.dispatch({'operation': 'restore', 'domainUuid': 'wrong'})
            self.assertTrue(guest.dispatch({'operation': 'expire'})['restored'])
            self.assertEqual(self.target.read_bytes(), original)

    def test_backup_corruption_refuses_restore(self):
        self.transaction.apply(b'.preview {}', 900)
        self.transaction.backup.write_bytes(b'corrupt')
        with self.assertRaisesRegex(RuntimeError, 'checksum'):
            self.transaction.restore()
        self.assertEqual(self.target.read_bytes().splitlines()[-1], b'.preview {}')

    @unittest.skipUnless(shutil.which('gresource') and shutil.which('glib-compile-resources'), 'GLib resource tools unavailable')
    def test_real_resource_round_trip(self):
        (self.root / 'a.css').write_bytes(b'.original {}')
        (self.root / 'b.svg').write_bytes(b'<svg/>')
        manifest = self.root / 'resource.xml'
        manifest.write_text('<gresources><gresource prefix="/org/test"><file compressed="true">a.css</file><file>b.svg</file></gresource></gresources>')
        bundle = self.root / 'source.gresource'
        subprocess.run(['glib-compile-resources', '--sourcedir', str(self.root), '--target', str(bundle), str(manifest)], check=True)
        result = guest.build_theme(bundle.read_bytes(), b'.preview {}', 'replace', ['/org/test/a.css'])
        bundle.write_bytes(result)
        self.assertEqual(guest.run('gresource', 'extract', str(bundle), '/org/test/a.css'), b'.preview {}')
        self.assertEqual(guest.run('gresource', 'extract', str(bundle), '/org/test/b.svg'), b'<svg/>')


class BridgeTests(unittest.TestCase):
    def test_rejects_wrong_uri_uuid_and_operation(self):
        for uri, domain in [('file:///tmp/test', DOMAIN), ('qemu:///system', '--all'), ('qemu:///system\n', DOMAIN)]:
            with self.assertRaises(ValueError):
                bridge.LibvirtBridge(uri, domain)
        client = bridge.LibvirtBridge('qemu:///system', DOMAIN)
        with self.assertRaises(ValueError):
            client.execute('arbitrary-command')

    def test_guest_status_is_bound_to_domain(self):
        client = bridge.LibvirtBridge('qemu:///system', DOMAIN)
        data = {'domainUuid': DOMAIN}
        with patch.object(client, 'virsh', side_effect=[json.dumps({'return': {'pid': 23}}).encode(), json.dumps({'return': {'exited': True, 'exitcode': 0, 'out-data': base64.b64encode(json.dumps({'result': data}).encode()).decode()}}).encode()]) as mock:
            self.assertEqual(client.guest('status'), data)
            call = mock.call_args_list[0].args
            self.assertEqual(call[:2], ('qemu-agent-command', DOMAIN))
            request = json.loads(call[2])
            self.assertEqual(request['arguments']['path'], bridge.GUEST)
            self.assertEqual(json.loads(base64.b64decode(request['arguments']['input-data'])), {'operation': 'status', 'domainUuid': DOMAIN})

    def test_large_css_is_chunked_and_validated_first(self):
        client = bridge.LibvirtBridge('qemu:///system', DOMAIN)
        css = b'x' * 100000
        writes = []
        commands = []
        def agent(command, arguments):
            commands.append(command)
            if command == 'guest-exec':
                return {'pid': 23}
            if command == 'guest-exec-status':
                return {'exited': True, 'exitcode': 0, 'out-data': base64.b64encode(json.dumps({'result': {'domainUuid': DOMAIN}}).encode()).decode()}
            if command == 'guest-file-open':
                self.assertTrue(arguments['path'].startswith('/var/lib/gnome-designer-vm/upload-'))
                return 42
            if command == 'guest-file-write':
                payload = base64.b64decode(arguments['buf-b64'])
                writes.append(payload)
                return {'count': len(payload)}
            return {}
        with patch.object(client, 'agent', side_effect=agent):
            client.guest('apply', base64.b64encode(css).decode())
        self.assertEqual(commands[:2], ['guest-exec', 'guest-exec-status'])
        self.assertEqual(b''.join(writes), css)
        self.assertLessEqual(max(map(len, writes)), 32768)
        self.assertIn('guest-file-close', commands)

    def test_short_write_closes_handle_without_apply(self):
        client = bridge.LibvirtBridge('qemu:///system', DOMAIN)
        with patch.object(client, 'agent', side_effect=[{'pid': 1}, {'exited': True, 'exitcode': 0, 'out-data': base64.b64encode(json.dumps({'result': {'domainUuid': DOMAIN}}).encode()).decode()}, 42, {'count': 0}, {}]) as mock:
            with self.assertRaisesRegex(IOError, 'Incomplete'):
                client.guest('apply', base64.b64encode(b'css').decode())
            self.assertEqual(mock.call_args.args[0], 'guest-file-close')

    @unittest.skipUnless(shutil.which('convert'), 'ImageMagick unavailable')
    def test_capture_uses_selected_domain_and_native_image_conversion(self):
        client = bridge.LibvirtBridge('qemu:///system', DOMAIN)
        def screenshot(*args):
            self.assertEqual(args[:2], ('screenshot', DOMAIN))
            Path(args[2]).write_bytes(b'P6\n1 1\n255\n\xff\x00\x00')
        with patch.object(client, 'virsh', side_effect=screenshot):
            result = client.capture()
        self.assertEqual(result['domainUuid'], DOMAIN)
        self.assertTrue(base64.b64decode(result['png']).startswith(b'\x89PNG\r\n\x1a\n'))


if __name__ == '__main__':
    unittest.main(verbosity=2)
