#!/usr/bin/env python3
"""Run manifest-defined native preview snapshots against explicit PNG baselines."""
import argparse
import base64
import json
import re
import select
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def load_cases(manifest):
    """Validate configuration before starting a renderer or writing baselines."""
    data = json.loads(manifest.read_text(encoding='utf-8'))
    cases = data['cases']
    if not isinstance(cases, list) or not cases:
        raise ValueError('Manifest must contain a nonempty cases list.')
    names = set()
    for case in cases:
        name = case['name']
        if not isinstance(name, str) or not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9_-]{0,79}', name) or name in names:
            raise ValueError(f'Invalid or duplicate case name: {name}')
        names.add(name)
        if type(case['toolkit']) is not int or case['toolkit'] not in (3, 4):
            raise ValueError(f'{name}: toolkit must be 3 or 4.')
        for dimension, maximum in [('width', 1800), ('height', 980)]:
            value = case.get(dimension, 400)
            if type(value) is not int or not 100 <= value <= maximum:
                raise ValueError(f'{name}: invalid {dimension}.')
        if type(case.get('scale', 1)) is not int or case.get('scale', 1) not in (1, 2):
            raise ValueError(f'{name}: scale must be 1 or 2.')
        if type(case.get('textScale', 100)) is not int or not 100 <= case.get('textScale', 100) <= 200:
            raise ValueError(f'{name}: textScale must be 100–200.')
        for flag in ('highContrast', 'requireViewport', 'rejectEllipsized', 'requireMetadata', 'requireAtspi', 'requireFocusIndicator'):
            if type(case.get(flag, False)) is not bool:
                raise ValueError(f'{name}: {flag} must be Boolean.')
        steps = case.get('focusSteps', 0)
        if type(steps) is not int or not 0 <= steps <= 40:
            raise ValueError(f'{name}: focusSteps must be 0–40.')
        names_expected = case.get('requiredAtspiNames', [])
        if not isinstance(names_expected, list) or any(not isinstance(n, str) or not n.strip() for n in names_expected):
            raise ValueError(f'{name}: invalid requiredAtspiNames.')
        if case.get('requireFocusIndicator') and not steps:
            raise ValueError(f'{name}: requireFocusIndicator requires focusSteps.')
        for key in ('requiredNameKeys', 'expectedFocusKeys'):
            values = case.get(key, [])
            if not isinstance(values, list) or any(not isinstance(value, str) or not re.fullmatch(r'n[0-9]+', value) for value in values):
                raise ValueError(f'{name}: invalid {key}.')
        if case.get('expectedFocusKeys') and not steps:
            raise ValueError(f'{name}: expectedFocusKeys requires focusSteps.')
        for key in ('fuzzPercent', 'maxChangedPercent'):
            value = case.get(key, 0)
            if type(value) not in (int, float) or not 0 <= value <= 100:
                raise ValueError(f'{name}: invalid {key}.')
        for path in [case['ui'], *case.get('styles', []), *case.get('resources', [])]:
            if not (manifest.parent / path).is_file():
                raise FileNotFoundError(f'{name}: {path}')
    return cases


def png_size(path):
    """Read dimensions directly from a PNG IHDR header."""
    with path.open('rb') as stream:
        header = stream.read(24)
    if len(header) != 24 or header[:8] != b'\x89PNG\r\n\x1a\n' or header[12:16] != b'IHDR':
        raise ValueError(f'Invalid PNG: {path}')
    return struct.unpack('>II', header[16:24])


def compare_images(baseline, actual, diff, fuzz):
    """Return changed-pixel percentage; dimension changes are always failures."""
    size = png_size(baseline)
    if size != png_size(actual):
        return None
    result = subprocess.run(['compare', '-metric', 'AE', '-fuzz', f'{fuzz}%', str(baseline), str(actual), str(diff)], capture_output=True, text=True, timeout=30)
    if result.returncode not in (0, 1):
        raise RuntimeError(result.stderr.strip() or 'ImageMagick comparison failed.')
    match = re.match(r'\s*([0-9.eE+\-]+)', result.stderr)
    if not match:
        raise RuntimeError(f'Unrecognized comparison metric: {result.stderr}')
    return 100 * float(match.group(1)) / (size[0] * size[1])


def render_case(case, folder):
    """Capture one case in a fresh native worker and Xvfb display."""
    request = {'method': 'render', 'xml': (folder / case['ui']).read_text(encoding='utf-8'),
               'styles': [{'path': str((folder / path).resolve()), 'text': (folder / path).read_text(encoding='utf-8')} for path in case.get('styles', [])],
               'resources': [str((folder / path).resolve()) for path in case.get('resources', [])],
               'width': case.get('width', 400), 'height': case.get('height', 400),
               'dark': case.get('dark', False), 'rtl': case.get('rtl', False), 'gallery': case.get('gallery', False),
               'nativeSamples': case.get('nativeSamples', False), 'state': case.get('state', 'normal'), 'matrix': case.get('matrix', False),
               'textScale': case.get('textScale', 100), 'highContrast': case.get('highContrast', False),
               'rootId': case.get('rootId'), 'adapters': case.get('adapters', {}), 'nativeControls': case.get('nativeControls', [])}
    scale = case.get('scale', 1)
    screen = '3840x2160x24' if scale == 2 else '1920x1080x24'
    command = ['xvfb-run', '-a', '-s', f'-screen 0 {screen} -nolisten tcp', 'env', 'GDK_BACKEND=x11', f'GDK_SCALE={scale}', f'ADW_DEBUG_HIGH_CONTRAST={int(case.get("highContrast", False))}',
               '/usr/bin/python3', str(ROOT / 'renderers/private_session.py'), '/usr/bin/python3', str(ROOT / 'renderers/gtk_renderer.py'), '--gtk', str(case['toolkit'])]
    # EOF must arrive only after the GLib asynchronous capture response.
    # Keep native stderr out of the JSON channel and retain diagnostic evidence.
    with tempfile.TemporaryDirectory(prefix='designer-capture-') as temp:
        diagnostic_path = Path(temp) / 'stderr.log'
        with diagnostic_path.open('wb') as diagnostic, subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=diagnostic, text=True, start_new_session=True) as worker:
            error = None
            result = None
            try:
                def exchange(payload):
                    worker.stdin.write(json.dumps(payload) + '\n')
                    worker.stdin.flush()
                    if not select.select([worker.stdout], [], [], 45)[0]:
                        raise TimeoutError('Renderer response timed out.')
                    line = worker.stdout.readline()
                    if not line:
                        raise RuntimeError('Renderer exited without returning a frame.')
                    response = json.loads(line)
                    if 'error' in response:
                        raise RuntimeError(response['error'])
                    return response['result']

                catalog = exchange({'method': 'catalog', 'nativeControls': request['nativeControls']}) if case.get('requireNativeCatalog') else None
                result = exchange(request)
                if catalog is not None:
                    result['nativeCatalog'] = [entry for entry in catalog if entry.get('nativeOrigin')]
                if case.get('requireAtspi') or case.get('requiredAtspiNames'):
                    result['atspi'] = exchange({'method': 'inspect-accessibility'})
                if case.get('focusSteps'):
                    focus = [result.get('quality', {}).get('focusKey')]
                    measurements = []
                    for _ in range(case['focusSteps']):
                        if case.get('requireFocusIndicator'):
                            probe = exchange({'method': 'probe-focus'})
                            step = probe['frame']
                            measurements.append(probe['measurement'])
                        else:
                            step = exchange({'method': 'input', 'kind': 'focus-step', 'backwards': False})
                        focus.append(step.get('quality', {}).get('focusKey'))
                    result['focusTrace'] = focus
                    result['focusMeasurements'] = measurements
            except Exception as failure:
                error = failure
            finally:
                worker.stdin.close()
                try:
                    worker.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    import os
                    import signal
                    os.killpg(worker.pid, signal.SIGKILL)
                    worker.wait()
                    if error is None:
                        error = RuntimeError('Renderer failed to exit cleanly.')
            with diagnostic_path.open('rb') as log:
                log.seek(max(0, diagnostic_path.stat().st_size - 16384))
                diagnostics = log.read().decode('utf-8', errors='replace').strip()
            if error is not None:
                raise RuntimeError(f'{error}\n{diagnostics}'.strip()) from error
            if worker.returncode != 0:
                raise RuntimeError(f'Renderer exited with status {worker.returncode}.\n{diagnostics}'.strip())
            if case.get('requireNativeCatalog'):
                result['nativeDiagnostics'] = diagnostics
            elif diagnostics:
                print(diagnostics, file=sys.stderr)
            return result


def quality_checks(case, result, size):
    """Validate explicit expectations without treating unobserved accessibility as a pass."""
    quality = result.get('quality')
    failures = []
    if quality is None:
        if any(key in case for key in ('scale', 'textScale', 'highContrast', 'requireViewport', 'rejectEllipsized', 'requireMetadata', 'requiredNameKeys', 'focusSteps', 'requireAtspi', 'requiredAtspiNames', 'requireFocusIndicator')):
            failures.append('Missing native quality metadata.')
        return failures
    for key, expected in [('scale', case.get('scale', 1)), ('textScale', case.get('textScale', 100)), ('highContrast', case.get('highContrast', False))]:
        if quality.get(key) != expected:
            failures.append(f'Native {key}: expected {expected}, got {quality.get(key)}.')
    if quality.get('baseDpi', 0) > 0 and abs(quality.get('dpi', 0) - quality['baseDpi'] * case.get('textScale', 100) / 100) > 1:
        failures.append('Native text DPI differs from the requested scale.')
    if (quality.get('pixelWidth'), quality.get('pixelHeight')) != size or size != (result['width'] * quality['scale'], result['height'] * quality['scale']):
        failures.append('Logical and physical capture dimensions disagree.')
    if case.get('requireViewport') and (result['width'], result['height']) != (case.get('width', 400), case.get('height', 400)):
        failures.append('Native logical viewport differs from the requested size.')
    widgets = {w['key']: w for w in result.get('widgets', [])}
    if case.get('requireMetadata') and not widgets:
        failures.append('No mapped widget metadata.')
    for key, widget in widgets.items():
        a = widget.get('accessibility') or {}
        if case.get('requireMetadata') and (not a or a.get('nameOrigin', '').startswith('unavailable')):
            failures.append(f'{key}: accessibility metadata unavailable.')
        if case.get('rejectEllipsized') and (a.get('ellipsized') or a.get('clipped')):
            failures.append(f'{key}: text is clipped or ellipsized.')
    for key in case.get('requiredNameKeys', []):
        a = widgets.get(key, {}).get('accessibility') or {}
        if not a.get('name', '').strip() and not any('label' in r or r == 'mnemonic-widget' for r in a.get('relations', [])):
            failures.append(f'{key}: no accessible name or source labeling hint.')
    if case.get('focusSteps') and len(result.get('focusTrace', [])) != case['focusSteps'] + 1:
        failures.append('Incomplete focus traversal.')
    if case.get('expectedFocusKeys') and not set(case['expectedFocusKeys']).issubset(set(result.get('focusTrace', []))):
        failures.append('One or more expected widget focus targets were not visited.')
    if case.get('requireAtspi') or case.get('requiredAtspiNames'):
        atspi = result.get('atspi', {})
        if atspi.get('status') != 'ok' or not atspi.get('nodes'):
            failures.append('Complete native AT-SPI tree unavailable.')
        observed = {node.get('name') for node in atspi.get('nodes', [])}
        if not set(case.get('requiredAtspiNames', [])).issubset(observed):
            failures.append('One or more expected AT-SPI names are missing.')
    if case.get('requireFocusIndicator'):
        measurements = result.get('focusMeasurements', [])
        if len(measurements) != case['focusSteps'] or any(m.get('status') != 'measured' or not m.get('meetsAreaReference') for m in measurements):
            failures.append('Focus perimeter contrast/area reference not met or unobserved.')
    return failures


def run(manifest, baselines, output, update=False):
    cases = load_cases(manifest)
    if baselines.resolve() == output.resolve():
        raise ValueError('Baseline and output directories must be separate.')
    output.mkdir(parents=True, exist_ok=True)
    if update:
        baselines.mkdir(parents=True, exist_ok=True)
    results = []
    for case in cases:
        name = case['name']
        row = {'name': name, 'status': 'error'}
        actual = output / f'{name}.png'
        baseline = baselines / f'{name}.png'
        diff = output / f'{name}.diff.png'
        try:
            diff.unlink(missing_ok=True)
            actual.unlink(missing_ok=True)
            result = render_case(case, manifest.parent)
            actual.write_bytes(base64.b64decode(result['png'], validate=True))
            size = png_size(actual)
            row['quality'] = result.get('quality')
            row['atspi'] = result.get('atspi')
            row['focusMeasurements'] = result.get('focusMeasurements', [])
            row['focusTrace'] = result.get('focusTrace', [])
            row['qualityFailures'] = quality_checks(case, result, size)
            if row['qualityFailures']:
                row['status'] = 'fail'
                raise RuntimeError('Native quality expectations were not met.')
            row['warnings'] = result.get('warnings', [])
            if row['warnings'] and not case.get('allowWarnings', False):
                raise RuntimeError('Native renderer reported warnings; inspect the report.')
            if update:
                baseline.write_bytes(actual.read_bytes())
                row['status'] = 'updated'
            elif not baseline.exists():
                row.update(status='missing-baseline', error='Run explicitly with --update to create a reviewed baseline.')
            else:
                changed = compare_images(baseline, actual, diff, case.get('fuzzPercent', 0))
                row['changedPercent'] = changed
                row['status'] = 'pass' if changed is not None and changed <= case.get('maxChangedPercent', 0) else 'fail'
                if changed is None:
                    row['error'] = 'Image dimensions changed.'
        except Exception as error:
            row['error'] = str(error)
        results.append(row)
        print(f"{row['status'].upper()} {name}", flush=True)
    (output / 'report.json').write_text(json.dumps(results, indent=2) + '\n', encoding='utf-8')
    return 0 if all(r['status'] in ('pass', 'updated') for r in results) else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('manifest', type=Path)
    parser.add_argument('--baselines', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--update', action='store_true', help='Explicitly create or replace baseline images.')
    args = parser.parse_args()
    try:
        return run(args.manifest.resolve(), args.baselines.resolve(), args.output.resolve(), args.update)
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(error, file=sys.stderr)
        return 2


if __name__ == '__main__':
    sys.exit(main())
