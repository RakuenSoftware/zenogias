# SPDX-License-Identifier: AGPL-3.0-only
"""Run the retail on-foot Deathblow trigger (80085eb4) as the oracle for the input patterns the runtime reads from the disc
(BattleOverlayTables.DeathblowPatterns; the domain contract --foot-deathblow-cases needs --disc-image).

80085eb4 is the test the on-foot attack page (80081e14) makes for an X input (kind 4): the turn's input codes
([800c3eac]+2cch, ffh after [+2d6h] codes) must equal one of the thirteen patterns of 800c3160, and the row that
pattern selects (800c31ac[command loadout]) must be learned in the character's ability word 0 (8006ecf4+id*20h,
state +16c0h). The routine is pure: every input it reads is placed here, and only its return value is compared.
Single-bit learned words identify the selected row; the exported cases also cover other inputs, other kinds, the
empty buffer, every character byte and every command loadout.
"""
import argparse
import itertools
import json
from pathlib import Path
import struct
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack


def foot_deathblow_combos(overlay):
    """The thirteen seven-byte input patterns of 800c3160 and the deathblow row each selects (800c31ac[command loadout],
    one table for every loadout), read from the battle overlay for the oracle's own check of its cases."""
    base=0x8006faf0;word=lambda address:struct.unpack_from('<I',overlay,address-base)[0]
    patterns=[list(overlay[word(0x800c3160+4*index)-base:word(0x800c3160+4*index)-base+7]) for index in range(13)]
    tables={word(0x800c31ac+4*loadout) for loadout in range(12)}
    if len(tables)!=1:raise ValueError('Command loadouts select different deathblow rows.')
    rows=list(overlay[tables.pop()-base:][:13])
    if sorted(rows)!=list(range(13)):raise ValueError('Unverified deathblow row table.')
    return dict(patterns=patterns,rows=rows)


def retail_cpu(overlay):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(0x8006faf0&0x1fffffff,overlay)
    cpu.mem_write(0x800c3eac&0x1fffffff,struct.pack('<I',0x80180000))
    return cpu


def retail_trigger(cpu,kind,codes,learned,character,loadout,slot=0):
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_PC
    write=lambda address,data:cpu.mem_write(address&0x1fffffff,data)
    buffer=bytes(codes)+b'\xff'*(7-len(codes))
    write(0x80180000+0x2cc,buffer);write(0x80180000+0x2d6,bytes([len(codes)]))
    write(0x800ccce8+slot*0x170+0x56,bytes([loadout]));write(0x800d2d24+slot,bytes([character]))
    write(0x8006ecf4+character*0x20,struct.pack('<H',learned))
    cpu.reg_write(UC_MIPS_REG_A0,kind);cpu.reg_write(UC_MIPS_REG_A1,slot)
    cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_V0,0xdead)
    cpu.emu_start(0x80085eb4,0x801ff000,count=4000)
    if cpu.reg_read(UC_MIPS_REG_PC)!=0x801ff000:raise RuntimeError('The retail Deathblow trigger did not return.')
    return cpu.reg_read(UC_MIPS_REG_V0)&255


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',nargs='?',type=Path,default=Path('disc1.bin'))
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));combos=foot_deathblow_combos(overlay)
    cpu=retail_cpu(overlay);cases=[];mismatches=0
    buffers=[list(codes) for length in range(6) for codes in itertools.product((0,2,3),repeat=length)]
    words=[0,0xfff8,0xffff]+[0x8000>>row for row in range(16)]
    def native(codes,learned):
        # The installed patterns and row table, as BattleEncounter applies them.
        if not codes or len(codes)>7:return -1
        padded=codes+[255]*(7-len(codes))
        for index,pattern in enumerate(combos['patterns']):
            if pattern==padded:
                row=combos['rows'][index];return row if learned&(0x8000>>row) else -1
        return -1
    for codes in buffers:
        for learned in words:
            for character,loadout in ((0,0),(2,3),(9,11),(10,6)):
                fired=retail_trigger(cpu,4,codes,learned,character,loadout)
                row=native(codes,learned)
                if bool(fired)!=(row>=0):mismatches+=1
                cases.append(dict(kind=4,codes=codes,learned=learned,character=character,loadout=loadout,fires=bool(fired),row=row if learned in (0x8000>>bit for bit in range(16)) and fired else None))
    # Any other input kind never triggers, whatever the buffer and word.
    for codes in buffers[:40]:
        for kind in (5,6,7):
            fired=retail_trigger(cpu,kind,codes,0xffff,0,0)
            if fired:mismatches+=1
            cases.append(dict(kind=kind,codes=codes,learned=0xffff,character=0,loadout=0,fires=bool(fired),row=None))
    for character in range(11):
        for loadout in range(12):
            for row,pattern in enumerate(combos['patterns']):
                codes=pattern[:pattern.index(255)];learned=0x8000>>combos['rows'][row]
                fired=retail_trigger(cpu,4,codes,learned,character,loadout)
                if not fired:mismatches+=1
                cases.append(dict(kind=4,codes=codes,learned=learned,character=character,loadout=loadout,fires=bool(fired),row=combos['rows'][row]))
    rows_seen=sorted({case['row'] for case in cases if case['row'] is not None})
    if mismatches or rows_seen!=list(range(13)):raise SystemExit(f'XENO_FOOT_DEATHBLOW_TRIGGER_FAIL mismatches={mismatches} rows={rows_seen}')
    if args.export_cases:
        args.export_cases.parent.mkdir(parents=True,exist_ok=True)
        args.export_cases.write_text(json.dumps(dict(cases=cases)))
    print(f'XENO_FOOT_DEATHBLOW_TRIGGER_PASS cases={len(cases)} fired={sum(case["fires"] for case in cases)} rows={len(rows_seen)}')


if __name__=='__main__':main()
