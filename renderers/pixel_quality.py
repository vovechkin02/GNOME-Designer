"""Conservative paired-frame focus measurements using actual opaque sRGB pixels."""
import base64
import math
import subprocess
from preview_quality import png_dimensions


def luminance(rgb):
    def linear(value):
        value /= 255
        return value / 12.92 if value <= .04045 else ((value + .055) / 1.055) ** 2.4
    return sum(weight * linear(value) for weight, value in zip((.2126, .7152, .0722), rgb))


def contrast(first, second):
    a, b = sorted((luminance(first), luminance(second)))
    return (b + .05) / (a + .05)


def raw_pixels(frame):
    png = base64.b64decode(frame['png'], validate=True)
    width, height = png_dimensions(png)
    if not 0 < width * height <= 9_000_000:
        raise ValueError('Capture exceeds pixel analysis limit.')
    data = subprocess.run(['convert', 'png:-', '-colorspace', 'sRGB', '-depth', '8', 'rgba:-'], input=png,
                          capture_output=True, check=True, timeout=10).stdout
    if len(data) != width * height * 4:
        raise ValueError('Unexpected pixel buffer size.')
    return width, height, data


def measure_focus(before, after, band=4):
    """Compare same-position pixels near a newly keyboard-focused source widget.

    This is a diagnostic, not automatic WCAG 2.4.13 certification: content,
    animation and composite bounds can alter pixels independently of focus.
    """
    def unknown(reason):
        return {'status': 'unknown', 'reason': reason, 'key': key}

    key = after.get('quality', {}).get('focusKey')
    if not key or before.get('quality', {}).get('focusKey') == key:
        return unknown('No distinct new source focus target.')
    a = next((w for w in before['widgets'] if w['key'] == key), None)
    b = next((w for w in after['widgets'] if w['key'] == key), None)
    fields = ('x', 'y', 'width', 'height')
    if not a or not b or any(abs(a[f] - b[f]) > .01 for f in fields):
        return unknown('Target allocation changed or is unavailable.')
    if any(before.get(f) != after.get(f) for f in ('width', 'height')):
        return unknown('Logical viewport changed.')
    scale = after['quality']['scale']
    if scale not in (1, 2) or before['quality']['scale'] != scale:
        return unknown('Device scale changed or is unsupported.')
    w, h, old = raw_pixels(before)
    nw, nh, new = raw_pixels(after)
    if (w, h) != (nw, nh) or (w, h) != (after['width'] * scale, after['height'] * scale):
        return unknown('Capture dimensions differ.')
    left, top = math.floor(b['x'] * scale), math.floor(b['y'] * scale)
    right, bottom = math.ceil((b['x'] + b['width']) * scale), math.ceil((b['y'] + b['height']) * scale)
    pad = band * scale
    if left < 0 or top < 0 or right > w or bottom > h or right <= left or bottom <= top:
        return unknown('Target is clipped or empty.')
    count = changed = qualifying = transparent = 0
    peak = 1.0
    # Scan only a narrow perimeter band; exclude the deep interior (e.g. caret).
    for y in range(max(0, top-pad), min(h, bottom+pad)):
        for x in range(max(0, left-pad), min(w, right+pad)):
            if left+pad <= x < right-pad and top+pad <= y < bottom-pad:
                continue
            i = 4 * (y*w+x)
            p, q = old[i:i+4], new[i:i+4]
            if p[3] != 255 or q[3] != 255:
                transparent += 1
                continue
            count += 1
            if p[:3] != q[:3]:
                changed += 1
                ratio = contrast(p[:3], q[:3])
                peak = max(peak, ratio)
                if ratio >= 3:
                    qualifying += 1
    if not count or transparent:
        return unknown('Perimeter contains nonopaque pixels or is empty.')
    reference = 2 * (2 * (b['width'] + b['height'])) * scale * scale
    return {'status': 'measured', 'key': key, 'sampledPixels': count, 'changedPixels': changed,
            'contrastPixels': qualifying, 'peakContrast': peak, 'referencePixels': reference,
            'meetsAreaReference': qualifying >= reference,
            'reason': 'Perimeter difference only; verify the changed pixels are the actual focus indicator.'}
