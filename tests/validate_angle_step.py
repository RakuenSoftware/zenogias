"""Export owned-retail cases for field opcode fe 72 (turn an angle toward a target).

fe 72 (800988b8) stores 80073930(current, target, step) in a script variable:
the 12-bit angle moves by step the shorter way round and stops on the target
instead of overshooting. This offline oracle executes that original routine and
writes the cases together with the converter's lowering of fe 72, one with
variable operands whose destination aliases the current angle (as field 70 does)
and one with signed immediates. XenoDomainContracts replays them through the
compiled flow effects. Original data and exported cases stay local.
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_RA, UC_MIPS_REG_SP, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import FieldEventCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack

OVERLAY = 0x8006faf0
EXTENDED = 0x800ae6a0
HANDLER = 0x800988b8
STEP = 0x80073930
RETURN = 0x801ff000


def lowering(code):
    script = bytearray(0xc4)
    struct.pack_into('<I', script, 0x80, 1)
    flow = FieldEventCompiler(bytes(script) + code + b'\x00', field=70).compile()['flow']
    return flow['nodes']['pc.0000']['transitions'][0]['effects']


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--export-cases', type=Path, required=True)
    parser.add_argument('--random-cases', type=int, default=20000)
    args = parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        overlay = unpack(disc.file(36))
    assert struct.unpack_from('<I', overlay, EXTENDED - OVERLAY + 0x72 * 4)[0] == HANDLER, 'Requires the original US field overlay.'
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0, 0x200000)
    cpu.mem_write(OVERLAY & 0x1fffffff, overlay)

    def retail(current, target, step):
        cpu.reg_write(UC_MIPS_REG_A0, current & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_A1, target & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_A2, step & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(STEP, RETURN, count=100)
        return cpu.reg_read(UC_MIPS_REG_V0)

    # Operands are 16-bit source words (signed immediates or script variables).
    angles = [-32768, -4097, -4096, -2049, -2048, -1, 0, 1, 0x7ff, 0x800, 0x801, 0xfff, 0x1000, 0x17ff, 32767]
    steps = [-32768, -0x800, -1, 0, 1, 2, 0x20, 0x7ff, 0x800, 0x801, 0xfff, 0x1000, 32767]
    triples = {(c, t, s) for c in angles for t in angles for s in steps}
    generator = random.Random(0x7e72)
    while len(triples) < len(angles) ** 2 * len(steps) + args.random_cases:
        triples.add((generator.randint(-32768, 32767), generator.randint(-32768, 32767), generator.choice((generator.randint(-32768, 32767), generator.randint(0, 0x80)))))
    cases = [[c, t, s, retail(c, t, s)] for c, t, s in sorted(triples)]
    assert all(0 <= value <= 0xfff for *_, value in cases)
    assert retail(0, 0x100, 0x20) == 0x20 and retail(0, 0xf00, 0x20) == 0xfe0 and retail(0, 0x10, 0x20) == 0x10 and retail(5, 5, 0x20) == 5
    # Field 70's form: destination 0x400 aliases current; target 0x402, step 0x404.
    variables = lowering(bytes.fromhex('fe 72 0004 0004 0204 0404 00'))
    # Immediate form: current/target/step from signed words; each case patches them.
    immediates = lowering(bytes.fromhex('fe 72 0004 0000 0000 0000 70'))
    args.export_cases.parent.mkdir(parents=True, exist_ok=True)
    args.export_cases.write_text(json.dumps(dict(variable_effects=variables, immediate_effects=immediates, cases=cases), separators=(',', ':')))
    print(f'XENO_ANGLE_STEP_RETAIL_EXPORT cases={len(cases)} handler={HANDLER:#x} routine={STEP:#x}')


if __name__ == '__main__':
    main()
