"""Draws the family web app's home-screen icons (Milestone 1.5, task 4) into src/Alaga.Web/wwwroot/icons.

A placeholder mark until there is a logo: a white "A" on the app's teal. Run from the repository root:
    python3 tools/make-app-icons.py [path to a bold font, default Inter Bold]
Needs Pillow. Inter is under the SIL Open Font License, which allows drawing it into images.
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

TEAL = (15, 94, 90, 255)  # #0f5e5a, the app's colour
WHITE = (255, 255, 255, 255)
FONT = sys.argv[1] if len(sys.argv) > 1 else "/usr/share/fonts/opentype/inter/Inter-Bold.otf"
OUT = os.path.join("src", "Alaga.Web", "wwwroot", "icons")


def icon(size, glyph_share, rounded):
    """A square icon: the teal fills it (with rounded corners when asked), the letter takes glyph_share of its height."""
    scale = 4  # draw large, then shrink, for smooth edges
    big = size * scale
    image = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    if rounded:
        draw.rounded_rectangle((0, 0, big - 1, big - 1), radius=int(big * 0.22), fill=TEAL)
    else:
        draw.rectangle((0, 0, big, big), fill=TEAL)
    font = ImageFont.truetype(FONT, int(big * glyph_share * 1.37))
    left, top, right, bottom = draw.textbbox((0, 0), "A", font=font)
    draw.text(((big - (right - left)) / 2 - left, (big - (bottom - top)) / 2 - top), "A", font=font, fill=WHITE)
    return image.resize((size, size), Image.LANCZOS)


def main():
    os.makedirs(OUT, exist_ok=True)
    # "any" icons: the browser shows them as they are.
    icon(192, 0.5, rounded=True).save(os.path.join(OUT, "icon-192.png"), optimize=True)
    icon(512, 0.5, rounded=True).save(os.path.join(OUT, "icon-512.png"), optimize=True)
    # Maskable: full-bleed, the letter well inside the central safe zone, as Android crops it to its own shape.
    icon(512, 0.36, rounded=False).save(os.path.join(OUT, "icon-maskable-512.png"), optimize=True)
    # iPhone and iPad: square and opaque; iOS rounds the corners itself.
    icon(180, 0.5, rounded=False).convert("RGB").save(os.path.join(OUT, "apple-touch-icon.png"), optimize=True)
    # The browser tab.
    icon(32, 0.6, rounded=True).save(os.path.join(OUT, "favicon-32.png"), optimize=True)


if __name__ == "__main__":
    main()
