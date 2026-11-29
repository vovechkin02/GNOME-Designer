#!/usr/bin/env bash
set -euo pipefail
sudo apt-get update
sudo apt-get install -y python3-gi dbus-x11 at-spi2-core gir1.2-atspi-2.0 gir1.2-gtk-4.0 gir1.2-adw-1 gir1.2-gtk-3.0 xvfb xauth xdotool imagemagick fonts-noto-core libglib2.0-bin libfontconfig1 libxml2-utils sassc librsvg2-bin inkscape

# Optional actual Wayland fractional qualification: sudo apt-get install sway grim
