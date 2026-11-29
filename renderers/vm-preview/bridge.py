#!/usr/bin/env python3
"""Single-request libvirt bridge; all guest operations are fixed protocol actions."""
import base64
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import uuid
import struct
from console_actions import input_action, require, snapshots
from gnome_designer_vm_scene import UPLOAD_LIMIT

UUID = re.compile(r'[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}', re.I)
GUEST = '/usr/local/libexec/gnome-designer-vm-guest'


def run(*args, timeout=25):
    result = subprocess.run(args, capture_output=True, timeout=timeout, check=False)
    if result.returncode:
        raise RuntimeError(result.stderr.decode(errors='replace').strip() or f'{args[0]} failed')
    return result.stdout


class LibvirtBridge:
    """Bind capture and guest requests to the same explicit libvirt UUID."""

    def __init__(self, uri, domain):
        if not isinstance(uri, str) or not re.fullmatch(r'qemu(?:\+ssh)?://[^\s]*', uri):
            raise ValueError('Use qemu:///system or qemu+ssh://.../system')
        if not isinstance(domain, str) or not UUID.fullmatch(domain):
            raise ValueError('Use the disposable VM domain UUID, not a name')
        self.prefix = ('virsh', '--connect', uri)
        self.domain = domain.lower()

    def virsh(self, *args):
        return run(*self.prefix, *args)

    def virsh_long(self, *args):
        return run(*self.prefix, *args, timeout=600)

    def agent(self, command, arguments):
        message = json.dumps({'execute': command, 'arguments': arguments}, separators=(',', ':'))
        reply = json.loads(self.virsh('qemu-agent-command', self.domain, message))
        if 'error' in reply:
            raise RuntimeError(str(reply['error']))
        return reply['return']

    def guest(self, operation, css=None):
        request = {'operation': operation, 'domainUuid': self.domain}
        if css is not None:
            # Validate the opt-in guest before opening a fixed private staging path.
            status = self.guest('status')
            if status.get('domainUuid', '').lower() != self.domain:
                raise RuntimeError('Guest identity verification failed before upload')
            data = base64.b64decode(css, validate=True)
            if not data or len(data) > (UPLOAD_LIMIT if operation == 'apply-assets' else 4 * 1024 * 1024):
                raise ValueError('Invalid CSS payload size')
            upload = uuid.uuid4().hex
            handle = self.agent('guest-file-open', {'path': '/var/lib/gnome-designer-vm/upload-' + upload, 'mode': 'wb'})
            try:
                # Stay below Linux's per-argument limit even after base64 encoding.
                for offset in range(0, len(data), 32768):
                    chunk = data[offset:offset + 32768]
                    result = self.agent('guest-file-write', {'handle': handle, 'buf-b64': base64.b64encode(chunk).decode()})
                    if result['count'] != len(chunk):
                        raise IOError('Incomplete guest upload')
                self.agent('guest-file-flush', {'handle': handle})
            finally:
                self.agent('guest-file-close', {'handle': handle})
            request['uploadId'] = upload
        process = self.agent('guest-exec', {'path': GUEST, 'arg': [], 'input-data': base64.b64encode(json.dumps(request).encode()).decode(), 'capture-output': True})
        deadline = time.monotonic() + 100
        while time.monotonic() < deadline:
            status = self.agent('guest-exec-status', {'pid': process['pid']})
            if status.get('exited'):
                if status.get('out-truncated') or status.get('err-truncated'):
                    raise RuntimeError('Guest response was truncated')
                raw = base64.b64decode(status.get('out-data', ''))
                if not raw:
                    raise RuntimeError('Guest helper produced no response; install and configure it in the VM')
                response = json.loads(raw)
                if 'error' in response or status.get('exitcode') != 0:
                    raise RuntimeError(response.get('error', 'Guest helper failed'))
                return response['result']
            time.sleep(.25)
        raise TimeoutError('Guest operation timed out; check guest status before retrying')

    def capture(self):
        with tempfile.TemporaryDirectory(prefix='gnome-designer-vm-') as folder:
            source = Path(folder) / 'screen'
            self.virsh('screenshot', self.domain, str(source), '--screen', '0')
            if not source.is_file() or source.stat().st_size > 64 * 1024 * 1024:
                raise ValueError('Missing or oversized VM screenshot')
            png = run('convert', '-limit', 'memory', '128MiB', '-limit', 'map', '256MiB', str(source), '-strip', 'png:-')
            if not png.startswith(b'\x89PNG\r\n\x1a\n') or len(png) > 32 * 1024 * 1024:
                raise ValueError('Invalid or oversized PNG')
            return {'png': base64.b64encode(png).decode(), 'domainUuid': self.domain}

    def execute(self, operation, css=None, value=None):
        if operation == 'capture':
            require(self)
            return self.capture()
        if operation == 'inspect':
            require(self, 'allowActorInspection')
            capture = self.capture()
            scene = self.guest('inspect')['scene']
            width, height = struct.unpack('>II', base64.b64decode(capture['png'])[16:24])
            if (width, height) != (scene['width'], scene['height']):
                raise ValueError('Actor stage and console dimensions differ; use one unscaled guest monitor')
            capture['scene'] = scene
            return capture
        if operation == 'input':
            input_action(self, value)
            return {'domainUuid': self.domain}
        if operation.startswith('snapshot-'):
            return snapshots(self, operation, value)
        if operation == 'apply-assets':
            if not isinstance(css, str) or len(css) > (UPLOAD_LIMIT * 4 // 3 + 4):
                raise ValueError('Theme package too large or missing')
            return self.guest(operation, css)
        if operation == 'wake':
            require(self, 'allowInput')
            self.virsh('send-key', self.domain, '--codeset', 'linux', '--holdtime', '80', 'KEY_SPACE')
            return {'domainUuid': self.domain}
        if operation in ('status', 'apply', 'validate', 'restore', 'restart-gdm', 'lock'):
            if operation in ('apply', 'validate') and (not isinstance(css, str) or len(css) > 5_600_000):
                raise ValueError('CSS payload too large or missing')
            return self.guest(operation, css if operation in ('apply', 'validate') else None)
        raise ValueError('Unsupported VM operation')


def main():
    try:
        data = sys.stdin.buffer.read(25 * 1024 * 1024 + 1)
        if len(data) > 25 * 1024 * 1024:
            raise ValueError('Request exceeds limit')
        request = json.loads(data)
        bridge = LibvirtBridge(request['uri'], request['domainUuid'])
        print(json.dumps({'result': bridge.execute(request['operation'], request.get('css'), request.get('value'))}))
    except Exception as error:
        print(json.dumps({'error': str(error)}))
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
