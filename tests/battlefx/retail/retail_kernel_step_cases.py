# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the kernel sprite step 800248d4 (the step every sprite program runs on outside a battle: 800591ad = 0):
one instruction from the loop head 8002490c in the MIPS sandbox on random task records, with the field's frame skip
(80059198 = 1, 80071fcc), recorded as retail_effect_cases.py records the battle step. The C# runner (`cases`) runs them on
the same interpreter with OverlayStep off.
Usage: retail_kernel_step_cases.py OUT.json [opcodes...]   (default: every opcode 80..ff the kernel step reaches, and draws)"""
import json, random, struct, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from retail_effect_cases import case, SIZE

STEP, HEAD, SKIP = 0x800248d4, 0x8002490c, 1
# 82 restarts the animation through 800245d8 and steps again at once (needs a set, +48); a4 starts one on the owner (+74);
# e0 spawns from the case's own random bank; 96 releases children (+6c list): their pointers are not in a case record.
# f7 (80021278) is unreachable on the kernel step: its tail (80021300) reads the word at s2 + 10h, and s2 is the opcode
# byte the step loaded (800248d4: lbu s2), so it reads 0x107, an unaligned address (an address error on the console).
EXCLUDED = {0x82, 0xa4, 0xe0, 0x96, 0xf7}
TARGET, COMMON = 0x801d0000, 0x801e0000
# bc points (800185a8) that need no battle state: <80h a parent anchor (no parent here), 80h the owner's place, 88h..8ah /
# 92h..95h owner anchors / raised places, 98h / a4h / a5h the task's own, each with and without bit 6 (destination).
BC_POINTS = [0x05, 0x80, 0x88, 0x89, 0x8a, 0x92, 0x93, 0x94, 0x95, 0x98, 0xa4, 0xa5]
with __import__('oracle.xenogears_disc', fromlist=['XenogearsDisc']).XenogearsDisc(os.environ.get('XENO_DISC1', '/home/virant/dev/wol/xeno/disc1.bin')) as _disc:
    COMMON_BANK = _disc.file(_disc.dirs[44])   # directory 44 file 0: the common effect bank bd spawns from (8006be20)
_COMMON_TABLE = struct.unpack_from('<I', COMMON_BANK, 4)[0]; _COMMON_COUNT = struct.unpack_from('<H', COMMON_BANK, _COMMON_TABLE)[0] & 0x3f
# The model build of f5 / f6 (TMD preparation 8002c59c / 8002c3e8, packet sizes and build 8002cb54 / 8002c8cc, 8003f968,
# 80032498) works on the allocated packets, not on the record: stubbed, the case checks the record and object +34.
MODEL_CALLS = (0x8002c59c, 0x8002c3e8, 0x8002cb54, 0x8002c8cc, 0x8003f968, 0x80032498)


TRAVEL = 0x801b0000
# Local operands (8001fba4) kept inside the record's locals or the window, as retail_effect_cases.py does for its opcodes.
LOCALS = {0xd1: (1, 2), 0xd2: (1, 2), 0xd3: (1, 2), 0xd5: (1, 2), 0xd6: (1,), 0xd7: (1, 2), 0xd8: (1, 2), 0xd9: (1, 2), 0xda: (1, 2),
          0xdb: (1,), 0xdc: (1, 2), 0xdd: (1, 2), 0xde: (1, 2), 0xe6: (1,), 0xe5: (1,), 0xdf: (1,), 0xd0: (1, 2)}
_travel = {}


_uploads = []


def upload_list(bank, rng):
    """fc: an upload list (8002dde4) a short way after the instruction: count, count skipped words, entries 1100h / 1101h."""
    at = 0x900; count = rng.randrange(1, 4); data = struct.pack('<I', count) + bytes(4 * count)
    for k in range(count):
        tag = rng.choice([0x1100, 0x1101, 0x1100])
        w, h = 2 * rng.randrange(1, 3), rng.randrange(1, 4)   # whole words, so the next tag is word-aligned (lw)
        data += struct.pack('<I4H2H', tag, rng.randrange(0x400), rng.randrange(0x200), rng.randrange(64), rng.randrange(64), w, h)
        data += bytes(rng.randrange(256) for _ in range(2 * w * h))
    if rng.random() < 0.3: data += struct.pack('<I', 0x1234)     # a foreign tag ends the list
    bank[at:at + len(data)] = data
    offset = at - 0x801; bank[0x801:0x804] = bytes([offset & 0xff, (offset >> 8) & 0xff, (offset >> 16) & 0xff])


def load_image(box):
    from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1
    rect = box.cpu.reg_read(UC_MIPS_REG_A0); data = box.cpu.reg_read(UC_MIPS_REG_A1)
    x, y, w, h = struct.unpack('<4h', box.read(rect, 8))
    _uploads.append([x, y, w, h, box.read(data, 2 * w * h).hex()])


def prepare(record, bank, rng):
    """Half the cases carry the travel record a sprite made outside a battle has (+a8 bit 0, +7c)."""
    a8 = struct.unpack_from('<I', record, 0xa8)[0] & ~1
    if rng.random() < 0.5: a8 |= 1
    struct.pack_into('<I', record, 0xa8, a8)
    travel = bytearray(rng.randrange(256) for _ in range(0x20))
    if rng.random() < 0.3: travel[0:8] = bytes(8)          # a1 / a3 then compute their value
    _travel['before'] = bytes(travel)
    op = bank[0x800]
    if op == 0xfc: upload_list(bank, rng)
    if op == 0xbc:
        bank[0x801] = rng.choice(BC_POINTS) | rng.choice([0, 0x40]) if rng.random() < 0.9 else rng.choice(BC_POINTS)
        struct.pack_into('<I', record, 0x3c, struct.unpack_from('<I', record, 0x3c)[0] & ~0x01000000)   # not a camera-space drawing
    if op == 0xbd: bank[0x801] = rng.randrange(_COMMON_COUNT)
    if op in (0xf5, 0xf6): bank[0x801:0x804] = bytes([0x3f, 0x01, 0x00])   # a word-aligned model (instruction + 0x140)
    target = bytearray(rng.randrange(256) for _ in range(SIZE)); struct.pack_into('<I', target, 0x3c, (struct.unpack_from('<I', target, 0x3c)[0] & ~3) | 1)
    for p in (0x20, 0x24, 0x44, 0x48, 0x4c, 0x50, 0x54, 0x58, 0x60, 0x64, 0x68, 0x6c, 0x70, 0x74, 0x7c, 0x88): struct.pack_into('<I', target, p, 0)
    _travel['target'] = bytes(target)
    _uploads.clear()
    for k in LOCALS.get(op, ()):
        sp = record[0x8c]; bank[0x800 + k] = rng.choice([rng.randrange(-sp, 16 - sp) & 0xff, 0x80 | rng.randrange(0x40)])


def setup(box):
    box.w8(0x800591ad, 0); box.w32(0x80059198, SKIP); box.w32(0x80059310, 0x5a5a); box.w32(0x80050108, 7)
    box.write(TRAVEL, _travel['before']); box.w32(0x80180000 + 0x7c, TRAVEL)
    box.write(TARGET, _travel['target']); box.w32(0x80180000 + 0x74, TARGET)                  # the owner +74
    box.write(TARGET + 0x100, bytes(0x40)); box.w32(TARGET + 0x20, TARGET + 0x100)              # with a drawing object (no subgroup table)
    box.write(COMMON, COMMON_BANK); box.w32(0x8006be20, COMMON + _COMMON_TABLE)


def finish(box):
    model = box.r32(0x801a0000 + 0x34)
    return dict(target=_travel['target'].hex(), model_at=(model - 0x80190000) if model else -1, travel=_travel['before'].hex(), travel_after=box.read(TRAVEL, 0x20).hex(), model_page=box.r32(0x80059310), model_mode=box.r32(0x80050108), uploads=list(_uploads))


def main():
    out = sys.argv[1]
    ops = [int(x, 16) for x in sys.argv[2:]] or [op for op in range(0x80, 0x100) if op not in EXCLUDED]
    rng = random.Random(11); box = Sandbox(); cases = []
    for op in ops:
        for k in range(12):
            operands = bytes(rng.randrange(256) for _ in range(3))
            if op == 0xc8: operands = bytes([rng.choice([0xa0, 0xa5, 0xbb, 0xb5, 0xbf, 0xb4, 0xa7, 0xac, 0xad, 0x8a, 0x91, 0xf3, 0x83])]) + operands[1:]
            cases.append(dict(op=op, step='kernel', skip=SKIP, **case(box, rng, bytes([op]) + operands, STEP, HEAD, setup, prepare, finish, {0x80044894: load_image, **({a: (lambda b: None) for a in MODEL_CALLS} if op in (0xf5, 0xf6) else {})})))
            if op == 0xbd: cases[-1]['common'] = COMMON_BANK.hex()
    if not sys.argv[2:]:
        for op in (0x00, 0x05, 0x13, 0x1f, 0x2f, 0x3a):
            for k in range(6): cases.append(dict(op=op, step='kernel', skip=SKIP, **case(box, rng, bytes([op, 0, 0, 0]), STEP, HEAD, setup, prepare, finish, {0x80044894: load_image, **({a: (lambda b: None) for a in MODEL_CALLS} if op in (0xf5, 0xf6) else {})})))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}: ' + ' '.join(sorted({f"{c['op']:02x}" for c in cases if c['error']})))


if __name__ == '__main__': main()
