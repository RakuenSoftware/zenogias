# SPDX-License-Identifier: AGPL-3.0-only
"""Retail jump explorer: which walk regions of a field connect by the player's jump.
Strict walking (no 0x800000, the body's classes, no steep uphill, layer changes only downward / level) gives regions; from
each region's boundary triangles the retail jump (retail_mover_cases' JumpSandbox: a7, 8008110c, the sprite tick, live)
is tried toward each of 8 headings, holding the direction; where it lands outside the known region, the new region is added.
usage: retail_jump_explore.py disc1.bin FIELD start_x,start_z goal_x,goal_z [goal...] > out.txt
Environment: HOPS=1|3 (jumps pressed at field frames 4 / 4, 26, 48 of 90, the direction held), STEP=0x200 (headings
tried), NEAR=units (start from every region triangle that near unknown firm ground, four points each), MATS=file (the
live material words, ValidateDiscOpening --dump-materials). Route steps: FIELD:X:Z:hAAA."""
import sys, math, json, collections
sys.path.insert(0, str(__import__('pathlib').Path(__file__).resolve().parent))
sys.path.insert(0, str(__import__('pathlib').Path(__file__).resolve().parents[2]))
import retail_mover_cases as M

image, field = sys.argv[1], sys.argv[2]
start = tuple(map(int, sys.argv[3].split(','))); goals = [tuple(map(int, a.split(','))) for a in sys.argv[4:]]
import os
HOPS = int(os.environ.get('HOPS', '1'))
meshes = M.meshes_of(image)
if os.environ.get('MATS'):
    # the live material words (the validator's --dump-materials): scripts rewrite them (80) before the player walks
    import struct
    data = bytearray(meshes[field]); base = struct.unpack_from('<I', data, 20)[0]
    words = [int(w) for w in open(os.environ['MATS']).read().split()]
    for i, w in enumerate(words):
        if base + 4 * i + 4 <= len(data): struct.pack_into('<I', data, base + 4 * i, w)
    meshes[field] = bytes(data)
mesh = M.Mesh(meshes[field]); box = M.JumpSandbox(image)
NL = len(mesh.layers) - 1; CLASSES = (0x24430 >> 8) & 7
tri = {}; 
for l in range(NL):
    for t in range(mesh.layers[l][0]): tri[(l, t)] = mesh.triangle(l, t)
def verts(n): return [mesh.vertex(n[0], v) for v in tri[n]['v']]
def cen(n): p = verts(n); return tuple(sum(c[i] for c in p) / 3 for i in range(3))
def inside(n, x, z):
    p = verts(n); s = [(p[(k+1)%3][0]-p[k][0])*(z-p[k][2])-(p[(k+1)%3][2]-p[k][2])*(x-p[k][0]) for k in range(3)]
    return all(v >= 0 for v in s) or all(v <= 0 for v in s)
def bad(n): w = tri[n]['word']; return bool(w & 0x800000) or bool(CLASSES & (w >> 5))
def steep(n): return bool(tri[n]['word'] & 0x400000)
cross = collections.defaultdict(list)
for n in tri:
    c = cen(n)
    for m in tri:
        if m[0] != n[0] and inside(m, c[0], c[2]):
            # the other surface's height at n's centre (plane through its corners)
            p = verts(m); (ax, ay, az), (bx, by, bz), (cx, cy, cz) = p
            ux, uy, uz, vx, vy, vz = bx-ax, by-ay, bz-az, cx-ax, cy-ay, cz-az
            nx, ny, nz = uy*vz-uz*vy, uz*vx-ux*vz, ux*vy-uy*vx
            h = ay - (nx*(c[0]-ax) + nz*(c[2]-az)) / ny if ny else ay
            if h >= c[1] - 2 and h - c[1] <= 40: cross[n].append(m)   # level or lower: walking off onto it
def walk_region(seeds):
    seen = set(s for s in seeds if not bad(s)); q = list(seen)
    while q:
        u = q.pop()
        for v in [(u[0], k) for k in tri[u]['n'] if k >= 0] + cross[u]:
            if v in seen or bad(v): continue
            if steep(v) and cen(v)[1] < cen(u)[1] - 2: continue
            seen.add(v); q.append(v)
    return seen
def locate_all(x, z): return [n for n in tri if inside(n, x, z)]
def jump(n, aim, at=None):
    x, _, z = at if at else cen(n); x, z = int(x), int(z)
    triangles, heights = [], []
    for l in range(NL):
        f, h = box.locate(x, z, l); triangles.append(f); heights.append(h)
    while len(triangles) < 4: triangles.append(0); heights.append(0)
    layer = n[0]; feet = heights[layer]
    pad = 0x1000; table = box.pad_direction(pad); view = (table - aim) & 0xfff
    hops = (4,) if HOPS == 1 else (4, 26, 48)
    pads = [[pad | (0x80 if f in hops else 0), 0x80 if f in hops else 0] for f in range(90)]
    case = dict(kind='jump', actor=dict(field=field, layer=layer, triangles=triangles, flags0=0x24430, flags4=0x04010400,
        position=[M.s32(x << 16), M.s32(feet << 16), M.s32(z << 16)], material=tri[n]['word'], walk_height=feet, ground=feet,
        normal=[0, -4096, 0], height=0x30, radius=16, view=view, alternate=0, launch=[0, 0, 0, 3], walk_animation=0xff, still=0, trail=0, keep_up=0), pads=pads)
    case['_mesh'] = meshes[field]
    frames = M.run_jump_case(box, case)
    # where the body first stands after the jump when that is firm ground; otherwise where it stands at the end, holding the
    # direction (a steep landing slides back)
    air = False
    for f in frames:
        if f['flags0'] & 0x800: air = True
        elif air:
            n2 = (f['layer'], f['triangles'][f['layer']])
            if n2 in tri and not steep(n2): return n2, (f['position'][0] >> 16, f['position'][1] >> 16, f['position'][2] >> 16)
            break
    f = frames[-1]; return (f['layer'], f['triangles'][f['layer']]), (f['position'][0] >> 16, f['position'][1] >> 16, f['position'][2] >> 16)
s0 = [n for n in locate_all(*start) if n[0] == 0][:1] or locate_all(*start)[:1]
region = walk_region(s0); regions = [region]; known = set(region); edges = []
goal_tris = {g: locate_all(*g) for g in goals}
print('start region', len(region), flush=True)
frontier = [region]; tried = 0
while frontier:
    r = frontier.pop(0)
    NEAR = int(os.environ.get('NEAR', '0'))
    if NEAR:
        # every region triangle near an unknown firm triangle (a stump, a ledge across a slope), from its centre and
        # half way to each corner
        firm = [cen(n) for n in tri if n not in known and not bad(n) and not steep(n)]
        boundary = [u for u in r if any((c[0] - cen(u)[0]) ** 2 + (c[2] - cen(u)[2]) ** 2 < NEAR * NEAR for c in firm)]
    else:
        boundary = [u for u in r if any(((u[0], k) not in known) for k in tri[u]['n'] if k >= 0)]
    print('boundary', len(boundary), flush=True)
    for u in boundary:
        c0 = cen(u); points = [c0] + ([((c0[0] + p[0]) / 2, 0, (c0[2] + p[2]) / 2) for p in verts(u)] if NEAR else [])
        for aim in range(0, 0x1000, int(os.environ.get('STEP', '0x200'), 16)):
          for point in points:
            tried += 1
            try: landed, at = jump(u, aim, point)
            except Exception as e: continue
            if landed in known or landed not in tri or bad(landed) or steep(landed): continue
            new = walk_region([landed]) - known
            if not new: continue
            known |= new; frontier.append(new)
            c = point; edges.append((u, aim, landed, at))
            print(f'jump from {u} at ({c[0]:.0f},{c[2]:.0f}) aim {aim:#x} -> {landed} at {at}: +{len(new)} triangles', flush=True)
            for g, ts in goal_tris.items():
                if any(t in known for t in ts): print('goal', g, 'reached', flush=True)
print('tried', tried, 'known', len(known), 'of', len(tri))
for g, ts in goal_tris.items(): print('goal', g, [(t, t in known) for t in ts])
