# SPDX-License-Identifier: AGPL-3.0-only
"""Run the world map's tree draw 8008615c (with 80099bfc) as the retail program runs it and record the packets it links.

The world-map program (private FAT file 37, at 0x8006faf0) and the boot executable run in the offline MIPS sandbox of
tests/validate_worldmap_encounters (Sandbox), with every coprocessor instruction of 8008615c, 80099bfc, SetFogNearFar
80048ab0 and its register setters 8004a0a4 / 8004a0b0 executed by the full GTE model (tests/fieldvm/psx_gte_model.FullGte).
Per map record: the metadata (map file b+1) is loaded, [8009c7ec] pointed at its +0x14 table and the relocation 80085f58
(with its sixteen fog CLUTs 8009d478) and the packet template 80085fe0 (its two buffers from the heap 80031bdc, given an
arena here) run live; the depth cue is InitGeom's (DQA -0x1062, DQB 0x1400000) through the live SetFogNearFar(near, 0xe80,
0x100), near 0xb00 when the record's exit code (8009b584 + record * 8 + 6) is 2, else 0x800. Per case: the view 8009c808
(RotMatrix 8003f738 of random angles, run live, and a translation), the roll 8009bd3c, the camera target 8009be28 / 8009be30,
the chunk table 8009d570 built by the live 800981c8 about the target (8009c838 = 8009c83c = 2), then the window 8009c838 /
8009c83c set to 2 + d (d in -1..1: the lag of 800980d4 by one frame), every loaded flag 8009d618 0, H 0x100 and the
screen offset (0xa0, centre y). 8008615c runs; its count 8009be04 and the linked packets (code word, xy0..3, uv, CLUT,
page, colour) with the SZ3 each was linked at (80099dd8) are exported for the C# draw (tests/domain --worldmap-trees=).

usage: validate_worldmap_trees.py disc1.bin --export-cases trees.json [--cases N]
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_0,UC_MIPS_REG_A0,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_V0,UC_MIPS_REG_T6

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
sys.path.insert(0,str(Path(__file__).resolve().parent/'fieldvm'))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import Sandbox,METADATA
from tests.validate_worldmap_package import RetailMap
from psx_gte_model import FullGte

DRAW,TREE,RELOCATE,TEMPLATE,TABLE_BUILD=0x8008615c,0x80099bfc,0x80085f58,0x80085fe0,0x800981c8
TREES,COUNT,LOADED,CHUNK_TABLE,WINDOW_X,WINDOW_Z=0x8009c7ec,0x8009be04,0x8009d618,0x8009d570,0x8009c838,0x8009c83c
VIEW,ROLL,TARGET,WIDTH,DEPTH,BUFFER,BUFFERS,OT_OWNER=0x8009c808,0x8009bd3c,0x8009be28,0x8009d160,0x8009d2b4,0x8009d7f0,0x8009d7e8,0x8009be3c
HEAP,FOG=0x80031bdc,0x80048ab0
RECORDS=0x8009b584
GTE_RANGES=((DRAW,0x800863e0),(TREE,0x80099e8c),(FOG,0x80048bc0),(0x8004a0a0,0x8004a0c0))
ARENA,OWNER,OT,PLACE,ANGLES=0x801d4000,0x801e0000,0x801e1000,0x801e2000,0x801e2100


class FlagGte(FullGte):
    """FullGte with the FLAG register of RTPS / RTPT (the draw reads it, cfc2 $31 at 80099d78): cleared by each command;
    MAC1..3 beyond 44 bits (30..25), IR1 / IR2 / IR3 saturated (24..22), SZ3 clamped (18), the division overflowed (17,
    H >= 2 SZ3), MAC0 beyond 32 bits (16 / 15, RTPT's last vector), SX2 / SY2 clamped (14 / 13), IR0 saturated (12); bit 31
    when any of 30..23 or 18..13 is set (hardware documentation, psx-spx)."""
    def command(self,word):
        function=word&0x3f
        if function not in(0x01,0x30):self.flag=0;return super().command(word)
        self.flag=0;vectors=[self.v[0]] if function==0x01 else self.v
        flag=0
        for index,vector in enumerate(vectors):
            last=index==len(vectors)-1
            for row in range(3):
                total=self.tr[row]<<12
                for column in range(3):total+=self.rt[row*3+column]*vector[column]
                if total>=1<<43:flag|=1<<(30-row)
                elif total<-(1<<43):flag|=1<<(27-row)
                mac=((total>>12)+0x80000000&0xffffffff)-0x80000000
                if not -0x8000<=mac<=0x7fff:flag|=1<<(24-row)
                if row==2:
                    if not 0<=mac<=0xffff:flag|=1<<18
                    z=max(0,min(0xffff,mac))
            if self.h>=z*2:flag|=1<<17
            sx_before=None
            super()._rtp(vector,12,False,last)
            sxy=self.sxy[2];sx=((sxy&0xffff)^0x8000)-0x8000;sy=((sxy>>16)^0x8000)-0x8000
            # the unclamped screen point (the model clamps it): recomputed from IR1 / IR2 and the division
            n=self._n(z)
            x=(self.ofx+self.ir[1]*n)>>16;y=(self.ofy+self.ir[2]*n)>>16
            if not -0x400<=x<=0x3ff:flag|=1<<14
            if not -0x400<=y<=0x3ff:flag|=1<<13
            if last:
                mac0=self.dqb+self.dqa*n
                if mac0>0x7fffffff:flag|=1<<16
                elif mac0<-0x80000000:flag|=1<<15
                if not 0<=(((mac0+0x80000000)&0xffffffff)-0x80000000)>>12<=0x1000:flag|=1<<12
        if flag&0x7f87e000:flag|=0x80000000
        self.flag=flag

    def _n(self,z):
        from psx_gte_model import UNR
        if self.h>=z*2:return 0x1ffff
        shift=0
        while shift<16 and (z<<shift)&0x8000==0:shift+=1
        numerator,divisor=self.h<<shift,z<<shift
        u=UNR[(divisor-0x7fc0)>>7]+0x101
        divisor=(0x2000080-divisor*u)>>8;divisor=(0x0000080+divisor*u)>>8
        return min(0x1ffff,(numerator*divisor+0x8000)>>16)


class Trees:
    def __init__(self,disc):
        self.disc=disc;box=self.box=Sandbox(disc);cpu=self.cpu=box.cpu
        cpu.mem_map(0x1f800000,0x1000)
        self.gte=FlagGte();self.words={}
        for begin,end in GTE_RANGES:
            for address in range(begin,end,4):
                word=struct.unpack('<I',box.read(address,4))[0]
                if word>>26 in(0x12,0x32,0x3a):
                    previous=struct.unpack('<I',box.read(address-4,4))[0]
                    if previous>>26 in(1,2,3,4,5,6,7) or previous&0xfc00003e==0x8:raise AssertionError(f'COP2 word in a delay slot at {address:#x}.')
                    self.words[address]=word;cpu.hook_add(UC_HOOK_CODE,self.coprocessor,begin=address,end=address)
        cpu.hook_add(UC_HOOK_CODE,self.heap,begin=HEAP,end=HEAP)
        cpu.hook_add(UC_HOOK_CODE,self.depth,begin=0x80099de0,end=0x80099de0)
        cpu.hook_add(UC_HOOK_CODE,self.link,begin=0x80099e54,end=0x80099e54)
        self.arena=ARENA;self.depths=[];self.sz=None

    def coprocessor(self,cpu,address,size,user):
        word,gte=self.words[address],self.gte
        operation,target,register=word>>26,UC_MIPS_REG_0+(word>>16&31),word>>11&31
        if operation==0x12:
            kind=word>>21&31
            if word&1<<25:gte.command(word)
            elif kind==0:cpu.reg_write(target,gte.read_data(register))
            elif kind==2:cpu.reg_write(target,gte.read_control(register))
            elif kind==4:gte.write_data(register,cpu.reg_read(target))
            elif kind==6:gte.write_control(register,cpu.reg_read(target))
            else:raise NotImplementedError(f'COP2 {word:#x}')
        else:
            memory=(cpu.reg_read(UC_MIPS_REG_0+(word>>21&31))+((word&0xffff)^0x8000)-0x8000)&0x1fffffff
            if operation==0x32:gte.write_data(word>>16&31,struct.unpack('<I',cpu.mem_read(memory,4))[0])
            else:cpu.mem_write(memory,struct.pack('<I',gte.read_data(word>>16&31)&0xffffffff))
        cpu.reg_write(UC_MIPS_REG_PC,address+4)

    def heap(self,cpu,address,size,user):
        length=cpu.reg_read(UC_MIPS_REG_A0);value=self.arena;self.arena=(self.arena+length+7)&~7
        self.box.write(value,bytes(length));cpu.reg_write(UC_MIPS_REG_V0,value);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))

    def depth(self,cpu,address,size,user):self.sz=cpu.reg_read(UC_MIPS_REG_T6)   # SZ3 of the RTPT (80099dd8)
    def link(self,cpu,address,size,user):self.depths.append(self.sz)

    def half(self,address):return struct.unpack_from('<h',self.box.program,address-0x8006faf0)[0]

    def load(self,record):
        box=self.box;retail=RetailMap(self.disc,box.program,record);metadata=retail.metadata
        box.write(METADATA,metadata);table=struct.unpack_from('<I',metadata,0x14)[0]
        box.word(TREES,METADATA+table);box.call(RELOCATE)
        self.arena=ARENA;box.word(BUFFER,0);box.call(TEMPLATE)
        width,depth,exit_code=self.half(RECORDS+record*8+2),self.half(RECORDS+record*8+4),self.half(RECORDS+record*8+6)
        box.word(WIDTH,width);box.word(DEPTH,depth)
        self.gte=FlagGte();self.gte.dqa=-0x1062;self.gte.dqb=0x1400000
        self.call(FOG,0xb00 if exit_code==2 else 0x800,0xe80,0x100)
        self.gte.h=0x100
        trees=[]
        for chunk in range(256):
            pointer,count=struct.unpack('<Ii',box.read(METADATA+table+chunk*8,8))
            for index in range(max(0,count)):trees.append(struct.unpack('<3h',box.read(pointer+index*8,6)))
        return width,depth,trees

    def call(self,address,a0,a1,a2):
        from unicorn.mips_const import UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_SP
        cpu=self.cpu
        for register,value in((UC_MIPS_REG_A0,a0),(UC_MIPS_REG_A1,a1),(UC_MIPS_REG_A2,a2)):cpu.reg_write(register,value&0xffffffff)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(address,0x801ff000,count=2000000)
        if cpu.reg_read(UC_MIPS_REG_PC)!=0x801ff000:raise AssertionError(f'{address:#x} did not return.')

    def case(self,record,width,depth,rng,trees):
        box=self.box
        if trees and rng.random()<0.85:
            x,_,z=rng.choice(trees);x+=rng.randrange(-1600,1600);z+=rng.randrange(-1600,1600)
        else:x,z=rng.randrange(width<<11),rng.randrange(depth<<11)
        x%=width<<11;z%=depth<<11
        target=((x<<12)|rng.randrange(0x1000),rng.randrange(-0x40,0x40)<<12,(z<<12)|rng.randrange(0x1000))
        angles=(rng.randrange(0x180,0x340) if rng.random()<0.8 else rng.randrange(0x40,0x180),rng.randrange(0x1000),rng.choice([0,0,0,rng.randrange(-0x80,0x80)]))
        box.write(ANGLES,struct.pack('<3h2x',*angles));self.call(0x8003f738,ANGLES,VIEW,0)
        translation=(rng.randrange(-0x100,0x100),rng.randrange(-0x200,0x80),rng.randrange(0x300,0x700))
        box.write(VIEW+0x14,struct.pack('<3i',*translation))
        roll=rng.choice([0,0,rng.randrange(-0x200,0x200)]);box.half(ROLL,roll)
        box.write(TARGET,struct.pack('<3i',*target));box.write(PLACE,struct.pack('<3i',*target))
        box.half(WINDOW_X,2);box.half(WINDOW_Z,2);self.call(TABLE_BUILD,PLACE,0,0)
        dx,dz=rng.choice([0,0,0,-1,1]),rng.choice([0,0,0,-1,1]);box.half(WINDOW_X,2+dx);box.half(WINDOW_Z,2+dz)
        box.write(LOADED,bytes(50))
        box.word(OT_OWNER,OWNER);box.word(OWNER+0x70,OT);box.write(OT,bytes(0x1000))
        centre=rng.choice([0x8c,0x8c,0x78,0x70])
        self.gte.ofx=0xa0<<16;self.gte.ofy=centre<<16
        self.depths=[];self.call(DRAW,0,0,0)
        count=box.word(COUNT);base=box.word(BUFFERS)&0xffffffff
        if count!=len(self.depths):raise AssertionError(f'{count} packets counted, {len(self.depths)} linked.')
        packets=[]
        for index in range(count):
            prim=box.read(base+index*0x28,0x28)
            xy=[v for o in(8,0x10,0x18,0x20) for v in struct.unpack_from('<2h',prim,o)]
            uv=[struct.unpack_from('<H',prim,o)[0] for o in(0xc,0x14,0x1c,0x24)]
            packets.append([self.depths[index],*xy,prim[4],prim[5],prim[6],prim[7],struct.unpack_from('<H',prim,0x16)[0],struct.unpack_from('<H',prim,0xe)[0],*uv])
        return dict(record=record,target=[target[0],target[2]],window=[((target[0]>>23)+dx)%width,((target[2]>>23)+dz)%depth],
                    view=[*struct.unpack('<9h',box.read(VIEW,18)),*translation],roll=roll,centre=centre,packets=packets)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path);parser.add_argument('--export-cases',type=Path,required=True);parser.add_argument('--cases',type=int,default=40)
    args=parser.parse_args();rng=random.Random(0x7ee5)
    with XenogearsDisc(args.disc) as disc:
        oracle=Trees(disc);cases=[];drawn=0;records=0;clipped=0
        for record in range(20):
            try:width,depth,trees=oracle.load(record)
            except Exception as error:print(f'record {record}: not loaded ({error})');continue
            records+=1
            for _ in range(args.cases):
                case=oracle.case(record,width,depth,rng,trees);cases.append(case);drawn+=len(case['packets']);clipped+=len(case['packets'])==0x200
    args.export_cases.write_text(json.dumps(dict(cases=cases)))
    print(f'XENO_WORLDMAP_TREES_ORACLE records={records} cases={len(cases)} packets={drawn} full_cases={clipped}')


if __name__=='__main__':main()
