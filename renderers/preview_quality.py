"""Preview scale validation and logical/physical coordinate conversion."""
import struct


def validate_scale(scale, text_scale, high_contrast):
    if type(scale) is not int or scale not in (1, 2):
        raise ValueError('GTK X11 scale must be 1 or 2.')
    if type(text_scale) is not int or not 100 <= text_scale <= 200:
        raise ValueError('Text scale must be 100–200 percent.')
    if type(high_contrast) is not bool:
        raise ValueError('High contrast must be Boolean.')


def physical_size(width, height, scale):
    if width < 1 or height < 1 or scale not in (1, 2):
        raise ValueError('Invalid logical capture dimensions or scale.')
    return width * scale, height * scale


def physical_point(x, y, scale, width, height):
    return (max(0, min(width * scale - 1, int(x) * scale)),
            max(0, min(height * scale - 1, int(y) * scale)))


def png_dimensions(png):
    if len(png) < 24 or png[:8] != b'\x89PNG\r\n\x1a\n' or png[12:16] != b'IHDR':
        raise ValueError('Invalid PNG capture.')
    return struct.unpack('>II', png[16:24])
