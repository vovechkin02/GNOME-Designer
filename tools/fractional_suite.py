#!/usr/bin/env python3
"""Qualify actual GTK4 fractional surface scale on a disposable headless Wayland compositor."""
import argparse
import base64
import json
import os
from pathlib import Path
import select
import shutil
import signal
import subprocess
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'renderers'))
from preview_quality import png_dimensions

SCALES = (1.25, 1.5, 1.75)
WIDTH, HEIGHT = 640, 480


def validate_capture(result, output, expected):
    """Check compositor, logical window, actual GDK surface and capture independently."""
    fractional = result.get('fractional') or {}
    errors = []
    if fractional.get('backend') != 'wayland' or not fractional.get('fullscreen'):
        errors.append('No fullscreen Wayland surface evidence.')
    if abs(fractional.get('surfaceScale', 0) - expected) > .01:
        errors.append('GTK did not negotiate the requested fractional surface scale.')
    if abs(output.get('scale', 0) - expected) > .01 or not output.get('active'):
        errors.append('Compositor did not activate the requested output scale.')
    if (result['width'], result['height']) != (WIDTH, HEIGHT):
        errors.append('Logical GTK viewport differs from requested size.')
    mode = output.get('current_mode') or {}
    if (mode.get('width'), mode.get('height')) != (round(WIDTH * expected), round(HEIGHT * expected)):
        errors.append('Compositor physical mode differs from requested scale.')
    if (output.get('rect', {}).get('width'), output.get('rect', {}).get('height')) != (WIDTH, HEIGHT):
        errors.append('Compositor logical viewport differs from requested size.')
    if png_dimensions(base64.b64decode(result['png'], validate=True)) != (round(WIDTH * expected), round(HEIGHT * expected)):
        errors.append('Physical screenshot dimensions differ from requested scale.')
    if not result.get('widgets'):
        errors.append('No native widget metadata.')
    if result.get('warnings'):
        errors.extend(result['warnings'])
    return errors


def stop(process):
    if process is None:
        return
    try:
        os.killpg(process.pid, signal.SIGTERM)
    except ProcessLookupError:
        pass
    try:
        process.wait(timeout=3)
    except subprocess.TimeoutExpired:
        os.killpg(process.pid, signal.SIGKILL)
        process.wait()


def run_case(ui, styles, scale, destination):
    """Start a private compositor and renderer with no access to the host display."""
    with tempfile.TemporaryDirectory(prefix='designer-wayland-') as temp:
        folder = Path(temp)
        config = folder / 'sway.conf'
        config.write_text(f'output HEADLESS-1 mode --custom {round(WIDTH*scale)}x{round(HEIGHT*scale)} scale {scale}\ndefault_border none\nfont monospace 10\n', encoding='utf-8')
        env = dict(os.environ, XDG_RUNTIME_DIR=temp, WLR_BACKENDS='headless', WLR_HEADLESS_OUTPUTS='1',
                   WLR_LIBINPUT_NO_DEVICES='1', WLR_RENDERER='pixman', GDK_BACKEND='wayland',
                   GNOME_DESIGNER_WAYLAND_QUALIFICATION='1', GTK_A11Y='none', GSK_RENDERER='cairo')
        for name in ('DISPLAY', 'WAYLAND_DISPLAY', 'WAYLAND_SOCKET', 'SWAYSOCK', 'GDK_SCALE', 'GDK_DPI_SCALE', 'AT_SPI_BUS_ADDRESS', 'WLR_DRM_DEVICES'):
            env.pop(name, None)
        compositor = worker = None
        log = destination / f'scale-{scale}.log'
        with log.open('wb') as diagnostics:
            try:
                compositor = subprocess.Popen(['sway', '-c', str(config)], env=env, stdout=diagnostics, stderr=diagnostics, start_new_session=True)
                deadline = time.monotonic() + 10
                while time.monotonic() < deadline:
                    if compositor.poll() is not None:
                        raise RuntimeError('Headless compositor exited; inspect log.')
                    sockets = list(folder.glob('sway-ipc.*.sock'))
                    displays = [p for p in folder.glob('wayland-*') if p.is_socket()]
                    if sockets and displays:
                        env['SWAYSOCK'], env['WAYLAND_DISPLAY'] = str(sockets[0]), displays[0].name
                        break
                    time.sleep(.1)
                else:
                    raise TimeoutError('Headless compositor sockets unavailable.')
                outputs = json.loads(subprocess.check_output(['swaymsg', '-t', 'get_outputs', '-r'], env=env, timeout=5))
                output = next(o for o in outputs if o['name'] == 'HEADLESS-1')
                worker = subprocess.Popen(['/usr/bin/python3', str(ROOT / 'renderers/gtk_renderer.py'), '--gtk', '4'],
                                          env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=diagnostics, text=True, start_new_session=True)
                payload = {'method': 'render', 'xml': ui.read_text(encoding='utf-8'), 'width': WIDTH, 'height': HEIGHT,
                           'styles': [{'path': str(p.resolve()), 'text': p.read_text(encoding='utf-8')} for p in styles]}
                worker.stdin.write(json.dumps(payload) + '\n')
                worker.stdin.flush()
                if not select.select([worker.stdout], [], [], 45)[0]:
                    raise TimeoutError('Wayland worker response timed out.')
                response = json.loads(worker.stdout.readline())
                if 'error' in response:
                    raise RuntimeError(response['error'])
                result = response['result']
                (destination / f'scale-{scale}.png').write_bytes(base64.b64decode(result['png'], validate=True))
                errors = validate_capture(result, output, scale)
                return {'scale': scale, 'status': 'fail' if errors else 'pass', 'errors': errors,
                        'fractional': result.get('fractional'), 'quality': result.get('quality'), 'output': output}
            finally:
                stop(worker)
                stop(compositor)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('ui', type=Path)
    parser.add_argument('--style', type=Path, action='append', default=[])
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    if any(args.output.iterdir()):
        parser.error('Choose a new or empty output folder.')
    missing = [name for name in ('sway', 'swaymsg', 'grim') if not shutil.which(name)]
    rows = []
    for scale in SCALES:
        try:
            if missing:
                raise RuntimeError('Missing optional dependencies: ' + ', '.join(missing))
            if os.geteuid() == 0:
                raise RuntimeError('Run as an ordinary WSL user, not root.')
            row = run_case(args.ui, args.style, scale, args.output)
        except Exception as error:
            row = {'scale': scale, 'status': 'unavailable', 'errors': [str(error)]}
        rows.append(row)
        print(f'{scale}: {row["status"]}', flush=True)
    (args.output / 'report.json').write_text(json.dumps(rows, indent=2) + '\n', encoding='utf-8')
    return 0 if all(row['status'] == 'pass' for row in rows) else 1


if __name__ == '__main__':
    sys.exit(main())
