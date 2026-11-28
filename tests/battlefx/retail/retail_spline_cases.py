# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the battle spline walk 800c08cc with five control points (the ribbon's draw 800b56e4 calls it with
5, the drawn points +78 and the segment routine 800b51b0): random s16 points (x, y, z, pad), the callback stubbed to
record each (from, to) pair of s32 points. 800c0d18's GTE GPF runs on the modelled coprocessor. The C# runner
(`splinecases`) runs BattleSpline.Segments with the overlay's weights (800c3a68).
Usage: retail_spline_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2

POINTS, CALLBACK = 0x801a0000, 0x80001100


class SplineSandbox(Sandbox):
    GTE_RANGES = Sandbox.GTE_RANGES + ((0x800c0d18, 0x800c0f40),)


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 300
    box = SplineSandbox(); rng = random.Random(5); cases = []
    for c in range(total):
        span = rng.choice([64, 512, 4096, 0x7fff])
        points = [(rng.randrange(-span, span), rng.randrange(-span, span), rng.choice([0, rng.randrange(-span, span)])) for _ in range(5)]
        box.reset()
        box.write(POINTS, b''.join(struct.pack('<hhhh', *p, 0) for p in points))
        segments = []
        def callback(b):
            a, q = b.cpu.reg_read(UC_MIPS_REG_A0), b.cpu.reg_read(UC_MIPS_REG_A1)
            segments.append([list(struct.unpack('<3i', b.read(a, 12))), list(struct.unpack('<3i', b.read(q, 12)))])
        state = box.run(0x800c08cc, regs={UC_MIPS_REG_A0: 5, UC_MIPS_REG_A1: POINTS, UC_MIPS_REG_A2: CALLBACK}, limit=200000, calls={CALLBACK: callback})
        cases.append(dict(points=points, segments=segments, error=state['error']))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, segments {sum(len(c["segments"]) for c in cases)}, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
