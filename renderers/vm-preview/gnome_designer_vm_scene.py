"""Bounded read-only scene inspection and asset validation for the disposable guest."""
import base64
import json
import math
import os
from pathlib import Path, PurePosixPath
import re
import stat
import time
import xml.etree.ElementTree as ET

ASSET_LIMIT = 8 * 1024 * 1024
UPLOAD_LIMIT = 18 * 1024 * 1024
ACTOR_LIMIT = 384 * 1024
ASSET_NAME = re.compile(r'/[A-Za-z0-9_./-]+\.(?:svg|png|jpg|jpeg|webp)', re.I)
CSS_NAME = re.compile(r'[A-Za-z_][A-Za-z0-9_-]{0,95}')


def asset_name(name):
    return (isinstance(name, str) and len(name) <= 300 and ASSET_NAME.fullmatch(name)
            and str(PurePosixPath(name)) == name and '..' not in PurePosixPath(name).parts
            and not name.startswith('//'))


def validate_image(name, data):
    """Accept bounded raster assets or self-contained, inert SVG theme artwork."""
    suffix = PurePosixPath(name).suffix.lower()
    if suffix == '.png' and data.startswith(b'\x89PNG\r\n\x1a\n'):
        return
    if suffix in ('.jpg', '.jpeg') and data.startswith(b'\xff\xd8\xff'):
        return
    if suffix == '.webp' and data[:4] == b'RIFF' and data[8:12] == b'WEBP':
        return
    if suffix == '.svg':
        text = data.decode('utf-8')
        text = re.sub(r'^\ufeff?<\?xml\s+[^?]*\?>', '', text, count=1)
        if re.search(r'<!\s*(?:DOCTYPE|ENTITY)|<\?', text, re.I):
            raise ValueError('SVG declarations or processing instructions are unsupported')
        root = ET.fromstring(text)
        if root.tag != '{http://www.w3.org/2000/svg}svg':
            raise ValueError('Expected an SVG document')
        for node in root.iter():
            local = node.tag.rsplit('}', 1)[-1].lower()
            if local in ('script', 'foreignobject', 'style') or not node.tag.startswith('{http://www.w3.org/2000/svg}'):
                raise ValueError('SVG must contain only inert SVG elements; inline style blocks are unsupported')
            for key, value in node.attrib.items():
                key = key.rsplit('}', 1)[-1].lower()
                if key.startswith('on') or key == 'base' or (key in ('href', 'src') and not value.startswith('#')):
                    raise ValueError('External SVG references are unsupported')
                if '\\' in value or '@import' in value.lower() or re.search(r'url\s*\(\s*[\"\']?[^#\s\"\']', value, re.I):
                    raise ValueError('External or escaped SVG style references are unsupported')
        return
    raise ValueError('Asset bytes do not match the configured image extension')


def decode_package(raw, allowed):
    """Decode CSS and asset bytes together; reject unknown members before any mutation."""
    value = json.loads(raw)
    if not isinstance(value, dict) or set(value) != {'css', 'assets'} or not isinstance(value['assets'], dict):
        raise ValueError('Invalid theme asset package')
    css = base64.b64decode(value['css'], validate=True)
    if not value['assets'] or len(value['assets']) > 32:
        raise ValueError('Choose 1–32 theme assets')
    assets = {}
    total = 0
    for name, encoded in value['assets'].items():
        if not asset_name(name) or name not in allowed:
            raise ValueError(f'Asset member not explicitly allowed: {name}')
        data = base64.b64decode(encoded, validate=True)
        total += len(data)
        if not data or total > ASSET_LIMIT:
            raise ValueError('Asset package exceeds 8 MiB')
        validate_image(name, data)
        assets[name] = data
    return css, assets


def _number(value, low, high):
    return type(value) in (int, float) and math.isfinite(value) and low <= value <= high


def validate_scene(value, now):
    """Validate untrusted session metadata; never accept text, passwords or arbitrary fields."""
    if not isinstance(value, dict) or value.get('protocol') != 1 or value.get('mode') not in ('gdm', 'unlock-dialog', 'user'):
        raise ValueError('Unsupported guest actor protocol or session mode')
    if not _number(value.get('timestamp'), now - 5, now + 1):
        raise ValueError('Guest actor metadata is stale')
    if (value.get('monitors') != 1 or not _number(value.get('width'), 1, 16384)
            or not _number(value.get('height'), 1, 16384)):
        raise ValueError('Actor mapping requires one monitor with a valid stage')
    count = 0
    def visit(node, depth):
        nonlocal count
        count += 1
        if not isinstance(node, dict) or depth > 20 or count > 1000:
            raise ValueError('Guest actor tree exceeds inspection limits')
        result = {}
        for key in ('type', 'name', 'classes', 'pseudo'):
            val = node.get(key, '')
            if not isinstance(val, str) or len(val) > 512:
                raise ValueError('Invalid actor metadata')
            # Only CSS identifier tokens are accepted, never arbitrary displayed strings.
            tokens = val.split()
            if key in ('type', 'name') and len(tokens) > 1 or any(not CSS_NAME.fullmatch(t) for t in tokens):
                val = ''
            result[key] = val
        for key in ('x', 'y', 'width', 'height'):
            val = node.get(key)
            if not _number(val, -65536 if key in ('x', 'y') else 0, 65536):
                raise ValueError('Invalid actor bounds')
            result[key] = val
        for key in ('foreground', 'background'):
            val = node.get(key, '')
            result[key] = val if isinstance(val, str) and re.fullmatch(r'#[0-9a-fA-F]{8}', val) else ''
        for key in ('visible', 'mapped'):
            result[key] = node.get(key) is True
        children = node.get('children', [])
        if not isinstance(children, list):
            raise ValueError('Invalid actor children')
        result['children'] = [visit(child, depth + 1) for child in children]
        return result
    return {key: value[key] for key in ('protocol', 'mode', 'timestamp', 'width', 'height', 'monitors')} | {'root': visit(value.get('root'), 0)}


def read_scene(uid, now=None, runtime=Path('/run/user')):
    """Read only a fresh, owned regular file, without following symlinks or blocking on FIFOs."""
    if type(uid) is not int or uid <= 0:
        raise ValueError('Expected a non-root graphical session UID')
    directory = os.open(runtime / str(uid), os.O_DIRECTORY | os.O_NOFOLLOW | os.O_RDONLY)
    try:
        if os.fstat(directory).st_uid != uid:
            raise ValueError('Unexpected runtime directory owner')
        fd = os.open('gnome-designer-system-actors.json', os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=directory)
        with os.fdopen(fd, 'rb') as stream:
            info = os.fstat(stream.fileno())
            if not stat.S_ISREG(info.st_mode) or info.st_uid != uid or info.st_mode & 0o077 or info.st_size > ACTOR_LIMIT:
                raise ValueError('Unsafe guest actor file')
            raw = stream.read(ACTOR_LIMIT + 1)
            if len(raw) > ACTOR_LIMIT:
                raise ValueError('Guest actor file exceeds limit')
        return validate_scene(json.loads(raw), time.time() if now is None else now)
    finally:
        os.close(directory)


def validate_css_structure(css):
    """Conservative structural preflight, not a native St grammar or cascade validator."""
    text = css.decode('utf-8', errors='strict')
    stack = []
    quote = None
    i = 0
    pairs = {')': '(', ']': '[', '}': '{'}
    while i < len(text):
        char = text[i]
        if char == '\\':
            i += 2
            continue
        if quote:
            if char == quote:
                quote = None
        elif text.startswith('/*', i):
            end = text.find('*/', i + 2)
            if end < 0:
                raise ValueError('Unterminated CSS comment')
            i = end + 2
            continue
        elif char in ('"', "'"):
            quote = char
        elif char in '([{':
            stack.append(char)
        elif char in ')]}':
            if not stack or stack.pop() != pairs[char]:
                raise ValueError('Unbalanced CSS delimiter')
        i += 1
    if quote or stack:
        raise ValueError('Unterminated CSS string or delimiter')
