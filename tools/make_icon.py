"""Generate the application icon (multi-size .ico) for TaskbarSysMon."""
from PIL import Image, ImageDraw
import os

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "icon.ico")
S = 256


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def render(size):
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    k = size / 256.0

    # rounded dark background
    r = int(56 * k)
    top = (0x2A, 0x33, 0x44)
    bot = (0x14, 0x1A, 0x24)
    for y in range(size):
        t = y / max(1, size - 1)
        d.line([(0, y), (size, y)], fill=lerp(top, bot, t) + (255,))
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, size - 1, size - 1], radius=r, fill=255)
    img.putalpha(mask)
    d = ImageDraw.Draw(img)

    # monitor outline
    m = int(28 * k)
    box = [m, int(40 * k), size - m, size - int(78 * k)]
    d.rounded_rectangle(box, radius=int(16 * k), outline=(0x6E, 0x8B, 0xB4), width=max(2, int(12 * k)))
    # stand
    cx = size // 2
    d.rectangle([cx - int(10 * k), box[3], cx + int(10 * k), box[3] + int(26 * k)],
                fill=(0x6E, 0x8B, 0xB4))
    d.rectangle([cx - int(42 * k), box[3] + int(26 * k), cx + int(42 * k), box[3] + int(38 * k)],
                fill=(0x6E, 0x8B, 0xB4))

    # graph line inside the monitor
    pts = [
        (box[0] + int(20 * k), box[3] - int(46 * k)),
        (box[0] + int(56 * k), box[3] - int(74 * k)),
        (box[0] + int(92 * k), box[3] - int(38 * k)),
        (box[0] + int(128 * k), box[3] - int(96 * k)),
        (box[0] + int(160 * k), box[3] - int(58 * k)),
        (box[0] + int(200 * k), box[3] - int(104 * k)),
    ]
    d.line(pts, fill=(0x4A, 0xDE, 0xA4), width=max(2, int(13 * k)), joint="curve")
    # hot dot on the last point
    px, py = pts[-1]
    rr = int(13 * k)
    d.ellipse([px - rr, py - rr, px + rr, py + rr], fill=(0xFF, 0x8A, 0x4D))

    return img


if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [render(s) for s in sizes]
    frames[-1].save(OUT, format="ICO", sizes=[(s, s) for s in sizes])
    print("wrote", OUT, os.path.getsize(OUT), "bytes")
