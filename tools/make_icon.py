# Builds app.ico: folder + magnifier ("file explorer search") icon.
# Sizes <256 are stored as 32-bit BMP (DIB) entries, 256 as PNG -> shows correctly in Windows Explorer.
import io, struct
from PIL import Image, ImageDraw, ImageFont

def draw(S=1024):
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0)); d = ImageDraw.Draw(im)
    k = S / 256.0
    def R(*v): return [int(x * k) for x in v]
    # folder back + tab
    d.rounded_rectangle(R(14, 46, 120, 92), radius=int(12*k), fill=(222, 160, 20, 255))
    d.rounded_rectangle(R(14, 66, 242, 222), radius=int(16*k), fill=(232, 172, 28, 255))
    # paper sheets peeking out
    d.rectangle(R(34, 74, 200, 120), fill=(255, 255, 255, 255))
    d.rectangle(R(44, 84, 150, 92), fill=(120, 160, 210, 255))
    d.rectangle(R(44, 100, 130, 108), fill=(120, 160, 210, 255))
    # folder front
    d.rounded_rectangle(R(14, 98, 242, 226), radius=int(16*k), fill=(255, 205, 50, 255))
    d.rounded_rectangle(R(14, 98, 242, 112), radius=int(8*k), fill=(255, 220, 95, 255))
    # magnifier
    cx, cy, r = 150, 150, 54
    d.ellipse(R(cx - r - 10, cy - r - 10, cx + r + 10, cy + r + 10), fill=(25, 70, 140, 255))
    d.ellipse(R(cx - r, cy - r, cx + r, cy + r), fill=(205, 235, 255, 255))
    d.ellipse(R(cx - r + 10, cy - r + 10, cx - 4, cy - 4), fill=(240, 250, 255, 255))
    d.line(R(cx + 44, cy + 44, 236, 236), fill=(25, 70, 140, 255), width=int(30*k))
    d.ellipse(R(222, 222, 250, 250), fill=(25, 70, 140, 255))
    return im

big = draw()
entries = []
for s in (16, 20, 24, 32, 40, 48, 64, 96, 128, 256):
    img = big.resize((s, s), Image.LANCZOS)
    if s == 256:
        b = io.BytesIO(); img.save(b, "PNG"); data = b.getvalue()
    else:
        px = img.tobytes("raw", "BGRA")
        rows = [px[y*s*4:(y+1)*s*4] for y in range(s)][::-1]          # bottom-up
        hdr = struct.pack("<IiiHHIIiiII", 40, s, s*2, 1, 32, 0, 0, 0, 0, 0, 0)
        mask_row = ((s + 31) // 32) * 4
        alpha = img.split()[3].load()
        mask = b""
        for y in range(s - 1, -1, -1):
            bits = bytearray(mask_row)
            for x in range(s):
                if alpha[x, y] < 128: bits[x // 8] |= 0x80 >> (x % 8)
            mask += bytes(bits)
        data = hdr + b"".join(rows) + mask
    entries.append((s, data))

out = struct.pack("<HHH", 0, 1, len(entries))
off = 6 + 16 * len(entries)
for s, data in entries:
    out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(data), off); off += len(data)
for s, data in entries: out += data
open("app.ico", "wb").write(out)
big.resize((256, 256), Image.LANCZOS).save("icon_preview.png")
