#!/usr/bin/env python3
"""Exercise bounded guest inspection, transactional assets and fixed console/checkpoint commands."""
import base64
import json
import os
from pathlib import Path
import shutil
import struct
import sys
import tempfile
import time
import unittest
from unittest.mock import Mock, patch
import xml.etree.ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'renderers/vm-preview'))
import bridge
import console_actions as actions
import guest
import gnome_designer_vm_scene as scene

DOMAIN = '12345678-1234-1234-1234-123456789abc'
NAME = 'gnome-designer-' + 'a' * 32
ASSET = '/org/test/icon.svg'
NEW_ASSET = '/org/test/new.svg'
CSS = '/org/test/theme.css'
SVG = b'<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><rect width="16" height="16"/></svg>'
XML = '<domain><uuid>'+DOMAIN+'</uuid><devices><input type="tablet"/><video><model heads="1"/></video><disk device="disk" type="file"><driver type="qcow2"/><target dev="vda"/></disk></devices></domain>'
SNAPSHOT = f'<domainsnapshot><name>{NAME}</name><description>{actions.MARKER}{DOMAIN}</description><state>running</state><memory snapshot="internal"/><disks><disk name="vda" snapshot="internal"/></disks>{XML}</domainsnapshot>'


def packet():
    return {'protocol': 1, 'mode': 'gdm', 'timestamp': 100, 'width': 800, 'height': 600, 'monitors': 1,
            'root': {'type': 'Stage', 'name': 'stage', 'classes': '', 'pseudo': '', 'x': 0, 'y': 0, 'width': 800, 'height': 600,
                     'visible': True, 'mapped': True, 'children': [], 'text': 'never export this'}}


def package(css=b'.sample {}', assets=None):
    return json.dumps({'css': base64.b64encode(css).decode(), 'assets': {key: base64.b64encode(value).decode() for key, value in (assets or {ASSET: SVG}).items()}}).encode()


class SceneTests(unittest.TestCase):
    def test_filters_actor_data_and_invalid_geometry(self):
        value = packet()
        value['root']['name'] = 'not a selector'
        value['root']['foreground'] = '#123456ff'
        result = scene.validate_scene(value, 100)
        self.assertNotIn('text', result['root'])
        self.assertEqual(result['root']['name'], '')
        self.assertEqual(result['root']['foreground'], '#123456ff')
        value['root']['x'] = float('nan')
        with self.assertRaises(ValueError): scene.validate_scene(value, 100)

    def test_stale_and_multi_monitor_rejected(self):
        with self.assertRaisesRegex(ValueError, 'stale'): scene.validate_scene(packet(), 106)
        value = packet(); value['monitors'] = 2
        with self.assertRaisesRegex(ValueError, 'one monitor'): scene.validate_scene(value, 100)

    def test_runtime_symlinks_and_fifo_are_rejected(self):
        # Use an actual non-root runtime owner if this fixture executes as root.
        uid = os.getuid() or 65534
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / str(uid); path.mkdir(mode=0o700)
            if os.getuid() == 0: os.chown(path, uid, uid)
            file = path / 'gnome-designer-system-actors.json'
            file.write_text(json.dumps(packet())); file.chmod(0o600)
            if os.getuid() == 0: os.chown(file, uid, uid)
            self.assertEqual(scene.read_scene(uid, 100, Path(folder))['mode'], 'gdm')
            file.chmod(0o644)
            with self.assertRaises(ValueError): scene.read_scene(uid, 100, Path(folder))
            file.unlink(); file.symlink_to('/etc/passwd')
            with self.assertRaises(OSError): scene.read_scene(uid, 100, Path(folder))
            file.unlink(); os.mkfifo(file)
            with self.assertRaises(ValueError): scene.read_scene(uid, 100, Path(folder))

    def test_bridge_checks_stage_matches_native_console(self):
        client = bridge.LibvirtBridge('qemu:///system', DOMAIN)
        png_header = b'\x89PNG\r\n\x1a\n' + b'\x00\x00\x00\rIHDR' + struct.pack('>II', 800, 600)
        status = {'domainUuid': DOMAIN, 'capabilities': {'allowActorInspection': True}}
        with patch.object(client, 'guest', side_effect=[status, {'scene': packet()}]), patch.object(client, 'capture', return_value={'png': base64.b64encode(png_header).decode(), 'domainUuid': DOMAIN}):
            self.assertEqual(client.execute('inspect')['scene']['mode'], 'gdm')
        invalid = packet(); invalid['width'] = 801
        with patch.object(client, 'guest', side_effect=[status, {'scene': invalid}]), patch.object(client, 'capture', return_value={'png': base64.b64encode(png_header).decode(), 'domainUuid': DOMAIN}):
            with self.assertRaisesRegex(ValueError, 'dimensions differ'): client.execute('inspect')

    @unittest.skipUnless(os.getuid() == 0, 'Root fixture for guest state owner validation')
    def test_dispatch_requires_matching_session_and_opt_in(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); target = root / 'theme.css'; target.write_text('.base {}'); state = root / 'state'
            config = {'domainUuid': DOMAIN, 'mode': 'append', 'allowActorInspection': True}
            session = {'Active': 'yes', 'Class': 'greeter', 'User': '120', 'LockedHint': 'no'}
            with patch.object(guest, 'configuration', return_value=(config, target, [])), patch.object(guest, 'STATE', state), patch.object(guest, 'sessions', return_value=[session]), patch.object(guest, 'read_scene', return_value=packet()) as reader:
                self.assertEqual(guest.dispatch({'operation': 'inspect', 'domainUuid': DOMAIN})['scene']['mode'], 'gdm')
                reader.assert_called_once_with(120)
                session['Class'] = 'user'
                with self.assertRaisesRegex(ValueError, 'session mode'): guest.dispatch({'operation': 'inspect', 'domainUuid': DOMAIN})
                config['allowActorInspection'] = False
                with self.assertRaisesRegex(ValueError, 'explicitly'): guest.dispatch({'operation': 'inspect', 'domainUuid': DOMAIN})


class AssetTests(unittest.TestCase):
    def test_asset_allowlist_and_validation(self):
        css, assets = scene.decode_package(package(), [ASSET])
        self.assertEqual(css, b'.sample {}'); self.assertEqual(assets, {ASSET: SVG})
        for member in ('/org/../test/icon.svg', '/org/test//icon.svg', '/org/test/icon.css', '/org/test/new.svg'):
            with self.assertRaises(ValueError): scene.decode_package(package(assets={member: SVG}), [ASSET])
        for svg in (b'<svg/>', b'<!DOCTYPE svg><svg xmlns="http://www.w3.org/2000/svg"/>', b'<svg xmlns="http://www.w3.org/2000/svg"><image href="file:///etc/passwd"/></svg>', b'<svg xmlns="http://www.w3.org/2000/svg"><script/></svg>'):
            with self.assertRaises(ValueError): scene.decode_package(package(assets={ASSET: svg}), [ASSET])

    def test_css_preflight_is_read_only(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder); target = path / 'theme.css'; target.write_bytes(b'.base {}'); state = path / 'state'; state.mkdir()
            txn = guest.ThemeTransaction(target, state, 'replace', [])
            _, _, _, data = txn.prepare(b'.rule { content: "}"; /* ] */ color: red; }')
            self.assertIn(b'color: red', data); self.assertEqual(target.read_bytes(), b'.base {}'); self.assertFalse(txn.journal.exists())
            for bad in (b'.rule {', b'.rule { color: rgb(1, 2, 3]; }', b'/*', b'"'):
                with self.assertRaises(ValueError): txn.apply(bad, 900)
                self.assertFalse(txn.journal.exists())
            with self.assertRaises(ValueError): txn.apply(b'.sample {}', 900, {ASSET: SVG})

    @unittest.skipUnless(os.getuid() == 0, 'Root fixture for guest state owner validation')
    def test_dispatch_rejects_unapproved_package_and_cleans_upload(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); target = root / 'theme.gresource'; target.write_bytes(b'original'); state = root / 'state'; state.mkdir(mode=0o700)
            upload_id = '1' * 32; upload = state / ('upload-' + upload_id); upload.write_bytes(package())
            config = {'domainUuid': DOMAIN, 'mode': 'replace', 'assetMembers': []}
            with patch.object(guest, 'configuration', return_value=(config, target, [CSS])), patch.object(guest, 'STATE', state), patch.object(guest, 'run'):
                with self.assertRaisesRegex(ValueError, 'explicitly allowed'): guest.dispatch({'operation': 'apply-assets', 'domainUuid': DOMAIN, 'uploadId': upload_id})
            self.assertFalse(upload.exists()); self.assertEqual(target.read_bytes(), b'original'); self.assertFalse((state / 'transaction.json').exists())

    @unittest.skipUnless(os.getuid() == 0, 'Root fixture for guest state owner validation')
    def test_dispatch_preflight_reports_no_native_parser(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); target = root / 'theme.css'; target.write_bytes(b'.base {}'); state = root / 'state'; state.mkdir(mode=0o700)
            upload_id = '2' * 32; upload = state / ('upload-' + upload_id); upload.write_bytes(b'.test {}')
            config = {'domainUuid': DOMAIN, 'mode': 'replace'}
            with patch.object(guest, 'configuration', return_value=(config, target, [])), patch.object(guest, 'STATE', state), patch.object(guest, 'sessions', return_value=[]):
                result = guest.dispatch({'operation': 'validate', 'domainUuid': DOMAIN, 'uploadId': upload_id})
            self.assertFalse(result['validation']['nativeStParsing']); self.assertIsNone(result['transaction']); self.assertFalse(upload.exists()); self.assertEqual(target.read_bytes(), b'.base {}')

    def _roundtrip(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); target = root / 'theme.gresource'; state = root / 'state'; state.mkdir()
            (root / 'theme.css').write_bytes(b'.base {}'); (root / 'icon.svg').write_bytes(b'old'); (root / 'unrelated.txt').write_bytes(b'keep')
            manifest = root / 'manifest.xml'; manifest.write_text('<gresources><gresource prefix="/org/test"><file>theme.css</file><file>icon.svg</file><file>unrelated.txt</file></gresource></gresources>')
            guest.run('glib-compile-resources', '--sourcedir', str(root), '--target', str(target), str(manifest))
            original = target.read_bytes(); txn = guest.ThemeTransaction(target, state, 'replace', [CSS]); txn.apply(b'.sample {}', 900, {ASSET: SVG, NEW_ASSET: SVG})
            self.assertEqual(guest.run('gresource', 'extract', str(target), ASSET), SVG)
            self.assertEqual(guest.run('gresource', 'extract', str(target), NEW_ASSET), SVG)
            self.assertEqual(guest.run('gresource', 'extract', str(target), '/org/test/unrelated.txt'), b'keep')
            self.assertEqual(guest.run('gresource', 'extract', str(target), CSS), b'.sample {}')
            txn.apply(b'.next {}', 900, {ASSET: SVG}); self.assertNotIn(NEW_ASSET.encode(), guest.run('gresource', 'list', str(target)))
            txn.restore(); self.assertEqual(target.read_bytes(), original)

    def test_asset_bundle_transaction_with_compiler_double(self):
        def fake(*args):
            if args[0] == 'glib-compile-resources':
                root = Path(args[2]); output = Path(args[4]); manifest = ET.parse(args[5]); entries = {}
                for resource in manifest.getroot():
                    prefix = resource.get('prefix').rstrip('/')
                    for item in resource:
                        entries[prefix + '/' + (item.get('alias') or item.text)] = base64.b64encode((root / item.text).read_bytes()).decode()
                output.write_text(json.dumps(entries)); return b''
            entries = json.loads(Path(args[2]).read_bytes())
            return '\n'.join(entries).encode() if args[1] == 'list' else base64.b64decode(entries[args[3]])
        with patch.object(guest, 'run', side_effect=fake): self._roundtrip()

    @unittest.skipUnless(shutil.which('gresource') and shutil.which('glib-compile-resources'), 'GLib resource CLI tools unavailable')
    def test_real_asset_bundle_roundtrip(self):
        self._roundtrip()


class ConsoleTests(unittest.TestCase):
    def setUp(self):
        self.client = bridge.LibvirtBridge('qemu:///system', DOMAIN)
        self.status = {'domainUuid': DOMAIN, 'capabilities': {'allowInput': True, 'allowSnapshots': True}, 'transaction': None, 'conflict': False}

    def test_capture_and_input_require_current_identity(self):
        with patch.object(self.client, 'guest', return_value={'domainUuid': 'other'}), patch.object(self.client, 'capture') as capture:
            with self.assertRaises(ValueError): self.client.execute('capture')
            capture.assert_not_called()
        with patch.object(self.client, 'guest', return_value={'domainUuid': DOMAIN, 'capabilities': {}}), patch.object(self.client, 'virsh') as virsh:
            with self.assertRaises(ValueError): self.client.execute('input', value={'kind': 'key', 'key': 'KEY_TAB'})
            virsh.assert_not_called()

    def test_key_allowlist(self):
        with patch.object(self.client, 'guest', return_value=self.status), patch.object(self.client, 'virsh') as virsh:
            actions.input_action(self.client, {'kind': 'key', 'key': 'KEY_TAB', 'shift': True})
            virsh.assert_called_once_with('send-key', DOMAIN, '--codeset', 'linux', '--holdtime', '80', 'KEY_LEFTSHIFT', 'KEY_TAB')
            with self.assertRaises(ValueError): actions.input_action(self.client, {'kind': 'key', 'key': 'KEY_A'})
            self.assertEqual(virsh.call_count, 1)

    def test_qmp_pointer_release_and_bounds(self):
        with patch.object(self.client, 'guest', return_value=self.status), patch.object(self.client, 'virsh', side_effect=[XML.encode(), b'{"return":{}}', b'{"error":{}}', b'{"return":{}}']) as virsh, patch.object(actions.time, 'sleep'):
            with self.assertRaises(RuntimeError): actions.input_action(self.client, {'kind': 'click', 'x': 0, 'y': 32767, 'button': 'left'})
            events = json.loads(virsh.call_args.args[2])['arguments']['events']
            self.assertEqual(events, [{'type': 'btn', 'data': {'button': 'left', 'down': False}}])
            with self.assertRaises(ValueError): actions.input_action(self.client, {'kind': 'click', 'x': -1, 'y': 0, 'button': 'left'})
            self.assertEqual(virsh.call_count, 4)

    def test_snapshot_create_requires_clean_and_qcow2(self):
        with patch.object(self.client, 'guest', return_value=self.status | {'transaction': {}}), patch.object(self.client, 'virsh_long') as mutation:
            with self.assertRaisesRegex(ValueError, 'Restore'): actions.snapshots(self.client, 'snapshot-create')
            mutation.assert_not_called()
        with patch.object(self.client, 'guest', return_value=self.status), patch.object(self.client, 'virsh', side_effect=[b'running', XML.replace('qcow2', 'raw').encode()]), patch.object(self.client, 'virsh_long') as mutation:
            with self.assertRaisesRegex(ValueError, 'qcow2'): actions.snapshots(self.client, 'snapshot-create')
            mutation.assert_not_called()

    def test_snapshot_create_and_revert_exact_command(self):
        with patch.object(self.client, 'guest', return_value=self.status), patch.object(actions.uuid, 'uuid4', return_value=Mock(hex='a'*32)), patch.object(self.client, 'virsh', side_effect=[b'running', XML.encode(), SNAPSHOT.encode(), (NAME+'\n').encode(), SNAPSHOT.encode()]), patch.object(self.client, 'virsh_long') as mutation:
            records = actions.snapshots(self.client, 'snapshot-create')['snapshots']
            self.assertEqual(records[0]['name'], NAME)
            mutation.assert_called_once_with('snapshot-create-as', DOMAIN, NAME, actions.MARKER+DOMAIN, '--atomic')
        with patch.object(self.client, 'guest', return_value=self.status), patch.object(self.client, 'virsh', side_effect=[SNAPSHOT.encode(), (NAME+'\n').encode(), SNAPSHOT.encode()]), patch.object(self.client, 'virsh_long') as mutation:
            actions.snapshots(self.client, 'snapshot-revert', NAME)
            mutation.assert_called_once_with('snapshot-revert', DOMAIN, NAME, '--running')

    def test_snapshot_rejects_unmanaged_and_incomplete_disk_and_nonleaf(self):
        with patch.object(self.client, 'guest', return_value=self.status), patch.object(self.client, 'virsh', side_effect=[SNAPSHOT.replace('name="vda" snapshot="internal"', 'name="vda" snapshot="no"').encode(), SNAPSHOT.encode(), b'child\n']), patch.object(self.client, 'virsh_long') as mutation:
            with self.assertRaises(ValueError): actions.snapshots(self.client, 'snapshot-revert', '--force')
            with self.assertRaisesRegex(ValueError, 'every writable disk'): actions.snapshots(self.client, 'snapshot-revert', NAME)
            with self.assertRaisesRegex(ValueError, 'leaf'): actions.snapshots(self.client, 'snapshot-delete', NAME)
            mutation.assert_not_called()


if __name__ == '__main__':
    unittest.main(verbosity=2)
