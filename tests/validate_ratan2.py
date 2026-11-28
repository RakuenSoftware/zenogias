# SPDX-License-Identifier: AGPL-3.0-only
"""Export owned-retail ratan2 cases for the shared engine's octant-angle effect.

Field opcode CA (8009a824) stores ratan2(y, x) from 8004b32c in a script
variable. This offline oracle executes that original routine and writes the
cases with the owned octant table. XenoDomainContracts replays them through
the compiled flow effect. Original data and exported cases stay local.
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_RA, UC_MIPS_REG_SP, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc

RATAN2 = 0x8004b32c
OCTANT = 0x80057030
RETURN = 0x801ff000


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--export-cases', type=Path, required=True)
    parser.add_argument('--random-cases', type=int, default=20000)
    args = parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        executable = disc.executable()
    load, size = struct.unpack_from('<II', executable, 24)
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0, 0x200000)
    cpu.mem_write(load & 0x1fffffff, executable[2048:2048 + size])
    octant = list(struct.unpack_from('<1025h', executable, 2048 + OCTANT - load))

    def retail(y, x):
        cpu.reg_write(UC_MIPS_REG_A0, y & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_A1, x & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(RATAN2, RETURN, count=200)
        value = cpu.reg_read(UC_MIPS_REG_V0) & 0xffffffff
        return value - (1 << 32) if value & 0x80000000 else value

    edges = [-32768, -32767, -4097, -1024, -1023, -2, -1, 0, 1, 2, 1023, 1024, 4097, 32767]
    pairs = {(y, x) for y in edges for x in edges}
    pairs |= {(0x300000, 0x600000), (0x600000, 0x300000), (-0x300000, 0x600001), (0x7fffff, 0x200000)}
    generator = random.Random(0x5a4e)
    while len(pairs) < len(edges) ** 2 + 4 + args.random_cases:
        pairs.add((generator.randint(-32768, 32767), generator.randint(-32768, 32767)))
    cases = [[y, x, retail(y, x)] for y, x in sorted(pairs)]
    # The source variable keeps the low 16 bits (sh in 8009a824).
    assert all(-0x800 <= angle <= 0x800 for _, _, angle in cases)
    assert retail(0, 0) == 0 and retail(1, 0) == 0x400 and retail(0, -1) == 0x800 and retail(-1, 0) == -0x400
    args.export_cases.parent.mkdir(parents=True, exist_ok=True)
    args.export_cases.write_text(json.dumps(dict(octant=octant, cases=cases), separators=(',', ':')))
    print(f'XENO_RATAN2_ORACLE_PASS cases={len(cases)} octant_entries={len(octant)} executable_routine={RATAN2:#x}')


if __name__ == '__main__':
    main()
