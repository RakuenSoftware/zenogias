# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the facing pass's ease 80073988 (-> 80073930): random current facing, goal, rate and 800adc18
(the snap frames), run in the field sandbox; the C# test (`FieldVmTests facing`) compares FieldInterpreter.Ease.
usage: retail_facing_cases.py disc1.bin out.json [cases]"""
import json, random, struct, sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_V0, UC_MIPS_REG_SP, UC_MIPS_REG_RA
sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox, RETURN

EASE = 0x80073988


def main():
    box = Sandbox(sys.argv[1]); out = sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 2000
    rng = random.Random(5); cases = []; cpu = box.cpu
    for _ in range(count):
        current = rng.choice([rng.randrange(0x1000), rng.randrange(-0x8000, 0x8000)]); goal = rng.randrange(-0x8000, 0x8000)
        rate = rng.choice([0x80, 0x100, 0x200, 0x400, rng.randrange(1, 0x800)]); snap = rng.choice([0, 0, 0, 1, 4])
        cpu.mem_write(0, box.snapshot); box.w(0x800adc18, struct.pack('<i', snap))
        cpu.reg_write(UC_MIPS_REG_A0, current & 0xffffffff); cpu.reg_write(UC_MIPS_REG_A1, goal & 0xffffffff); cpu.reg_write(UC_MIPS_REG_A2, rate)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(EASE, RETURN, count=10000)
        cases.append(dict(current=current, goal=goal, rate=rate, snap=snap, result=cpu.reg_read(UC_MIPS_REG_V0)))
    json.dump(cases, open(out, 'w')); print(f'{len(cases)} facing cases')


if __name__ == '__main__': main()
