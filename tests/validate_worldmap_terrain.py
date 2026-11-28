# SPDX-License-Identifier: AGPL-3.0-only
"""Run the world map's terrain draw (800983a0 then 8009932c, with 800987ac, 80099708 and 8009980c) as the retail program runs it
and record its words and the triangles it links.

The sandbox is tests/validate_worldmap_trees (the program and the executable in tests/validate_worldmap_encounters.Sandbox,
every coprocessor instruction run by its FlagGte, here with NCLIP added). Per map record: the metadata and the terrain chunks
(file b+9, the chunk table 8009c184) are loaded; the depth cue is InitGeom's through the live SetFogNearFar (as the trees);
80098044 (the four planes, OuterProduct0 8004a4d8) runs live; 8009d534 is the base matrix 8009a180 (the window start's copy);
800978fc (the triangle buffer and its POLY_FT3 templates, heap given an arena) runs live; the fog tables 8009ccb4 (GetClut) and
8009cd54 (GetTPage) are built by the set-up's own loop 80097ad8..80097b84 run live; the fog CLUT rows are 800931d8 run live over
the record's CLUT rows (0, 0x1e0) and (0, 0x1e1) (its texture files b+3 then b+2, the TIMs at their rectangles) with the fog
colour 8009bb48. Per case: the view 8009c808 (RotMatrix 8003f738 of random angles, a translation), the camera target
8009be28 / 8009be30, the chunk table 8009d570 built by the live 800981c8 about the target (window 8009c838 = 8009c83c = 2), the
draw clock 8009c5bc (a multiple of 0x40) and the phase 8009c618 (0x400), H 0x100 and the screen offset (0xa0, centre y).
800983a0 runs, then 8009932c with the triangle buffer; exported: the chunk words 8009d618, the tile words 8009d650, and every
linked triangle (its ordering-table slot, the packet's code word, xy0..2, CLUT, page, uv0..2), for tests/domain --worldmap-terrain=.

usage: validate_worldmap_terrain.py disc1.bin --export-cases terrain.json [--cases N]
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_T5,UC_MIPS_REG_S2,UC_MIPS_REG_S3

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
sys.path.insert(0,str(Path(__file__).resolve().parent/'fieldvm'))
from oracle.xenogears_disc import XenogearsDisc,unpack
from tests.validate_worldmap_trees import Trees,FlagGte,VIEW,TARGET,CHUNK_TABLE,WINDOW_X,WINDOW_Z,TABLE_BUILD,RECORDS,PLACE,ANGLES
from tests.validate_worldmap_package import RetailMap

VISIBILITY,DRAW,PLANES,BUFFERS_INIT,FOG_BLEND=0x800983a0,0x8009932c,0x80098044,0x800978fc,0x800931d8
CHUNK_WORDS,TILE_WORDS,COUNT,CLOCK,PHASE,BASE_COPY,BASE,FOG_COLOUR=0x8009d618,0x8009d650,0x8009d7dc,0x8009c5bc,0x8009c618,0x8009d534,0x8009a180,0x8009bb48
TRIANGLES=0x8009bcb4          # [8009bcb4]: the triangle buffer 800978fc allocates and fills with templates
GTE_MORE=((VISIBILITY,0x80098cc0),(DRAW,0x80099bfc),(0x8004931c,0x8004947c),(0x80049efc,0x80049f2c),(0x80049f8c,0x80049fac),(0x8004a4d8,0x8004a54c))
OT,SOURCE,DESTINATION=0x801e1000,0x801e3000,0x801e4000


class NclipGte(FlagGte):
    def command(self,word):
        if word&0x3f==0x06:
            x=[((v&0xffff)^0x8000)-0x8000 for v in self.sxy];y=[((v>>16)^0x8000)-0x8000 for v in self.sxy]
            value=x[0]*y[1]+x[1]*y[2]+x[2]*y[0]-x[0]*y[2]-x[1]*y[0]-x[2]*y[1]
            self.mac[0]=((value+0x80000000)&0xffffffff)-0x80000000;return
        super().command(word)


def vram_rows(disc,base):
    """The record's VRAM rows 0x1e0 and 0x1e1 (x 0..255): its texture files b+3 then b+2, each a packed TIM list."""
    rows={0x1e0:[0]*256,0x1e1:[0]*256};directory=disc.dirs[0x24]
    for number in(3,2):
        data=unpack(disc.file(directory+base+number-2));count=struct.unpack_from('<I',data,0)[0]
        for index in range(count):
            offset=struct.unpack_from('<I',data,4+4*index)[0]
            if offset+8>len(data) or struct.unpack_from('<I',data,offset)[0]!=0x10:continue
            flags=struct.unpack_from('<I',data,offset+4)[0];at=offset+8
            def block(at):
                length,x,y,w,h=struct.unpack_from('<IHHHH',data,at)
                for r in range(h):
                    if y+r in rows:
                        for c in range(w):
                            if 0<=x+c<256:rows[y+r][x+c]=struct.unpack_from('<H',data,at+12+(r*w+c)*2)[0]
                return at+length
            if flags&8:at=block(at)
            block(at)
    return rows


class Terrain(Trees):
    def __init__(self,disc):
        super().__init__(disc);box=self.box;cpu=self.cpu
        self.gte=NclipGte()
        for begin,end in GTE_MORE:
            for address in range(begin,end,4):
                if address in self.words:continue
                word=struct.unpack('<I',box.read(address,4))[0]
                if word>>26 in(0x12,0x32,0x3a):self.words[address]=word;cpu.hook_add(UC_HOOK_CODE,self.coprocessor,begin=address,end=address)
        cpu.hook_add(UC_HOOK_CODE,self.slot,begin=0x80099a14,end=0x80099a14)
        cpu.hook_add(UC_HOOK_CODE,self.slot,begin=0x80099b80,end=0x80099b80)
        self.slots=[]

    def slot(self,cpu,address,size,user):self.slots.append((cpu.reg_read(UC_MIPS_REG_T5)-OT)//4)

    def load_terrain(self,record):
        width,depth,_=self.load(record)
        gte=self.gte;self.gte=NclipGte();self.gte.dqa,self.gte.dqb,self.gte.h=gte.dqa,gte.dqb,gte.h
        box=self.box;retail=RetailMap(self.disc,box.program,record);box.load_map(retail)
        self.call(PLANES,0,0,0)
        box.write(BASE_COPY,box.read(BASE,0x20))
        self.arena=0x800c0000;self.call(BUFFERS_INIT,0,0,0)   # two 0x10000 buffers, clear of the sandbox's own areas
        # 80097ad8..80097b84: the CLUT table (GetClut(0, 0x1b0 + i), i 0..63) and the page table (seven GetTPage).
        cpu=self.cpu;sp=0x801fe000;box.write(sp+0x10,struct.pack('<2h',0,0x1b0))
        cpu.reg_write(UC_MIPS_REG_SP,sp);cpu.reg_write(UC_MIPS_REG_S2,0);cpu.reg_write(UC_MIPS_REG_S3,0x8009ccb4)
        cpu.emu_start(0x80097ad8,0x80097b88,count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC)!=0x80097b88:raise AssertionError('The fog table loop did not finish.')
        # 800931d8(source, destination, 0x20, 8009bb48) over each CLUT row.
        rows=vram_rows(self.disc,self.half(RECORDS+record*8));fog=[]
        for row in(0x1e0,0x1e1):
            box.write(SOURCE,struct.pack('<256H',*rows[row]));box.write(DESTINATION,bytes(0x2000))
            self.call_four(FOG_BLEND,SOURCE,DESTINATION,0x20,FOG_COLOUR)
            fog.append(list(struct.unpack('<8192H',box.read(DESTINATION,0x4000))))
        return width,depth,rows,fog

    def call_four(self,address,a0,a1,a2,a3):
        from unicorn.mips_const import UC_MIPS_REG_A3
        cpu=self.cpu
        for register,value in((UC_MIPS_REG_A0,a0),(UC_MIPS_REG_A1,a1),(UC_MIPS_REG_A2,a2),(UC_MIPS_REG_A3,a3)):cpu.reg_write(register,value&0xffffffff)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(address,0x801ff000,count=5000000)
        if cpu.reg_read(UC_MIPS_REG_PC)!=0x801ff000:raise AssertionError(f'{address:#x} did not return.')

    def terrain_case(self,record,width,depth,rng):
        box=self.box
        x,z=rng.randrange(width<<11),rng.randrange(depth<<11)
        target=((x<<12)|rng.randrange(0x1000),rng.randrange(-0x40,0x40)<<12,(z<<12)|rng.randrange(0x1000))
        angles=(rng.randrange(0x100,0x340) if rng.random()<0.85 else rng.randrange(0x20,0x100),rng.randrange(0x1000),rng.choice([0,0,0,rng.randrange(-0x80,0x80)]))
        box.write(ANGLES,struct.pack('<3h2x',*angles));self.call(0x8003f738,ANGLES,VIEW,0)
        translation=(rng.randrange(-0x100,0x100),rng.randrange(-0x300,0x100),rng.randrange(0x300,0x800))
        box.write(VIEW+0x14,struct.pack('<3i',*translation))
        box.write(TARGET,struct.pack('<3i',*target));box.write(PLACE,struct.pack('<3i',*target))
        box.half(WINDOW_X,2);box.half(WINDOW_Z,2);self.call(TABLE_BUILD,PLACE,0,0)
        clock=rng.randrange(0x400)*0x40;box.word(CLOCK,clock);box.word(PHASE,0x400)
        centre=rng.choice([0x8c,0x8c,0x78,0x70])
        self.gte.ofx=0xa0<<16;self.gte.ofy=centre<<16
        self.call(VISIBILITY,TARGET,0,0)
        chunks=list(struct.unpack('<25h',box.read(CHUNK_WORDS,50)));tiles=list(struct.unpack('<100h',box.read(TILE_WORDS,200)))
        buffer=box.word(TRIANGLES)&0xffffffff;box.write(OT,bytes(0x1000));self.slots=[]
        self.call(DRAW,OT,buffer,TARGET)
        count=box.word(COUNT)
        if count!=len(self.slots):raise AssertionError(f'{count} triangles counted, {len(self.slots)} linked.')
        triangles=[]
        for index in range(count):
            prim=box.read(buffer+index*0x20,0x20)
            xy=[v for o in(8,0x10,0x18) for v in struct.unpack_from('<2h',prim,o)]
            triangles.append([self.slots[index],struct.unpack_from('<I',prim,4)[0],*xy,struct.unpack_from('<H',prim,0xe)[0],struct.unpack_from('<H',prim,0x16)[0],
                              *(struct.unpack_from('<H',prim,o)[0] for o in(0xc,0x14,0x1c))])
        return dict(record=record,target=[target[0],target[2]],view=[*struct.unpack('<9h',box.read(VIEW,18)),*translation],clock=clock,phase=0x400,
                    centre=centre,chunks=chunks,tiles=tiles,triangles=triangles)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path);parser.add_argument('--export-cases',type=Path,required=True);parser.add_argument('--cases',type=int,default=30)
    parser.add_argument('--records',default='0,1,9')
    args=parser.parse_args();rng=random.Random(0x7e44a1)
    with XenogearsDisc(args.disc) as disc:
        oracle=Terrain(disc);cases=[];fogs=[];drawn=0;full=0
        for record in(int(value) for value in args.records.split(',')):
            width,depth,rows,fog=oracle.load_terrain(record)
            fogs.append(dict(record=record,source=[rows[0x1e0],rows[0x1e1]],rows=fog))
            for _ in range(args.cases):
                case=oracle.terrain_case(record,width,depth,rng);cases.append(case);drawn+=len(case['triangles']);full+=len(case['triangles'])>=0x7fe
            print(f'XENO_WORLDMAP_TERRAIN record={record} cases={args.cases} triangles={sum(len(c["triangles"]) for c in cases if c["record"]==record)}',flush=True)
    args.export_cases.write_text(json.dumps(dict(cases=cases,fog=fogs)))
    print(f'XENO_WORLDMAP_TERRAIN_ORACLE cases={len(cases)} triangles={drawn} full_cases={full} hidden_chunks={sum(c["chunks"].count(-1) for c in cases)}')


if __name__=='__main__':main()
