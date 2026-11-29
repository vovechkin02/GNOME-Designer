"""Source-preserving staging for disposable native GTK and Shell theme previews."""
import os
import re
import shutil
import subprocess
from pathlib import Path
from urllib.parse import unquote, urlsplit

from css_staging import stage_css

# Consume complete import tokens before ordinary strings and URL expressions.
IMPORTS = re.compile(
    r'/\*[\s\S]*?\*/|(?P<import>@import\s+(?:url\(\s*(?P<uq>["\']?)(?P<url>[^)"\'\n]+)(?P=uq)\s*\)|(?P<q>["\'])(?P<quoted>[^"\'\n]+)(?P=q)))'
    r'|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'', re.DOTALL)


def theme_names(toolkit, data_dirs, home):
    """Discover installed GTK theme directories without loading third-party code."""
    names = {'Adwaita', 'HighContrast'}
    for folder in [Path(home) / '.themes', *(Path(d) / 'themes' for d in data_dirs)]:
        if not folder.is_dir():
            continue
        for theme in folder.iterdir():
            if (theme / f'gtk-{toolkit}.0' / 'gtk.css').is_file():
                names.add(theme.name)
    return sorted(names, key=str.casefold)


class ThemeStager:
    """Stage local imports recursively with original source paths and bounded traversal."""

    def __init__(self, directory, drafts=None, convert=lambda path: path, relocate=None):
        self.directory = Path(directory)
        self.directory.mkdir(parents=True, exist_ok=True)
        self.convert = convert
        self.relocate = relocate or (lambda text, source: stage_css(text, source.parent))
        self.drafts = {}
        self.source_paths = {}
        self.cache = {}
        self.visits = 0
        self.characters = 0
        for path, text in (drafts or {}).items():
            self.drafts[Path(convert(path)).resolve()] = (path, text)

    def read(self, source):
        """Use the current editor snapshot in preference to a saved file."""
        return self.drafts[source][1] if source in self.drafts else source.read_text(encoding='utf-8-sig')

    @staticmethod
    def local_import(value, folder):
        """Recognize plain local relative, absolute and file-URI imports."""
        value = value.strip()
        if not value or '\\' in value or '#' in value or '?' in value:
            return None
        parts = urlsplit(value)
        if parts.scheme and (parts.scheme != 'file' or parts.netloc not in ('', 'localhost')):
            return None
        return (folder / unquote(parts.path)).resolve()

    def stage(self, text, source=None, label=None, chain=(), target=None):
        """Write a staged stylesheet, preserving imported source line numbering."""
        source = Path(source).resolve() if source else None
        if source is not None and source in chain:
            raise ValueError('Cyclic CSS import: ' + ' -> '.join(map(str, (*chain, source))))
        self.visits += 1
        self.characters += len(text)
        if self.visits > 512 or len(chain) > 32 or self.characters > 16_000_000:
            raise ValueError('Theme import staging limit exceeded.')
        target = Path(target) if target else self.directory / f'css-{self.visits}.css'
        folder = source.parent if source else None

        def replace(match):
            if not match.group('import') or folder is None:
                return match.group(0)
            value = match.group('url') or match.group('quoted')
            imported = self.local_import(value, folder)
            if imported is None:
                return match.group(0)
            if imported.suffix.lower() != '.css':
                raise ValueError(f'Unsupported CSS import: {imported}')
            if imported in (*chain, source):
                raise ValueError('Cyclic CSS import: ' + str(imported))
            child = self.cache.get(imported)
            if child is None:
                child = self.stage(self.read(imported), imported, chain=(*chain, source))
                self.cache[imported] = child
            return '@import url("' + child.as_uri() + '")' + '\n' * match.group(0).count('\n')

        staged = IMPORTS.sub(replace, text)
        if folder is not None:
            staged = self.relocate(staged, source)
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(staged, encoding='utf-8')
        self.source_paths[str(target)] = label or (self.drafts.get(source, (str(source), ''))[0] if source else 'Unsaved stylesheet')
        return target

    def compile_sass(self, source, root, text):
        """Compile a bounded local snapshot tree; never execute Meson or write project files."""
        source, root = Path(source).resolve(), Path(root).resolve()
        relative = source.relative_to(root)
        mirror = self.directory / f'sass-{self.visits}'
        mirror.mkdir(parents=True, exist_ok=True)
        count = size = 0
        for folder, dirs, files in os.walk(root, followlinks=False):
            dirs[:] = [d for d in dirs if not d.startswith('.') and d not in ('build', 'bin', 'obj', 'node_modules') and not d.startswith('build-') and not (Path(folder) / d).is_symlink()]
            for name in files:
                path = Path(folder) / name
                if path.is_symlink() or path.suffix.lower() not in ('.scss', '.sass', '.css'):
                    continue
                value = text if path == source else self.read(path)
                count += 1
                size += len(value)
                if count > 2048 or size > 16_000_000:
                    raise ValueError('Sass snapshot tree exceeds staging limits.')
                dest = mirror / path.relative_to(root)
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_text(value, encoding='utf-8')
        for path, (_, value) in self.drafts.items():
            if path.is_relative_to(root) and path.suffix.lower() in ('.scss', '.sass', '.css') and not (mirror / path.relative_to(root)).exists():
                count += 1
                size += len(value)
                if count > 2048 or size > 16_000_000:
                    raise ValueError('Sass snapshot tree exceeds staging limits.')
                dest = mirror / path.relative_to(root)
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_text(value, encoding='utf-8')
        entry = mirror / relative
        entry.parent.mkdir(parents=True, exist_ok=True)
        entry.write_text(text, encoding='utf-8')
        compiler = shutil.which('sassc')
        if not compiler:
            raise ValueError('Install sassc in the preview distribution for live Sass compilation.')
        command = [compiler, '-I', str(mirror)]
        if source.suffix.lower() == '.sass':
            command.append('-a')
        try:
            result = subprocess.run([*command, str(entry)], cwd=entry.parent, capture_output=True, text=True, timeout=15)
        except subprocess.TimeoutExpired as error:
            raise ValueError('Sass compilation timed out.') from error
        if result.returncode:
            raise ValueError('Sass compilation failed: ' + result.stderr.strip()[:4000])
        if len(result.stdout) > 4_000_000:
            raise ValueError('Compiled Sass exceeds preview limit.')
        return result.stdout
