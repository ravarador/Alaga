"""Draws the app's home-screen icons (Milestone 1.5, task 4) into src/Alaga.Web/wwwroot/icons.

The mark is the one beside the product's name on every page (src/Alaga.Shared/Layout/BrandMark.razor): an
open ring on teal. The Android app has the same mark as drawings, in src/Alaga.Mobile/Resources.
Run from the repository root:
    python3 tools/make-app-icons.py
Needs Pillow.
"""
import os

from PIL import Image, ImageDraw

TEAL = (15, 118, 110, 255)  # #0f766e, --brand in src/Alaga.Shared/wwwroot/app.css
WHITE = (255, 255, 255, 255)
CLEAR = (0, 0, 0, 0)
OUT = os.path.join("src", "Alaga.Web", "wwwroot", "icons")

# As in BrandMark.razor, in shares of its 26 units: the ring is 16 wide with a line of 3, the corners 7.
MARK = 16 / 26
LINE = 3 / 16
CORNER = 7 / 26


def icon(size, ring_share=MARK, rounded=False, background=TEAL):
    """A square icon: the teal fills it (with rounded corners when asked), the ring takes ring_share of its width."""
    scale = 8  # draw large, then shrink, for smooth edges
    big = size * scale
    image = Image.new("RGBA", (big, big), CLEAR)
    draw = ImageDraw.Draw(image)
    draw.rounded_rectangle((0, 0, big - 1, big - 1), radius=int(big * CORNER) if rounded else 0, fill=background)
    ring = big * ring_share
    edge = (big - ring) / 2
    # Open at the top right: from three o'clock around to twelve.
    draw.arc((edge, edge, edge + ring, edge + ring), start=0, end=270, fill=WHITE, width=round(ring * LINE))
    return image.resize((size, size), Image.LANCZOS)


def main():
    os.makedirs(OUT, exist_ok=True)
    # "any" icons: the browser shows them as they are.
    icon(192, rounded=True).save(os.path.join(OUT, "icon-192.png"), optimize=True)
    icon(512, rounded=True).save(os.path.join(OUT, "icon-512.png"), optimize=True)
    # Maskable: full-bleed, the ring well inside the central safe zone, as Android crops it to its own shape.
    icon(512, 0.46).save(os.path.join(OUT, "icon-maskable-512.png"), optimize=True)
    # iPhone and iPad: square and opaque; iOS rounds the corners itself.
    icon(180).convert("RGB").save(os.path.join(OUT, "apple-touch-icon.png"), optimize=True)
    # The browser tab.
    icon(32, rounded=True).save(os.path.join(OUT, "favicon-32.png"), optimize=True)
    # Android's status bar shows a notification's badge from its shape alone.
    icon(96, 0.92, background=CLEAR).save(os.path.join(OUT, "badge-96.png"), optimize=True)


if __name__ == "__main__":
    main()
