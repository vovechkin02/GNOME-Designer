#!/usr/bin/env python3
"""Independent project resource compilation and preview asset tests."""
import ctypes.util
import os
from pathlib import Path
import shutil
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'renderers'))
from project_resources import compile_project, local
from project_assets import PreviewAssets


class ProjectResourcesTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.base = Path(self.temp.name)
        self.root = self.base / 'repo'; self.root.mkdir()
        self.out = self.base / 'out'; self.out.mkdir()
        (self.root / 'data').mkdir()
        (self.root / 'data' / 'a.txt').write_text('sample')
        self.manifest = self.root / 'a.gresource.xml'
        self.manifest.write_text('<gresources><gresource prefix="/app"><file alias="sample">a.txt</file></gresource></gresources>')
        self.spec = {'manifest': self.manifest.name, 'sourceDirectories': ['data']}
        self.compiler = self.base / 'compiler'
        self.compiler.write_text('#!/usr/bin/env python3\nimport pathlib,sys\npathlib.Path(sys.argv[sys.argv.index("--target")+1]).write_bytes(b"test-bundle")\n')
        self.compiler.chmod(0o755)

    def test_generation(self):
        before = self.manifest.read_bytes()
        self.assertEqual(compile_project(self.root, [self.spec], self.out, str(self.compiler)), ['0.gresource'])
        self.assertEqual((self.out / '0.gresource').read_bytes(), b'test-bundle')
        self.assertEqual(self.manifest.read_bytes(), before)
        self.assertEqual((self.root / 'data' / 'a.txt').read_text(), 'sample')

    def test_missing_ambiguous(self):
        (self.root / 'a.txt').write_text('ambiguous')
        with self.assertRaisesRegex(ValueError, 'ambiguous'):
            compile_project(self.root, [dict(self.spec, sourceDirectories=['data', '.'])], self.out, str(self.compiler))
        (self.root / 'data' / 'a.txt').unlink()
        with self.assertRaisesRegex(ValueError, 'missing'):
            compile_project(self.root, [self.spec], self.out, str(self.compiler))
        self.assertEqual(list(self.out.iterdir()), [])

    def test_duplicate_uri(self):
        with self.assertRaisesRegex(ValueError, 'Duplicate'):
            compile_project(self.root, [self.spec, self.spec], self.out, str(self.compiler))
        self.assertEqual(list(self.out.iterdir()), [])

    def test_traversal_and_link(self):
        for value in ('../external', '/tmp/external', 'C:/external', 'a\\b'):
            with self.assertRaises(ValueError): local(self.root, value)
        (self.root / 'outside').symlink_to(self.base, target_is_directory=True)
        with self.assertRaises(ValueError): local(self.root, 'outside/file')
        self.manifest.write_text('<gresources><gresource prefix="/app"><file>../a.txt</file></gresource></gresources>')
        with self.assertRaises(ValueError): compile_project(self.root, [self.spec], self.out, str(self.compiler))

    def test_failed_generation_does_not_publish(self):
        other = self.root / 'b.gresource.xml'
        other.write_text(self.manifest.read_text().replace('/app', '/other'))
        self.compiler.write_text('#!/usr/bin/env python3\nimport pathlib,sys\nif sys.argv[1].endswith("b.gresource.xml"): sys.exit(3)\npathlib.Path(sys.argv[sys.argv.index("--target")+1]).write_bytes(b"test")\n')
        import subprocess
        with self.assertRaises(subprocess.CalledProcessError):
            compile_project(self.root, [self.spec, dict(self.spec, manifest=other.name)], self.out, str(self.compiler))
        self.assertEqual(list(self.out.iterdir()), [])

    def test_no_overwrite(self):
        (self.out / '0.gresource').write_bytes(b'old')
        with self.assertRaisesRegex(ValueError, 'not empty'):
            compile_project(self.root, [self.spec], self.out, str(self.compiler))
        self.assertEqual((self.out / '0.gresource').read_bytes(), b'old')

    @unittest.skipUnless(shutil.which('glib-compile-resources') and shutil.which('gresource'), 'GLib resource CLI tools unavailable')
    def test_native_bundle(self):
        import subprocess
        compile_project(self.root, [self.spec], self.out)
        actual = subprocess.check_output(['gresource', 'extract', str(self.out / '0.gresource'), '/app/sample'])
        self.assertEqual(actual, b'sample')


class FakeTheme:
    def __init__(self): self.paths = ['/native']; self.resource = ['/native-resource']; self.added = []
    def get_search_path(self): return self.paths
    def set_search_path(self, paths): self.paths = paths
    def get_resource_path(self): return self.resource
    def set_resource_path(self, paths): self.resource = paths
    def add_resource_path(self, path): self.added.append(path)
    def rescan_if_needed(self): pass
    def get_icon_names(self): return ['z', 'a', 'a']
    def list_icons(self, context): return self.get_icon_names()


class FakeSettings:
    def __init__(self): self.theme = 'default'
    def get_property(self, name): return self.theme
    def set_property(self, name, value): self.theme = value


class AssetTests(unittest.TestCase):
    def setUp(self):
        from types import SimpleNamespace as NS
        self.theme, self.settings = FakeTheme(), FakeSettings()
        self.gtk = NS(IconTheme=NS(get_for_display=lambda _: self.theme, get_default=lambda: self.theme), Settings=NS(get_default=lambda: self.settings))
        self.gdk = NS(Display=NS(get_default=lambda: None))
        self.pango = NS(FontMap=NS(get_default=lambda: NS(changed=lambda: None)))

    def test_gtk4_paths_restore(self):
        assets = PreviewAssets()
        assets.apply(self.gtk, self.gdk, True, {'iconPaths': ['/project'], 'resourceIconPaths': ['/app/icons'], 'iconTheme': 'custom'}, str, self.pango)
        self.assertEqual(self.theme.paths, ['/project', '/native'])
        self.assertEqual(self.theme.resource, ['/app/icons', '/native-resource'])
        self.assertEqual(self.settings.theme, 'custom')
        self.assertEqual(assets.icons(self.gtk, self.gdk, True), ['a', 'z'])
        assets.apply(self.gtk, self.gdk, True, {}, str, self.pango)
        self.assertEqual(self.theme.paths, ['/native']); self.assertEqual(self.theme.resource, ['/native-resource']); self.assertEqual(self.settings.theme, 'default')

    def test_gtk3_resource_paths_dedup(self):
        assets = PreviewAssets()
        for revision in (0, 1): assets.apply(self.gtk, self.gdk, False, {'resourceIconPaths': ['/app/icons'], 'assetRevision': revision}, str, self.pango)
        self.assertEqual(self.theme.added, ['/app/icons'])
        self.assertEqual(assets.icons(self.gtk, self.gdk, False), ['a', 'z'])

    @unittest.skipUnless(ctypes.util.find_library('fontconfig'), 'Fontconfig unavailable')
    def test_actual_fontconfig(self):
        fonts = list(Path('/usr/share/fonts').rglob('*.ttf'))
        if not fonts: self.skipTest('No sample font installed')
        assets = PreviewAssets()
        assets.apply(self.gtk, self.gdk, True, {'fonts': [str(fonts[0])]}, str, self.pango)
        self.assertIsNotNone(assets.fonts)
        assets.apply(self.gtk, self.gdk, True, {}, str, self.pango)


if __name__ == '__main__': unittest.main()
