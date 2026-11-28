#!/usr/bin/env python3
"""Independent GTK3 + libatspi bus fixture; run under Xvfb and private D-Bus."""
import ctypes as c
import ctypes.util
import os
from pathlib import Path
import select
import subprocess
import sys
import time
import unittest

ROOT = Path(__file__).resolve().parents[1]


def fn(lib, name, result, *args):
    function = getattr(lib, name)
    function.restype, function.argtypes = result, args
    return function


def fixture():
    gtk = c.CDLL(ctypes.util.find_library('gtk-3'))
    if not fn(gtk, 'gtk_init_check', c.c_int, c.c_void_p, c.c_void_p)(None, None):
        raise RuntimeError('GTK display unavailable')
    builder = fn(gtk, 'gtk_builder_new_from_file', c.c_void_p, c.c_char_p)(str(ROOT / 'samples/accessibility-gtk3.ui').encode())
    window = fn(gtk, 'gtk_builder_get_object', c.c_void_p, c.c_void_p, c.c_char_p)(builder, b'window')
    fn(gtk, 'gtk_widget_show_all', None, c.c_void_p)(window)
    print('ready', flush=True)
    fn(gtk, 'gtk_main', None)()


class NativeAtspiTest(unittest.TestCase):
    def test_private_bus_names(self):
        if not os.environ.get('DISPLAY') or not os.environ.get('DBUS_SESSION_BUS_ADDRESS'):
            self.skipTest('Run under Xvfb and private D-Bus')
        if not ctypes.util.find_library('atspi') or not ctypes.util.find_library('gtk-3'):
            self.skipTest('Native GTK3 / libatspi required')
        lib = c.CDLL(ctypes.util.find_library('atspi'))
        gobject = c.CDLL(ctypes.util.find_library('gobject-2.0'))
        glib = c.CDLL(ctypes.util.find_library('glib-2.0'))
        unref = fn(gobject, 'g_object_unref', None, c.c_void_p)
        free = fn(glib, 'g_free', None, c.c_void_p)
        init = fn(lib, 'atspi_init', c.c_int)
        desktop = fn(lib, 'atspi_get_desktop', c.c_void_p, c.c_int)
        count = fn(lib, 'atspi_accessible_get_child_count', c.c_int, c.c_void_p, c.c_void_p)
        child = fn(lib, 'atspi_accessible_get_child_at_index', c.c_void_p, c.c_void_p, c.c_int, c.c_void_p)
        pid = fn(lib, 'atspi_accessible_get_process_id', c.c_uint, c.c_void_p, c.c_void_p)
        name = fn(lib, 'atspi_accessible_get_name', c.c_void_p, c.c_void_p, c.c_void_p)
        fn(lib, 'atspi_set_timeout', None, c.c_int, c.c_int)(1000, 1000)
        worker = subprocess.Popen([sys.executable, __file__, '--fixture'], stdout=subprocess.PIPE, text=True)
        initialized = False
        try:
            self.assertTrue(select.select([worker.stdout], [], [], 5)[0], 'Fixture did not start')
            self.assertEqual(worker.stdout.readline().strip(), 'ready')
            self.assertEqual(init(), 0)
            initialized = True
            app = None
            deadline = time.monotonic() + 8
            while time.monotonic() < deadline and app is None:
                root = desktop(0)
                if root:
                    for index in range(max(0, min(count(root, None), 100))):
                        candidate = child(root, index, None)
                        if candidate:
                            if pid(candidate, None) == worker.pid:
                                app = candidate
                                break
                            unref(candidate)
                    unref(root)
                if app is None:
                    time.sleep(.2)
            self.assertIsNotNone(app, 'Fixture not registered on private AT-SPI bus')
            names = set()

            def visit(node, depth):
                if depth > 12:
                    return
                value = name(node, None)
                if value:
                    names.add(c.string_at(value).decode())
                    free(value)
                for index in range(max(0, min(count(node, None), 100))):
                    item = child(node, index, None)
                    if item:
                        visit(item, depth + 1)
                        unref(item)

            try:
                visit(app, 0)
                self.assertIn('Save document', names)
                self.assertIn('Document name', names)
            finally:
                unref(app)
        finally:
            if initialized:
                fn(lib, 'atspi_exit', c.c_int)()
            worker.terminate()
            worker.wait(timeout=5)
            worker.stdout.close()


if __name__ == '__main__':
    if '--fixture' in sys.argv:
        fixture()
    else:
        unittest.main()
