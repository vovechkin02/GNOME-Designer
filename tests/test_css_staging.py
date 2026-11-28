#!/usr/bin/env python3
"""Independent tests for source-aware GTK CSS staging."""
import pathlib
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'renderers'))
from css_staging import stage_css


class CssStagingTest(unittest.TestCase):
    def test_relative_urls_and_imports(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            css = '@import "nested/colors.css";\nbutton {background-image: url("icon with space.svg");}'
            staged = stage_css(css, root)
            self.assertIn('@import url("' + (root / 'nested/colors.css').as_uri() + '");', staged)
            self.assertIn('url("' + (root / 'icon with space.svg').as_uri() + '")', staged)
            self.assertEqual(css.count('\n'), staged.count('\n'))

    def test_comments_and_strings(self):
        css = '/* @import "fake.css"; url(fake.svg) */\nbutton {font-family: "url(fake.svg)";}'
        self.assertEqual(stage_css(css, '/tmp'), css)

    def test_multiline_tokens_keep_line_count(self):
        css = '@import\n  "child.css";\nbutton {background-image: url(\n "icon.svg"\n);\ncolor: red;}'
        staged = stage_css(css, '/tmp')
        self.assertEqual(css.count('\n'), staged.count('\n'))
        self.assertEqual(css[:css.index('color:')].count('\n'), staged[:staged.index('color:')].count('\n'))

    def test_absolute_and_unsupported(self):
        css = 'button {background-image: url(resource:///a.svg), url(/tmp/a.svg), url("file:///a.svg"), url("x.svg#id");}'
        self.assertEqual(stage_css(css, '/tmp'), css)


if __name__ == '__main__':
    unittest.main()
