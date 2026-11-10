"""Export owned-retail cases for the Battling round result (byte 80050622).

The Battling program (disc file 35 at 8006faf0, kernel module 4) classifies each
decided round in 80075060 and stores the code that field fe c0 hands to the lobby
script. This offline oracle executes that routine and its HP-fraction helper
8008f4f4 on the original overlay with chosen fighter records, and writes the
cases, together with the converter's lowering of fe c0, for
XenoDomainContracts to replay through BattlingRules and the typed result register. Original data and
exported cases stay local.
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
from asset_pipeline.field_events import FieldEventCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack

OVERLAY = 0x8006faf0
RESULT = 0x80075060
HP_ABOVE = 0x8008f4f4
PLAYER = 0x8009872c
OPPONENT = 0x80097010
RESULT_BYTE = 0x80050622
ATTACK_PRESSES = PLAYER + 0x1660
SHOTS_FIRED = PLAYER + 0x165c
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
        overlay = unpack(disc.file(35))
    assert struct.unpack_from('<I', overlay, RESULT - OVERLAY)[0] == 0x27bdffe8 and struct.unpack_from('<I', overlay, HP_ABOVE - OVERLAY)[0] == 0x848300bc, 'Requires the original US Battling program.'
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0, 0x200000)
    cpu.mem_write(OVERLAY & 0x1fffffff, overlay)

    def poke(address, fmt, value):
        cpu.mem_write(address & 0x1fffffff, struct.pack(fmt, value))

    def call(entry, a0, a1=0):
        cpu.reg_write(UC_MIPS_REG_A0, a0 & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_A1, a1 & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(entry, RETURN, count=400)
        return cpu.reg_read(UC_MIPS_REG_V0)

    def fraction(hp, maximum, numerator):
        poke(PLAYER + 0xb4, '<h', hp)
        poke(PLAYER + 0xbc, '<h', maximum)
        return call(HP_ABOVE, PLAYER, numerator)

    def result(won, hp, maximum, enemy_hp, enemy_maximum, shot_overheat, boost_overheat, attack_presses, shots_fired):
        poke(PLAYER + 0xb4, '<h', hp)
        poke(PLAYER + 0xbc, '<h', maximum)
        poke(PLAYER + 0xd8, '<I', OPPONENT)
        poke(OPPONENT + 0xb4, '<h', enemy_hp)
        poke(OPPONENT + 0xbc, '<h', enemy_maximum)
        poke(PLAYER + 0x1654, '<i', shot_overheat)
        poke(PLAYER + 0x1658, '<i', boost_overheat)
        poke(ATTACK_PRESSES, '<i', attack_presses)
        poke(SHOTS_FIRED, '<i', shots_fired)
        poke(RESULT_BYTE, '<B', 0)
        call(RESULT, won)
        return cpu.mem_read(RESULT_BYTE & 0x1fffffff, 1)[0]

    generator = random.Random(0xbf22)
    edges = [-32768, -256, -1, 0, 1, 15, 16, 17, 100, 255, 256, 1000, 4095, 4096, 9999, 32767]
    fractions = [[hp, maximum, numerator, fraction(hp, maximum, numerator)] for hp in edges for maximum in edges for numerator in (0x10, 0x60, 0xe0)]
    while len(fractions) < len(edges) ** 2 * 3 + args.random_cases:
        hp, maximum, numerator = generator.randint(-32768, 32767), generator.randint(-32768, 32767), generator.choice((0x10, 0x60, 0xe0))
        fractions.append([hp, maximum, numerator, fraction(hp, maximum, numerator)])
    results = []
    while len(results) < args.random_cases:
        maximum = generator.choice((generator.randint(1, 32767), generator.randint(1, 2000), generator.randint(-32768, 32767)))
        enemy_maximum = generator.choice((generator.randint(1, 32767), generator.randint(1, 2000)))
        span = max(1, abs(maximum))
        case = [generator.randint(0, 1), generator.randint(-1, span) if generator.random() < 0.9 else generator.randint(-32768, 32767), maximum,
                generator.randint(-1, enemy_maximum), enemy_maximum,
                generator.choice((generator.randint(0, span * 2), generator.randint(-5, 5), generator.randint(-2**31, 2**31 - 1))),
                generator.choice((generator.randint(0, span * 2), generator.randint(-5, 5), generator.randint(-2**31, 2**31 - 1))),
                generator.choice((0, 0, 1, generator.randint(-2**31, 2**31 - 1))), generator.choice((0, 1, 1, generator.randint(-2**31, 2**31 - 1)))]
        results.append(case + [result(*case)])
    seen = {case[-1] for case in results}
    assert seen == {1, 2, 3, 0x81, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88}, sorted(seen)
    assert result(1, 225, 255, 0, 255, 0, 0, 0, 0) == 2 and result(1, 224, 255, 0, 255, 0, 0, 0, 0) == 1 and result(1, 16, 255, 0, 255, 0, 0, 0, 0) == 3
    args.export_cases.parent.mkdir(parents=True, exist_ok=True)
    args.export_cases.write_text(json.dumps(dict(fractions=fractions, results=results, result_effects=lowering(bytes.fromhex('fe c0 04 04'))), separators=(',', ':')))
    print(f'XENO_BATTLING_RESULT_RETAIL_EXPORT fractions={len(fractions)} results={len(results)} routine={RESULT:#x} helper={HP_ABOVE:#x} codes={len(seen)}')


if __name__ == '__main__':
    main()
