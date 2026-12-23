"""Spike: decode a map's .i3d.shapes and join it with the i3d scene graph."""
import sys, os, zipfile, re, math, time, pickle, collections
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path += [HERE, os.path.join(HERE, "dl_importer")]
from i3d_shapes_reader import parse_shapes_bytes
from i3d_shapes_models import parse_shape_entity, parse_spline_entity

def identity(): return [[1,0,0,0],[0,1,0,0],[0,0,1,0],[0,0,0,1]]
def mul(a, b): return [[sum(a[i][k]*b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]
def local(e):
    t = [float(v) for v in (e.get("translation") or "0 0 0").split()]
    rx, ry, rz = [math.radians(float(v)) for v in (e.get("rotation") or "0 0 0").split()]
    s = [float(v) for v in (e.get("scale") or "1 1 1").split()]
    c, q = math.cos, math.sin
    X = [[1,0,0,0],[0,c(rx),-q(rx),0],[0,q(rx),c(rx),0],[0,0,0,1]]
    Y = [[c(ry),0,q(ry),0],[0,1,0,0],[-q(ry),0,c(ry),0],[0,0,0,1]]
    Z = [[c(rz),-q(rz),0,0],[q(rz),c(rz),0,0],[0,0,1,0],[0,0,0,1]]
    m = mul(Z, mul(Y, X))
    for i in range(3):
        for j in range(3): m[i][j] *= s[j]
        m[i][3] = t[i]
    return m

def load(mods, name):
    z = zipfile.ZipFile(f"{mods}/FS25_{name}.zip"); n = {x.lower(): x for x in z.namelist()}
    md = z.read("modDesc.xml").decode("utf-8", "ignore")
    cfg = re.search(r'<map\b[^>]*configFilename="([^"]+)"', md).group(1)
    root = ET.fromstring(z.read(n[cfg.lower()]))
    i3dp = root.findtext("filename").lower()
    i3d = ET.fromstring(z.read(n[i3dp]))
    ext = i3d.find("Shapes").get("externalShapesFile")
    sp = (os.path.dirname(i3dp) + "/" + ext.lower()).lstrip("/")
    cache = os.path.join(HERE, f"cache_{name}.pkl")
    if os.path.exists(cache):
        geo = pickle.load(open(cache, "rb"))
    else:
        t0 = time.time()
        sf = parse_shapes_bytes(z.read(n[sp]))
        geo = {"version": sf.header.version, "shapes": {}, "splines": {}, "errors": [], "count": len(sf.entities)}
        for e in sf.entities:
            try:
                if e.entity_type.name == "SHAPE":
                    s = parse_shape_entity(e, sf.header.version)
                    geo["shapes"][s.id] = ([(p.x, p.y, p.z) for p in s.positions],
                                           [(t.p1-1, t.p2-1, t.p3-1) for t in s.triangles], s.unread_bytes)
                elif e.entity_type.name.startswith("SPLINE"):
                    s = parse_spline_entity(e, sf.header.version)
                    geo["splines"][s.id] = ([(p.x, p.y, p.z) for p in s.points], s.form_closed)
                else:
                    geo["errors"].append(f"unknown type {e.type}")
            except Exception as ex:
                geo["errors"].append(f"{type(ex).__name__}: {ex}")
        geo["seconds"] = round(time.time() - t0, 1)
        pickle.dump(geo, open(cache, "wb"))

    files = {f.get("fileId"): f.get("filename") for f in i3d.findall("Files/File")}
    mats = {}
    for m in i3d.findall("Materials/Material"):
        tex = [files.get(c.get("fileId"), "") for c in m if c.get("fileId")]
        sh = files.get(m.get("customShaderId"), "")
        mats[m.get("materialId")] = (m.get("name") or "", os.path.basename(sh),
                                     os.path.basename(tex[0]) if tex else "")
    insts = []
    def walk(e, M, path, visible):
        W = mul(M, local(e))
        visible = visible and e.get("visibility") != "false"
        p = path + [e.get("name") or ""]
        if e.tag == "Shape":
            insts.append({"name": e.get("name"), "path": "/".join(p), "M": W, "visible": visible,
                          "shapeId": int(e.get("shapeId") or 0),
                          "mats": [mats.get(i.strip(), ("?", "", "")) for i in (e.get("materialIds") or "").split(",") if i.strip()]})
        for k in e: walk(k, W, p, visible)
    for k in i3d.find("Scene"): walk(k, identity(), [], True)
    return z, n, root, geo, insts

def world(M, p):
    x, y, z = p
    return (M[0][0]*x+M[0][1]*y+M[0][2]*z+M[0][3], M[2][0]*x+M[2][1]*y+M[2][2]*z+M[2][3])
