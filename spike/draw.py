import sys, os, struct, zlib, collections
sys.path.append(os.path.dirname(os.path.abspath(__file__)))
from geo import *
import png

z, n, root, geo, insts = load(sys.argv[1], sys.argv[2])
size, S = int(root.get("width")), 1024

# original PDA, central half
ovk = [k for k in n if k.endswith(".dds") and "overview" in k][0]
b = z.read(n[ovk]); H, W = struct.unpack_from("<II", b, 12)
def c565(c): return ((c >> 11)*255//31, ((c >> 5) & 63)*255//63, (c & 31)*255//31)
orig = bytearray(S*S*3)
for y in range(S):
    sy = H//4 + y*(H//2)//S
    for x in range(S):
        sx = W//4 + x*(W//2)//S
        a, c, bits = struct.unpack_from("<HHI", b, 128+((sy//4)*(W//4)+sx//4)*8)
        p0, p1 = c565(a), c565(c); i = (bits >> (2*((sy % 4)*4+sx % 4))) & 3
        orig[(y*S+x)*3:(y*S+x)*3+3] = bytes(p0 if i == 0 else p1 if i == 1 else
            tuple(((2*p0[k]+p1[k]) if i == 2 else (p0[k]+2*p1[k]))//3 for k in range(3)))

def classify(i):
    name, shader, tex = (s.lower() for s in (i["mats"][0] if i["mats"] else ("", "", "")))
    if shader.startswith("oceanshader") or "watersim" in name: return "water"
    if "decal" in name or "decal" in shader: return None
    if tex.startswith("fahrbahn") or name.startswith("road") or "asphalt" in name or "junction" in name: return "road"

def tri(img, p, col):
    (x0, y0), (x1, y1), (x2, y2) = p
    d = (x1-x0)*(y2-y0)-(x2-x0)*(y1-y0)
    if abs(d) < 1e-9: return
    for y in range(max(0, int(min(y0, y1, y2))), min(S, int(max(y0, y1, y2))+2)):
        for x in range(max(0, int(min(x0, x1, x2))), min(S, int(max(x0, x1, x2))+2)):
            px_, py_ = x+.5, y+.5
            u = ((px_-x0)*(y2-y0)-(x2-x0)*(py_-y0))/d
            v = ((x1-x0)*(py_-y0)-(px_-x0)*(y1-y0))/d
            if u >= -.02 and v >= -.02 and u+v <= 1.02: img[(y*S+x)*3:(y*S+x)*3+3] = col

def to_px(p): return ((p[0]+size/2)*S/size, (p[1]+size/2)*S/size)
over, alone = bytearray(orig), bytearray(bytes((225, 222, 210)) * (S*S))
count = collections.Counter()
for cls, col, solo in (("water", bytes((0, 0, 200)), bytes((90, 160, 220))), ("road", bytes((255, 0, 200)), bytes((60, 60, 65)))):
    for i in insts:
        if i["shapeId"] not in geo["shapes"] or not i["visible"] or classify(i) != cls: continue
        V, T, _ = geo["shapes"][i["shapeId"]]
        P = [to_px(world(i["M"], p)) for p in V]
        for t in T:
            if max(t) < len(P):
                q = [P[k] for k in t]; tri(over, q, col); tri(alone, q, solo)
        count[cls] += 1
png.write_png(f"g_{sys.argv[2]}_original.png", S, S, orig)
png.write_png(f"g_{sys.argv[2]}_overlay.png", S, S, over)
png.write_png(f"g_{sys.argv[2]}_geometry.png", S, S, alone)
print(dict(count), "version", geo["version"], "errors", len(geo["errors"]), "decode s", geo.get("seconds"))
