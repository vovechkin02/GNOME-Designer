#!/usr/bin/env python3
"""Supervise a disposable nested Shell and stage unsaved stylesheet revisions."""
import json
import os
from pathlib import Path
import re
import shutil
import signal
import subprocess
import sys
import time
from urllib.parse import urlsplit

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from theme_project import ThemeStager

# Match comments and strings first, so URLs inside them are not rewritten.
_CSS_REFERENCES = re.compile(
    r'''/\*[\s\S]*?\*/|@import\s+(?P<iq>["'])(?P<import>[^"'\n]+)(?P=iq)|'''
    r'''url\(\s*(?P<uq>["']?)(?P<url>[^)'"\n]+)(?P=uq)\s*\)|'''
    r'''"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*' ''', re.I | re.X)


def relocate_css(text, source):
    """Resolve ordinary relative CSS references from their original source directory."""
    def replace(match):
        value = match.group('import') or match.group('url')
        if value is None:
            return match.group(0)
        value = value.strip()
        if not value or value.startswith(('/', '#')) or urlsplit(value).scheme or '\\' in value:
            return match.group(0)
        parts = urlsplit(value)
        from urllib.parse import unquote
        path = (source.parent / unquote(parts.path)).resolve().as_uri()
        if parts.query:
            path += '?' + parts.query
        if parts.fragment:
            path += '#' + parts.fragment
        return ('@import ' if match.group('import') else '') + f'url("{path}")'
    return _CSS_REFERENCES.sub(replace, text)


def atomic_json(path, value):
    temp = path.with_suffix('.tmp')
    temp.write_text(json.dumps(value), encoding='utf-8')
    temp.replace(path)


def read_json(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def install_extensions(paths, destination):
    """Copy explicitly selected, trusted GNOME 48 extensions to the private profile."""
    if not isinstance(paths, list) or len(paths) > 8 or any(not isinstance(path, str) for path in paths):
        raise ValueError('Select at most eight trusted extension directories.')
    enabled = ['preview@gnome-designer.local']
    for path in paths:
        source = Path(subprocess.check_output(['wslpath', '-a', path], text=True).strip()).resolve()
        metadata = read_json(source / 'metadata.json')
        uuid = metadata.get('uuid', '')
        versions = metadata.get('shell-version', [])
        if not isinstance(uuid, str) or len(uuid) > 180 or not re.fullmatch(r'[A-Za-z0-9._+-]+@[A-Za-z0-9._+-]+', uuid) or uuid in enabled:
            raise ValueError(f'Invalid or duplicate extension UUID: {uuid}')
        if not isinstance(versions, list) or '48' not in versions:
            raise ValueError(f'Extension {uuid} does not declare GNOME Shell 48 compatibility.')
        if not (source / 'extension.js').is_file():
            raise ValueError(f'Extension {uuid} has no extension.js.')
        # Do not follow symlinks out of a selected tree or copy special files.
        for child in source.rglob('*'):
            if child.is_symlink() or not (child.is_file() or child.is_dir()):
                raise ValueError(f'Extension {uuid} contains a symlink or special file: {child.name}')
        shutil.copytree(source, destination / uuid, ignore=shutil.ignore_patterns('.git', '__pycache__'))
        enabled.append(uuid)
    return enabled


def run(source, session):
    if os.geteuid() == 0:
        raise RuntimeError('Do not run Shell preview as root.')
    if not os.environ.get('WAYLAND_DISPLAY'):
        raise RuntimeError('A compatible parent Wayland compositor is required.')
    if not source.is_file() or not session.is_dir():
        raise RuntimeError('Missing source or session directory.')
    if not shutil.which('gnome-shell'):
        raise RuntimeError('Install GNOME Shell 48 in the preview distribution.')
    base = Path(os.environ['GNOME_DESIGNER_BASE'])
    env = os.environ.copy()
    version = subprocess.check_output(['gnome-shell', '--version'], text=True).strip()
    if not re.search(r'\b48(?:\.|\s|$)', version):
        raise RuntimeError(f'GNOME Shell 48 required; detected {version}.')
    extension = base / 'data/gnome-shell/extensions/preview@gnome-designer.local'
    extension.mkdir(parents=True)
    for name in ('extension.js', 'metadata.json', 'adapter-protocol.mjs'):
        shutil.copyfile(Path(__file__).parent / name, extension / name)
    (extension / 'preview.css').write_text('', encoding='utf-8')
    env['GNOME_DESIGNER_SESSION'] = str(session)
    env['GNOME_DESIGNER_STAGE'] = str(extension)
    # The private D-Bus session is established by the caller before launching this supervisor.
    config = session / 'extensions.json'
    enabled = install_extensions(read_json(config) if config.exists() else [], extension.parent)
    subprocess.run(['gsettings', 'set', 'org.gnome.shell', 'enabled-extensions', json.dumps(enabled)], env=env, check=True)
    subprocess.run(['gsettings', 'set', 'org.gnome.shell', 'disable-user-extensions', 'false'], env=env, check=True)
    process = subprocess.Popen(['gnome-shell', '--nested', '--wayland', '--wayland-display=gnome-designer-' + base.name], env=env, start_new_session=True)
    revision = -1
    stopping = False

    def stop(_signum, _frame):
        nonlocal stopping
        stopping = True

    signal.signal(signal.SIGTERM, stop)
    signal.signal(signal.SIGINT, stop)
    try:
        while process.poll() is None and not stopping:
            if (session / 'stop').exists() or not session.is_dir():
                break
            heartbeat = session / 'heartbeat'
            if not heartbeat.exists() or time.time() - heartbeat.stat().st_mtime > 45:
                print('Designer heartbeat expired.', file=sys.stderr, flush=True)
                break
            try:
                request = read_json(session / 'style.json')
                number = request['revision']
                text = request['text']
                mode = request.get('mode', 'overlay')
                if mode not in ('overlay', 'base'):
                    raise ValueError('Invalid stylesheet mode.')
                if type(number) is not int or not 0 <= number <= 2**31-1 or not isinstance(text, str) or len(text) > 4_000_000:
                    raise ValueError('Invalid stylesheet request.')
                if number > revision:
                    # Unique URI per revision prevents the St stylesheet cache from reusing old contents.
                    filename = f'style-{number}.css'
                    def convert(path):
                        return path if path.startswith('/') else subprocess.check_output(['wslpath', '-a', path], text=True).strip()
                    staging = ThemeStager(extension / f'imports-{number}', request.get('drafts'), convert, relocate_css)
                    if request.get('sassRoot'):
                        text = staging.compile_sass(source, convert(request['sassRoot']), text)
                    staging.stage(text, source, target=extension / filename)
                    atomic_json(extension / 'style-ready.json', {'revision': number, 'filename': filename, 'mode': mode})
                    revision = number
                    # Remove only versions older than the last acknowledged version; a pending reader may still need newer files.
                    try:
                        applied = read_json(session / 'style-status.json').get('applied', -1)
                    except (OSError, ValueError):
                        applied = -1
                    for candidate in extension.glob('style-*.css'):
                        if int(candidate.stem.split("-")[1]) < applied:
                            try:
                                candidate.unlink()
                                shutil.rmtree(extension / f'imports-{candidate.stem.split("-")[1]}', ignore_errors=True)
                            except OSError:
                                pass
            except FileNotFoundError:
                pass
            except (OSError, ValueError, KeyError) as error:
                print(f'Stylesheet staging: {error}', file=sys.stderr, flush=True)
            time.sleep(.25)
        return process.poll() or 0
    finally:
        if process.poll() is None:
            try:
                os.killpg(process.pid, signal.SIGTERM)
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                os.killpg(process.pid, signal.SIGKILL)
                process.wait()
            except ProcessLookupError:
                pass


def cleanup_transport(session):
    """Remove transient protocol files only from an explicitly marked designer session."""
    try:
        if not re.fullmatch(r'gnome-designer-shell-[0-9a-f]{32}', session.name) or (session / 'owner').read_text() != session.name:
            return
    except OSError:
        return
    for name in ('frame.json', 'style.json', 'scene.json', 'input.json', 'extensions.json', 'layout.json', 'style-status.json', 'heartbeat', 'stop', 'owner'):
        try:
            (session / name).unlink(missing_ok=True)
        except OSError:
            pass
    for candidate in session.glob('desktop-layout-*.json'):
        if re.fullmatch(r'desktop-layout-(?:request|status)-[A-Za-z0-9._+-]+@[A-Za-z0-9._+-]+\.json', candidate.name):
            try:
                candidate.unlink()
            except OSError:
                pass
    try:
        session.rmdir()
    except OSError:
        pass


if __name__ == '__main__':
    if len(sys.argv) != 3 or not os.environ.get('GNOME_DESIGNER_PRIVATE_BUS'):
        sys.exit('Use launch-integrated.sh with source CSS and session directory.')
    transport = Path(sys.argv[2]).resolve()
    try:
        sys.exit(run(Path(sys.argv[1]).resolve(), transport))
    finally:
        cleanup_transport(transport)
