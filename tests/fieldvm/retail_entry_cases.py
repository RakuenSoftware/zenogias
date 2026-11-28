# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the entrance placement 8009fa54 (op 16's 800a0b6c call): a random entrance table (800adc00: 0xff, then rows of
x, z s16, layer, camera, facing; camera / facing 0xff often), a random row, variables 6 and 8 (800c3a68, both signed in the
bitmap 800adbf8 or not), run in the field sandbox with the placement 8009e574 recorded and returned. Recorded: the
placement's x / z, entity +0x10, the camera heading words 800af9e6 (s16), 800afa0c and 800af9f0, entity +0x104 / +0x106 /
+0x108. The C# test (`FieldVmTests entry`) compares FieldEntranceView and the row the port reads (FieldSceneSource.Entrances).
usage: retail_entry_cases.py disc1.bin out.json [cases]"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC
sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox, RETURN

ENTRY, PLACE = 0x8009fa54, 0x8009e574
TABLE, ENTITY, BITMAP, VARS = 0x80180000, 0x801a0000, 0x80190000, 0x800c3a68


def main():
    box = Sandbox(sys.argv[1]); out = sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 2000
    rng = random.Random(16); cases = []; cpu = box.cpu; placed = []
    def place(uc, address, size, user):
        placed.append((uc.reg_read(UC_MIPS_REG_A0), uc.reg_read(UC_MIPS_REG_A1))); uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE, place, begin=PLACE, end=PLACE)
    for _ in range(count):
        rows = [dict(x=rng.randrange(-0x8000, 0x8000), z=rng.randrange(-0x8000, 0x8000), layer=rng.randrange(4),
                     camera=rng.choice([0xff, rng.randrange(8), rng.randrange(256)]), facing=rng.choice([0xff, rng.randrange(8), rng.randrange(256)]))
                for _ in range(rng.randrange(1, 6))]
        entry = rng.randrange(len(rows))
        table = bytes([0xff]) + b''.join(struct.pack('<hhBBB', r['x'], r['z'], r['layer'], r['camera'], r['facing']) for r in rows)
        var6, var8 = rng.randrange(-0x8000, 0x8000), rng.randrange(-0x8000, 0x8000); unsigned = rng.randrange(4)
        cpu.mem_write(0, box.snapshot); placed.clear()
        box.w(TABLE, table); box.w(0x800adc00, struct.pack('<I', TABLE)); box.w(0x800b0078, struct.pack('<I', ENTITY)); box.w(ENTITY, bytes(0x140))
        box.w(BITMAP, struct.pack('<I', (unsigned & 1) << 3 | (unsigned >> 1) << 4)); box.w(0x800adbf8, struct.pack('<I', BITMAP))
        box.w(VARS + 6, struct.pack('<h', var6)); box.w(VARS + 8, struct.pack('<h', var8))
        cpu.reg_write(UC_MIPS_REG_A0, entry); cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(ENTRY, RETURN, count=100000)
        h = lambda a: struct.unpack('<H', box.r(a, 2))[0]; w = lambda a: struct.unpack('<I', box.r(a, 4))[0]
        cases.append(dict(table=table.hex(), entry=entry, var6=var6, var8=var8, unsigned6=unsigned & 1, unsigned8=unsigned >> 1,
                          place=[[a & 0xffffffff, b & 0xffffffff] for a, b in placed], layer=h(ENTITY + 0x10),
                          heading=h(0x800af9e6), goal=w(0x800afa0c), fixed=w(0x800af9f0), facing=[h(ENTITY + 0x104), h(ENTITY + 0x106), h(ENTITY + 0x108)]))
    json.dump(cases, open(out, 'w')); print(f'{len(cases)} entry cases')


if __name__ == '__main__': main()
