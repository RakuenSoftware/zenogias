# SPDX-License-Identifier: AGPL-3.0-only
"""Run the map's ground-shadow draw 800747dc as the retail program runs it and export its packets.

The world-map program and the boot executable run in the offline MIPS sandbox (validate_worldmap_travel.Retail over one map
configuration: chunk table, terrain). The packet buffers come from the template 80074594 run as retail code (the heap
80031bdc served from a cleared arena; GetClut 80043a58, GetTPage 80043a1c and SetSemiTrans 80043bfc run). Every coprocessor
instruction of the draw, of the map's ground routines 80093740 / 80093978 and of the kernel routines they reach (OuterProduct
8004a480 / 8004a4d8, VectorNormal 80048d7c, ScaleMatrix 80049dcc, MulMatrix 80049acc, RotMatrixY 8004afec) runs on the full
geometry model (tests/fieldvm/psx_gte_model.FullGte, here with the FLAG bits the draw tests: IR, SZ, division and screen
saturation; bit 31 their summary). Per case: the ring of records 80074794 leaves at [8009d30c] with its count 8009be38, the
view 8009c808 (RotMatrix 8003f738 of a pitch and yaw, a translation in front of the eye), the camera target 8009be28 /
8009be30, the Yggdrasil heading 8006ee66, H and the offset (0xa0, centre); then the draw, and the packets read back from the
ordering table ([[8009be3c] + 0x70], slots 0xff..0, each slot's list in link order) for tests/domain --worldmap-shadows=.
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_0,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_V0,UC_MIPS_REG_A0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
sys.path.insert(0,str(Path(__file__).resolve().parent/'fieldvm'))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_travel import Retail
from psx_gte_model import FullGte,s16,s32,wrap44

DRAW,TEMPLATE,REGISTER=0x800747dc,0x80074594,0x80074794
LIST_POINTER,COUNT,BUFFERS,BUFFER_INDEX,DRAW_BUFFER=0x8009d30c,0x8009be38,0x8009be14,0x8009d7f0,0x8009be3c
VIEW,TARGET_X,TARGET_Z,HEADING=0x8009c808,0x8009be28,0x8009be30,0x8006ee66
ARENA,STRUCT,TABLE=0x801e0000,0x801e8000,0x801e9000
PROJECTION=0x100
# Coprocessor code the draw reaches: the draw, the ground routines, the kernel geometry block.
RANGES=((0x800747dc,0x80074e58),(0x80093740,0x80093a5c),(0x80048000,0x8004c000))


class FlagGte(FullGte):
    """FullGte with the FLAG register the commands raise (cleared at each command): IR1..3 saturation (bits 24..22), SZ3
    (18), the division overflow (17), SX2 / SY2 (14, 13); bit 31 summarises bits 30..23 and 18..13."""
    def command(self,word):
        self.flag=0;super().command(word)
        if self.flag&0x7f87e000:self.flag|=0x80000000

    def _mac_ir(self,index,value,shift,lm):
        value=s32(value>>shift);self.mac[index]=value
        low=0 if lm else -0x8000
        if not low<=value<=0x7fff:self.flag|=1<<(25-index)
        self.ir[index]=max(low,min(0x7fff,value))

    def _rtp(self,vector,shift,lm,last):
        sums=[]
        for row in range(3):
            total=self.tr[row]<<12
            for column in range(3):total=wrap44(total+self.rt[row*3+column]*vector[column])
            sums.append(total)
        for row in range(3):self._mac_ir(row+1,sums[row],shift,lm)
        z=s32(sums[2]>>12)
        if not 0<=z<=0xffff:self.flag|=1<<18
        z=max(0,min(0xffff,z));self.sz=[self.sz[1],self.sz[2],self.sz[3],z]
        if self.h<z*2:
            shift_z=0
            while shift_z<16 and (z<<shift_z)&0x8000==0:shift_z+=1
            from psx_gte_model import UNR
            numerator,divisor=self.h<<shift_z,z<<shift_z
            u=UNR[(divisor-0x7fc0)>>7]+0x101
            divisor=(0x2000080-divisor*u)>>8;divisor=(0x0000080+divisor*u)>>8
            n=min(0x1ffff,(numerator*divisor+0x8000)>>16)
        else:n=0x1ffff;self.flag|=1<<17
        sx=(self.ofx+self.ir[1]*n)>>16;sy=(self.ofy+self.ir[2]*n)>>16
        if not -0x400<=sx<=0x3ff:self.flag|=1<<14
        if not -0x400<=sy<=0x3ff:self.flag|=1<<13
        sx=max(-0x400,min(0x3ff,sx));sy=max(-0x400,min(0x3ff,sy))
        self.sxy=[self.sxy[1],self.sxy[2],(sx&0xffff)|(sy&0xffff)<<16]
        if last:self.mac[0]=s32(self.dqb+self.dqa*n);self.ir[0]=max(0,min(0x1000,self.mac[0]>>12))


class Shadows:
    def __init__(self,disc,configuration):
        self.retail=Retail(disc,configuration);self.package=self.retail.package;box=self.box=self.retail.box;cpu=box.cpu
        self.gte=FlagGte();self.words={}
        for begin,end in RANGES:
            data=box.read(begin,end-begin)
            for offset in range(0,len(data),4):
                word=struct.unpack_from('<I',data,offset)[0];address=begin+offset
                if word>>26 in(0x12,0x32,0x3a):
                    if word>>26==0x12 and not word&1<<25 and (word>>21&31) not in(0,2,4,6):continue
                    self.words[address]=word;cpu.hook_add(UC_HOOK_CODE,self.coprocessor,begin=address,end=address)
        # The heap: 80031bdc(size) serves the arena in order.
        self.arena=ARENA
        def allocate(c,address,size,data):
            size=c.reg_read(UC_MIPS_REG_A0);c.reg_write(UC_MIPS_REG_V0,self.arena);self.arena+=size+15&~15
            c.reg_write(UC_MIPS_REG_PC,c.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,allocate,begin=0x80031bdc,end=0x80031bdc)
        self.gte.h=PROJECTION;self.gte.ofx=0xa0<<16
        box.write(ARENA,bytes(0x8000));box.call(TEMPLATE)
        box.word(BUFFER_INDEX,0);box.word(DRAW_BUFFER,STRUCT);box.word(STRUCT+0x70,TABLE)

    def coprocessor(self,cpu,address,size,user):
        word,gte=self.words[address],self.gte
        operation,target,register=word>>26,UC_MIPS_REG_0+(word>>16&31),word>>11&31
        if operation==0x12:
            kind=word>>21&31
            if word&1<<25:gte.command(word)
            elif kind==0:cpu.reg_write(target,gte.read_data(register)&0xffffffff)
            elif kind==2:cpu.reg_write(target,gte.read_control(register)&0xffffffff)
            elif kind==4:gte.write_data(register,cpu.reg_read(target))
            elif kind==6:gte.write_control(register,cpu.reg_read(target))
        else:
            memory=(cpu.reg_read(UC_MIPS_REG_0+(word>>21&31))+((word&0xffff)^0x8000)-0x8000)&0x1fffffff
            if operation==0x32:gte.write_data(word>>16&31,struct.unpack('<I',cpu.mem_read(memory,4))[0])
            else:cpu.mem_write(memory,struct.pack('<I',gte.read_data(word>>16&31)&0xffffffff))
        cpu.reg_write(UC_MIPS_REG_PC,address+4)

    def case(self,rng):
        box=self.box
        tx=rng.randrange(0x400,0x7c00)<<12;tz=rng.randrange(0x400,0x7c00)<<12
        pitch,yaw=rng.randrange(0x180,0x340),rng.randrange(0x1000)
        box.write(0x801c5000,struct.pack('<3h',pitch,yaw,0));box.call(0x8003f738,0x801c5000,VIEW)
        translation=(rng.randrange(-0x40,0x40),rng.randrange(-0x80,0x40),rng.choice([rng.randrange(0x300,0x600)]*4+[rng.randrange(0xe00,0x1100),rng.randrange(-0x200,0x100)]))
        box.write(VIEW+0x14,struct.pack('<3i',*translation))
        heading=rng.randrange(0x1000);centre=rng.choice([0x78,0x8c,0x70])
        records=[]
        for _ in range(rng.randrange(1,8)):
            kind=rng.choice([0,0,1,1,2,3]) if rng.random()<0.95 else rng.randrange(-2,6)
            records.append([kind,(tx>>12)+rng.randrange(-0x180,0x180),(tz>>12)+rng.randrange(-0x180,0x180)])
        # 80074794 run as retail code for each record (the ring and its count), from a cleared count.
        box.word(COUNT,0)
        for kind,x,z in records:
            box.write(0x801c5100,struct.pack('<3i',x<<12,0,z<<12));box.call(REGISTER,kind,0x801c5100)
        box.word(TARGET_X,tx);box.word(TARGET_Z,tz);box.half(HEADING,heading)
        box.write(TABLE,bytes(0x400));self.gte.ofy=centre<<16
        box.call(DRAW)
        if box.word(COUNT)!=0:raise AssertionError('800747dc left the count')
        packets=[]
        for slot in range(0xff,-1,-1):
            at=box.word(TABLE+slot*4)&0xffffff
            while at:
                p=0x80000000|at;tag=box.word(p)&0xffffffff
                r,g,b,code=box.read(p+4,4)
                xy=[struct.unpack('<2h',box.read(p+8+8*k,4)) for k in range(4)]
                uv=[struct.unpack('<H',box.read(p+12+8*k,2))[0] for k in range(4)]
                clut=struct.unpack('<H',box.read(p+14,2))[0];page=struct.unpack('<H',box.read(p+22,2))[0]
                packets.append(dict(slot=slot,code=code,rgb=[r,g,b],xy=[list(v) for v in xy],uv=uv,clut=clut,page=page))
                at=tag&0xffffff
        view=list(struct.unpack('<9h',box.read(VIEW,18)))+list(struct.unpack('<3i',box.read(VIEW+0x14,12)))
        return dict(records=records,target=[tx,tz],view=view,heading=heading,centre=centre,packets=packets)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--cases',type=int,default=200)
    args=parser.parse_args()
    out=[];packets=0;kinds=set()
    with XenogearsDisc(args.disc) as disc:
        for configuration in (0,1,2):
            shadows=Shadows(disc,configuration);rng=random.Random(0x5ad0+configuration)
            for index in range(args.cases):
                case=shadows.case(rng);case['configuration']=configuration;out.append(case)
                packets+=len(case['packets']);kinds.update(p['code'] for p in case['packets'])
    if args.export_cases:args.export_cases.write_text(json.dumps(out))
    print(f'XENO_WORLDMAP_SHADOWS_ORACLE cases={len(out)} packets={packets} codes={sorted(kinds)} skipped={sum(len(c["records"]) for c in out)-packets}')


if __name__=='__main__':main()
