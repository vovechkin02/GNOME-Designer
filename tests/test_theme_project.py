#!/usr/bin/env python3
"""Independent theme package staging and compiler boundary tests."""
import pathlib
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'renderers'))
from theme_project import ThemeStager, theme_names


class ThemeProjectTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = pathlib.Path(self.temp.name) / 'theme'
        self.root.mkdir()
        self.staged = pathlib.Path(self.temp.name) / 'preview'

    def test_nested_drafts_and_asset_origin(self):
        (self.root / 'nested').mkdir()
        entry = self.root / 'gtk.css'
        child = self.root / 'nested/base.css'
        leaf = self.root / 'nested/colors.css'
        child.write_text('@import url(colors.css);\nbutton { background-image: url("asset.svg"); }')
        leaf.write_text('button { color: red; }')
        text = '@import "nested/base.css";'
        stager = ThemeStager(self.staged, {str(leaf): 'button { color: blue; }'})
        target = stager.stage(text, entry)
        self.assertIn('file:', target.read_text())
        self.assertIn('color: blue', ''.join(p.read_text() for p in self.staged.glob('*.css')))
        self.assertIn((child.parent / 'asset.svg').as_uri(), ''.join(p.read_text() for p in self.staged.glob('*.css')))
        self.assertEqual(leaf.read_text(), 'button { color: red; }')
        self.assertIn(str(leaf), stager.source_paths.values())

    def test_cycle_rejected(self):
        a = self.root / 'a.css'
        b = self.root / 'b.css'
        a.write_text('@import "b.css";')
        b.write_text('@import "a.css";')
        with self.assertRaisesRegex(ValueError, 'Cyclic'):
            ThemeStager(self.staged).stage(a.read_text(), a)

    def test_missing_import_rejected(self):
        with self.assertRaises(FileNotFoundError):
            ThemeStager(self.staged).stage('@import url("absent.css");', self.root / 'a.css')

    def test_comments_and_strings_preserved(self):
        text = '/* @import "missing.css"; */\nbutton { font-family: "@import missing.css"; }'
        self.assertEqual(ThemeStager(self.staged).stage(text, self.root / 'a.css').read_text(), text)

    def test_repeated_import_keeps_order_and_reuses_file(self):
        child = self.root / 'common.css'
        child.write_text('button {color: red;}')
        target = ThemeStager(self.staged).stage('@import "common.css";\n@import url(common.css);', self.root / 'gtk.css')
        lines = target.read_text().splitlines()
        self.assertEqual(lines[0], lines[1])
        self.assertEqual(len(list(self.staged.glob('*.css'))), 2)

    def test_theme_discovery_toolkit_specific(self):
        for name, version in [('Only3', 3), ('Only4', 4)]:
            path = self.root / 'themes' / name / f'gtk-{version}.0'
            path.mkdir(parents=True)
            (path / 'gtk.css').touch()
        self.assertIn('Only3', theme_names(3, [self.root], self.root))
        self.assertNotIn('Only4', theme_names(3, [self.root], self.root))
        self.assertIn('Only4', theme_names(4, [self.root], self.root))

    def test_sass_snapshot_and_source_unchanged(self):
        entry = self.root / 'gtk.scss'
        entry.write_text('@import "tokens"; button {color: $accent;}')
        partial = self.root / '_tokens.scss'
        partial.write_text('$accent: red;')
        stager = ThemeStager(self.staged, {str(partial): '$accent: blue;'})
        def compile(args, **kwargs):
            path = pathlib.Path(args[-1])
            self.assertEqual((path.parent / '_tokens.scss').read_text(), '$accent: blue;')
            self.assertEqual(path.read_text(), entry.read_text())
            self.assertNotEqual(path, entry)
            return type('Completed', (), {'returncode': 0, 'stdout': 'button {color: blue;}', 'stderr': ''})()
        with patch('theme_project.shutil.which', return_value='/fake/sassc'), patch('theme_project.subprocess.run', side_effect=compile):
            self.assertIn('blue', stager.compile_sass(entry, self.root, entry.read_text()))
        self.assertEqual(partial.read_text(), '$accent: red;')

    def test_real_sassc_when_installed(self):
        import shutil
        if not shutil.which('sassc'):
            self.skipTest('sassc is not installed')
        entry = self.root / 'gtk.scss'
        partial = self.root / '_tokens.scss'
        partial.write_text('$accent: red;')
        css = ThemeStager(self.staged, {str(partial): '$accent: blue;'}).compile_sass(entry, self.root, '@import "tokens"; button {color: $accent;}')
        self.assertIn('blue', css)
        self.assertEqual(partial.read_text(), '$accent: red;')


if __name__ == '__main__':
    unittest.main()
