#!/usr/bin/env python3
"""Independent model and action setup tests; no GI dependency."""
from pathlib import Path
import sys
import unittest
from types import SimpleNamespace
from unittest.mock import Mock
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'renderers'))
from gallery_samples import sample_items, populate, install_menu_actions


class GallerySamplesTests(unittest.TestCase):
    def test_bounds_and_empty(self):
        self.assertEqual(sample_items({'galleryItems': []}), [])
        self.assertEqual(sample_items({'galleryItems': ['日本語', 'عربي']}), ['日本語', 'عربي'])
        for bad in ('text', [1], ['a'] * 25, ['a' * 513]):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                sample_items({'galleryItems': bad})

    def test_text_buffer(self):
        widget = Mock()
        widget.__gtype__ = SimpleNamespace(name='GtkTextView')
        self.assertTrue(populate(Mock(), None, True, widget, ['one', 'two']))
        widget.get_buffer().set_text.assert_called_once_with('one\ntwo')

    def test_list_box_both_toolkits(self):
        for gtk4 in (False, True):
            gtk = Mock()
            widget = Mock()
            widget.__gtype__ = SimpleNamespace(name='GtkListBox')
            self.assertTrue(populate(gtk, None, gtk4, widget, ['one', 'two']))
            self.assertEqual(gtk.Label.call_count, 2)
            self.assertEqual((widget.append if gtk4 else widget.add).call_count, 2)
            self.assertEqual((widget.add if gtk4 else widget.append).call_count, 0)

    def test_combo_empty_and_populated(self):
        widget = Mock()
        widget.__gtype__ = SimpleNamespace(name='GtkComboBoxText')
        self.assertTrue(populate(Mock(), None, False, widget, []))
        widget.set_active.assert_not_called()
        self.assertTrue(populate(Mock(), None, False, widget, ['a', 'b']))
        widget.set_active.assert_called_once_with(0)
        self.assertEqual(widget.append_text.call_count, 2)

    def test_menu_action_isolation(self):
        gio = Mock()
        actions = [Mock(), Mock(), Mock()]
        gio.SimpleAction.new.side_effect = actions
        window = Mock()
        install_menu_actions(gio, window)
        for action, enabled in zip(actions, [True, True, False]):
            action.set_enabled.assert_called_once_with(enabled)
            action.connect.assert_not_called()
        window.insert_action_group.assert_called_once_with('gallery', gio.SimpleActionGroup.return_value)

    def test_unknown_is_not_modified(self):
        widget = Mock()
        widget.__gtype__ = SimpleNamespace(name='GtkButton')
        self.assertFalse(populate(Mock(), None, True, widget, ['sample']))
        self.assertEqual(widget.method_calls, [])


if __name__ == '__main__':
    unittest.main()
