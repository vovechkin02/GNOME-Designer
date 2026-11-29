#!/usr/bin/env python3
"""GNOME-Designer privileged helper for an explicitly provisioned disposable VM."""
import fcntl
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
from gnome_designer_vm_scene import UPLOAD_LIMIT, asset_name, decode_package, read_scene, validate_css_structure

CONFIG = Path('/etc/gnome-designer-vm.json')
STATE = Path('/var/lib/gnome-designer-vm')
LIMIT = 4 * 1024 * 1024
BUNDLE_LIMIT = 128 * 1024 * 1024
UUID = re.compile(r'[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}', re.I)


def run(*args):
    """Execute a fixed guest tool without shell interpretation."""
    result = subprocess.run(args, capture_output=True, timeout=60, check=False)
    if result.returncode:
        raise RuntimeError(result.stderr.decode(errors='replace').strip() or f'{args[0]} failed')
    return result.stdout


def digest(data):
    return hashlib.sha256(data).hexdigest()


def atomic(path, data, metadata=None):
    """Write on the same filesystem and preserve original file attributes."""
    fd, name = tempfile.mkstemp(prefix='.gnome-designer-', dir=path.parent)
    try:
        with os.fdopen(fd, 'wb') as stream:
            stream.write(data)
            stream.flush()
            if metadata is not None:
                os.fchown(stream.fileno(), metadata.stat().st_uid, metadata.stat().st_gid)
                shutil.copystat(metadata, name)
            os.fsync(stream.fileno())
        os.replace(name, path)
        directory = os.open(path.parent, os.O_RDONLY | os.O_DIRECTORY)
        try:
            os.fsync(directory)
        finally:
            os.close(directory)
    finally:
        Path(name).unlink(missing_ok=True)


def read_limited(path, limit=BUNDLE_LIMIT):
    with path.open('rb') as stream:
        data = stream.read(limit + 1)
    if len(data) > limit:
        raise ValueError(f'{path.name} exceeds size limit')
    return data


def build_theme(original, css, mode, members, assets=None):
    """Replace or append to selected CSS resources; retain every resource path."""
    def update(data):
        return data + b'\n/* GNOME-Designer preview */\n' + css if mode == 'append' else css

    assets = assets or {}
    if not members:
        if assets:
            raise ValueError("Asset transfer requires a configured GResource bundle")
        return update(original)
    with tempfile.TemporaryDirectory(prefix='gnome-designer-resource-') as folder:
        root = Path(folder)
        source = root / 'original.gresource'
        source.write_bytes(original)
        names = run('gresource', 'list', str(source)).decode().splitlines()
        if len(names) != len(set(names)) or not set(members) <= set(names):
            raise ValueError('Configured CSS member missing or duplicate resource path')
        manifest = ET.Element('gresources')
        resource = ET.SubElement(manifest, 'gresource', prefix='/')
        total = 0
        updated = {}
        expected = list(names) + sorted(set(assets) - set(names))
        for index, name in enumerate(expected):
            path = PurePosixPath(name)
            if not name.startswith('/') or '..' in path.parts or name == '/':
                raise ValueError('Invalid resource name')
            data = assets[name] if name in assets else run('gresource', 'extract', str(source), name)
            if name in members:
                data = update(data)
            if name in assets or name in members:
                updated[name] = data
            total += len(data)
            if total > BUNDLE_LIMIT:
                raise ValueError('Extracted bundle exceeds size limit')
            filename = f'asset-{index}'
            (root / filename).write_bytes(data)
            ET.SubElement(resource, 'file', alias=name[1:]).text = filename
        xml = root / 'manifest.xml'
        ET.ElementTree(manifest).write(xml, encoding='utf-8', xml_declaration=True)
        output = root / 'preview.gresource'
        run('glib-compile-resources', '--sourcedir', str(root), '--target', str(output), str(xml))
        if set(run('gresource', 'list', str(output)).decode().splitlines()) != set(expected):
            raise ValueError('Rebuilt resource paths do not match original')
        for name, expected_bytes in updated.items():
            if run('gresource', 'extract', str(output), name) != expected_bytes:
                raise ValueError('Rebuilt resource bytes do not match staged input')
        return read_limited(output)


class ThemeTransaction:
    """Track a single configured target and preserve the original across revisions."""

    def __init__(self, target, state, mode, members):
        self.target = target
        self.state = state
        self.mode = mode
        self.members = members
        self.backup = state / 'original'
        self.journal = state / 'transaction.json'

    def info(self):
        if not self.journal.exists():
            return None
        entry = json.loads(self.journal.read_text())
        if entry['target'] != str(self.target):
            raise RuntimeError('Configured target changed; restore original configuration first')
        return entry

    def verify(self, entry):
        current = digest(read_limited(self.target))
        if current not in entry['allowed']:
            raise RuntimeError('Theme changed outside designer; backup retained for manual recovery')
        original = read_limited(self.backup)
        if digest(original) != entry['original']:
            raise RuntimeError('Original backup checksum mismatch')
        return original, current

    def prepare(self, css, assets=None):
        """Build and check a preview without modifying the target or journal."""
        if not css or len(css) > LIMIT or b'\0' in css:
            raise ValueError('CSS must be nonempty UTF-8 within 4 MiB')
        validate_css_structure(css)
        entry = self.info()
        if entry:
            original, current = self.verify(entry)
        else:
            original = read_limited(self.target)
            current = digest(original)
        replacement = build_theme(original, css, self.mode, self.members, assets)
        if len(replacement) > BUNDLE_LIMIT:
            raise ValueError('Preview bundle exceeds size limit')
        return entry, original, current, replacement

    def apply(self, css, lease_seconds, assets=None):
        entry, original, current, replacement = self.prepare(css, assets)
        # Recheck before changing the file; never intentionally overwrite an external edit.
        if digest(read_limited(self.target)) != current:
            raise RuntimeError('Theme changed during preparation')
        if entry is None:
            atomic(self.backup, original, self.target)
            os.chmod(self.backup, 0o600)
        original_hash = digest(original)
        next_hash = digest(replacement)
        entry = {'target': str(self.target), 'original': original_hash,
                 'allowed': sorted({original_hash, current, next_hash}),
                 'expires': int(time.time()) + lease_seconds}
        # Journal before replacement so rollback can recover either side of a crash.
        atomic(self.journal, json.dumps(entry).encode())
        atomic(self.target, replacement, self.target)
        entry['allowed'] = sorted({original_hash, next_hash})
        atomic(self.journal, json.dumps(entry).encode())
        return entry

    def restore(self):
        entry = self.info()
        if entry is None:
            return False
        original, current = self.verify(entry)
        if current != entry['original']:
            atomic(self.target, original, self.target)
        self.journal.unlink()
        self.backup.unlink(missing_ok=True)
        return True


def configuration():
    """Require root-owned opt-in configuration and a real virtualized guest."""
    if os.geteuid() != 0 or CONFIG.is_symlink() or CONFIG.stat().st_uid != 0 or CONFIG.stat().st_mode & 0o022:
        raise RuntimeError('Root-owned guest configuration required')
    config = json.loads(CONFIG.read_text())
    if config.get('disposable') is not True or not UUID.fullmatch(config.get('domainUuid', '')):
        raise ValueError('Explicit disposable guest and domain UUID required')
    run('systemd-detect-virt', '--vm')
    actual = Path('/sys/class/dmi/id/product_uuid').read_text().strip().lower()
    if actual != config['domainUuid'].lower():
        raise ValueError('Guest DMI UUID does not match configured domain UUID')
    target = Path(config['themeTarget']).resolve(strict=True)
    if not target.is_relative_to('/usr/share/gnome-shell') or not target.is_file() or target.stat().st_uid != 0 or target.stat().st_mode & 0o022:
        raise ValueError('Theme target must be a root-owned file under /usr/share/gnome-shell')
    if config.get('mode') not in ('append', 'replace'):
        raise ValueError('Configure append or replace explicitly')
    members = config.get('cssMembers', [])
    if not isinstance(members, list) or any(not isinstance(m, str) or not m.startswith('/') or not m.endswith('.css') for m in members):
        raise ValueError('CSS members must be absolute resource paths')
    if (target.suffix == '.gresource') != bool(members) or target.suffix not in ('.css', '.gresource'):
        raise ValueError('Configure CSS members for a resource bundle or none for a CSS file')
    allowed = config.get("assetMembers", [])
    if not isinstance(allowed, list) or len(allowed) > 128 or any(not asset_name(name) for name in allowed) or (allowed and not members):
        raise ValueError("Configure exact image asset resource paths for a GResource bundle")
    if len(set(allowed)) != len(allowed):
        raise ValueError("Duplicate allowed asset paths")
    return config, target, members


def sessions():
    """Report only local graphical session IDs and state, not user names."""
    result = []
    for line in run('loginctl', 'list-sessions', '--no-legend', '--no-pager').decode().splitlines():
        fields = line.split()
        if not fields:
            continue
        sid = fields[0]
        if not re.fullmatch(r'[A-Za-z0-9]+', sid):
            continue
        try:
            data = dict(item.split('=', 1) for item in run('loginctl', 'show-session', sid, '-p', 'Type', '-p', 'Class', '-p', 'Remote', '-p', 'Active', '-p', 'LockedHint', '-p', 'User').decode().splitlines() if '=' in item)
        except RuntimeError:
            continue  # session may have disappeared
        if data.get('Remote') == 'no' and data.get('Type') in ('wayland', 'x11'):
            result.append({'id': sid, **data})
    return result


def dispatch(request):
    config, target, members = configuration()
    operation = request.get('operation')
    if operation != 'expire' and request.get('domainUuid', '').lower() != config['domainUuid'].lower():
        raise ValueError('Request domain UUID does not match configured guest')
    STATE.mkdir(mode=0o700, exist_ok=True)
    if STATE.is_symlink() or STATE.stat().st_uid != 0 or STATE.stat().st_mode & 0o077:
        raise RuntimeError('Guest state directory must be private and root-owned')
    with (STATE / 'lock').open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        transaction = ThemeTransaction(target, STATE, config['mode'], members)
        if operation == 'expire':
            for upload in STATE.glob('upload-*'):
                if time.time() - upload.stat().st_mtime > 900:
                    upload.unlink()
            entry = transaction.info()
            return {'restored': bool(entry and entry['expires'] <= time.time() and transaction.restore())}
        if operation == 'inspect':
            if config.get('allowActorInspection') is not True:
                raise ValueError('Enable actor inspection explicitly in guest configuration')
            active = [item for item in sessions() if item.get('Active') == 'yes' and item.get('Class') in ('greeter', 'user')]
            if len(active) != 1:
                raise RuntimeError('Exactly one active graphical greeter or user session is required')
            session = active[0]
            scene = read_scene(int(session['User']))
            if (session['Class'] == 'greeter') != (scene['mode'] == 'gdm') or (session.get('LockedHint') == 'yes' and scene['mode'] != 'unlock-dialog'):
                raise ValueError('Actor metadata does not match active session mode')
            return {'domainUuid': config['domainUuid'], 'scene': scene}
        validation = None
        if operation in ('apply', 'apply-assets', 'validate'):
            if operation != 'validate':
                run('systemctl', 'is-active', '--quiet', 'gnome-designer-vm-rollback.timer')
            upload_id = request.get('uploadId', '')
            if not re.fullmatch(r'[0-9a-f]{32}', upload_id):
                raise ValueError('Invalid upload identifier')
            upload = STATE / ('upload-' + upload_id)
            if upload.is_symlink() or not upload.is_file() or upload.stat().st_uid != 0:
                raise ValueError('Missing or invalid guest upload')
            try:
                if operation == 'apply-assets':
                    if not members:
                        raise ValueError('Asset transfer requires a GResource bundle')
                    css, assets = decode_package(read_limited(upload, UPLOAD_LIMIT), config.get('assetMembers', []))
                    transaction.apply(css, 900, assets)
                elif operation == 'validate':
                    _, _, _, replacement = transaction.prepare(read_limited(upload, LIMIT))
                    validation = {'kind': 'structural-and-resource-preflight', 'bytes': len(replacement), 'sha256': digest(replacement), 'nativeStParsing': False}
                else:
                    transaction.apply(read_limited(upload, LIMIT), 900)
            finally:
                upload.unlink(missing_ok=True)
        elif operation == 'restore':
            transaction.restore()
        elif operation == 'restart-gdm':
            # Explicit, disruptive scene transition in a disposable guest only.
            run('systemctl', '--no-block', 'restart', 'gdm3.service')
        elif operation == 'lock':
            candidates = [item for item in sessions() if item.get('Class') == 'user' and item.get('Active') == 'yes']
            if len(candidates) != 1:
                raise RuntimeError('Exactly one active local graphical user session is required; log in using VM console')
            run('loginctl', 'lock-session', candidates[0]['id'])
        elif operation != 'status':
            raise ValueError('Unsupported guest operation')
        entry = transaction.info()
        conflict = False
        if entry:
            try:
                transaction.verify(entry)
            except RuntimeError:
                conflict = True
        return {'conflict': conflict, 'target': str(target), 'mode': config['mode'], 'members': members,
                'transaction': entry, 'sessions': [{k: v for k, v in item.items() if k != 'User'} for item in sessions()], 'domainUuid': config['domainUuid'],
                'capabilities': {key: config.get(key) is True for key in ('allowInput', 'allowActorInspection', 'allowSnapshots')},
                'assetMembers': config.get('assetMembers', []), 'validation': validation}


def main():
    try:
        if sys.argv[1:] == ['--expire']:
            result = dispatch({'operation': 'expire'})
        elif not sys.argv[1:]:
            data = sys.stdin.buffer.read(6 * 1024 * 1024 + 1)
            if len(data) > 6 * 1024 * 1024:
                raise ValueError('Request too large')
            result = dispatch(json.loads(data))
        else:
            raise ValueError('Unsupported argument')
        print(json.dumps({'result': result}))
    except Exception as error:
        print(json.dumps({'error': str(error)}))
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
