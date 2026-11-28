# SPDX-License-Identifier: AGPL-3.0-only
"""Qualify the exile scene's Gear recovery against the owner's retail handler.

This is an offline instruction oracle. Gameplay executes translated WoL flows.
"""
import hashlib
from pathlib import Path
import struct
import sys

from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_PC, UC_MIPS_REG_RA

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack


def main():
    disc=XenogearsDisc(sys.argv[1])
    overlay=unpack(disc.file(36))
    assert hashlib.sha256(overlay).hexdigest()=='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc'
    assert struct.unpack_from('<I',overlay,0x800ae6a0-0x8006faf0+0xa4*4)[0]==0x80088198
    cases=0
    for maximum_hp,maximum_fuel in ((0,0),(1,1),(0x12345678,65535),(0xffffffff,32768)):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
        cpu.mem_write(0x5a39c,struct.pack('<I',0x80180000))
        cpu.mem_write(0xb0078,struct.pack('<I',0x8017f000))
        cpu.mem_write(0x17f0cc,struct.pack('<H',0xffff))
        original=bytearray([0x5a]*0x2400);expected=bytearray(original)
        for gear in range(20):
            offset=0x978+gear*0xa4
            hp=(maximum_hp+gear)&0xffffffff;fuel=(maximum_fuel+gear)&65535
            for target in (original,expected):
                struct.pack_into('<I',target,offset+0x64,hp)
                struct.pack_into('<H',target,offset+0x3a,fuel)
            struct.pack_into('<I',expected,offset+0x60,hp)
            struct.pack_into('<H',expected,offset+0x38,fuel)
        cpu.mem_write(0x180000,bytes(original));cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x80088198,0x801ff000,count=1000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert cpu.mem_read(0x180000,len(expected))==expected
        assert cpu.mem_read(0x17f0cc,2)==b'\0\0'
        cases+=1
    print(f'XENO_LAHAN_AFTERMATH_SOURCE_PASS cases={cases} gear_records=20 hp_u32=1 fuel_u16=1 other_bytes_unchanged=1 source_pc_wrap=1')


if __name__=='__main__':main()
