"""The world-map program (private FAT file 37) in an offline MIPS sandbox over the real map files (Sandbox) and the
addresses of its encounter, map-loop and terrain words, which the other world-map oracles build on.
"""
import argparse
import json
import struct
import sys
import tempfile
from pathlib import Path

from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack
from tests.validate_worldmap_package import RetailMap

BASE=0x8006faf0
STATE=0x8006d634                 # [8005a39c]
SEED=0x8005a1fc                  # 8003fa38
TIMERS,COUNT,PERIOD,COUNTDOWN,DUE=0x8009c854,0x8009bcc4,0x8009be40,0x8009d64c,0x8009d80c
ENABLED,FADING,MENU,EXIT_NAME,MESSAGE,EXIT_CODE=0x8009d554,0x8009c178,0x8009d804,0x8009bd24,0x8009ce68,0x8009d7cc
POSITION=0x8009d55c
CHUNKS,WIDTH,REGIONS=0x8009c184,0x8009d160,0x8009d73c
TERRAIN,METADATA,SCRATCH=0x80100000,0x80180000,0x801c0000
RETURN=0x801ff000


class Sandbox:
    def __init__(self,disc):
        self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);self.cpu.mem_map(0,0x200000)
        executable=disc.executable();load,size=struct.unpack_from('<II',executable,24)
        self.write(load,executable[2048:2048+size]);self.program=unpack(disc.file(37));self.write(BASE,self.program)

    def write(self,address,data):self.cpu.mem_write(address&0x1fffffff,bytes(data))
    def read(self,address,size):return bytes(self.cpu.mem_read(address&0x1fffffff,size))
    def word(self,address,value=None):
        if value is None:return struct.unpack('<i',self.read(address,4))[0]
        self.write(address,struct.pack('<I',value&0xffffffff))
    def half(self,address,value=None):
        if value is None:return struct.unpack('<h',self.read(address,2))[0]
        self.write(address,struct.pack('<H',value&0xffff))

    def call(self,address,a0=0,a1=0,until=RETURN):
        self.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);self.cpu.reg_write(UC_MIPS_REG_RA,RETURN)
        self.cpu.reg_write(UC_MIPS_REG_A0,a0&0xffffffff);self.cpu.reg_write(UC_MIPS_REG_A1,a1&0xffffffff)
        self.cpu.emu_start(address,until,count=2000000)
        if self.cpu.reg_read(UC_MIPS_REG_PC)!=until:raise AssertionError(f'Retail routine {address:#x} did not return.')
        value=self.cpu.reg_read(UC_MIPS_REG_V0)
        return value-0x100000000 if value&0x80000000 else value

    def load_map(self,retail):
        """The chunk pointer table, map width and encounter region pointers of one loaded map."""
        self.write(TERRAIN,b''.join(retail.chunks));self.write(METADATA,retail.metadata)
        self.write(CHUNKS,struct.pack('<256I',*(TERRAIN+index*2048 for index in range(256))))
        self.word(WIDTH,retail.width);self.write(REGIONS,struct.pack('<16I',*(METADATA+offset for offset in retail.regions)))

    def point(self,x,z):
        self.write(SCRATCH,struct.pack('<4i',x,0,z,0));return SCRATCH
