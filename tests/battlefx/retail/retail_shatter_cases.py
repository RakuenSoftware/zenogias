# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for effect f9 1d (800b494c -> 800b6a7c -> module 3's 801fc4c4, the shatter): TMDs found in the ability
banks (directory 0x0c), the operand record random, the kernel random (8003fa38) a recorded sequence; module 3 (directory
0x0c file 5, engine directory 14 file 3) is loaded at 801fc000. 8001d1d8 (the kernel task) is stubbed to hand a zeroed
74h-byte block; the fragments (+70), count (+58), life (+5c) and the matrix copy (+38..+54) are recorded, and the drawing
object's +2c/+30/+34 after. The C# runner (`shattercases`) runs the f9 1d instruction on BattleEffectVm.
Usage: retail_shatter_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from oracle.xenogears_disc import XenogearsDisc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_V0

TASK, OBJECT, MODEL, OPERAND, KTASK = 0x80180000, 0x801a0000, 0x80140000, 0x801a8000, 0x80170000
KEYS = {0, 4, 8, 0xc, 0x10, 0x14, 0x18, 0x1c, 0x100, 0x104, 0x108, 0x10c, 0x110, 0x114, 0x118, 0x11c}


def tmds(disc):
    found = []
    base = disc.dirs[14]
    for k in range(0x20, 0x200):
        try: data = disc.file(base + k)
        except Exception: continue
        at = 0
        while True:
            at = data.find(b'\x41\x00\x00\x00\x00\x00\x00\x00', at)
            if at < 0 or len(found) > 400: break
            try:
                count = struct.unpack_from('<I', data, at + 8)[0]
                if not 1 <= count <= 8: raise ValueError
                table = at + 12
                vt, vn, nt, nn, pt, pn, sc = struct.unpack_from('<7I', data, table)
                if not (0 < vn < 2000 and 0 < pn < 2000): raise ValueError
                cursor, ok = table + pt, True
                for n in range(pn):
                    ilen, flag, mode = data[cursor + 1], data[cursor + 2], data[cursor + 3]
                    key = (mode & 0x1c) | ((flag & 1) ^ 1) << 8
                    if mode >> 5 != 1 or key not in KEYS: ok = False; break
                    cursor += (ilen + 1) * 4
                if ok and cursor <= len(data) and table + vt + vn * 8 <= len(data):
                    found.append((k, at, data[at:max(cursor, table + vt + vn * 8, table + nt + nn * 8)]))
            except (ValueError, struct.error, IndexError): pass
            at += 4
    return found


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 60
    with XenogearsDisc(DISCS[1]) as disc:
        module = disc.file(disc.dirs[14] + 3)
        models = tmds(disc)
    box = Sandbox(); rng = random.Random(7); cases = []
    for c in range(total):
        file, at, tmd = models[rng.randrange(len(models))]
        record = bytes(rng.randrange(256) for _ in range(6))
        matrix = bytes(rng.randrange(256) for _ in range(0x20))
        randoms = [rng.randrange(0x8000) for _ in range(4 * 2048)]
        box.reset()
        box.write(0x801fc000, module)
        task = bytearray(0xb4); struct.pack_into('<I', task, 0x20, OBJECT)
        box.write(TASK, task)
        obj = bytearray(0x54); obj[0xc:0x2c] = matrix
        struct.pack_into('<I', obj, 0x34, MODEL + 12); struct.pack_into('<I', obj, 0x2c, 0x801b0000); struct.pack_into('<I', obj, 0x30, 0x801b0000)
        box.write(OBJECT, obj); box.write(MODEL, tmd)
        box.write(OPERAND, struct.pack('<h', 0x10)); box.write(OPERAND + 0x10, record)
        used = [0]
        def rand(b): b.cpu.reg_write(UC_MIPS_REG_V0, randoms[used[0]]); used[0] += 1
        def ktask(b): b.write(KTASK, bytes(0x80)); b.cpu.reg_write(UC_MIPS_REG_V0, KTASK)
        state = box.run(0x800b6a7c, regs={UC_MIPS_REG_A0: TASK, UC_MIPS_REG_A1: OPERAND}, limit=4000000, calls={0x8003fa38: rand, 0x8001d1d8: ktask})
        count, life = box.r32(KTASK + 0x58), box.r32(KTASK + 0x5c)
        frags = box.read(box.r32(KTASK + 0x70), count * 0x54) if count < 4000 and box.r32(KTASK + 0x70) else b''
        cases.append(dict(tmd=tmd.hex(), record=record.hex(), matrix=matrix.hex(), randoms=randoms[:used[0]], error=state['error'],
                          count=count, life=life, kmatrix=box.read(KTASK + 0x38, 0x20).hex(), fragments=frags.hex(),
                          object_after=box.read(OBJECT + 0x2c, 12).hex(), file=file, at=at))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases from {len(models)} TMDs, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
