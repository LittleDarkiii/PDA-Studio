import zlib, struct
def write_png(path, w, h, rgb):
    raw = b"".join(b"\0" + bytes(rgb[y*w*3:(y+1)*w*3]) for y in range(h))
    def ch(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    open(path, "wb").write(b"\x89PNG\r\n\x1a\n" + ch(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + ch(b"IDAT", zlib.compress(raw, 6)) + ch(b"IEND", b""))

def c565(c): return ((c >> 11) * 255 // 31, ((c >> 5) & 63) * 255 // 63, (c & 31) * 255 // 31)

def dxt1_preview(b, out, size=1024):
    """Sample a DXT1 DDS down to size x size."""
    h, w = struct.unpack_from("<II", b, 12)
    img = bytearray(size * size * 3)
    for y in range(size):
        sy = y * h // size
        for x in range(size):
            sx = x * w // size
            off = 128 + ((sy // 4) * (w // 4) + sx // 4) * 8
            a, bb, bits = struct.unpack_from("<HHI", b, off)
            p = [c565(a), c565(bb)]
            if a > bb:
                p += [tuple((2*p[0][i]+p[1][i])//3 for i in range(3)), tuple((p[0][i]+2*p[1][i])//3 for i in range(3))]
            else:
                p += [tuple((p[0][i]+p[1][i])//2 for i in range(3)), (0, 0, 0)]
            img[(y*size+x)*3:(y*size+x)*3+3] = bytes(p[(bits >> (2*((sy % 4)*4 + sx % 4))) & 3])
    write_png(out, size, size, img)
