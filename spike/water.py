import sys, os, struct, zlib, math, collections
sys.path.append(os.path.dirname(os.path.abspath(__file__)))
exec(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "draw.py")).read().split("over, alone = ")[0])

def png16(b):
    w, h, depth, ctype = struct.unpack(">IIBB", b[16:26]); assert depth == 16 and ctype == 0
    p, idat = 8, []
    while p < len(b):
        ln = struct.unpack_from(">I", b, p)[0]
        if b[p+4:p+8] == b"IDAT": idat.append(b[p+8:p+8+ln])
        p += 12 + ln
    raw = zlib.decompress(b"".join(idat)); st = w*2; prev = bytearray(st); out = []
    for y in range(h):
        f = raw[y*(st+1)]; row = bytearray(raw[y*(st+1)+1:(y+1)*(st+1)])
        if f:
            for x in range(st):
                a = row[x-2] if x >= 2 else 0; bb = prev[x]; c = prev[x-2] if x >= 2 else 0
                if f == 1: row[x] = (row[x]+a) & 255
                elif f == 2: row[x] = (row[x]+bb) & 255
                elif f == 3: row[x] = (row[x]+(a+bb)//2) & 255
                else:
                    q = a+bb-c; pa, pb, pc = abs(q-a), abs(q-bb), abs(q-c)
                    row[x] = (row[x] + (a if pa <= pb and pa <= pc else bb if pb <= pc else c)) & 255
        out.append(struct.unpack(f">{w}H", bytes(row))); prev = row
    return w, h, out

t = ET.fromstring(z.read(n[root.findtext("filename").lower()])).find(".//TerrainTransformGroup")
hs = float(t.get("heightScale"))
dk = [k for k in n if k.split("/")[-1] == "dem.png"][0]
dw, dh, dem = png16(z.read(n[dk]))
def ground(x, z_):
    i = min(dw-1, max(0, round((x+size/2)/size*(dw-1)))); j = min(dh-1, max(0, round((z_+size/2)/size*(dh-1))))
    return dem[j][i]/65535*hs

# every mesh with "water"/"ocean" in material, shader, texture or node path
water = []
for i in insts:
    if i["shapeId"] not in geo["shapes"]: continue
    txt = (i["path"] + " " + " ".join(" ".join(m) for m in i["mats"])).lower()
    if "water" in txt or "ocean" in txt: water.append(i)
kinds = collections.Counter((i["mats"][0][0], i["mats"][0][1], i["visible"]) for i in water if i["mats"])
print("water candidates (material, shader, visible):", kinds.most_common(15))

img = bytearray(orig); mask = bytearray(S*S)
for i in water:
    if not i["visible"] or not i["mats"] or not i["mats"][0][1].lower().startswith(("oceanshader", "watershader", "riverwater", "flowingwater")): continue
    V, T, _ = geo["shapes"][i["shapeId"]]
    W3 = []
    for p in V:
        M = i["M"]
        W3.append(tuple(M[r][0]*p[0]+M[r][1]*p[1]+M[r][2]*p[2]+M[r][3] for r in range(3)))
    for tr in T:
        (ax, ay, az), (bx, by, bz), (cx, cy, cz) = (W3[k] for k in tr)
        P = [to_px((ax, az)), to_px((bx, bz)), to_px((cx, cz))]
        d = (P[1][0]-P[0][0])*(P[2][1]-P[0][1])-(P[2][0]-P[0][0])*(P[1][1]-P[0][1])
        if abs(d) < 1e-9: continue
        for y in range(max(0, int(min(q[1] for q in P))), min(S, int(max(q[1] for q in P))+2)):
            for x in range(max(0, int(min(q[0] for q in P))), min(S, int(max(q[0] for q in P))+2)):
                px_, py_ = x+.5, y+.5
                u = ((px_-P[0][0])*(P[2][1]-P[0][1])-(P[2][0]-P[0][0])*(py_-P[0][1]))/d
                v = ((P[1][0]-P[0][0])*(py_-P[0][1])-(px_-P[0][0])*(P[1][1]-P[0][1]))/d
                if u < -.02 or v < -.02 or u+v > 1.02: continue
                level = ay + u*(by-ay) + v*(cy-ay)
                if ground((x+.5)*size/S-size/2, (y+.5)*size/S-size/2) < level:
                    img[(y*S+x)*3:(y*S+x)*3+3] = bytes((255, 40, 40)); mask[y*S+x] = 1
png.write_png(f"g_{sys.argv[2]}_water.png", S, S, img)
print("water pixels", sum(mask), "dem", dw)
