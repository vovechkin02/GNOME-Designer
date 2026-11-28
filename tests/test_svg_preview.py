#!/usr/bin/env python3
"""Native librsvg smoke checks for sample assets and source-relative preview staging."""
import base64
import ctypes as C
import ctypes.util
import pathlib
import shutil
import struct
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
CLI = shutil.which('rsvg-convert')
LIB = ctypes.util.find_library('rsvg-2')
CAIRO = ctypes.util.find_library('cairo')
GOBJECT = ctypes.util.find_library('gobject-2.0')


class Rectangle(C.Structure):
    _fields_ = [(name, C.c_double) for name in ('x', 'y', 'width', 'height')]


def render(source, output, width, height):
    """Prefer the production CLI; otherwise exercise the installed native library."""
    if CLI:
        with output.open('wb') as target:
            subprocess.run([CLI, '-w', str(width), '-h', str(height), str(source)], stdout=target, check=True)
        return
    svg, cairo, gobject = C.CDLL(LIB), C.CDLL(CAIRO), C.CDLL(GOBJECT)
    svg.rsvg_handle_new_from_file.argtypes = [C.c_char_p, C.c_void_p]
    svg.rsvg_handle_new_from_file.restype = C.c_void_p
    svg.rsvg_handle_render_document.argtypes = [C.c_void_p, C.c_void_p, C.POINTER(Rectangle), C.c_void_p]
    svg.rsvg_handle_render_document.restype = C.c_int
    cairo.cairo_image_surface_create.argtypes = [C.c_int, C.c_int, C.c_int]
    cairo.cairo_image_surface_create.restype = C.c_void_p
    cairo.cairo_create.argtypes = [C.c_void_p]
    cairo.cairo_create.restype = C.c_void_p
    cairo.cairo_surface_write_to_png.argtypes = [C.c_void_p, C.c_char_p]
    cairo.cairo_surface_write_to_png.restype = C.c_int
    cairo.cairo_destroy.argtypes = [C.c_void_p]
    cairo.cairo_surface_destroy.argtypes = [C.c_void_p]
    gobject.g_object_unref.argtypes = [C.c_void_p]
    handle = svg.rsvg_handle_new_from_file(bytes(source), None)
    if not handle:
        raise ValueError('librsvg rejected the sample')
    surface = cairo.cairo_image_surface_create(0, width, height)
    context = cairo.cairo_create(surface)
    try:
        if not svg.rsvg_handle_render_document(handle, context, C.byref(Rectangle(0, 0, width, height)), None):
            raise ValueError('librsvg render failed')
        if cairo.cairo_surface_write_to_png(surface, bytes(output)):
            raise ValueError('Cairo PNG write failed')
    finally:
        cairo.cairo_destroy(context)
        cairo.cairo_surface_destroy(surface)
        gobject.g_object_unref(handle)


@unittest.skipUnless(CLI or (LIB and CAIRO and GOBJECT), 'librsvg unavailable')
class SvgPreviewTests(unittest.TestCase):
    def test_sample_renders_at_requested_size(self):
        with tempfile.TemporaryDirectory() as folder:
            target = pathlib.Path(folder) / 'preview.png'
            render(ROOT / 'samples/vector-editor.svg', target, 512, 512)
            data = target.read_bytes()
            self.assertEqual(data[:8], b'\x89PNG\r\n\x1a\n')
            self.assertEqual(struct.unpack('>II', data[16:24]), (512, 512))
            self.assertGreater(len(data), 2000)

    def test_sibling_staging_preserves_relative_asset(self):
        with tempfile.TemporaryDirectory() as folder:
            root = pathlib.Path(folder)
            asset = root / 'asset.svg'
            asset.write_text('<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><rect width="10" height="10" fill="red"/></svg>')
            # Stage an actual PNG referenced by the SVG rather than relying on SVG-in-SVG support.
            render(asset, root / 'asset.png', 10, 10)
            uri = 'data:image/png;base64,' + base64.b64encode((root / 'asset.png').read_bytes()).decode()
            original = '<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><image href="asset.png" width="10" height="10"/></svg>'
            staged = root / '.gnome-designer-stage.svg'
            embedded = root / 'embedded.svg'
            staged.write_text(original)
            embedded.write_text(original.replace('asset.png', uri))
            render(staged, root / 'relative.png', 10, 10)
            render(embedded, root / 'embedded.png', 10, 10)
            self.assertEqual((root / 'relative.png').read_bytes(), (root / 'embedded.png').read_bytes())
            self.assertEqual((root / 'relative.png').read_bytes(), (root / 'asset.png').read_bytes())
            self.assertEqual(staged.read_text(), original)


if __name__ == '__main__':
    print('Backend:', 'rsvg-convert' if CLI else 'native librsvg shared library')
    unittest.main(verbosity=2)
