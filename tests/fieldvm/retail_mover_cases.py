# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the walk surface (FieldWalkSurface) and the move (FieldInterpreter.Commit) on real field walkmeshes.

Runs, in the MIPS sandbox of retail_field_cases.py with a disc field's walkmesh in memory as 80071198..80071280 leave it
(800afb18 base, 800afb20 materials, 800afb24 / 800afb34 / 800afb44 triangles, vertices, counts, 800afb54 layers):
- walk: the walk step 8007bac0 (ground) or 8007b814 (air / held / carried) for actor 0's script entity (a0 = the step,
  a2 = a zeroed wall-edge buffer, a3 = the direction), with their crossings 8007bef4 / 8007c694, the slide 8007b6c4, the
  heights 8007b07c, ratan2 8004b32c and 80099a4c live; the step, the return, +0 and +0x72 are compared.
- frame: the same step, then (when it was not blocked) the velocity +0x30 = the step and the move 80084a40(actor 0,
  carrier top, field entity, script entity, carrier count) with 8008492c, 8007d3d4, 80080968 and VectorNormal live; the
  trail write 80081c54 is stubbed (it has its own oracle) and the debug print skipped (800c268c = 1). Compared: +0, the
  triangles +8..+0xe, the layer +0x10, the material +0x14, the position +0x20..+0x28, the normal +0x50..+0x58, +0x72,
  +0x74, +0xf0, the model's lift +0x10 and ground +0x84, and the pad mask 800adb00.
The actor starts inside a triangle of a body layer with its triangles found by retail 8007b1c4 (some made stale or -1);
targeted cases start beside the field 15 gap (triangle 261 between the steep 254..256, around (597, -1151)), beside
field 15's 0x20000 slip triangles and field 14's steep (0x400000) and closed (0x800000) triangles, heading at them.
The C# test (`FieldVmTests mover --cases=<file>`) runs FieldWalkSurface.Step and FieldInterpreter.Commit on the same
state and compares every word above.

usage: retail_mover_cases.py disc1.bin out.json [cases per kind]
"""
import json, math, os, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0
sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base
import retail_camera_frame_cases as frame
from oracle.xenogears_disc import XenogearsDisc, unpack

ACTORS, ENTITIES, MODELS = base.ACTORS, base.ENTITIES, 0x80118000   # past the largest walkmesh (field 48, 0x13e1c bytes from 0x80100000)
SCRATCH = 0x80168000             # the step (3 words), the edge buffer (+0x20), 8007b1c4's point (+0x40) and normal (+0x50)
CONTROLLED, SUSPENDED, KEEP_UP, SETTLED, FREE, MASK, DEBUG = 0x800b226c, 0x800b21cc, 0x800b21cf, 0x800adc0c, 0x800adb98, 0x800adb00, 0x800c268c
TRAIL = 0x80081c54
EXTRA_GTE = frame.EXTRA_GTE
FIELDS = (14, 15, 1, 2, 4, 13, 3, 5, 10, 20, 22, 30, 40, 70, 102, 125, 171, 6, 7, 8, 9, 11, 12, 16, 17, 18, 19, 21, 23, 24,
          48, 51, 52, 57, 58, 65, 69, 71, 78, 86, 88, 94, 119, 164, 166)   # the last: several layers, triangles with depth bytes


def s32(v): return ((v + 0x80000000) & 0xffffffff) - 0x80000000


class MoverSandbox(base.Sandbox):
    def __init__(self, image):
        super().__init__(image)
        self.gte = base.FollowGte()
        for begin, end in EXTRA_GTE:
            for address in range(begin, end, 4):
                word = struct.unpack('<I', self.r(address, 4))[0]
                if word >> 26 in (0x12, 0x32, 0x3a) and address not in self.words:
                    self.words[address] = word; self.cpu.hook_add(UC_HOOK_CODE, self.coprocessor, begin=address, end=address)
        self.trails = []
        self.cpu.hook_add(UC_HOOK_CODE, self.trail, begin=TRAIL, end=TRAIL)
        self.snapshot = bytes(self.cpu.mem_read(0, 0x200000))

    def trail(self, cpu, address, size, user):
        self.trails.append(cpu.reg_read(UC_MIPS_REG_A0)); cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))

    def call(self, address, *arguments, stack=()):
        cpu = self.cpu; sp = 0x801fe000
        for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), arguments): cpu.reg_write(register, value & 0xffffffff)
        for index, value in enumerate(stack): self.w(sp + 0x10 + 4 * index, struct.pack('<I', value & 0xffffffff))
        cpu.reg_write(UC_MIPS_REG_SP, sp); cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(address, base.RETURN, count=2000000)
        if cpu.reg_read(UC_MIPS_REG_PC) != base.RETURN: raise RuntimeError(f'{address:08x} did not return')
        return s32(cpu.reg_read(UC_MIPS_REG_V0))

    def locate(self, x, z, layer):
        """8007b1c4(x, z, layer, &point, &normal): the triangle (0 when none) and the height."""
        triangle = self.call(0x8007b1c4, x, z, layer, SCRATCH + 0x40, stack=(SCRATCH + 0x50,))
        return triangle, struct.unpack('<h', self.r(SCRATCH + 0x42, 2))[0]


def meshes_of(image):
    found = {}
    with XenogearsDisc(image) as disc:
        for field in FIELDS:
            bundle = disc.field(field)
            if len(bundle) < 0x200: continue
            data = unpack(bundle[struct.unpack_from('<I', bundle, 0x134)[0]:])
            if 2 <= struct.unpack_from('<I', data)[0] <= 4: found[str(field)] = data
    return found


class Mesh:
    def __init__(self, data):
        self.data = data; self.layers = frame.layers(data); self.materials = struct.unpack_from('<I', data, 20)[0]
    def triangle(self, layer, index):
        count, offset, _ = self.layers[layer]
        a, b, c, ab, bc, ca, material, flags = struct.unpack_from('<6hBB', self.data, offset + index * 14)
        return dict(v=(a, b, c), n=(ab, bc, ca), material=material, flags=flags - 256 if flags >= 128 else flags, word=struct.unpack_from('<I', self.data, self.materials + 4 * material)[0])
    def vertex(self, layer, index):
        return struct.unpack_from('<3h', self.data, self.layers[layer][2] + index * 8)
    def inside(self, rng, layer, index):
        corners = [self.vertex(layer, v) for v in self.triangle(layer, index)['v']]
        w = [rng.random() + 0.05 for _ in range(3)]; t = sum(w)
        return tuple(int(round(sum(wi * c[axis] for wi, c in zip(w, corners)) / t)) for axis in (0, 2)), corners


def targeted(meshes, rng):
    """Start triangles beside the triangles the route met: (field, layer, triangle, aim point) lists."""
    found = []
    for field, bits in (('15', 0x20000), ('15', 0x400000), ('14', 0x400000), ('14', 0x800000)):
        if field not in meshes: continue
        mesh = Mesh(meshes[field])
        for layer in range(len(mesh.layers) - 1):
            for index in range(mesh.layers[layer][0]):
                t = mesh.triangle(layer, index)
                if t['word'] & bits: continue
                for edge, neighbour in enumerate(t['n']):
                    if neighbour >= 0 and mesh.triangle(layer, neighbour)['word'] & bits:
                        a, b = mesh.vertex(layer, t['v'][edge]), mesh.vertex(layer, t['v'][(edge + 1) % 3])
                        found.append((field, layer, index, ((a[0] + b[0]) // 2, (a[2] + b[2]) // 2)))
    return found


def make_case(rng, box, meshes, kind, target=None):
    if target and target[0] == 'gap':
        key = '15'; mesh = Mesh(meshes[key]); x, z = 597 + rng.randrange(-40, 41), -1151 + rng.randrange(-40, 41)
        layer = 0; aim = (597 + rng.randrange(-60, 61), -1151 + rng.randrange(-60, 61))
        if rng.random() < 0.5: aim = (rng.choice([540, 650]), -1151 + rng.randrange(-30, 31))
    elif target:
        key, layer, index, aim = target; mesh = Mesh(meshes[key]); (x, z), _ = mesh.inside(rng, layer, index)
    else:
        key = rng.choice(sorted(meshes)); mesh = Mesh(meshes[key]); layer = rng.randrange(len(mesh.layers) - 1)
        index = rng.randrange(mesh.layers[layer][0]); (x, z), _ = mesh.inside(rng, layer, index); aim = None
    frame.place_walkmesh(box, mesh.data)
    triangles, heights = [], []
    for l in range(len(mesh.layers) - 1):
        found, height = box.locate(x, z, l); triangles.append(found); heights.append(height)
    while len(triangles) < 4: triangles.append(0); heights.append(0)
    for l in range(len(mesh.layers) - 1):
        r = rng.random()
        if r < 0.06: triangles[l] = rng.choice([n for n in mesh.triangle(l, triangles[l])['n'] if n >= 0] or [triangles[l]])   # stale by one
        elif r < 0.08: triangles[l] = -1
    # Feet on the own surface or near another layer's (the layer choice and the ceiling test at their boundaries), or about
    # 0x40 above the surface (8007bac0's drop limit).
    others = [heights[l] for l in range(len(mesh.layers) - 1) if triangles[l] >= 0]
    feet = rng.choice([heights[layer]] * 3 + others) + rng.choice([0, 0, 0, 0, -1, 1, -rng.randrange(1, 40), rng.randrange(1, 20), -0x40, -0x3f, -0x41, -0x42])
    if aim is not None: direction = (-int(round(math.atan2(aim[1] - z, aim[0] - x) * 2048 / math.pi))) & 0xfff
    else: direction = rng.randrange(0x1000)
    speed = rng.choice([0x10000, 0x20000, 0x20000, 0x40000, 0x80000, rng.randrange(0x100000)] * 6 + [rng.randrange(0x400000, 0x4000000)])   # some cross 0x20 triangles
    step = [int(math.cos(direction * math.pi / 2048) * speed) & ~0xfff, rng.choice([0, 0, 0, rng.randrange(-0x40000, 0x40000)]), int(-math.sin(direction * math.pi / 2048) * speed) & ~0xfff]
    if rng.random() < 0.05: step = [0, step[1], 0]
    flags0 = rng.choice([0, 0x400, 0x400, 0x200, 0x100, 0x700, rng.randrange(0x800) & 0x700])
    for bit, p in ((0x800, 0.08), (0x1000, 0.08), (0x40000, 0.08), (0x4000000, 0.15), (0x1000000, 0.03), (0x10000, 0.03), (0x400000, 0.05), (0x2000, 0.1), (0x4000, 0.2)):
        if rng.random() < p: flags0 |= bit
    flags4 = 0
    for bit, p in ((1, 0.04), (2, 0.04), (4, 0.04), (8, 0.05), (0x10, 0.05), (0x20, 0.05), (0x200000, 0.03)):
        if rng.random() < p: flags4 |= bit
    word = Mesh(mesh.data).triangle(layer, triangles[layer])['word'] if triangles[layer] >= 0 else 0
    actor = dict(field=key, layer=layer, triangles=triangles, flags0=flags0, flags4=flags4,
                 position=[s32((x << 16) | rng.choice([0, 0, rng.randrange(0x10000)])), s32((feet << 16) | rng.choice([0, 0, 0, rng.randrange(0x10000)])), s32((z << 16) | rng.choice([0, 0, rng.randrange(0x10000)]))],
                 step=[s32(v) for v in step], direction=direction if rng.random() < 0.9 else rng.randrange(0x10000) - 0x8000, ground=kind_ground(rng, flags0),
                 material=word if rng.random() < 0.85 else rng.choice([0, 0x20000, 0x400000, 0x200000, rng.randrange(1 << 32)]),
                 walk_height=heights[layer] + rng.choice([0, 0, rng.randrange(-20, 20)]), elevation=feet + rng.choice([0, -10, 10]),
                 height=rng.choice([0, 0x30, 0x60, 0x90]), lift=rng.choice([0, 0, 0, 0, rng.randrange(-0x40000, 0x40000)]), gravity=rng.choice([0x10000, 0x10000, rng.randrange(0x20000)]),
                 model_ground=rng.choice([feet, feet, feet, heights[layer], rng.randrange(-300, 300)]), carrier=rng.choice([0xff] * 8 + [1]),
                 normal=[rng.randrange(-4096, 4097) for _ in range(3)], fall=rng.choice([0, 0x10000, rng.randrange(0x100000)]),
                 carrier_top=rng.choice([0x7fffffff] * 4 + [feet + rng.randrange(-20, 20)]), count=0, controlled=rng.choice([0, 0, 1]),
                 suspended=rng.choice([0] * 9 + [1]), keep_up=rng.choice([0] * 5 + [1]), velocity=[0, 0, 0])
    if rng.random() < 0.1: actor['carrier_top'] = actor['model_ground'] - 10 + rng.choice([-1, 0, 1, 10])
    if actor['carrier_top'] != 0x7fffffff: actor['count'] = rng.choice([0, 2])
    if rng.random() < 0.2:
        # A head height that reaches another layer's depth (top + 4 * flags byte) at about the feet.
        l = rng.randrange(len(mesh.layers) - 1)
        if triangles[l] >= 0:
            depth = heights[l] + 4 * max(0, mesh.triangle(l, triangles[l])['flags'])
            actor['height'] = max(0, min(0xffff, feet - depth + rng.choice([-1, 0, 1, 2])))
    return dict(kind=kind, actor=actor)


def kind_ground(rng, flags0):
    return (flags0 & 0x41800) == 0 and rng.random() < 0.9


def setup(box, case):
    a = case['actor']; entity, model, field = ENTITIES, MODELS, ACTORS
    box.w(0x800afb10, struct.pack('<I', ACTORS)); box.w(field + 4, struct.pack('<I', model)); box.w(field + 0x4c, struct.pack('<I', entity))
    box.w(entity, struct.pack('<II', a['flags0'], a['flags4'])); box.w(entity + 8, struct.pack('<4h', *a['triangles'])); box.w(entity + 0x10, struct.pack('<h', a['layer']))
    box.w(entity + 0x14, struct.pack('<I', a['material'])); box.w(entity + 0x1a, struct.pack('<H', a['height'])); box.w(entity + 0x20, struct.pack('<3i', *a['position']))
    box.w(entity + 0x30, struct.pack('<3i', *a['velocity'])); box.w(entity + 0x40, bytes(12)); box.w(entity + 0x50, struct.pack('<3i', *a['normal']))
    box.w(entity + 0x72, struct.pack('<h', a['walk_height'])); box.w(entity + 0x74, bytes([a['carrier']])); box.w(entity + 0xec, struct.pack('<h', a['elevation']))
    box.w(entity + 0xf0, struct.pack('<i', a['fall']))
    box.w(model + 0x10, struct.pack('<i', a['lift'])); box.w(model + 0x1c, struct.pack('<i', a['gravity'])); box.w(model + 0x84, struct.pack('<h', a['model_ground']))
    box.w(CONTROLLED, struct.pack('<I', a['controlled'])); box.w(SUSPENDED, bytes([a['suspended']])); box.w(KEEP_UP, bytes([a['keep_up']]))
    box.w(SETTLED, struct.pack('<I', 1)); box.w(FREE, struct.pack('<I', 0)); box.w(MASK, struct.pack('<H', 0x1234)); box.w(DEBUG, struct.pack('<I', 1))


def collect(box):
    entity, model = ENTITIES, MODELS
    f0, f4 = struct.unpack('<II', box.r(entity, 8))
    return dict(flags0=f0, flags4=f4, triangles=list(struct.unpack('<4h', box.r(entity + 8, 8))), layer=struct.unpack('<h', box.r(entity + 0x10, 2))[0],
                material=struct.unpack('<I', box.r(entity + 0x14, 4))[0], position=list(struct.unpack('<3i', box.r(entity + 0x20, 12))),
                normal=list(struct.unpack('<3i', box.r(entity + 0x50, 12))), walk_height=struct.unpack('<h', box.r(entity + 0x72, 2))[0], carrier=box.r(entity + 0x74, 1)[0],
                fall=struct.unpack('<i', box.r(entity + 0xf0, 4))[0], lift=struct.unpack('<i', box.r(model + 0x10, 4))[0], ground=struct.unpack('<h', box.r(model + 0x84, 2))[0],
                mask=struct.unpack('<H', box.r(MASK, 2))[0])


def run_case(box, case):
    box.cpu.mem_write(0, box.snapshot); box.trails = []
    a = case['actor']
    data = case['_mesh']; frame.place_walkmesh(box, data)
    setup(box, case)
    box.w(SCRATCH, struct.pack('<3i', *a['step'])); box.w(SCRATCH + 0x20, bytes(16))
    routine = 0x8007bac0 if a['ground'] else 0x8007b814
    result = box.call(routine, SCRATCH, ENTITIES, SCRATCH + 0x20, a['direction'])
    after = dict(result=result, step=list(struct.unpack('<3i', box.r(SCRATCH, 12))), walk=collect(box))
    if case['kind'] == 'frame' and result != -1:
        box.w(ENTITIES + 0x30, box.r(SCRATCH, 12))
        after['commit'] = box.call(0x80084a40, 0, a['carrier_top'], ACTORS, ENTITIES, stack=(a['count'],))
        after['moved'] = collect(box); after['trails'] = list(box.trails)
    return after


# ---- jump: the player's jump, frame by frame (a7, the actor frame 8008110c, the draw pass's sprite tick 80023210) ----
JUMP_SET, JUMP_OBJECT, JUMP_TRAVEL, JUMP_BANK = 0x80120000, 0x80120100, 0x80120200, 0x80121000
A7, ACTOR_FRAME, SPRITE_TICK, START_ANIMATION, PAD_RESET = 0x8009f5f4, 0x8008110c, 0x80023210, 0x800245d8, 0x80035db0
SCRIPTS, ENCOUNTER, MUL_MATRIX, TALK = 0x800a2030, 0x80079288, 0x8004920c, 0x8008399c   # the talk check has its own oracle (collision)
SCRIPT_ENTITY, ACTOR_COUNT, HELD, PRESSED, MENU, HOLD, ALTERNATE, VIEW = 0x800b0078, 0x800adbfc, 0x800afe9c, 0x800c2694, 0x800adb64, 0x800b2176, 0x800b2354, 0x800af98c
STILL, JUMP_TRAIL, TRAIL_HEAD, LAUNCH = 0x800adb02, 0x800adb28, 0x800b2360, 0x800b2340   # 800b2340 ticks, 2342 counter, 2344 enabled, 2346 animation
CHOICES = [0x800c2a14 + 0x498 * i for i in range(4)]
PAD_TABLE, CONTROL_TICK = 0x800adf68, 0x800adb68
POINTERS = (0x20, 0x24, 0x44, 0x48, 0x4c, 0x50, 0x54, 0x58, 0x60, 0x64, 0x68, 0x6c, 0x70, 0x74, 0x7c, 0x88)
# Pad bits: up 0x1000, right 0x2000, down 0x4000, left 0x8000; the jump is 0x80 (8009f748 / 8009f7a8).
DIRECTIONS = (0x1000, 0x2000, 0x4000, 0x8000, 0x3000, 0x6000, 0xc000, 0x9000)


def fei_bank(image):
    """Party drawing 0 (Fei): field file 5 (directory 4 entry 3), the bank 80076ac0 draws the leader from."""
    with XenogearsDisc(image) as disc: return unpack(disc.file(disc.dirs[4] + 3))


class JumpSandbox(MoverSandbox):
    def __init__(self, image):
        super().__init__(image)
        self.bank = fei_bank(image); self.resets = 0
        for address in (SCRIPTS, ENCOUNTER, MUL_MATRIX, TALK): self.cpu.hook_add(UC_HOOK_CODE, self.skip, begin=address, end=address)
        self.cpu.hook_add(UC_HOOK_CODE, self.reset, begin=PAD_RESET, end=PAD_RESET)
        for address in (0x8007bac0, 0x8007b814): self.cpu.hook_add(UC_HOOK_CODE, self.edge, begin=address, end=address)
        self.snapshot = bytes(self.cpu.mem_read(0, 0x200000))

    def trail(self, cpu, address, size, user): pass                       # the trail write 80081c54 runs live here
    def skip(self, cpu, address, size, user): cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))
    def reset(self, cpu, address, size, user): self.resets += 1
    def edge(self, cpu, address, size, user):
        # The walk's wall-edge buffer (a2, 80082bb8's stack) zeroed, as the port and the walk cases start it: retail reads
        # stale stack there when a probe is refused inside its start triangle (mover1's open point), which no port keeps.
        self.w(cpu.reg_read(UC_MIPS_REG_A2), bytes(16))
    def pad_direction(self, pad):
        return struct.unpack('<H', self.r(PAD_TABLE + 2 * ((pad >> 12) ^ 0xf), 2))[0]


def jump_record(position, ground):
    """The drawn object as the field's sprite setup leaves a party sprite (80076ac0 / 8002435c, XenoFieldHost.SetUpSprite):
    mode 1, rate 0x100 (+ac bits 7..18), +40 bits 8..12 = 3, scale 0xc00, speed scale 0x2000, gravity 0x10000, the actor's
    position and ground, outside a battle (+a8 bit 0); pointers are the sandbox's (the runtime keeps its own)."""
    r = bytearray(0xb4)
    struct.pack_into('<3i', r, 0, *position); struct.pack_into('<i', r, 0x1c, 0x10000); struct.pack_into('<H', r, 0x2c, 0xc00)
    struct.pack_into('<I', r, 0x3c, 1); struct.pack_into('<I', r, 0x40, 3 << 8); struct.pack_into('<H', r, 0x82, 0x2000)
    struct.pack_into('<h', r, 0x84, ground); r[0x8c] = 0x10; r[0x2b] = 0x2d; struct.pack_into('<I', r, 0xa8, 1); struct.pack_into('<I', r, 0xac, 0x100 << 7)
    return r


def make_jump_case(rng, box, meshes, target):
    """A standing actor on a walk layer: frames of pad words (a direction, the jump pressed once or held, or none), run until
    it has landed and walked on, or a fall from above its surface (drop)."""
    kind, field = target[0], target[1]
    mesh = Mesh(meshes[field]); frame.place_walkmesh(box, mesh.data)
    if kind == 'ledge':
        x, z, layer = target[2], target[3], target[4]
    elif kind in ('steep', 'class'):   # on (or beside) a triangle whose material is steep (0x400000) or has jump classes
        layer, index = target[2], target[3]; (x, z), _ = mesh.inside(rng, layer, index)
    else:
        layer = rng.randrange(len(mesh.layers) - 1)
        index = rng.randrange(mesh.layers[layer][0]); (x, z), _ = mesh.inside(rng, layer, index)
        if kind == 'floor':   # field 15's ravine floor (layer 0) under the gap and the ledges either side
            x, z, layer = rng.randrange(-900, -680), rng.randrange(-860, -740), 0
    triangles, heights = [], []
    for l in range(len(mesh.layers) - 1):
        found, height = box.locate(x, z, l); triangles.append(found); heights.append(height)
    while len(triangles) < 4: triangles.append(0); heights.append(0)
    if triangles[layer] <= 0 and heights[layer] == 0 and kind != 'ledge': return None
    feet = heights[layer] - (rng.randrange(8, 120) if kind == 'drop' else 0)
    word = mesh.triangle(layer, triangles[layer])['word']
    aim = target[5] if kind == 'ledge' else rng.randrange(0x1000)
    pad = rng.choice(DIRECTIONS); table = box.pad_direction(pad)
    view = (table - aim) & 0xfff if not table & 0x8000 else 0
    walk = rng.choice([0, 0, 1, 3, 8, 20]) if kind != 'ledge' else rng.choice([0, 1, 4, 10])
    frames = rng.randrange(60, 110)
    style = rng.choice(['press', 'press', 'hold', 'twice', 'still', 'none'] if kind not in ('ledge', 'drop', 'steep') else (['press', 'hold'] if kind == 'ledge' else ['still', 'still', 'press', 'hold'] if kind == 'steep' else ['none', 'press']))
    steer = rng.random() < 0.8 or kind == 'ledge'
    pads = []
    for f in range(frames):
        held = pad if steer or f < walk else 0
        if style == 'still': held = 0
        jump = (style == 'press' and f == walk) or (style == 'hold' and f >= walk) or (style == 'twice' and f in (walk, walk + rng.randrange(2, 40))) or (style == 'still' and f >= 40)
        pads.append([held | (0x80 if jump else 0), 0x80 if jump and (style != 'hold' or f == walk) else 0])
    flags0 = 0x24430 if rng.random() < 0.7 else (0x4000 | rng.choice([0, 0x400, 0x200, 0x600, 0x100]) | rng.choice([0, 0x20000, 0x30]))
    launch = [0, 0, 0, 3] if rng.random() < 0.85 else [rng.choice([0, 4, 10]), 0, 1, rng.choice([3, 3, 5])]   # 800b2340 ticks, 2342 counter, 2344 enabled, 2346 animation
    walk_animation = 0xff if rng.random() < 0.85 or kind == 'ledge' else rng.choice([1, 3, 5])   # +0xea (10 / 11's walk animation) overrides
    return dict(kind='jump', target=kind, actor=dict(
        field=field, layer=layer, triangles=triangles, flags0=flags0, flags4=rng.choice([0x04010400, 0x04010400, 0x10400, 0x400]),
        position=[s32(x << 16), s32(feet << 16), s32(z << 16)], record=jump_record([s32(x << 16), s32(feet << 16), s32(z << 16)], feet if kind != 'drop' else heights[layer]).hex(), material=word, walk_height=heights[layer], ground=feet if kind != 'drop' else heights[layer],
        normal=[0, -4096, 0], height=0x30, radius=16, view=view, alternate=0, launch=launch, walk_animation=walk_animation, still=0, trail=rng.randrange(0x20), keep_up=0),
        pads=pads)


def jump_setup(box, case):
    a = case['actor']; entity, model, field = ENTITIES, MODELS, ACTORS
    box.w(0x800afb10, struct.pack('<I', ACTORS)); box.w(ACTOR_COUNT, struct.pack('<I', 1)); box.w(CONTROLLED, struct.pack('<I', 0)); box.w(SCRIPT_ENTITY, struct.pack('<I', entity))
    box.w(field, bytes(0x5c)); box.w(field + 4, struct.pack('<I', model)); box.w(field + 0x4c, struct.pack('<I', entity)); box.w(field + 0x58, struct.pack('<H', 0x240))
    e = bytearray(0x140)
    struct.pack_into('<II4hh', e, 0, a['flags0'], a['flags4'], *a['triangles'], a['layer']); struct.pack_into('<I', e, 0x14, a['material'])
    struct.pack_into('<H', e, 0x1a, a['height']); struct.pack_into('<H', e, 0x1e, a['radius']); struct.pack_into('<3i', e, 0x20, *a['position'])
    struct.pack_into('<3i', e, 0x50, *a['normal']); struct.pack_into('<3h', e, 0x68, *[(v >> 16) for v in a['position']])
    struct.pack_into('<h', e, 0x72, a['walk_height']); e[0x74] = 0xff; e[0x75] = 0xff; struct.pack_into('<H', e, 0x76, 0x100)
    struct.pack_into('<H', e, 0xe4, 0); struct.pack_into('<HHH', e, 0xe6, 0, 0, a['walk_animation']); struct.pack_into('<HHH', e, 0x104, 0x8000, 0x8000, 0x8000)
    struct.pack_into('<h', e, 0x11e, 0x200)
    box.w(entity, e)
    record = jump_record(a['position'], a['ground'])
    struct.pack_into('<I', record, 0x20, JUMP_OBJECT); struct.pack_into('<I', record, 0x24, JUMP_SET); struct.pack_into('<I', record, 0x44, JUMP_BANK)
    struct.pack_into('<I', record, 0x48, JUMP_BANK); struct.pack_into('<I', record, 0x7c, JUMP_TRAVEL)
    table = struct.unpack_from('<I', box.bank, 4)[0]
    struct.pack_into('<I', record, 0x60, JUMP_BANK + table + ((struct.unpack_from('<H', box.bank, table)[0] & 0x3f) + 1) * 2)   # 8002435c: the alias table
    box.w(model, record); box.w(JUMP_OBJECT, bytes(0x54)); box.w(JUMP_OBJECT + 6, struct.pack('<3H', 0x1000, 0x1000, 0x1000)); box.w(JUMP_TRAVEL, bytes(0x20))
    bank = box.bank; box.w(JUMP_BANK, bank)
    table, frames, palettes = struct.unpack_from('<3I', bank, 4)
    box.w(JUMP_SET, struct.pack('<I4HII', JUMP_BANK + frames, 0, 0, 0, 0, JUMP_BANK + palettes, JUMP_BANK + table))
    box.w(0x800591ad, bytes([0])); box.w(0x80059198, struct.pack('<I', 1))
    box.w(SETTLED, struct.pack('<I', 1)); box.w(FREE, struct.pack('<I', 0)); box.w(MASK, struct.pack('<H', 0xffff)); box.w(DEBUG, struct.pack('<I', 1))
    box.w(SUSPENDED, bytes([0])); box.w(KEEP_UP, bytes([a['keep_up']])); box.w(0x800b234e, struct.pack('<h', 0)); box.w(0x800b21ce, bytes([0]))
    box.w(MENU, struct.pack('<I', 0xff)); box.w(HOLD, struct.pack('<h', 0)); box.w(ALTERNATE, bytes([a['alternate']])); box.w(VIEW, struct.pack('<h', a['view']))
    for address in CHOICES: box.w(address, struct.pack('<h', -1))
    box.w(STILL, struct.pack('<h', a['still'])); box.w(TRAIL_HEAD, struct.pack('<I', a['trail'])); box.w(JUMP_TRAIL, struct.pack('<I', 0x5a5a))
    box.w(LAUNCH, struct.pack('<4H', *a['launch']))
    box.w(0x800b218c, struct.pack('<h', 0x1000)); box.w(0x800b2178, struct.pack('<h', 0)); box.w(0x800b2176, struct.pack('<h', 0))


def jump_state(box):
    entity, model = ENTITIES, MODELS
    record = bytearray(box.r(model, 0xb4)); cursor = struct.unpack_from('<I', record, 0x64)[0]; header = struct.unpack_from('<I', record, 0x58)[0]
    for p in POINTERS: struct.pack_into('<I', record, p, 0)
    f0, f4 = struct.unpack('<II', box.r(entity, 8))
    return dict(flags0=f0, flags4=f4, triangles=list(struct.unpack('<4h', box.r(entity + 8, 8))), layer=struct.unpack('<h', box.r(entity + 0x10, 2))[0],
                material=struct.unpack('<I', box.r(entity + 0x14, 4))[0], position=list(struct.unpack('<3i', box.r(entity + 0x20, 12))),
                velocity=list(struct.unpack('<3i', box.r(entity + 0x30, 12))), normal=list(struct.unpack('<3i', box.r(entity + 0x50, 12))),
                walk_height=struct.unpack('<h', box.r(entity + 0x72, 2))[0], carrier=box.r(entity + 0x74, 1)[0], fall=struct.unpack('<i', box.r(entity + 0xf0, 4))[0],
                animation=struct.unpack('<h', box.r(entity + 0xe8, 2))[0], direction=list(struct.unpack('<2H', box.r(entity + 0x104, 4))),
                record=record.hex(), cursor=cursor - JUMP_BANK if cursor else -1, header=header - JUMP_BANK if header else -1, travel=box.r(JUMP_TRAVEL, 0x20).hex(),
                still=struct.unpack('<h', box.r(STILL, 2))[0], jump_trail=struct.unpack('<I', box.r(JUMP_TRAIL, 4))[0], launch_counter=struct.unpack('<h', box.r(LAUNCH + 2, 2))[0],
                mask=struct.unpack('<H', box.r(MASK, 2))[0], resets=box.resets)


def run_jump_case(box, case):
    box.cpu.mem_write(0, box.snapshot); box.trails = []; box.resets = 0
    frame.place_walkmesh(box, case['_mesh']); jump_setup(box, case)
    box.call(START_ANIMATION, MODELS, 0)                                    # the setup's animation 0 (80076f38)
    frames = []
    for held, pressed in case['pads']:
        box.w(HELD, struct.pack('<H', held)); box.w(PRESSED, struct.pack('<H', pressed))
        box.w(CONTROL_TICK, struct.pack('<I', 0))                         # 800a2030 (the scripts' frame) clears 800adb68 first
        box.call(A7)                                                       # the player's script: a7
        box.call(ACTOR_FRAME)                                              # 8008110c after the scripts (800a2030 skipped)
        field_flags = struct.unpack('<H', box.r(ACTORS + 0x58, 2))[0]; f0, f4 = struct.unpack('<II', box.r(ENTITIES, 8))
        if (field_flags & 0x60) == 0x40 and (f4 & 0x600) != 0x200 and not f4 & 0x1000 and not f0 & 1: box.call(SPRITE_TICK, MODELS)   # 80075360..800753fc
        frames.append(jump_state(box))
    return frames


def jump_targets(meshes):
    """Field 15's gap: the layer-1 ledge at (-725, -800) west to (-848, -797) (the route's only crossing), aimed straight
    and a little either side; then the ravine floor below it, and jumps and drops on every field of the set."""
    found = []
    for dx, dz, aim in ((0, 0, 0x800), (0, 4, 0x800), (-5, -3, 0x7f0), (3, 2, 0x810), (-8, 0, 0x7c0), (2, -6, 0x840)):
        found.append(('ledge', '15', -725 + dx, -800 + dz, 1, aim))
    for field in sorted(meshes):
        mesh = Mesh(meshes[field])
        for layer in range(len(mesh.layers) - 1):
            for index in range(mesh.layers[layer][0]):
                word = mesh.triangle(layer, index)['word']
                if word & 0x400000: found.append(('steep', field, layer, index))
                if (word >> 3) & 3: found.append(('class', field, layer, index))
    return found


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 2000
    only = sys.argv[4] if len(sys.argv) > 4 else None             # 'jump': the jump cases alone
    meshes = meshes_of(image); cases = []; failures = 0
    if only != 'jump':
        box = MoverSandbox(image); rng = random.Random(20261112)
        targets = targeted(meshes, rng)
        plans = [('walk', None)] * per + [('frame', None)] * per + [('frame', ('gap',))] * (per // 4) + [(rng.choice(['walk', 'frame']), rng.choice(targets)) for _ in range(per // 2)]
        for kind, target in plans:
            while True:
                case = make_case(rng, box, meshes, kind, target); case['_mesh'] = meshes[case['actor']['field']]
                try: case['after'] = run_case(box, case)
                except Exception as error:
                    failures += 1
                    if failures > per: raise RuntimeError(f'no case runs ({error!r})')
                    continue
                del case['_mesh']; case['target'] = target[0] if target and target[0] == 'gap' else (f'{target[0]}:{target[2]}' if target else None)
                cases.append(case); break
    box = JumpSandbox(image); rng = random.Random(20261113); jumps = max(1, per // 20)
    targets = jump_targets(meshes); ledges = [t for t in targets if t[0] == 'ledge']
    steep, classed = [t for t in targets if t[0] == 'steep'], [t for t in targets if t[0] == 'class']
    plans = [t for t in ledges for _ in range(3)] + [('floor', '15')] * jumps
    plans += [rng.choice(steep) for _ in range(jumps)] + ([rng.choice(classed) for _ in range(jumps)] if classed else [])
    plans += [(rng.choice(['jump', 'jump', 'drop']), rng.choice(sorted(meshes))) for _ in range(4 * jumps)]
    skipped = 0
    for target in plans:
        for attempt in range(50):
            case = make_jump_case(rng, box, meshes, target)
            if case is None: continue
            case['_mesh'] = meshes[case['actor']['field']]
            try: case['frames'] = run_jump_case(box, case)
            except Exception as error:
                skipped += 1
                if skipped > 4 * len(plans): raise RuntimeError(f'no jump case runs ({error!r})')
                if os.environ.get('JUMP_TRACE'): print('unrunnable', target, repr(error))
                continue
            del case['_mesh']; cases.append(case); break
    Path(out).write_text(json.dumps(dict(walkmeshes={key: data.hex() for key, data in meshes.items()}, cases=cases)))
    walks = [c for c in cases if c['kind'] != 'jump']
    blocked = sum(1 for c in walks if c['after']['result'] == -1); moved = sum(1 for c in walks if c['after'].get('commit') == 0)
    gap = [c for c in walks if c['target'] == 'gap']
    jumps = [c for c in cases if c['kind'] == 'jump']
    def landed(c): return any(f['flags0'] & 0x800 for f in c['frames']) and not c['frames'][-1]['flags0'] & 0x800
    ledge = [c for c in jumps if c['target'] == 'ledge']
    crossed = sum(1 for c in ledge if c['frames'][-1]['position'][0] >> 16 < -800 and c['frames'][-1]['layer'] == 0)
    print(f'{len(walks)} retail mover cases ({blocked} walks blocked, {moved} moves, {len(gap)} at the field 15 gap: {sum(1 for c in gap if c["after"]["result"] == 0)} steps taken; {failures} unrunnable states skipped); '
          f'{len(jumps)} jump cases ({sum(len(c["frames"]) for c in jumps)} frames, {sum(1 for c in jumps if landed(c))} jumped and landed, field 15 ledge {crossed} of {len(ledge)} across the gap; {skipped} unrunnable skipped)')


if __name__ == '__main__':
    main()
