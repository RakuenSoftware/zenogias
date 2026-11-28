# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the actor draw pass's screen test 80075e84..80075ecc: a random projected point (SXY word at sp+0x98,
X low half, Y high half; near the edges and anywhere in -0x400..0x3ff) and a random script entity +4, run in the field
sandbox up to 80075ed0; recorded: +4 after the test. The C# test (`FieldVmTests screen`) compares FieldProjection.OffScreen.
usage: retail_screen_test_cases.py disc1.bin out.json [cases]"""
import json, random, struct, sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_S1
sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox

BEGIN, END, ENTITY, STACK = 0x80075e84, 0x80075ed0, 0x801a0000, 0x801fe000


def main():
    box = Sandbox(sys.argv[1]); out = sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 4000
    rng = random.Random(0x200); cases = []; cpu = box.cpu
    def coordinate(edges):
        return rng.choice([rng.randrange(-0x400, 0x400), rng.choice(edges) + rng.randrange(-3, 4)])
    for _ in range(count):
        x = coordinate([-0x27, 0x167, -9, 0x139]); y = coordinate([-9, 0x139, -0x27, 0x167]); flags = rng.randrange(1 << 32)
        cpu.mem_write(0, box.snapshot)
        box.w(STACK + 0x98, struct.pack('<hh', x, y)); box.w(ENTITY + 4, struct.pack('<I', flags))
        cpu.reg_write(UC_MIPS_REG_SP, STACK); cpu.reg_write(UC_MIPS_REG_S1, ENTITY)
        cpu.emu_start(BEGIN, END, count=100)
        cases.append(dict(x=x, y=y, flags=flags, result=struct.unpack('<I', box.r(ENTITY + 4, 4))[0]))
    json.dump(cases, open(out, 'w')); print(f'{len(cases)} screen test cases')


if __name__ == '__main__': main()
