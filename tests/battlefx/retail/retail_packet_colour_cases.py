# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the colours of a TMD effect model's packets (BattleModelPackets): TMDs found in the ability banks
(retail_shatter_cases.tmds); 800b1720(TMD object, packets, rate, raw) builds the packets, then type 15's recolour
800b2aec(TMD object, packets, packets 2, r, g, b) runs with random object colour words; the packet colour bytes are read
per primitive at the offsets of its packet (POLY_F*/FT* +4; G3 +4, +c, +14; G4 and +1c; GT3 +4, +10, +1c; GT4 and +28),
after each step. Lights (type 7 with +40 bit 1, 80025840..800258e0): random object angles (+44..+48), object matrix (+0c)
and light colour (+4c..+50): RotMatrix 8003f738 and MulMatrix0 8004920c run on the modelled coprocessor for
MulMatrix0(8004fda0, MulMatrix0(rot, object)); the colour of random normals through NCS (hardware model, sf = 1, lm = 1,
back colour 20h << 4). The C# runner (`packetcolourcases`) checks BattleModelPackets.
Usage: retail_packet_colour_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS, word
from retail_shatter_cases import tmds
from oracle.xenogears_disc import XenogearsDisc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP

MODEL, PACKETS, PACKETS2, M0, M1, M2, ANGLES = 0x80140000, 0x80160000, 0x80168000, 0x80170000, 0x80170040, 0x80170080, 0x801700c0
OFFSETS = {0: [4], 4: [4], 8: [4], 0xc: [4], 0x10: [4, 0xc, 0x14], 0x18: [4, 0xc, 0x14, 0x1c], 0x14: [4, 0x10, 0x1c], 0x1c: [4, 0x10, 0x1c, 0x28]}


class Box(Sandbox):
    GTE_RANGES = Sandbox.GTE_RANGES + ((0x8004920c, 0x80049314),)


def s16(v): v &= 0xffff; return v - 0x10000 if v & 0x8000 else v


def colours(box, tmd, packets):
    """Per primitive the packet's corner colours (r, g, b), walking packets as 800b2aec does (olen + 1 words)."""
    table = MODEL + 12; prims = box.r32(table + 0x10) + table; count = box.r32(table + 0x14); out = []
    cursor = packets
    for n in range(count):
        mode = box.r8(prims + 3); olen = box.r8(prims)
        out.append([list(box.read(cursor + o, 3)) for o in OFFSETS[mode & 0x1c]])
        cursor += (olen + 1) * 4; prims += (box.r8(prims + 1) + 1) * 4
    return out


def ncs(light, colour, normal):
    ir = [max(0, min(0x7fff, sum(light[r * 3 + c] * normal[c] for c in range(3)) >> 12)) for r in range(3)]
    rgb = []
    for r in range(3):
        mac = ((0x200 << 12) + sum(colour[r * 3 + c] * ir[c] for c in range(3))) >> 12
        rgb.append(max(0, min(0xff, max(0, min(0x7fff, mac)) >> 4)))
    return rgb


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 200
    with XenogearsDisc(DISCS[1]) as disc: models = tmds(disc)
    box = Box(); rng = random.Random(11); cases = []
    statics = [s16(word(0x8004fd80 + 2 * i & ~3) >> (16 * (i & 1))) for i in range(9)]
    light0 = [s16(word(0x8004fda0 + 2 * i & ~3) >> (16 * (i & 1))) for i in range(9)]
    for c in range(total):
        file, at, tmd = models[rng.randrange(len(models))]
        box.reset(); box.write(MODEL, tmd)
        rate, raw = rng.randrange(5), rng.randrange(2)
        st = box.run(0x800b1720, regs={UC_MIPS_REG_A0: MODEL + 12, UC_MIPS_REG_A1: PACKETS, UC_MIPS_REG_A2: rate, UC_MIPS_REG_A3: raw}, limit=2000000)
        prepared = colours(box, tmd, PACKETS)
        box.write(PACKETS2, box.read(PACKETS, 0x8000))
        add = [rng.choice([rng.randrange(-0x100, 0x100), rng.randrange(-0x20, 0x20), rng.randrange(-0x8000, 0x8000)]) for _ in range(3)]
        sp = 0x801ff000; box.w32(sp + 0x10, add[1]); box.w32(sp + 0x14, add[2])
        st2 = box.run(0x800b2aec, regs={UC_MIPS_REG_A0: MODEL + 12, UC_MIPS_REG_A1: PACKETS, UC_MIPS_REG_A2: PACKETS2, UC_MIPS_REG_A3: add[0], UC_MIPS_REG_SP: sp}, limit=2000000)
        recoloured = colours(box, tmd, PACKETS); recoloured2 = colours(box, tmd, PACKETS2)
        # Lights.
        angles = [rng.randrange(-0x1000, 0x1000) for _ in range(3)]
        obj = [rng.randrange(-0x1000, 0x1001) for _ in range(9)]
        lcol = [rng.choice([rng.randrange(0, 0x1000), rng.randrange(-0x8000, 0x8000)]) for _ in range(3)]
        box.write(ANGLES, struct.pack('<3h', *angles)); box.write(M0, struct.pack('<9h', *obj))
        st3 = box.run(0x8003f738, regs={UC_MIPS_REG_A0: ANGLES, UC_MIPS_REG_A1: M1})
        st4 = box.run(0x8004920c, regs={UC_MIPS_REG_A0: M1, UC_MIPS_REG_A1: M0, UC_MIPS_REG_A2: M1})
        st5 = box.run(0x8004920c, regs={UC_MIPS_REG_A0: 0x8004fda0, UC_MIPS_REG_A1: M1, UC_MIPS_REG_A2: M2})
        light = list(struct.unpack('<9h', box.read(M2, 18)))
        colour = list(statics); colour[0], colour[3], colour[6] = lcol
        normals = [[rng.randrange(-0x1000, 0x1001) for _ in range(3)] for _ in range(4)]
        cases.append(dict(tmd=tmd.hex(), rate=rate, raw=raw, add=add, prepared=prepared, recoloured=recoloured, recoloured2=recoloured2,
                          angles=angles, object=obj, light_colour=lcol, light=light, normals=normals, ncs=[ncs(light, colour, n) for n in normals],
                          error=st['error'] or st2['error'] or st3['error'] or st4['error'] or st5['error']))
    json.dump(dict(cases=cases, light0=light0, colour0=statics), open(out, 'w'))
    print(f'{len(cases)} cases from {len(models)} TMDs, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
