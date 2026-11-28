# SPDX-License-Identifier: AGPL-3.0-only
"""Ports of the world-map program's terrain routines (private FAT file 37, loaded at 0x8006faf0), instruction by
instruction, over its tables and the map files read straight from the owned disc (RetailMap). The other world-map
oracles build on it.
"""
import argparse
import json
import struct
import sys
import tempfile
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack

BASE=0x8006faf0


def s32(value):
    value&=0xffffffff
    return value-0x100000000 if value&0x80000000 else value


def sdiv8(value):
    """bgez / addiu 7 / sra 3: the compiler's signed division by eight."""
    return (value+7 if value<0 else value)>>3


class RetailMap:
    """Memory model of one loaded map: program tables, metadata and the chunk pointer table."""
    def __init__(self,disc,program,progress_index):
        self.program=program
        self.base=self.half(0x8009b584+progress_index*8)
        self.width=self.half(0x8009b584+progress_index*8+2)    # 0x80071cbc -> 0x8009d160
        directory=disc.dirs[0x24]
        self.metadata=unpack(disc.file(directory+self.base+1-2))
        sector,size=disc.entries[directory+self.base+9-2]
        raw=disc.read(sector,size)
        # 0x8009c184[chunk]: chunk z*width+x is sector z*width+x of file base+9 (file base+10 holds the transposed order).
        self.chunks=[raw[index*2048:(index+1)*2048] for index in range(256)]
        other_sector,other_size=disc.entries[directory+self.base+10-2];other=disc.read(other_sector,other_size)
        if any(other[(x*16+z)*2048:(x*16+z+1)*2048]!=self.chunks[z*16+x] for x in range(16) for z in range(16)):raise AssertionError('Terrain files base+9 and base+10 disagree.')
        table=struct.unpack_from('<I',self.metadata,4)[0]
        self.entries=table+struct.unpack_from('<I',self.metadata,table)[0]                       # 0x8009d3f4
        groups=table+struct.unpack_from('<I',self.metadata,table+4)[0]
        self.groups=[table+struct.unpack_from('<I',self.metadata,groups+index*4)[0] for index in range(4)]   # 0x8009bd00
        self.regions=struct.unpack_from('<16I',self.metadata,0x2c)                                # 0x8009d73c

    def half(self,address):return struct.unpack_from('<h',self.program,address-BASE)[0]
    def word(self,address):return struct.unpack_from('<i',self.program,address-BASE)[0]
    def meta_half(self,offset):return struct.unpack_from('<h',self.metadata,offset)[0]

    def material(self,x,z):
        """0x80093e8c."""
        chunk=s32(sdiv8(z>>20)*self.width+sdiv8(x>>20))
        cell=((z&0x7ff000)>>19)<<4|(x&0x7ff000)>>19
        return struct.unpack_from('<h',self.chunks[chunk],0x510+cell*2)[0]

    def terrain_type(self,x,z):
        """0x80093f18."""
        material=self.material(x,z);shape=(material&15)<<4
        first=s32(((sdiv8(x)&0xffff)-self.word(0x8009b464+shape))*self.word(0x8009b364+shape))
        second=s32(((sdiv8(z)&0xffff)-self.word(0x8009b46c+shape))*self.word(0x8009b36c+shape))
        return ((material&0xffffffff)>>4 if s32((first>>12)+(second>>12))>0 else (material&0xffffffff)>>7)&7

    def vertex_word(self,x,z):
        """0x80093660: the chunk and the offset of the vertex word under the point."""
        chunk=s32(sdiv8(z>>20)*self.width+sdiv8(x>>20))
        local_x,local_z,tile=(x>>12)&0x7ff,(z>>12)&0x7ff,0
        if local_x>=0x400:tile=1;local_x-=0x400
        if local_z>=0x400:tile|=2;local_z-=0x400
        row=sdiv8(local_z>>4);column=sdiv8(local_x>>4)
        return chunk,tile*0x144+(row*9+column)*4

    def region(self,x,z):
        """0x80094028."""
        chunk,offset=self.vertex_word(x,z)
        return (self.chunks[chunk][offset+3]>>2)&15

    def may_enter(self,mode,terrain):
        """0x80094060."""
        return self.half(0x8009bac8+(mode<<4)+(terrain<<1))

    def encounter_region(self,x,z):
        """0x80075e94..0x80075ec8."""
        region=self.region(x,z)
        if self.terrain_type(x,z)==4:region=self.half(0x8009a3a0+(region<<1))
        return region

    def entry(self,identifier):
        """0x80073448 with flag 0x2000 of the travel word clear."""
        cursor=self.entries
        while self.meta_half(cursor+2)!=-1:
            if self.meta_half(cursor+2)==identifier:return self.meta_half(cursor)<<12,0,self.meta_half(cursor+4)<<12
            cursor+=8
        return 0,0,0

    def exit_hit(self,x,z,group):
        """0x80094238: (record offset or -1, exit name or -1, message or -1)."""
        x,z=(x&0xffffffff)>>12&0xffff,(z&0xffffffff)>>12&0xffff
        record=self.groups[group]
        while self.meta_half(record+8)!=-1:
            left,top,width,depth=(self.meta_half(record+offset) for offset in (0,2,4,6))
            if x>=left and left+width>=x and z>=top and top+depth>=z:
                name=struct.unpack_from('<H',self.metadata,record+12)[0]
                if self.meta_half(record+14)==4:return -1,-1,name
                return record,name,-1
            record+=16
        return -1,-1,-1
