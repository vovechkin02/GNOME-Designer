"""Fixed libvirt console and checkpoint operations; no arbitrary monitor commands."""
import json
import re
import time
import uuid
import xml.etree.ElementTree as ET

KEYS = {'KEY_TAB', 'KEY_ENTER', 'KEY_ESC', 'KEY_SPACE', 'KEY_BACKSPACE', 'KEY_UP', 'KEY_DOWN',
        'KEY_LEFT', 'KEY_RIGHT', 'KEY_HOME', 'KEY_END', 'KEY_PAGEUP', 'KEY_PAGEDOWN', 'KEY_DELETE'}
NAME = re.compile(r'gnome-designer-[0-9a-f]{32}')
MARKER = 'GNOME-Designer clean theme checkpoint v1 '


def require(bridge, capability=None, clean=False):
    status = bridge.guest('status')
    if status.get('domainUuid', '').lower() != bridge.domain or (capability is not None and status.get('capabilities', {}).get(capability) is not True):
        raise ValueError(f'Guest identity or opt-in {capability} not confirmed')
    if clean and (status.get('transaction') is not None or status.get('conflict')):
        raise ValueError('Restore the guest theme before managing snapshots')
    return status


def input_action(bridge, value):
    require(bridge, 'allowInput')
    if not isinstance(value, dict):
        raise ValueError('Invalid input action')
    if value.get('kind') == 'key':
        key = value.get('key')
        if key not in KEYS:
            raise ValueError('Only visual navigation keys are supported')
        keys = ['KEY_LEFTSHIFT', key] if key == 'KEY_TAB' and value.get('shift') is True else [key]
        bridge.virsh('send-key', bridge.domain, '--codeset', 'linux', '--holdtime', '80', *keys)
        return
    if value.get('kind') not in ('click', 'scroll'):
        raise ValueError('Unsupported input action')
    x, y = value.get('x'), value.get('y')
    if type(x) is not int or type(y) is not int or not (0 <= x <= 32767 and 0 <= y <= 32767):
        raise ValueError('Pointer must use normalized absolute coordinates')
    button = value.get('button')
    if button not in (('left', 'right') if value['kind'] == 'click' else ('wheel-up', 'wheel-down')):
        raise ValueError('Unsupported pointer button')
    # Require a single absolute tablet before routing normalized coordinates.
    root = ET.fromstring(bridge.virsh('dumpxml', bridge.domain))
    videos = root.findall('./devices/video/model')
    if len(root.findall("./devices/input[@type='tablet']")) != 1 or len(videos) != 1 or videos[0].get('heads', '1') != '1':
        raise ValueError('Configure one absolute tablet and one video head in the disposable VM')
    def send(events):
        reply = json.loads(bridge.virsh('qemu-monitor-command', bridge.domain, json.dumps({'execute': 'input-send-event', 'arguments': {'events': events}})))
        if 'error' in reply or 'return' not in reply:
            raise RuntimeError('QEMU rejected the console input event')
    send([{'type': 'abs', 'data': {'axis': axis, 'value': coordinate}} for axis, coordinate in [('x', x), ('y', y)]])
    try:
        send([{'type': 'btn', 'data': {'button': button, 'down': True}}])
        time.sleep(.06)
    finally:
        send([{'type': 'btn', 'data': {'button': button, 'down': False}}])


def snapshot_names(bridge):
    names = bridge.virsh('snapshot-list', bridge.domain, '--name').decode().splitlines()
    if len(names) > 256:
        raise ValueError('Snapshot inventory exceeds limit')
    return [name for name in names if name]


def snapshot_info(bridge, name):
    if not NAME.fullmatch(name):
        raise ValueError('Only GNOME-Designer checkpoints are manageable')
    root = ET.fromstring(bridge.virsh('snapshot-dumpxml', bridge.domain, name))
    if (root.findtext('name') != name or root.findtext('description') != MARKER + bridge.domain
            or root.findtext('domain/uuid', '').lower() != bridge.domain or root.findtext('state') != 'running'
            or root.find('memory') is None or root.find('memory').get('snapshot') != 'internal'):
        raise ValueError('Snapshot is not a compatible clean full-VM checkpoint')
    disks = root.findall('disks/disk')
    writable = [disk.find('target') for disk in root.findall('domain/devices/disk') if disk.get('device') == 'disk' and disk.find('readonly') is None]
    internal = {disk.get('name') for disk in disks if disk.get('snapshot') == 'internal'}
    if (not writable or any(disk is None or disk.get('dev') not in internal for disk in writable)
            or any(disk.get('snapshot') not in ('internal', 'no') for disk in disks)):
        raise ValueError('Snapshot does not cover every writable disk internally')
    return {'name': name, 'created': root.findtext('creationTime', ''), 'parent': root.findtext('parent/name', '')}


def snapshots(bridge, operation, name=None):
    require(bridge, 'allowSnapshots', clean=operation != 'snapshot-list')
    if operation == 'snapshot-create':
        if bridge.virsh('domstate', bridge.domain).decode().strip() != 'running':
            raise ValueError('A running disposable VM is required')
        # Reject external or non-qcow2 writable disks, and request atomic full state.
        root = ET.fromstring(bridge.virsh('dumpxml', bridge.domain))
        disks = [disk for disk in root.findall('devices/disk') if disk.get('device') == 'disk' and disk.find('readonly') is None]
        if root.findall('devices/filesystem') or root.findall('devices/hostdev') or not disks or any(disk.find('shareable') is not None or disk.get('type') != 'file' or disk.get('snapshot', 'internal') != 'internal' or disk.find('driver') is None or disk.find('driver').get('type') != 'qcow2' for disk in disks):
            raise ValueError('Full checkpoints require file-backed qcow2 writable disks')
        name = 'gnome-designer-' + uuid.uuid4().hex
        bridge.virsh_long('snapshot-create-as', bridge.domain, name, MARKER + bridge.domain, '--atomic')
        snapshot_info(bridge, name)
    elif operation in ('snapshot-revert', 'snapshot-delete'):
        snapshot_info(bridge, name or '')
        if operation == 'snapshot-revert':
            bridge.virsh_long('snapshot-revert', bridge.domain, name, '--running')
        else:
            if bridge.virsh('snapshot-list', bridge.domain, '--from', name, '--name').strip():
                raise ValueError('Only leaf checkpoints can be removed')
            bridge.virsh_long('snapshot-delete', bridge.domain, name)
    elif operation != 'snapshot-list':
        raise ValueError('Unsupported snapshot operation')
    records = []
    for item in snapshot_names(bridge):
        if NAME.fullmatch(item):
            try:
                records.append(snapshot_info(bridge, item))
            except ValueError:
                continue
    return {'domainUuid': bridge.domain, 'snapshots': records}
