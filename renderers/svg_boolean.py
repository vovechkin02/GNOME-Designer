#!/usr/bin/env python3
"""Run a geometry-only SVG Boolean job with Inkscape in a disposable directory."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

SVG = '{http://www.w3.org/2000/svg}'
OPERATIONS = ('union', 'difference', 'intersection', 'exclusion')


def combine(source, operation):
    """Accept only the two synthetic operands; never load the original asset."""
    if operation not in OPERATIONS:
        raise ValueError('Unsupported Boolean operation')
    if len(source) > 2_000_000 or '<!' in source or '<?' in source:
        raise ValueError('Unsupported or oversized geometry input')
    root = ET.fromstring(source)
    if root.tag != SVG + 'svg' or set(root.attrib) - {'width', 'height', 'viewBox'}:
        raise ValueError('Expected a synthetic SVG root')
    if len(root) != 2 or [p.get('id') for p in root] != ['operand-a', 'operand-b']:
        raise ValueError('Expected two ordered operands')
    for node in root:
        if (node.tag != SVG + 'path' or len(node) or not node.get('d') or
                set(node.attrib) - {'id', 'd', 'fill-rule', 'transform'}):
            raise ValueError('Only explicit path geometry is accepted')
    executable = shutil.which('inkscape')
    if not executable:
        raise RuntimeError('Install Inkscape in the selected WSL distribution.')
    with tempfile.TemporaryDirectory(prefix='gnome-designer-boolean-') as folder:
        directory = Path(folder)
        input_path = directory / 'input.svg'
        output_path = directory / 'output.svg'
        input_path.write_text(source, encoding='utf-8')
        env = dict(os.environ, INKSCAPE_PROFILE_DIR=str(directory / 'profile'))
        actions = f'select-by-id:operand-a,operand-b;path-{operation};export-filename:{output_path};export-do'
        completed = subprocess.run([executable, str(input_path), '--batch-process', '--actions=' + actions],
                                   env=env, capture_output=True, text=True, timeout=30, check=True)
        if not output_path.is_file() or output_path.stat().st_size > 8_000_000:
            raise RuntimeError('Inkscape did not return a bounded SVG result: ' + completed.stderr[-500:])
        result = ET.parse(output_path).getroot()
        paths = result.findall(SVG + 'path')
        if len(paths) > 1 or any(node.tag.startswith(SVG) and node.tag not in
                                {SVG + n for n in ('path', 'defs', 'metadata', 'title', 'desc')} for node in result):
            raise RuntimeError('Inkscape returned unexpected geometry')
        # Return only geometry and fill rule, not Inkscape metadata or resource references.
        clean = ET.Element(SVG + 'svg')
        for path in paths:
            if path.get('d') is None:
                raise RuntimeError('Missing path geometry')
            attrs = {k: v for k, v in path.attrib.items() if k in ('d', 'transform', 'fill-rule')}
            for declaration in path.get('style', '').split(';'):
                name, _, value = declaration.partition(':')
                if name.strip() == 'fill-rule':
                    attrs['fill-rule'] = value.strip()
            ET.SubElement(clean, SVG + 'path', attrs)
        return ET.tostring(clean, encoding='unicode')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('operation', choices=OPERATIONS)
    parser.add_argument('input', type=Path)
    args = parser.parse_args()
    print(combine(args.input.read_text(encoding='utf-8'), args.operation))


if __name__ == '__main__':
    main()
