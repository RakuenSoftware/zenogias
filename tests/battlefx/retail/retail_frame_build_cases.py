# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the kernel frame build 8001dae8 (8001d53c for sheet sets): sprite banks of the party's battle drawings
and attack bundles (directory 45), enemy rosters (directory 13) and ability banks (directory 14); a random frame, picture
origin, CLUT, semi-transparency bits (+3c byte >> 5), palette flag (+3c bit 30) and variant (+3c bits 20..23), colour word
(+28), scale (+2c), sometimes an actor page table (+a8 bit 0, +7c +18); the parts buffer (object +30) starts random. The
queued VRAM writes (800251c8) are recorded with their source (an offset in the bank, or none: a clear). The C# runner
(`buildcases`) runs SpriteBank.BuildParts on the same.
Usage: retail_frame_build_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from oracle.xenogears_disc import XenogearsDisc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP

TASK, OBJECT, SETREC, BANK, PARTS, GROUPS, TRAVEL, PAGES = 0x80180000, 0x801a0000, 0x801a1000, 0x80100000, 0x801a2000, 0x801a1800, 0x801a1900, 0x801a1a00


def banks(disc):
    out = []
    for f in list(range(1, 12)) + list(range(16, 27)):
        out.append((f'party.{f}', disc.file(disc.dirs[45] + f)))
    for s in range(0, 40, 3):
        try: data = disc.file(disc.dirs[13] + 2 * s + 1)
        except Exception: continue
        if len(data) < 8: continue
        n = data[0]
        for i in range(min(n, 8)):
            control = struct.unpack_from('<i', data, 8 + 12 * i)[0]
            if data[8 + 12 * i + 8] == 0 and 0 < control < len(data): out.append((f'enemy.{s}.{i}', data[control:]))
    for a in range(0, 0x100, 9):
        try: out.append((f'ability.{a}', disc.file(disc.dirs[14] + 0x20 + 2 * a)))
        except Exception: pass
    good = []
    for name, data in out:
        try:
            if len(data) < 16: continue
            sections, table, frames, palettes = struct.unpack_from('<4I', data, 0)
            if not 3 <= sections <= 64 or not 16 <= frames < len(data) or not 16 <= palettes < len(data): continue
            if struct.unpack_from('<H', data, frames)[0] & 0x1ff == 0: continue
            word = struct.unpack_from('<H', data, frames)[0]; sound = True
            for f in range(1, (word & 0x1ff) + 1):
                at = frames + struct.unpack_from('<H', data, frames + 2 * f)[0]; n = data[at] & 0x3f
                for k in range(n):
                    tile = frames + (struct.unpack_from('<H', data, at + 4 + 2 * k)[0] if word & 0x8000 else struct.unpack_from('<H', data, at + 6 + 4 * k)[0] * 4)
                    if tile + 6 > len(data): sound = False
            if not sound: continue
            good.append((name, data))
        except (struct.error, IndexError): pass
    return good


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 600
    with XenogearsDisc(DISCS[1]) as disc: sets = banks(disc)
    box = Sandbox(); rng = random.Random(11); cases = []
    for c in range(total):
        name, data = sets[rng.randrange(len(sets))]
        table, frames, palettes = struct.unpack_from('<3I', data, 4)
        count = struct.unpack_from('<H', data, frames)[0] & 0x1ff
        sheet = bool(struct.unpack_from('<H', data, frames)[0] & 0x8000)
        frame = rng.randrange(1, count + 1) if rng.random() < 0.97 else count + 1
        variants = struct.unpack_from('<H', data, palettes + 2)[0]
        origin = (rng.choice([0x300, 0x100, 0x140, 0x2c0, rng.randrange(0x400)]), rng.choice([0x100, 0x1c0, 0, rng.randrange(0x200)]))
        clut = (rng.choice([0, 0x100, rng.randrange(0x400) & ~0xf]), rng.choice([0x1c0, 0x1c3, rng.randrange(0x200)]))
        semi, bit30, variant = rng.randrange(8), rng.random() < 0.5, rng.randrange(variants + 1) if variants < 15 else 0
        colour, scale = rng.randrange(1 << 32), rng.choice([0x1000, 0x800, 0xc00, rng.randrange(-0x2000, 0x2000)])
        paged = sheet and rng.random() < 0.3
        page_table = [(rng.randrange(0x400), rng.randrange(0x200)) for _ in range(8)]
        box.reset()
        box.write(BANK, data)
        record = bytearray(0xb4)
        struct.pack_into('<I', record, 0x20, OBJECT); struct.pack_into('<I', record, 0x24, SETREC)
        struct.pack_into('<I', record, 0x28, colour); struct.pack_into('<h', record, 0x2c, scale)
        word3c = 1 | (semi << 5) | (variant << 20) | (0x40000000 if bit30 else 0)
        struct.pack_into('<I', record, 0x3c, word3c)
        rotating = not sheet and rng.random() < 0.25
        struct.pack_into('<I', record, 0x40, (rng.randrange(1 << 32) & ~(0xf << 13)) | (0xe << 13 if rotating else 0))
        struct.pack_into('<I', record, 0xa8, 1 if paged else 0)
        struct.pack_into('<I', record, 0x7c, TRAVEL)
        box.write(TASK, record)
        obj = bytearray(0x54); struct.pack_into('<I', obj, 0x30, PARTS); struct.pack_into('<I', obj, 0x34, GROUPS); box.write(OBJECT, obj)
        parts = bytes(rng.randrange(256) for _ in range(64 * 0x18)); box.write(PARTS, parts)
        travel = bytearray(0x20); struct.pack_into('<I', travel, 0x18, PAGES if paged else 0); box.write(TRAVEL, travel)
        box.write(PAGES, b''.join(struct.pack('<HH', x, y) for x, y in page_table))
        slot = (rng.randrange(4), rng.randrange(0x48))   # 8001f530's row (gp+24h) and column (gp+26h); the sandbox's gp is 0
        box.w16(0x24, slot[0]); box.w16(0x26, slot[1])
        box.write(SETREC, struct.pack('<I4HII', BANK + frames, origin[0], origin[1], clut[0], clut[1], BANK + palettes, BANK + table))
        queue = []
        def upload(b):
            src, x, y, w = (b.cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3))
            h = b.r32(b.cpu.reg_read(UC_MIPS_REG_SP) + 0x10)
            sx = lambda v: v - 0x100000000 if v & 0x80000000 else v
            queue.append([src - BANK if src else -1, sx(x), sx(y), sx(w), sx(h)])
        state = box.run(0x8001dae8, regs={UC_MIPS_REG_A0: TASK, UC_MIPS_REG_A1: frame, UC_MIPS_REG_A2: SETREC}, limit=2000000,
                        calls={0x800251c8: upload, 0x800234ac: lambda b: None})
        after = box.read(TASK, 0xb4); built = box.read(PARTS, 64 * 0x18).hex()
        # f9 3d (800b4edc) on the built parts: its two MoveImage calls (8004495c); then f9 27 (800b6464) on them.
        moves = []
        def move(b):
            rect = b.cpu.reg_read(UC_MIPS_REG_A0)
            moves.append([b.s16(rect), b.s16(rect + 2), b.s16(rect + 4), b.s16(rect + 6), b.cpu.reg_read(UC_MIPS_REG_A1), b.cpu.reg_read(UC_MIPS_REG_A2)])
        capture = box.run(0x800b4edc, regs={UC_MIPS_REG_A0: TASK}, limit=10000, calls={0x8004495c: move})
        shift = [rng.randrange(256), rng.randrange(256)]; box.write(0x801a3000, bytes(shift))
        shifted = box.run(0x800b6464, regs={UC_MIPS_REG_A0: TASK, UC_MIPS_REG_A1: 0x801a3000}, limit=100000)
        extra = dict(moves=moves, shift=shift, parts_shifted=box.read(PARTS, 64 * 0x18).hex(), error2=capture['error'] or shifted['error'])
        cases.append(dict(set=name, frame=frame, origin=origin, clut=clut, semi=semi, palettes=bit30,
                          variant=variant, colour=colour, scale=scale, pages=page_table if paged else None, parts=parts.hex(),
                          error=state['error'], parts_after=built, h36=struct.unpack_from('<h', after, 0x36)[0],
                          e38=struct.unpack_from('<h', after, 0x38)[0], w40=struct.unpack_from('<I', after, 0x40)[0], w40_before=struct.unpack_from('<I', record, 0x40)[0],
                          w3c=struct.unpack_from('<I', after, 0x3c)[0], queue=queue, rotating=rotating, slot=slot, slot_after=[box.s16(0x24), box.s16(0x26)], **extra))
    used = {c['set'] for c in cases}
    json.dump(dict(banks={n: d.hex() for n, d in sets if n in used}, cases=cases), open(out, 'w'))
    print(f'{len(cases)} cases over {len(sets)} sets ({sum(1 for c in cases if c["queue"])} with uploads), errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
