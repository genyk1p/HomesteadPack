"""Homestead: the models and textures of the box modules, the hoppers and the route recorders — all drawn here, no outside art
(todo/homestead-beta-tz.md, Б1).

    python gen_models.py            write the files (only those whose content changes)
    python gen_models.py --check    write nothing; list what differs (exit 0)
    python gen_models.py --strict   as --check, exit 3 if anything differs
The check compares the mod's files with what this script makes, pictures by their pixels.

Written (GameData/Homestead/Models/..., the icon — in GameData/Homestead/Icons):
  Box/box.mu, box_<scheme>.png             a container 1 × 2 × 1 m: the square cargo containers (by MODEL scale), drills, depot,
                                           terminal, pad kit and the base modules
  Hopper/hopper250.mu, hopper375.mu, hopper_<scheme>.png      the hoppers' tanks, 2.5 and 3.75 m
  Recorder/recorder.mu, recorder_<scheme>.png                 the route's transporter and connector
  crew-transfers.png                       the button of the crew flights window (SpaceCenterFlightsWindow.cs)

What the saves and the base's cells depend on, and so must not change (SIZES, checked at every run): the outer size of what is
seen and of the collider, the model's origin, the names of the hopper's end pieces (F125Top, F125Bot, F250Top, F250Bot), which
ModuleStructuralNode shows and hides by the nodes of the part.
  - «Top» and «Bot» are in the model's axes; the hoppers' MODEL nodes turn it (rotation), in the 3.75 m one top to bottom.
  - The end pieces have no collider, as before: a part on a node past the end touches the piece it sees.

.mu is the game's own model file (PartReader in Assembly-CSharp): objects with names, colliders, materials — nothing has to be
added by a module in the game, unlike a .dae (Homestead_PlainModel).
"""
from __future__ import annotations

import argparse
import io
import math
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

MOD = Path(__file__).resolve().parents[1]
MODELS = MOD / "GameData" / "Homestead" / "Models"

# file -> {object or "collider": (min, max)}, m, about the model's origin: what the parts had before this script
SIZES = {
    "Box/box.mu": {"seen": ((-0.5, -1, -0.5), (0.5, 1, 0.5)), "collider": ((-0.5, -1, -0.5), (0.5, 1, 0.5))},
    "Hopper/hopper250.mu": {
        "seen": ((-1.3, -2, -1.35), (1.3, 2, 1.35)), "collider": ((-1.2075, -2, -1.2075), (1.2075, 2, 1.2075)),
        "F125Top": ((-1.25, 2, -1.25), (1.25, 2.5, 1.25)), "F125Bot": ((-1.25, -2.5, -1.25), (1.25, -2, 1.25))},
    "Hopper/hopper375.mu": {
        "seen": ((-1.925, -3, -1.975), (1.925, 3, 1.975)), "collider": ((-1.875, -3, -1.875), (1.875, 3, 1.875)),
        "F250Top": ((-1.875, 3, -1.875), (1.875, 3.5, 1.875)), "F250Bot": ((-1.875, -3.5, -1.875), (1.875, -3, 1.875)),
        "F125Top": ((-1.25, 3.5, -1.25), (1.25, 4, 1.25)), "F125Bot": ((-1.25, -4, -1.25), (1.25, -3.5, 1.25))},
    "Recorder/recorder.mu": {"seen": ((-0.12, -0.18, -0.142), (0.12, 0.18, 0.056)),
                             "collider": ((-0.12, -0.18, -0.125), (0.12, 0.18, -0.005))},
}
SIZE_MATCH = 0.0015   # m

# The paint by what the part does: (body, band). Pad kit: concrete with hazard stripes; bioreactor: light with lime bands.
LIGHT, DARK = (214, 212, 202), (66, 71, 77)
BOX_SCHEMES = {
    "container": ((196, 196, 190), DARK), "yellow": ((208, 158, 38), DARK), "orange": ((190, 90, 34), LIGHT),
    "green": ((82, 126, 62), LIGHT), "blue": ((54, 98, 146), LIGHT), "gray": ((104, 109, 114), LIGHT),
    "bio": ((184, 192, 176), (112, 160, 34)), "pad": ((156, 150, 140), "hazard"),
}
HOPPER_SCHEMES = {"fuel": (164, 54, 38), "harvest": (214, 164, 40), "life": (82, 132, 62), "make": (196, 94, 34)}
RECORDER_SCHEMES = {"orange": (206, 104, 34), "green": (82, 132, 62)}
HOPPER_BODY = (178, 180, 178)
STEEL = (88, 92, 97)
GLOSS = 70            # the pictures' alpha: KSP/Specular shines by it


def fail(msg: str) -> None:
    raise SystemExit(f"gen_models: {msg}")


# ---------------------------------------------------------------- geometry

class Mesh:
    """Triangles with their own corner normals and texture places. Every face is given with the direction it looks in; the order
    of its corners is then set so that the game shows it from that side."""

    def __init__(self) -> None:
        self.v, self.n, self.uv, self.t = [], [], [], []

    def face(self, pts, normals, uvs) -> None:
        """A convex face: corners in order, a normal a corner (or one for all), places in the picture."""
        if isinstance(normals[0], (int, float)):
            normals = [normals] * len(pts)
        at = len(self.v)
        self.v += [tuple(map(float, p)) for p in pts]
        self.n += [unit(n) for n in normals]
        self.uv += uvs
        look = [sum(n[i] for n in normals) for i in range(3)]
        for i in range(1, len(pts) - 1):
            a, b, c = at, at + i, at + i + 1
            e, f = sub(self.v[b], self.v[a]), sub(self.v[c], self.v[a])
            turn = dot(cross(e, f), look)
            if abs(turn) < 1e-12:
                continue
            self.t += [(a, b, c) if turn > 0 else (a, c, b)]

    def box(self, lo, hi, pic) -> None:
        for axis in range(3):
            u, w = [i for i in range(3) if i != axis]
            for side, at in ((-1, lo[axis]), (1, hi[axis])):
                pts = []
                for cu, cw in ((0, 0), (1, 0), (1, 1), (0, 1)):
                    p = [0.0] * 3
                    p[axis], p[u], p[w] = at, (lo, hi)[cu][u], (lo, hi)[cw][w]
                    pts.append(p)
                n = [0, 0, 0]
                n[axis] = side
                self.face(pts, n, pic.corners())

    def lathe(self, profile, seg, pic, axis=1, centre=(0, 0, 0), smooth=True) -> None:
        """A turned body: profile [(along, radius)…] round an axis, its side only; the picture once round it."""
        a0, a1 = profile[0][0], profile[-1][0]
        for (y0, r0), (y1, r1) in zip(profile, profile[1:]):
            slope = (r0 - r1, abs(y1 - y0)) if y1 != y0 else (math.copysign(1, r0 - r1), 0)
            for i in range(seg):
                ring = []
                for k in (i, i + 1):
                    ang = 2 * math.pi * k / seg
                    ring.append((math.cos(ang), math.sin(ang), k / seg))
                mid = 2 * math.pi * (i + 0.5) / seg
                pts, ns, uvs = [], [], []
                for (c, s, u), (y, r) in ((ring[0], (y0, r0)), (ring[1], (y0, r0)), (ring[1], (y1, r1)), (ring[0], (y1, r1))):
                    nc, ns_ = (c, s) if smooth else (math.cos(mid), math.sin(mid))
                    pts.append(place((r * c, y, r * s), axis, centre))
                    ns.append(place((nc * slope[1], slope[0] if y1 >= y0 else -slope[0], ns_ * slope[1]), axis, (0, 0, 0)))
                    uvs.append(pic.at(u, (y - a0) / (a1 - a0) if a1 != a0 else 0.5))
                self.face(pts, ns, uvs)

    def disc(self, y, r, seg, pic, look, axis=1, centre=(0, 0, 0)) -> None:
        pts, uvs = [], []
        for i in range(seg):
            ang = 2 * math.pi * i / seg
            c, s = math.cos(ang), math.sin(ang)
            pts.append(place((r * c, y, r * s), axis, centre))
            uvs.append(pic.at(0.5 + c / 2, 0.5 + s / 2))
        self.face(pts, place((0, look, 0), axis, (0, 0, 0)), uvs)

    def bounds(self):
        return (tuple(min(p[i] for p in self.v) for i in range(3)), tuple(max(p[i] for p in self.v) for i in range(3)))


def sub(a, b):
    return [a[i] - b[i] for i in range(3)]


def dot(a, b):
    return sum(a[i] * b[i] for i in range(3))


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def unit(a):
    k = math.sqrt(dot(a, a))
    return tuple(x / k for x in a)


def place(p, axis, centre):
    """A point of a body turned round Y, put round another axis."""
    x, y, z = p
    q = {0: (y, x, z), 1: (x, y, z), 2: (x, z, y)}[axis]
    return tuple(q[i] + centre[i] for i in range(3))


class Pic:
    """A part of a picture, in its points from the top left; u to the right, v up, 0…1 inside it."""
    EDGE = 5   # points left out at its edges: smaller copies of the picture mix neighbours

    def __init__(self, size, x0, y0, x1, y1):
        self.size, self.box = size, (x0, y0, x1, y1)

    def at(self, u, v):
        x0, y0, x1, y1 = self.box
        e = self.EDGE
        x = x0 + e + u * (x1 - x0 - 2 * e)
        y = y1 - e - v * (y1 - y0 - 2 * e)
        return (x / self.size[0], 1 - y / self.size[1])

    def corners(self):
        return [self.at(0, 0), self.at(1, 0), self.at(1, 1), self.at(0, 1)]


# ---------------------------------------------------------------- .mu

class Node:
    def __init__(self, name, mesh=None, collider=None, box=None, children=()):
        self.name, self.mesh, self.collider, self.box, self.children = name, mesh, collider, box, list(children)

    def all(self):
        yield self
        for c in self.children:
            yield from c.all()


def s(text: str) -> bytes:
    raw = text.encode("utf-8")
    if len(raw) > 127:
        fail(f"a name longer than 127 bytes: {text}")
    return bytes([len(raw)]) + raw


def mesh_bytes(m: Mesh, seen: bool) -> bytes:
    out = struct.pack("<3i", 13, len(m.v), 1)
    out += struct.pack("<i", 14) + b"".join(struct.pack("<3f", *p) for p in m.v)
    if seen:
        out += struct.pack("<i", 15) + b"".join(struct.pack("<2f", *p) for p in m.uv)
        out += struct.pack("<i", 17) + b"".join(struct.pack("<3f", *p) for p in m.n)
    idx = [i for t in m.t for i in t]
    return out + struct.pack("<2i", 19, len(idx)) + struct.pack(f"<{len(idx)}i", *idx) + struct.pack("<i", 22)


def node_bytes(n: Node) -> bytes:
    out = s(n.name) + struct.pack("<10f", 0, 0, 0, 0, 0, 0, 1, 1, 1, 1)
    out += struct.pack("<i", 24) + s("Untagged") + struct.pack("<i", 0)
    if n.collider is not None:
        out += struct.pack("<i2?", 25, False, True) + mesh_bytes(n.collider, False)
    if n.box is not None:
        lo, hi = n.box
        out += struct.pack("<i?6f", 28, False, *[hi[i] - lo[i] for i in range(3)], *[(hi[i] + lo[i]) / 2 for i in range(3)])
    if n.mesh is not None:
        out += struct.pack("<i", 7) + mesh_bytes(n.mesh, True)
        out += struct.pack("<i2?2i", 8, True, True, 1, 0)
    for c in n.children:
        out += struct.pack("<i", 0) + node_bytes(c) + struct.pack("<i", 1)
    return out


def mu_bytes(root: Node, picture: str) -> bytes:
    """One material (KSP/Specular) and its picture, a file beside the model."""
    mat = s("homestead") + s("KSP/Specular") + struct.pack("<i", 3)
    mat += s("_MainTex") + struct.pack("<2i4f", 4, 0, 1, 1, 0, 0)
    mat += s("_SpecColor") + struct.pack("<i4f", 0, 0.35, 0.35, 0.35, 1)
    mat += s("_Shininess") + struct.pack("<if", 2, 0.3)
    body = node_bytes(root) + struct.pack("<2i", 10, 1) + mat + struct.pack("<2i", 12, 1) + s(picture) + struct.pack("<i", 0)
    return struct.pack("<2i", 76543, 5) + s(root.name) + body


# ---------------------------------------------------------------- the box

BOX_PX = (1024, 1024)
BOX_SIDE, BOX_CAP = Pic(BOX_PX, 0, 0, 512, 1024), Pic(BOX_PX, 512, 0, 1024, 512)
BOX_STEEL, BOX_CORNER = Pic(BOX_PX, 512, 512, 768, 768), Pic(BOX_PX, 768, 512, 1024, 768)
BOX_RING = Pic(BOX_PX, 512, 768, 1024, 1024)


def box_model() -> Node:
    m = Mesh()
    w, h, corner, beam = 0.5, 1.0, 0.12, 0.07
    inner = w - beam
    for x in (-1, 1):
        for z in (-1, 1):
            for y in (-1, 1):   # corner blocks
                m.box(*span((x * (w - corner), x * w), (y * (h - corner), y * h), (z * (w - corner), z * w)), BOX_CORNER)
            m.box(*span((x * inner, x * w), (-(h - corner), h - corner), (z * inner, z * w)), BOX_STEEL)   # posts
    for a in (-1, 1):
        for y0, y1, deep in ((h - beam, h, w), (-h, -h + beam, w), (-beam / 2, beam / 2, w - 0.012)):   # beams round it
            reach = w - corner if deep == w else inner
            m.box(*span((-reach, reach), (y0, y1), (a * inner, a * deep)), BOX_STEEL)
            m.box(*span((a * inner, a * deep), (y0, y1), (-reach, reach)), BOX_STEEL)
    # the sides: a sheet pressed in ribs, above and below the middle beam
    ribs, back, front = 7, 0.452, 0.474
    step = 2 * inner / ribs
    line = []
    for i in range(ribs):
        x = -inner + i * step
        line += [(x, back), (x + step * 0.25, back), (x + step * 0.38, front), (x + step * 0.87, front)]
    line.append((inner, back))
    for y0, y1 in ((beam / 2, h - beam), (-h + beam, -beam / 2)):
        for (xa, da), (xb, db) in zip(line, line[1:]):
            for turn in range(4):
                def put(x, d, y):
                    return {0: (x, y, d), 1: (d, y, -x), 2: (-x, y, -d), 3: (-d, y, x)}[turn]
                n = put(-(db - da), xb - xa, 0)
                uv = [BOX_SIDE.at(0.5 + x / (2 * inner), 0.5 + y / (2 * h)) for x, y in ((xa, y0), (xb, y0), (xb, y1), (xa, y1))]
                m.face([put(xa, da, y0), put(xb, db, y0), put(xb, db, y1), put(xa, da, y1)], n, uv)
    for y in (-1, 1):   # the ends: a plate and a ring the neighbour's node touches
        plate = [(-inner, y * 0.965, -inner), (inner, y * 0.965, -inner), (inner, y * 0.965, inner), (-inner, y * 0.965, inner)]
        m.face(plate, (0, y, 0), BOX_CAP.corners())
        m.lathe([(y * 0.965, 0.34), (y, 0.34)], 24, BOX_RING)
        m.disc(y, 0.34, 24, BOX_CAP, y)
    return Node("box", mesh=m, box=((-w, -h, -w), (w, h, w)))


def span(*pairs):
    """((a, b) × 3) -> its low and high corners."""
    return [min(p) for p in pairs], [max(p) for p in pairs]


# ---------------------------------------------------------------- the hoppers

HOP_PX = (1024, 1024)
HOP_WRAP, HOP_CONE = Pic(HOP_PX, 0, 0, 1024, 512), Pic(HOP_PX, 0, 512, 1024, 640)
HOP_CAP, HOP_PORT, HOP_STEEL = Pic(HOP_PX, 0, 640, 384, 1024), Pic(HOP_PX, 384, 640, 768, 1024), Pic(HOP_PX, 768, 640, 1024, 1024)
SEG = 24   # a multiple of 4: the widest points lie on the axes


def hopper_model(name, r, h, port_x, port_z, port_r, pieces) -> Node:
    """r, h — the collider's radius and half height; pieces: (name, from, to, radius from, radius to)."""
    m = Mesh()
    rb, rim, band = r - 0.07, 0.12, 0.05
    m.lathe([(-h + rim, rb), (h - rim, rb)], SEG, HOP_WRAP)
    for y in (-1, 1):
        a, b = sorted((y * (h - rim), y * h))
        m.lathe([(a, rb), (a, r), (b, r), (b, rb)], SEG, HOP_STEEL)
        m.disc(y * h, r, SEG, HOP_CAP, y)
        c = y * h / 3
        m.lathe([(c - band, rb), (c - band, rb + 0.03), (c + band, rb + 0.03), (c + band, rb)], SEG, HOP_STEEL)
    for axis, reach in ((0, port_x), (2, port_z)):
        for side in (-1, 1):
            m.lathe([(side * rb * 0.85, port_r), (side * reach, port_r)], 20, HOP_STEEL, axis)
            m.disc(side * reach, port_r, 20, HOP_PORT, side, axis)
    hull = Mesh()
    hull.lathe([(-h, r), (h, r)], SEG, HOP_STEEL)
    for y in (-1, 1):
        hull.disc(y * h, r, SEG, HOP_STEEL, y)
    ends = []
    for piece, y0, y1, r0, r1 in pieces:
        p = Mesh()
        lip = 0.06 * (1 if y1 > y0 else -1)
        p.lathe([(y0, r0), (y0 + lip, r0)], SEG, HOP_STEEL)
        p.lathe([(y0 + lip, r0), (y1 - lip, r1)], SEG, HOP_CONE)
        p.lathe([(y1 - lip, r1), (y1, r1)], SEG, HOP_STEEL)
        look = 1 if y1 > y0 else -1
        p.disc(y1, r1, SEG, HOP_CAP, look)
        p.disc(y0, r0, SEG, HOP_CAP, -look)
        ends.append(Node(piece, mesh=p))
    return Node(name, mesh=m, children=[Node("COL", collider=hull)] + ends)


# ---------------------------------------------------------------- the recorder

REC_PX = (256, 256)
REC_FACE, REC_SIDE, REC_STEEL = Pic(REC_PX, 0, 0, 128, 192), Pic(REC_PX, 128, 0, 256, 128), Pic(REC_PX, 128, 128, 256, 256)


def recorder_model() -> Node:
    m = Mesh()
    m.box((-0.12, -0.18, -0.118), (0.12, 0.18, -0.02), REC_SIDE)
    m.box((-0.1, -0.16, -0.02), (0.1, 0.16, 0.056), REC_STEEL)
    m.face([(-0.105, -0.165, -0.125), (0.105, -0.165, -0.125), (0.105, 0.165, -0.125), (-0.105, 0.165, -0.125)], (0, 0, -1),
           [REC_FACE.at(1, 0), REC_FACE.at(0, 0), REC_FACE.at(0, 1), REC_FACE.at(1, 1)])
    edge = [((-0.12, -0.18), (0.12, -0.18)), ((0.12, -0.18), (0.12, 0.18)), ((0.12, 0.18), (-0.12, 0.18)), ((-0.12, 0.18), (-0.12, -0.18))]
    for (ax, ay), (bx, by) in edge:   # the bevel round the face
        def inn(x, y):
            return (math.copysign(0.105, x), math.copysign(0.165, y), -0.125)
        m.face([(ax, ay, -0.118), (bx, by, -0.118), inn(bx, by), inn(ax, ay)], (ax + bx, ay + by, -0.3), REC_STEEL.corners())
    for x in (-0.06, 0.06):   # the stub aerials
        m.lathe([(-0.125, 0.014), (-0.142, 0.014)], 10, REC_STEEL, 2, (x, 0.13, 0))
        m.disc(-0.142, 0.014, 10, REC_STEEL, -1, 2, (x, 0.13, 0))
    return Node("recorder", mesh=m, box=((-0.12, -0.18, -0.125), (0.12, 0.18, -0.005)))


# ---------------------------------------------------------------- pictures

def shade(c, k):
    return tuple(max(0, min(255, round(x * k))) for x in c)


class Paint:
    def __init__(self, size, base, seed):
        self.im = Image.new("RGB", size, base)
        self.d = ImageDraw.Draw(self.im)
        self.rng = np.random.default_rng(seed)

    def rect(self, box, fill):
        self.d.rectangle((box[0], box[1], box[2] - 1, box[3] - 1), fill=fill)

    def hazard(self, box, pitch=64):
        """Yellow and black slanting stripes."""
        x0, y0, x1, y1 = box
        tile = Image.new("RGB", (x1 - x0, y1 - y0), (212, 166, 36))
        d = ImageDraw.Draw(tile)
        hgt = y1 - y0
        for x in range(-hgt - pitch, x1 - x0 + pitch, pitch):
            d.polygon([(x, hgt), (x + pitch // 2, hgt), (x + pitch // 2 + hgt, 0), (x + hgt, 0)], fill=(38, 38, 38))
        self.im.paste(tile, (x0, y0))

    def bolts(self, pts, r, c):
        for x, y in pts:
            self.d.ellipse((x - r, y - r, x + r, y + r), fill=shade(c, 0.55))
            self.d.ellipse((x - r + 1, y - r + 1, x + r - 2, y + r - 2), fill=shade(c, 1.2))

    def wear(self, box, edge, depth, spread):
        """Dirt in soft spots over a part of the picture and darker edges (edge points wide, 0 — none)."""
        x0, y0, x1, y1 = box
        a = np.asarray(self.im).astype(np.float32).copy()
        w, h = x1 - x0, y1 - y0
        k = np.ones((h, w), np.float32)
        for cells, amp in ((8, spread), (32, spread * 0.6)):
            small = self.rng.random((cells, cells), dtype=np.float32) * 2 - 1
            big = Image.fromarray(small, mode="F").resize((w, h), Image.BICUBIC)
            k += np.asarray(big) * amp
        if edge:
            yy, xx = np.mgrid[0:h, 0:w]
            near = np.minimum(np.minimum(xx, w - 1 - xx), np.minimum(yy, h - 1 - yy)).astype(np.float32)
            k *= 1 - depth * np.clip(1 - near / edge, 0, 1) ** 2
        a[y0:y1, x0:x1] *= k[:, :, None]
        self.im = Image.fromarray(np.clip(a, 0, 255).round().astype(np.uint8), "RGB")
        self.d = ImageDraw.Draw(self.im)

    def done(self) -> Image.Image:
        out = self.im.convert("RGBA")
        out.putalpha(GLOSS)
        return out


def box_picture(body, band) -> Image.Image:
    p = Paint(BOX_PX, STEEL, 7)
    p.rect(BOX_SIDE.box, body)
    stripes = ((150, 262), (640, 700))            # a wide band on the upper sheet, a thin one on the lower
    for y0, y1 in stripes:
        if band == "hazard":
            p.hazard((0, y0, 512, y1))
        else:
            p.rect((0, y0, 512, y1), band)
    dark = DARK if band == "hazard" else band
    p.rect((300, 800, 452, 892), shade(body, 0.62))          # the plate with the seals' marks
    p.rect((306, 806, 446, 886), shade(LIGHT, 0.86))
    for i in range(4):
        p.rect((318, 818 + i * 16, 434 - i * 22, 825 + i * 16), shade(DARK, 0.9))
    p.wear(BOX_SIDE.box, 46, 0.45, 0.07)
    x0, y0, x1, y1 = BOX_CAP.box
    p.rect(BOX_CAP.box, shade(body, 0.82))
    cx, cy = (x0 + x1) // 2, (y0 + y1) // 2
    p.d.ellipse((cx - 200, cy - 200, cx + 200, cy + 200), fill=STEEL, outline=shade(STEEL, 0.5), width=6)
    p.d.ellipse((cx - 150, cy - 150, cx + 150, cy + 150), fill=shade(STEEL, 0.8), outline=dark, width=12)
    for i in range(8):
        a = math.pi * i / 4 + math.pi / 8
        p.d.line((cx + 60 * math.cos(a), cy + 60 * math.sin(a), cx + 138 * math.cos(a), cy + 138 * math.sin(a)),
                 fill=shade(STEEL, 0.5), width=8)
    p.bolts([(cx + 176 * math.cos(math.pi * i / 8), cy + 176 * math.sin(math.pi * i / 8)) for i in range(16)], 8, STEEL)
    p.wear(BOX_CAP.box, 30, 0.35, 0.06)
    p.wear(BOX_STEEL.box, 0, 0, 0.09)
    p.rect(BOX_CORNER.box, shade(STEEL, 0.78))
    p.d.ellipse((768 + 76, 512 + 48, 768 + 180, 512 + 208), fill=shade(STEEL, 0.3), outline=shade(STEEL, 1.15), width=6)
    p.wear(BOX_CORNER.box, 24, 0.4, 0.08)
    p.wear(BOX_RING.box, 0, 0, 0.08)
    return p.done()


def hopper_picture(band) -> Image.Image:
    p = Paint(HOP_PX, STEEL, 11)
    p.rect(HOP_WRAP.box, HOPPER_BODY)
    for y0, y1 in ((20, 120), (392, 492)):      # coloured bands above and below, the seams of the sheets between
        p.rect((0, y0, 1024, y1), band)
    for i in range(8):
        x = 64 + i * 128
        p.rect((x - 2, 0, x + 2, 512), shade(HOPPER_BODY, 0.55))
        p.bolts([(x + dx, y) for dx in (-12, 12) for y in range(140, 385, 40)], 4, HOPPER_BODY)
    for y in (126, 256, 386):
        p.rect((0, y - 2, 1024, y + 2), shade(HOPPER_BODY, 0.55))
    for i in range(0, 8, 2):                    # hatches between the ports
        x = 128 * i + 128
        p.d.rounded_rectangle((x - 40, 150, x + 40, 236), 14, fill=shade(HOPPER_BODY, 0.8), outline=shade(HOPPER_BODY, 0.45), width=4)
        p.rect((x - 24, 186, x + 24, 198), band)
    p.wear(HOP_WRAP.box, 0, 0, 0.07)
    p.rect(HOP_CONE.box, shade(HOPPER_BODY, 0.86))
    for i in range(16):
        p.rect((32 + i * 64 - 2, 512, 32 + i * 64 + 2, 640), shade(HOPPER_BODY, 0.5))
    p.rect((0, 560, 1024, 584), band)
    p.wear(HOP_CONE.box, 0, 0, 0.07)
    for box, rings in ((HOP_CAP.box, ((186, 1.0), (150, 0.8), (96, 0.62), (40, 0.9))), (HOP_PORT.box, ((186, 1.1), (140, 0.55), (110, 0.85)))):
        cx, cy = (box[0] + box[2]) // 2, (box[1] + box[3]) // 2
        for r, k in rings:
            p.d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=shade(STEEL, k), outline=shade(STEEL, 0.45), width=4)
        p.bolts([(cx + 168 * math.cos(math.pi * i / 10), cy + 168 * math.sin(math.pi * i / 10)) for i in range(20)], 6, STEEL)
        p.d.arc((cx - 128, cy - 128, cx + 128, cy + 128), 0, 360, fill=band, width=10)
        p.wear(box, 0, 0, 0.06)
    p.wear(HOP_STEEL.box, 0, 0, 0.08)
    return p.done()


def recorder_picture(body) -> Image.Image:
    p = Paint(REC_PX, STEEL, 3)
    p.rect(REC_FACE.box, body)
    p.rect((14, 20, 114, 72), (30, 36, 38))                      # the screen and its graph
    p.d.line([(20, 58), (38, 46), (54, 54), (72, 34), (90, 42), (108, 28)], fill=(126, 206, 140), width=3)
    for i in range(3):
        p.d.ellipse((18 + i * 34, 88, 40 + i * 34, 110), fill=(44, 46, 48), outline=LIGHT, width=2)
    p.rect((14, 130, 114, 140), LIGHT)
    p.rect((14, 150, 80, 158), LIGHT)
    p.wear(REC_FACE.box, 10, 0.35, 0.05)
    p.rect(REC_SIDE.box, shade(body, 0.85))
    p.wear(REC_SIDE.box, 12, 0.35, 0.05)
    p.wear(REC_STEEL.box, 0, 0, 0.08)
    return p.done()


def crew_icon() -> Image.Image:
    """Two figures and the arrows between places: 36 × 36, light on nothing, drawn eight times larger."""
    k = 8
    im = Image.new("RGBA", (36 * k, 36 * k), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    c = (234, 229, 214, 255)
    for x in (11, 25):
        d.ellipse(((x - 4) * k, 3 * k, (x + 4) * k, 11 * k), fill=c)
        d.pieslice(((x - 6) * k, 12 * k, (x + 6) * k, 28 * k), 180, 360, fill=c)
    g = (227, 176, 75, 255)
    d.rectangle((8 * k, 25 * k, 27 * k, 27 * k), fill=g)
    d.polygon([(26 * k, 22.5 * k), (32 * k, 26 * k), (26 * k, 29.5 * k)], fill=g)
    d.rectangle((9 * k, 31 * k, 28 * k, 33 * k), fill=g)
    d.polygon([(10 * k, 28.5 * k), (4 * k, 32 * k), (10 * k, 35.5 * k)], fill=g)
    return im.resize((36, 36), Image.LANCZOS)


# ---------------------------------------------------------------- all the files

def check_sizes(url: str, root: Node) -> None:
    want = dict(SIZES[url])
    for n in root.all():
        if n.mesh is not None:
            same_size(url, n.name, n.mesh.bounds(), want.pop("seen" if n is root else n.name, None))
        got = n.collider.bounds() if n.collider is not None else n.box
        if got is not None:
            same_size(url, "collider", got, want.pop("collider", None))
    if want:
        fail(f"{url}: no {', '.join(want)} in the model")


def same_size(url, what, got, want) -> None:
    if want is None:
        fail(f"{url}: «{what}» is not in SIZES")
    if any(abs(a - b) > SIZE_MATCH for g, w in zip(got, want) for a, b in zip(g, w)):
        fail(f"{url}, {what}: {[[round(x, 4) for x in g] for g in got]}, must be {want}")


def build() -> dict[Path, bytes | Image.Image]:
    models = {
        "Box/box.mu": (box_model(), "box_container.png"),
        "Hopper/hopper250.mu": (hopper_model("hopper250", 1.2075, 2.0, 1.3, 1.35, 0.4, [
            ("F125Top", 2.0, 2.5, 1.25, 0.625), ("F125Bot", -2.0, -2.5, 1.25, 0.625)]), "hopper_fuel.png"),
        "Hopper/hopper375.mu": (hopper_model("hopper375", 1.875, 3.0, 1.925, 1.975, 0.8, [
            ("F250Top", 3.0, 3.5, 1.875, 1.25), ("F250Bot", -3.0, -3.5, 1.875, 1.25),
            ("F125Top", 3.5, 4.0, 1.25, 0.625), ("F125Bot", -3.5, -4.0, 1.25, 0.625)]), "hopper_fuel.png"),
        "Recorder/recorder.mu": (recorder_model(), "recorder_orange.png"),
    }
    files = {}
    for url, (root, picture) in models.items():
        check_sizes(url, root)
        files[MODELS / url] = mu_bytes(root, picture)
    for name, (body, band) in BOX_SCHEMES.items():
        files[MODELS / "Box" / f"box_{name}.png"] = box_picture(body, band)
    for name, band in HOPPER_SCHEMES.items():
        files[MODELS / "Hopper" / f"hopper_{name}.png"] = hopper_picture(band)
    for name, body in RECORDER_SCHEMES.items():
        files[MODELS / "Recorder" / f"recorder_{name}.png"] = recorder_picture(body)
    files[MODELS.parent / "Icons" / "crew-transfers.png"] = crew_icon()
    return files


def same(path: Path, made) -> bool:
    if not path.exists():
        return False
    if isinstance(made, bytes):
        return path.read_bytes() == made
    with Image.open(path) as im:
        return im.mode == made.mode and im.size == made.size and im.tobytes() == made.tobytes()


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--check", action="store_true", help="write nothing, list what differs (exit 0)")
    ap.add_argument("--strict", action="store_true", help="as --check, exit 3 if anything differs")
    args = ap.parse_args()
    differ = [(path, made) for path, made in build().items() if not same(path, made)]
    for path, made in differ:
        print(f"{'differs' if args.check or args.strict else 'written'}: {path.relative_to(MOD).as_posix()}")
        if args.check or args.strict:
            continue
        path.parent.mkdir(parents=True, exist_ok=True)
        if isinstance(made, bytes):
            path.write_bytes(made)
        else:
            raw = io.BytesIO()
            made.save(raw, "PNG", optimize=True)
            path.write_bytes(raw.getvalue())
    print(f"gen_models: {len(differ)} file(s) {'differ' if args.check or args.strict else 'written'}")
    return 3 if args.strict and differ else 0


if __name__ == "__main__":
    sys.exit(main())
