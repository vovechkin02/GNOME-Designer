#!/usr/bin/env python3
"""Compile explicitly trusted, repository-local GResource manifests into disposable bundles."""
import argparse
import json
import os
from pathlib import Path, PurePosixPath
import subprocess
import tempfile
import xml.etree.ElementTree as ET


def local(root, name):
    if not isinstance(name, str) or not name or '\\' in name or ':' in name:
        raise ValueError(f'Invalid local path: {name!r}')
    relative = PurePosixPath(name)
    if relative.is_absolute() or '..' in relative.parts:
        raise ValueError(f'Path escapes repository: {name}')
    candidate = root
    for part in relative.parts:
        candidate = candidate / part
        if candidate.is_symlink():
            raise ValueError(f'Symbolic link not allowed: {candidate}')
    return candidate


def compile_project(root, manifests, output, compiler='glib-compile-resources'):
    """Validate all manifests, then compile to a new generation; never touch project files."""
    root = Path(root).resolve(strict=True)
    output = Path(output).resolve(strict=True)
    if output == root or root in output.parents:
        raise ValueError('Bundle cache must be outside the repository.')
    jobs, seen = [], set()
    for spec in manifests:
        manifest = local(root, spec['manifest'])
        directories = list(dict.fromkeys(local(root, item) for item in spec['sourceDirectories']))
        if not directories or not all(d.is_dir() for d in directories):
            raise ValueError('Missing source directory.')
        content = manifest.read_bytes()
        text = content.decode("utf-8-sig")
        if "<!DOCTYPE" in text.upper() or "<!ENTITY" in text.upper():
            raise ValueError("DTD and entities are not allowed in resource manifests.")
        document = ET.fromstring(content)
        if document.tag != 'gresources':
            raise ValueError('Expected gresources root.')
        for group in document:
            if group.tag != 'gresource':
                raise ValueError('Unsupported manifest element.')
            prefix = group.get('prefix', '/')
            if not prefix.startswith('/') or any(p in ('.', '..') for p in prefix.split('/')):
                raise ValueError('Invalid prefix.')
            for entry in group:
                if entry.tag != 'file' or len(entry):
                    raise ValueError('Unsupported file entry.')
                name = (entry.text or '').strip()
                alias = entry.get('alias', name)
                if not alias or alias.startswith("/") or "\\" in alias or ":" in alias or any(p in ("", ".", "..") for p in alias.split("/")):
                    raise ValueError("Invalid resource alias.")
                # Validate before joining with the source directory, including absolute paths.
                local(root, name)
                candidates = list(dict.fromkeys(local(root, (d.relative_to(root) / name).as_posix()) for d in directories))
                matches = [p for p in candidates if p.is_file()]
                if len(matches) != 1:
                    raise ValueError(f'{manifest}: {name}: missing or ambiguous source')
                uri = prefix.rstrip('/') + '/' + alias
                if uri in seen:
                    raise ValueError(f'Duplicate resource URI: {uri}')
                seen.add(uri)
                allowed = {'xml-stripblanks', 'json-stripblanks', 'to-pixdata'}
                if set(filter(None, entry.get('preprocess', '').split(','))) - allowed:
                    raise ValueError('Unsupported preprocessing operation.')
        jobs.append((manifest, directories, content))
    with tempfile.TemporaryDirectory(prefix='build-', dir=output) as stage:
        staged = Path(stage)
        for index, (manifest, directories, content) in enumerate(jobs):
            snapshot = staged / str(index) / manifest.name
            snapshot.parent.mkdir()
            snapshot.write_bytes(content)
            args = [compiler, str(snapshot), '--target', str(staged / f'{index}.gresource')]
            args += [f'--sourcedir={directory}' for directory in directories]
            try:
                subprocess.run(args, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=30, cwd=root)
            except subprocess.CalledProcessError as error:
                raise subprocess.CalledProcessError(error.returncode, error.cmd, error.stdout, f"{manifest}: {error.stderr}") from error
            if not (staged / f"{index}.gresource").is_file():
                raise ValueError(f"Compiler did not produce a bundle: {manifest}")
        # Caller supplies a fresh generation directory. Only publish after all jobs succeeded.
        targets = [output / f'{i}.gresource' for i in range(len(jobs))]
        if any(p.exists() for p in targets):
            raise ValueError('Output generation is not empty.')
        for target in targets:
            os.replace(staged / target.name, target)
        return [p.name for p in targets]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('request')
    parser.add_argument('root')
    parser.add_argument('output')
    args = parser.parse_args()
    with open(args.request, encoding='utf-8-sig') as stream:
        request = json.load(stream)
    print(json.dumps(compile_project(args.root, request, args.output)))


if __name__ == '__main__':
    main()
