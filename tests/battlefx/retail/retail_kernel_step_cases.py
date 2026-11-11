"""Retail cases for the kernel sprite step 800248d4 (the step every sprite program runs on outside a battle: 800591ad = 0):
one instruction from the loop head 8002490c in the MIPS sandbox on random task records, with the field's frame skip
(80059198 = 1, 80071fcc), recorded as retail_effect_cases.py records the battle step. The C# runner (`cases`) runs them on
the same interpreter with OverlayStep off.
Usage: retail_kernel_step_cases.py OUT.json [opcodes...]   (default: every opcode 80..ff the kernel step reaches, and draws)"""
import json, random, struct, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from retail_effect_cases import case

STEP, HEAD, SKIP = 0x800248d4, 0x8002490c, 1
# 82 restarts the animation through 800245d8 and steps again at once (needs a set, +48); a4 starts one on the owner (+74);
# e0 spawns (heap task lists); 96 releases children (+6c list); fc uploads a picture to VRAM (8001fb30): their pointers are
# not in a case record.
EXCLUDED = {0x82, 0xa4, 0xe0, 0x96, 0xfc}


TRAVEL = 0x801b0000
# Local operands (8001fba4) kept inside the record's locals or the window, as retail_effect_cases.py does for its opcodes.
LOCALS = {0xd1: (1, 2), 0xd2: (1, 2), 0xd3: (1, 2), 0xd5: (1, 2), 0xd6: (1,), 0xd7: (1, 2), 0xd8: (1, 2), 0xd9: (1, 2), 0xda: (1, 2),
          0xdb: (1,), 0xdc: (1, 2), 0xdd: (1, 2), 0xde: (1, 2), 0xe6: (1,), 0xe5: (1,), 0xdf: (1,), 0xd0: (1, 2)}
_travel = {}


def prepare(record, bank, rng):
    """Half the cases carry the travel record a sprite made outside a battle has (+a8 bit 0, +7c)."""
    a8 = struct.unpack_from('<I', record, 0xa8)[0] & ~1
    if rng.random() < 0.5: a8 |= 1
    struct.pack_into('<I', record, 0xa8, a8)
    travel = bytearray(rng.randrange(256) for _ in range(0x20))
    if rng.random() < 0.3: travel[0:8] = bytes(8)          # a1 / a3 then compute their value
    _travel['before'] = bytes(travel)
    op = bank[0x800]
    for k in LOCALS.get(op, ()):
        sp = record[0x8c]; bank[0x800 + k] = rng.choice([rng.randrange(-sp, 16 - sp) & 0xff, 0x80 | rng.randrange(0x40)])


def setup(box):
    box.w8(0x800591ad, 0); box.w32(0x80059198, SKIP); box.w32(0x80059310, 0x5a5a); box.w32(0x80050108, 7)
    box.write(TRAVEL, _travel['before']); box.w32(0x80180000 + 0x7c, TRAVEL)


def finish(box):
    return dict(travel=_travel['before'].hex(), travel_after=box.read(TRAVEL, 0x20).hex(), model_page=box.r32(0x80059310), model_mode=box.r32(0x80050108))


def main():
    out = sys.argv[1]
    ops = [int(x, 16) for x in sys.argv[2:]] or [op for op in range(0x80, 0x100) if op not in EXCLUDED]
    rng = random.Random(11); box = Sandbox(); cases = []
    for op in ops:
        for k in range(12):
            operands = bytes(rng.randrange(256) for _ in range(3))
            if op == 0xc8: operands = bytes([rng.choice([0xa0, 0xa5, 0xbb, 0xb5, 0xbf, 0xb4, 0xa7, 0xac, 0xad, 0x8a, 0x91, 0xf3, 0x83])]) + operands[1:]
            cases.append(dict(op=op, step='kernel', skip=SKIP, **case(box, rng, bytes([op]) + operands, STEP, HEAD, setup, prepare, finish)))
    if not sys.argv[2:]:
        for op in (0x00, 0x05, 0x13, 0x1f, 0x2f, 0x3a):
            for k in range(6): cases.append(dict(op=op, step='kernel', skip=SKIP, **case(box, rng, bytes([op, 0, 0, 0]), STEP, HEAD, setup, prepare, finish)))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}: ' + ' '.join(sorted({f"{c['op']:02x}" for c in cases if c['error']})))


if __name__ == '__main__': main()
