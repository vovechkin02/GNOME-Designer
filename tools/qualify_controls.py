#!/usr/bin/env python3
"""Qualify opt-in native Majoris visual controls with isolated GTK4 captures."""
import argparse
import base64
import json
import sys
from pathlib import Path

from visual_suite import render_case, png_size, quality_checks

ROOT = Path(__file__).resolve().parents[1]
FIXTURES = ROOT / 'samples' / 'majoris-controls'
CATALOG_PROPERTIES = {
    'ImageKitView': {'fit-mode': True, 'allow-zoom': True, 'image-width': False},
    'MediaKitView': {'session': True}, 'MediaKitControls': {'session': True},
    'MajorisUiToolbar': {'compact': True, 'divider': True},
    'MajorisUiToolbarGroup': {'visible': True},
}
PROFILES = {
    'image': ('ImageKitGtk', {'ImageKitView': {'state': 'ready', 'image-width': '160', 'image-height': '96', 'fit-mode': 'contain'}}),
    'media': ('MediaKitGtk', {'MediaKitView': {'session': 'none'}, 'MediaKitControls': {'session': 'none'}}),
    'toolbar': ('MajorisUi', {'MajorisUiToolbar': {'compact': 'true', 'divider': 'true'}, 'MajorisUiToolbarGroup': {'visible': 'true'}}),
}


def control_checks(profile, result):
    """Require real GTypes, mapped allocations, expected values and native origin."""
    namespace, expected = PROFILES[profile]
    failures = []
    catalog = {entry['name']: entry for entry in result.get('nativeCatalog', [])}
    for kind, values in expected.items():
        entry = catalog.get(kind, {})
        if not entry.get('nativeOrigin', '').startswith(namespace + '.'):
            failures.append(f'{kind}: missing native catalog provenance.')
        properties = {prop['name']: prop for prop in entry.get('properties', [])}
        for name, writable in CATALOG_PROPERTIES[kind].items():
            if properties.get(name, {}).get('writable') is not writable:
                failures.append(f'{kind}.{name}: native property metadata missing or unexpected mutability.')
        candidates = [w for w in result.get('widgets', []) if w.get('type') == kind]
        if not candidates:
            failures.append(f'{kind}: no mapped native widget.')
            continue
        for widget in candidates:
            if not widget.get('nativeOrigin', '').startswith(namespace + '.'):
                failures.append(f'{kind}: missing native registration provenance.')
            if widget.get('width', 0) <= 0 or widget.get('height', 0) <= 0:
                failures.append(f'{kind}: no positive allocation.')
            for name, value in values.items():
                if widget.get('nativeValues', {}).get(name) != value:
                    failures.append(f'{kind}.{name}: expected {value}, got {widget.get("nativeValues", {}).get(name)}.')
    if any('Preview adapter:' in warning for warning in result.get('warnings', [])):
        failures.append('A substitution was used; native qualification cannot pass.')
    return failures


def run(output, profiles, light=None, dark=None):
    """Capture each profile independently at light, dark and HiDPI; continue after errors."""
    manifest = json.loads((FIXTURES / 'native-controls.json').read_text())
    output.mkdir(parents=True, exist_ok=False)
    results = []
    for profile in profiles:
        namespace, _ = PROFILES[profile]
        entries = [entry for entry in manifest if entry['namespace'] == namespace]
        for variant, is_dark, scale in [('light', False, 1), ('dark', True, 1), ('hidpi', False, 2)]:
            name = f'{profile}-{variant}'
            stylesheet = dark if is_dark else light
            case = {'name': name, 'toolkit': 4, 'ui': profile + '.ui', 'width': 640, 'height': 360,
                    'scale': scale, 'requireViewport': True, 'dark': is_dark, 'gallery': True, 'nativeControls': entries, 'requireNativeCatalog': True,
                    'styles': [str(stylesheet)] if stylesheet else []}
            row = {'name': name, 'status': 'error', 'styles': case['styles']}
            try:
                result = render_case(case, FIXTURES)
                path = output / (name + '.png')
                path.write_bytes(base64.b64decode(result['png'], validate=True))
                row['quality'] = result.get('quality')
                row['catalog'] = result.get('nativeCatalog', [])
                row['widgets'] = [w for w in result.get('widgets', []) if w.get('nativeOrigin')]
                row['warnings'] = result.get('warnings', [])
                row['nativeDiagnostics'] = result.get('nativeDiagnostics', '')
                row['failures'] = control_checks(profile, result) + quality_checks(case, result, png_size(path))
                if any(marker in row['nativeDiagnostics'].upper() for marker in ('-CRITICAL', 'SEGMENTATION FAULT', '-ERROR **')):
                    row['failures'].append('Native GTK/GObject critical diagnostic detected.')
                if row['warnings']:
                    row['failures'].append('Native renderer reported warnings.')
                row['status'] = 'fail' if row['failures'] else 'pass'
            except Exception as error:
                row['error'] = str(error)
            results.append(row)
            print(f'{row["status"].upper()} {name}', flush=True)
    report = {'scope': 'Native widget construction, visual samples, geometry and scale; not codec, HDR or playback qualification.',
              'theme': 'explicit stylesheets' if light or dark else 'runtime default GTK/libadwaita', 'cases': results}
    (output / 'report.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    return 0 if all(row['status'] == 'pass' for row in results) else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True, help='New output folder; must not already exist.')
    parser.add_argument('--profile', choices=PROFILES, action='append')
    parser.add_argument('--light-css', type=Path)
    parser.add_argument('--dark-css', type=Path)
    args = parser.parse_args()
    try:
        if bool(args.light_css) != bool(args.dark_css):
            raise ValueError('Supply both light and dark CSS, or neither.')
        styles = [p.resolve(strict=True) if p else None for p in (args.light_css, args.dark_css)]
        return run(args.output.resolve(), list(dict.fromkeys(args.profile or PROFILES)), *styles)
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 2


if __name__ == '__main__':
    sys.exit(main())
