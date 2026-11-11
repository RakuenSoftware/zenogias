"""Retail oracle for the field camera's frame update (FieldCamera.Frame).

Runs the frame update 80073230 of the field overlay in the MIPS sandbox of retail_field_cases.py over generated camera
blocks (800af880..800afa48), the release count 800b21d8 and the mode counters 800adbac / 800adbb0:
- script mode (1) and modes outside 0..2 (the tracks, the common tail 80072d74 with the easing, the heading mask);
- full frames in modes 0 and 2: the rotation 800726e8, the follow point 80072a38 (camera area walk 8007cd80 over the last
  walk layer of a disc field's walkmesh, the wall crossing 800723e4, the eye turned by 80073684), the eye height clamp
  8007b1c4 (80073328..80073410), the return check and the tail. The walkmesh sits in memory as 80071198..80071280
  leaves it (800afb18 base, 800afb20 materials, 800afb24 / 800afb34 / 800afb44 triangles, vertices, counts, 800afb54
  layers); the camera actor 800b233e's script entity (800afb10 + 0x5c * actor, +0x4c) holds the position +0x20..+0x28
  and the walk height +0x72; 800b21cd and 800adba8 are given. Walks that end where retail writes no wall edge (80072a38
  then reads stale stack words) are marked 'stale' and must be rejected by the runtime.
The C# test (`FieldVmTests camera-frame --cases=<file>`) runs FieldCamera.Frame on the same state and compares every
register, drawn points and goals included; only the shake offset 800af8e0 (engine presentation) is not compared.

usage: retail_camera_frame_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC
sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack
from validate_battling_math import Gte, s16, s32

FRAME, COUNTERS = 0x80073230, 0x800adbac
WALKMESH, HELD, PAD, DEBUG = 0x80100000, 0x800adba8, 0x800afe9c, 0x800c268c
# The walk 8007cd80 leaves without a wall edge here (80072a38 then reads stack words nothing wrote).
STALE = (0x8007d170, 0x8007d184)
# COP2 code the follow update reaches beyond retail_field_cases.GTE_RANGES: 8007b1c4 (NCLIP), 8007cd80 (NCLIP),
# ApplyMatrixLV 8004947c, PushMatrix / PopMatrix 8004960c / 800496ac, OuterProduct12 8004a480.
EXTRA_GTE = ((0x8007b1c4, 0x8007b478), (0x8007cd80, 0x8007d3d4), (0x8004947c, 0x800495dc), (0x8004960c, 0x80049750), (0x8004a480, 0x8004a4d8))
FIELDS = (1, 2, 4, 15, 22, 102, 171, 3, 5, 10, 20, 30, 40)


class FollowGte(Gte):
    """The modelled GTE plus what the walkmesh and the eye turn use: SXY0..2, NCLIP into MAC0, the translation."""
    def __init__(self):
        super().__init__(); self.sxy = [0, 0, 0]; self.mac0 = 0; self.translation = [0, 0, 0]

    def write_data(self, register, value):
        if 12 <= register <= 14: self.sxy[register - 12] = value & 0xffffffff
        elif register == 24: self.mac0 = s32(value)
        else: super().write_data(register, value)

    def read_data(self, register):
        if 12 <= register <= 14: return self.sxy[register - 12]
        if register == 24: return self.mac0 & 0xffffffff
        return super().read_data(register)

    def write_control(self, register, value):
        if 5 <= register <= 7: self.translation[register - 5] = s32(value)
        else: super().write_control(register, value)

    def read_control(self, register):
        if 5 <= register <= 7: return self.translation[register - 5] & 0xffffffff
        return super().read_control(register)

    def command(self, word):
        if word & 0x3f == 0x06:
            (x0, y0), (x1, y1), (x2, y2) = [(s16(v), s16(v >> 16)) for v in self.sxy]
            self.mac0 = s32(x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1); return
        super().command(word)


def walkmeshes(image, rng):
    """Each field's walkmesh section as retail loads it, and a variant whose material words have bit 0x800000 drawn at
    random (the camera region the walk follows)."""
    found = {}
    with XenogearsDisc(image) as disc:
        for field in FIELDS:
            bundle = disc.field(field)
            if len(bundle) < 0x200: continue
            data = unpack(bundle[struct.unpack_from('<I', bundle, 0x134)[0]:])
            if not 1 <= struct.unpack_from('<I', data)[0] <= 4: continue
            found[f'{field}'] = data
            variant = bytearray(data); materials = struct.unpack_from('<I', data, 20)[0]
            for offset in range(materials, len(variant) - 3, 4):
                word = struct.unpack_from('<I', variant, offset)[0]
                struct.pack_into('<I', variant, offset, word ^ 0x800000 if rng.random() < 0.3 else word)
            found[f'{field}m'] = bytes(variant)
    return found


def layers(data):
    count = struct.unpack_from('<I', data)[0]
    result = []
    for layer in range(count):
        size = struct.unpack_from('<I', data, 4 + layer * 4)[0]; triangles, vertices = struct.unpack_from('<2I', data, 24 + layer * 8)
        result.append((size // 14, triangles, vertices))
    return result


def place_walkmesh(box, data):
    """80071198..80071280: base, material table, per-layer triangles / vertices / counts, the layer count."""
    box.w(WALKMESH, data); count = struct.unpack_from('<I', data)[0]
    box.w(0x800afb18, struct.pack('<I', WALKMESH)); box.w(0x800afb54, struct.pack('<h', count))
    box.w(0x800afb20, struct.pack('<I', WALKMESH + struct.unpack_from('<I', data, 20)[0]))
    for layer, (triangles, offset, vertices) in enumerate(layers(data)):
        box.w(0x800afb24 + 4 * layer, struct.pack('<I', WALKMESH + offset)); box.w(0x800afb34 + 4 * layer, struct.pack('<I', WALKMESH + vertices))
        box.w(0x800afb44 + 4 * layer, struct.pack('<I', triangles))


def block(rng):
    data = bytearray.fromhex(base.camera_block(rng))
    struct.pack_into('<h', data, 0xb4, rng.choice([1, 1, 1, 3, -1]))                         # mode 800af934
    struct.pack_into('<H', data, 0xbc, rng.choice([0, 1, 2, 3, rng.randrange(0x10000)]))      # moving 800af93c
    for offset in (0xbe, 0xe0): struct.pack_into('<h', data, offset, rng.choice([0, 1, 2, 30, -1]))
    flags = struct.unpack_from('<I', data, 0x158)[0]
    struct.pack_into('<I', data, 0x158, flags | (0x10 if rng.random() < 0.5 else 0))          # follow flags 800af9d8
    struct.pack_into('<h', data, 0x190, rng.choice([0, 1, 2, 20, -1]))                        # distance ticks 800afa10
    struct.pack_into('<h', data, 0x1a8, rng.choice([0, 1, 1]))                                # shake active 800afa28
    struct.pack_into('<h', data, 0x1aa, rng.choice([0, 1, 5, -1]))                            # shake ticks 800afa2a
    struct.pack_into('<h', data, 0x1ac, rng.choice([0, 1]))                                   # shake ends 800afa2c
    return data.hex()


def follow_case(rng, meshes):
    """A mode 0 / 2 frame: a field's walkmesh, the camera actor somewhere on (or off) its last layer, the area around it."""
    key = rng.choice(sorted(meshes)); data = meshes[key]
    count, offset, vertices = layers(data)[-1]
    def vertex(index): return struct.unpack_from('<3h', data, vertices + index * 8)
    triangle = rng.randrange(count); corners = [vertex(i) for i in struct.unpack_from('<3h', data, offset + triangle * 14)]
    weights = [rng.random() for _ in range(3)]; total = sum(weights)
    x, y, z = (int(sum(w * c[axis] for w, c in zip(weights, corners)) / total) for axis in range(3))
    if rng.random() < 0.25: x, z = x + rng.randrange(-600, 600), z + rng.randrange(-600, 600)
    camera = bytearray.fromhex(block(rng))
    struct.pack_into('<h', camera, 0xb4, rng.choice([0, 0, 2]))
    for offset_, value in ((0x104, rng.choice([1, 2, 8, 9, 12, 30])), (0x108, rng.choice([1, 2, 8, 9, 12, 30]))): struct.pack_into('<i', camera, offset_, value)
    struct.pack_into('<i', camera, 0x178, rng.choice([0x100, 0x200, 0x300, 0x80, rng.randrange(0x40, 0x800)]))   # distance
    struct.pack_into('<h', camera, 0x17c, rng.choice([30, 0, 45, 60, -20, rng.randrange(-90, 90)]))               # pitch
    struct.pack_into('<h', camera, 0x17e, rng.choice([0x1000, 0x1000, 0x800, 0x1800]))                               # zoom
    if rng.random() < 0.3: struct.pack_into('<4h', camera, 0x15c, 1, 1, 1, 1)                                         # area as field init
    else:
        width, depth = rng.randrange(0, 2000), rng.randrange(0, 2000)
        struct.pack_into('<4h', camera, 0x15c, x - rng.randrange(-200, width + 200), z + rng.randrange(-200, depth + 200), width, -depth)
    struct.pack_into('<h', camera, 0x164, rng.choice([0, 0, 0, rng.randrange(-0x800, 0x800)]))                         # angle x
    struct.pack_into('<h', camera, 0x166, rng.choice([0x800, 0, 0x200, 0xe00, rng.randrange(0x1000)]))                 # heading
    struct.pack_into('<h', camera, 0x168, rng.choice([0, 0, 0, rng.randrange(-0x800, 0x800)]))                         # angle z
    flags = rng.choice([0, 0, 1, 8, 9, 0x4000, 0x8000, 0x10, rng.randrange(0x10000)])
    struct.pack_into('<I', camera, 0x158, flags)
    struct.pack_into('<h', camera, 0x180, rng.choice([0, 1, 2, 10]))                                                   # pitch ticks
    struct.pack_into('<i', camera, 0x184, rng.randrange(-90, 90) << 16 | rng.randrange(0x10000))
    struct.pack_into('<i', camera, 0x188, rng.randrange(-0x20000, 0x20000))
    struct.pack_into('<h', camera, 0x19c, rng.choice([0, 1, 2, 10]))                                                   # zoom ticks
    struct.pack_into('<i', camera, 0x1a0, rng.randrange(0x800, 0x1800) << 16)
    struct.pack_into('<i', camera, 0x1a4, rng.randrange(-0x400000, 0x400000))
    for point in (0x00, 0x10, 0x30, 0x40):   # drawn and goal points near the actor
        struct.pack_into('<3i', camera, point, *((v + rng.randrange(-400, 400)) << 16 | rng.randrange(0x10000) for v in (x, y, z)))
    position = [(x << 16) | rng.randrange(0x10000), ((y + rng.choice([0, 0, -8, 30])) << 16) | rng.randrange(0x10000), (z << 16) | rng.randrange(0x10000)]
    return dict(camera=camera.hex(), release=rng.choice([0, 0, 1, 2]), counters=[rng.randrange(8), rng.choice([0, 3, 0x3f, 0x40, 0x41])], seed=rng.randrange(1 << 32),
                walkmesh=key, actor=rng.randrange(base.ACTOR_COUNT), position=[v - (1 << 32) if v >= 1 << 31 else v for v in position],
                height=y + rng.choice([0, 0, 5, -40]), track_height=rng.choice([0, 0, 1]), held=rng.choice([0, 1]), pad=rng.choice([0, 0, 4, 8, 12]))


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 1000
    box = base.Sandbox(image); cpu = box.cpu; rng = random.Random(20261113); cases = []
    box.gte = FollowGte()
    for begin, end in EXTRA_GTE:
        for address in range(begin, end, 4):
            word = struct.unpack('<I', box.r(address, 4))[0]
            if word >> 26 in (0x12, 0x32, 0x3a) and address not in box.words:
                box.words[address] = word; cpu.hook_add(UC_HOOK_CODE, box.coprocessor, begin=address, end=address)
    stale = []
    for address in STALE: cpu.hook_add(UC_HOOK_CODE, lambda *_: stale.append(1), begin=address, end=address)
    for _ in range(count):
        case = dict(camera=block(rng), release=rng.choice([0, 0, 1, 2]), counters=[rng.randrange(8), rng.randrange(0x50)], seed=rng.randrange(1 << 32))
        cpu.mem_write(0, box.snapshot)
        box.w(base.CAMERA, bytes.fromhex(case['camera'])); box.w(base.RELEASE, struct.pack('<I', case['release']))
        box.w(COUNTERS, struct.pack('<2I', *case['counters'])); box.w(0x8005a1fc, struct.pack('<I', case['seed']))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(FRAME, base.RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != base.RETURN: raise RuntimeError('80073230 did not return')
        case['after'] = dict(camera=box.r(base.CAMERA, base.CAMERA_SIZE).hex(), release=struct.unpack('<I', box.r(base.RELEASE, 4))[0],
                             counters=list(struct.unpack('<2I', box.r(COUNTERS, 8))))
        cases.append(case)
    # The follow update's rotation 800726e8 alone (modes 0 and 2 call it first, 80073328): the camera block, the held pad
    # 800afe9c; 800c268c is set so its debug draw call 80284ea4 (outside the loaded code) is skipped.
    for _ in range(count):
        data = bytearray.fromhex(block(rng))
        struct.pack_into('<h', data, 0xb4, rng.choice([0, 2]))
        data[0x174] = rng.choice([0, 0, 0xff, 1 << rng.randrange(8), rng.randrange(256)])                  # avoided sectors 800af9f4
        data[0x175] = rng.choice([0, 0, 0xff, 1 << rng.randrange(8), rng.randrange(256)])                  # stop sectors 800af9f5
        struct.pack_into('<h', data, 0x176, rng.choice([0, 0, 0, 1, 8, 3]))                                # turn frames 800af9f6
        struct.pack_into('<i', data, 0x16c, rng.choice([-0x400000, 0x400000, 0, rng.randrange(-0x1000000, 0x1000000)]))
        struct.pack_into('<i', data, 0x158, struct.unpack_from('<i', data, 0x158)[0] & ~0x8000 if rng.random() < 0.7 else struct.unpack_from('<i', data, 0x158)[0] | 0x8000)
        case = dict(camera=data.hex(), release=0, counters=[0, 0], seed=0, rotate=rng.choice([0, 4, 8, 12, 0, rng.randrange(0x10000)]))
        cpu.mem_write(0, box.snapshot)
        box.w(base.CAMERA, bytes(data)); box.w(0x800afe9c, struct.pack('<H', case['rotate'])); box.w(0x800c268c, struct.pack('<I', 1))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(0x800726e8, base.RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != base.RETURN: raise RuntimeError('800726e8 did not return')
        case['after'] = dict(camera=box.r(base.CAMERA, base.CAMERA_SIZE).hex(), release=0, counters=[0, 0])
        cases.append(case)
    # Full frames in modes 0 and 2 (80073328..80073410, then the tail).
    meshes = walkmeshes(image, rng)
    for _ in range(count):
        case = follow_case(rng, meshes)
        cpu.mem_write(0, box.snapshot)
        place_walkmesh(box, meshes[case['walkmesh']])
        box.w(base.CAMERA, bytes.fromhex(case['camera'])); box.w(base.RELEASE, struct.pack('<I', case['release']))
        box.w(COUNTERS, struct.pack('<2I', *case['counters'])); box.w(0x8005a1fc, struct.pack('<I', case['seed']))
        box.w(0x800afb10, struct.pack('<I', base.ACTORS)); box.w(base.CAMERA_ACTOR, struct.pack('<H', case['actor']))
        entity = base.ENTITIES + case['actor'] * 0x200
        box.w(base.ACTORS + case['actor'] * 0x5c + 0x4c, struct.pack('<I', entity))
        box.w(entity + 0x20, struct.pack('<3i', *case['position'])); box.w(entity + 0x72, struct.pack('<h', case['height']))
        box.w(base.TRACK_HEIGHT, bytes([case['track_height']])); box.w(HELD, struct.pack('<I', case['held']))
        box.w(PAD, struct.pack('<H', case['pad'])); box.w(DEBUG, struct.pack('<I', 1))
        stale.clear()
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(FRAME, base.RETURN, count=2000000)
        if cpu.reg_read(UC_MIPS_REG_PC) != base.RETURN: raise RuntimeError('80073230 (follow) did not return')
        case['stale'] = bool(stale)
        case['after'] = dict(camera=box.r(base.CAMERA, base.CAMERA_SIZE).hex(), release=struct.unpack('<I', box.r(base.RELEASE, 4))[0],
                             counters=list(struct.unpack('<2I', box.r(COUNTERS, 8))), held=struct.unpack('<I', box.r(HELD, 4))[0])
        cases.append(case)
    Path(out).write_text(json.dumps(dict(walkmeshes={key: data.hex() for key, data in meshes.items()}, cases=cases)))
    print(f'{len(cases)} retail camera frame cases ({sum(c.get("stale", False) for c in cases)} stale walls)')


if __name__ == '__main__':
    main()
