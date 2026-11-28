# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the ribbon segment 800b51b0 (called by 800c08cc from the ribbon's draw 800b56e4): a run of up to 16
segments with random 3D points (equal points skipped by the routine), the projection 8004a67c stubbed to hand random screen
points, a random width (800c3e9c), semi bits (800c3d4c), layer bytes (800d2fd8) and owner depth (800d3334). Recorded per
call: whether a POLY_FT4 was made, its four corners, u/v, texture page, CLUT, code byte, and the segment counter
800d2fcc, and the order-table entry AddPrim (80043b48, recorded) files it at. The owner depth includes the gate's edges
(0, 1, fffh, 1000h, negative). The C# runner (`ribboncases`) runs BattleRibbonDrawing.Quad on the same.
Usage: retail_ribbon_quad_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A3, UC_MIPS_REG_SP, UC_MIPS_REG_V0

BUFFER, OT, A, B, OPERAND = 0x80140000, 0x80150000, 0x801a0000, 0x801a0010, 0x801a0100


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 200
    box = Sandbox(); rng = random.Random(9); cases = []
    for c in range(total):
        box.reset()
        width, semi = rng.choice([4, 1, 8, rng.randrange(1, 64)]), rng.randrange(8)
        layers = bytes(rng.choice([0, 0, rng.randrange(256)]) for _ in range(4))
        box.write(OPERAND, layers)
        box.w32(0x80059580, BUFFER); box.w32(0x80059534, BUFFER + 0x10000); box.w32(0x8005956c, OT)
        box.w16(0x800c3e9c, width); box.w16(0x800c3d4c, semi); box.w32(0x800d2fd8, OPERAND); depth = rng.choice([rng.randrange(0x10, 0x400), 0, 1, 2, 3, 0xffd, 0xffe, 0xfff, 0x1000, 0x1001, rng.randrange(-0x8000, 0x8000)]); box.w16(0x800d3334, depth)
        box.w32(0x800d2fcc, 0)
        calls_out = []
        span = rng.choice([8, 64, 300])
        for k in range(rng.randrange(1, 17)):
            same = rng.random() < 0.1
            a = [rng.randrange(-50, 50) for _ in range(3)]; b = list(a) if same else [rng.randrange(-50, 50) for _ in range(3)]
            box.write(A, struct.pack('<3i', *a)); box.write(B, struct.pack('<3i', *b))
            s0 = (rng.randrange(-span, 320 + span), rng.randrange(-span, 224 + span)); s1 = (s0[0] + rng.randrange(-span, span), s0[1] + rng.randrange(-span, span))
            def project(bx):
                bx.write(bx.cpu.reg_read(UC_MIPS_REG_A3), struct.pack('<hh', *s0))
                bx.write(bx.r32(bx.cpu.reg_read(UC_MIPS_REG_SP) + 0x10), struct.pack('<hh', *s1))
                bx.cpu.reg_write(UC_MIPS_REG_V0, 0x80)
            filed = []
            def add_prim(bx): filed.append((bx.cpu.reg_read(UC_MIPS_REG_A0) - OT) // 4)
            before = box.r32(0x80059580)
            state = box.run(0x800b51b0, regs={UC_MIPS_REG_A0: A, UC_MIPS_REG_A1: B}, limit=200000, calls={0x8004a67c: project, 0x80043b48: add_prim})
            after = box.r32(0x80059580)
            prim = box.read(before + 0x10, 0x28) if after - before == 0x38 and filed else None
            entry = dict(a=a, b=b, s0=s0, s1=s1, error=state['error'], counter=box.r32(0x800d2fcc), made=prim is not None)
            if prim:
                h = lambda o: struct.unpack_from('<h', prim, o)[0]
                entry.update(corners=[[h(8), h(10)], [h(0x10), h(0x12)], [h(0x18), h(0x1a)], [h(0x20), h(0x22)]],
                             uv=[[prim[0xc], prim[0xd]], [prim[0x14], prim[0x15]], [prim[0x1c], prim[0x1d]], [prim[0x24], prim[0x25]]],
                             tpage=struct.unpack_from('<H', prim, 0x16)[0], clut=struct.unpack_from('<H', prim, 0xe)[0], code=prim[7], entry=filed[-1])
            calls_out.append(entry)
        cases.append(dict(width=width, semi=semi, layers=list(layers), depth=depth, calls=calls_out))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} runs, segments {sum(len(c["calls"]) for c in cases)}, made {sum(1 for c in cases for e in c["calls"] if e["made"])}, errors {sum(1 for c in cases for e in c["calls"] if e["error"])}')


if __name__ == '__main__': main()
