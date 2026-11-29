#!/usr/bin/env python3
"""Check GNOME-Designer project boundaries and stable source organization."""
import ast
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def check(root):
    """Return actionable violations; do not mutate the repository."""
    errors = []
    src = root / 'src'
    core = src / 'GnomeDesigner.Core'
    winforms = src / 'GnomeDesigner.WinForms'
    core_project = core / 'GnomeDesigner.Core.csproj'
    windows_project = winforms / 'GnomeDesigner.WinForms.csproj'
    expected = {core_project: set(), windows_project: {core_project}}
    for project, references in expected.items():
        try:
            actual = {(project.parent / item.attrib['Include']).resolve() for item in ET.parse(project).iter('ProjectReference')}
            if actual != {path.resolve() for path in references}:
                errors.append(f'{project.name}: unexpected project dependencies: {sorted(map(str, actual))}')
        except (OSError, ET.ParseError, KeyError) as error:
            errors.append(f'{project.name}: {error}')
    for folder, namespace in ((core, 'GnomeDesigner.Core'), (winforms, 'GnomeDesigner.WinForms')):
        for file in sorted(folder.rglob('*.cs')):
            if any(part in ('bin', 'obj') for part in file.relative_to(folder).parts):
                continue
            relative = file.relative_to(root)
            text = file.read_text(encoding='utf-8-sig')
            if file.parent == folder and not (folder == winforms and file.name == 'Program.cs'):
                errors.append(f'{relative}: place source in a feature folder')
            if not re.search(rf'^namespace {re.escape(namespace)}\s*;', text, re.M):
                errors.append(f'{relative}: preserve the project namespace')
            if folder == core and re.search(r'^using\s+(?:GnomeDesigner\.WinForms|System\.Windows\.Forms)\b', text, re.M):
                errors.append(f'{relative}: core must not depend on WinForms')
            if file.name != 'WslProcessFactory.cs' and re.search(r'new\s+ProcessStartInfo\s*\(\s*"wsl\.exe"', text):
                errors.append(f'{relative}: construct WSL processes through WslProcessFactory')
            if re.search(r'_\s*=\s*[^;\n]*\.DisposeAsync\s*\(', text):
                errors.append(f'{relative}: await or explicitly track asynchronous disposal')
            if 'ThemeTokenGraph.PathComparer' in text:
                errors.append(f'{relative}: use SourcePaths.Comparer instead of coupling to tokens')
    for name in ('renderer_protocol.py', 'widget_catalog.py', 'native_style_inspector.py'):
        path = root / 'renderers' / name
        try:
            tree = ast.parse(path.read_text(encoding='utf-8'))
            for node in ast.walk(tree):
                imports = [alias.name for alias in node.names] if isinstance(node, ast.Import) else [node.module or ''] if isinstance(node, ast.ImportFrom) else []
                if any(value == 'gi' or value.startswith('gi.') or value == 'gtk_renderer' for value in imports):
                    errors.append(f'{path.relative_to(root)}: inject runtime toolkit dependencies rather than importing the entry point or GI')
        except (OSError, SyntaxError) as error:
            errors.append(f'{path.relative_to(root)}: {error}')
    return errors


def main():
    """Print a deterministic report and return a CI-compatible status."""
    errors = check(ROOT)
    for error in errors:
        print(error, file=sys.stderr)
    if errors:
        print(f'Architecture: {len(errors)} violation(s).', file=sys.stderr)
        return 1
    print('Architecture checks passed (project references, feature folders, namespaces, WSL factory, path policy and renderer dependency direction).')
    return 0


if __name__ == '__main__':
    sys.exit(main())
