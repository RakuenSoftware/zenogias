# SPDX-License-Identifier: AGPL-3.0-only
"""Run the retail battle entry routines and export their per-frame state.

    .venv/bin/python tests/validate_battle_entry.py disc1.bin --export-cases=.cache/battle-entry/cases.json

The standard routine (800b7424 / 800b6f0c), the tile routine in disc file 2615 (801e8320 / 801e7f4c) and the wave
routine (801e8df0 / 801e8964 / 801e8a64) run unmodified. The SDK calls that need the geometry coprocessor are
supplied exactly: Square0, SquareRoot0 over its table 80056a00 (the coprocessor's leading-zero count) and ApplyMatrixLV
(the split into the bits above 15 and the low 15); ratan2 (8004b32c, plain code over 80057030) runs unmodified. rand is
the C library generator with a chosen seed.
res://tests/battle_entry_contracts.tscn replays the exported cases against BattleEntryTransition.
"""
import json
import math
import struct
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack

STATE,BUFFER,RETURN,STACK=0x80100000,0x800ccb34,0x801ff000,0x801fe000


def machine(disc,seed):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_GP
    executable=disc.executable();load=struct.unpack_from('<I',executable,24)[0]
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(load&0x1fffff,executable[2048:]);cpu.mem_write(0x6faf0,unpack(disc.file(38)));cpu.mem_write(0x1e4000,disc.file(2615))
    cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
    state=dict(seed=seed,triangles=[])
    read=lambda address,count:bytes(cpu.mem_read(address&0x1fffff,count))
    write=lambda address,data:cpu.mem_write(address&0x1fffff,data)
    signed=lambda value:value-(1<<32) if value&0x80000000 else value
    def leave(value=None):
        if value is not None:cpu.reg_write(UC_MIPS_REG_V0,value&0xffffffff)
        cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
    def rand(*_):
        state['seed']=(state['seed']*1103515245+12345)&0xffffffff;leave(state['seed']>>16&0x7fff)
    def square(*_):
        values=struct.unpack('<3i',read(cpu.reg_read(UC_MIPS_REG_A0),12));write(cpu.reg_read(UC_MIPS_REG_A1),struct.pack('<3I',*(value*value&0xffffffff for value in values)));leave()
    table=struct.unpack('<192h',read(0x80056a00,384))
    def root(*_):
        value=cpu.reg_read(UC_MIPS_REG_A0)
        if value in (0,0xffffffff):leave(0);return
        if value&0x80000000:raise RuntimeError('SquareRoot0 of a negative operand reads outside its table.')
        even=(32-value.bit_length())&~1;mantissa=value<<(even-24) if even>=24 else value>>(24-even)
        leave(((table[mantissa-64]<<((31-even)>>1))&0xffffffff)>>12)
    def split(value):
        if value>=0:high=value>>15;high=high-0x10000 if high&0x8000 else high&0xffff;return high,value&0x7fff
        magnitude=-value;return -(magnitude>>15),-(magnitude&0x7fff)
    def apply(*_):
        matrix=struct.unpack('<9h',read(cpu.reg_read(UC_MIPS_REG_A0),18));vector=struct.unpack('<3i',read(cpu.reg_read(UC_MIPS_REG_A1),12))
        parts=[split(value) for value in vector];out=[]
        for row in range(3):
            low=sum(matrix[row*3+column]*parts[column][1] for column in range(3))>>12
            high=sum(matrix[row*3+column]*parts[column][0] for column in range(3))<<3
            out.append(((low+high+0x80000000)&0xffffffff)-0x80000000)
        write(cpu.reg_read(UC_MIPS_REG_A2),struct.pack('<3i',*out));leave()
    def average(*_):
        corners=[struct.unpack('<3h',read(cpu.reg_read(register),6)) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2)]
        state['triangles'].append(corners);write(struct.unpack('<I',read(cpu.reg_read(UC_MIPS_REG_SP)+0x1c,4))[0],bytes(4));leave(0)
    for address,hook in ((0x8003fa38,rand),(0x8004a414,square),(0x80048c4c,root),(0x8004947c,apply),(0x8004a67c,average),
            (0x8004a0bc,lambda *_:leave()),(0x8004a0dc,lambda *_:leave(0)),(0x8004a12c,lambda *_:leave()),(0x8004a14c,lambda *_:leave()),(0x80049efc,lambda *_:leave()),(0x80049f8c,lambda *_:leave()),(0x80043b48,lambda *_:leave())):
        cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
    def call(address,*arguments):
        for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value)
        cpu.reg_write(UC_MIPS_REG_RA,RETURN);cpu.reg_write(UC_MIPS_REG_SP,STACK);cpu.emu_start(address,RETURN,count=20000000)
        if cpu.reg_read(UC_MIPS_REG_PC)!=RETURN:raise RuntimeError(f'Retail routine {address:#x} did not return.')
    write(STATE+4,struct.pack('<I',STATE))
    return SimpleMachine(call,read,write,state)


class SimpleMachine:
    def __init__(self,call,read,write,state):self.call,self.read,self.write,self.state=call,read,write,state
    def word(self,address):return struct.unpack('<i',self.read(address,4))[0]


def pieces(disc,seed,frames,still=None):
    """Standard pieces (still is None) or tiles: position, angles and both buffers' shades after each frame."""
    cpu=machine(disc,seed);standard=still is None
    count,row,group=(20,0x9b0,0x87a0) if standard else (10,0x4d8,0x21e8)
    rows=14 if standard else 7
    if not standard:cpu.write(0x801e963c,bytes([still]))
    cpu.call(0x800b7424 if standard else 0x801e8320,STATE)
    def sample():
        result=[]
        for part in range(2):
            for line in range(rows):
                for column in range(count):
                    base=STATE+0x3c+part*group+line*row+column*0x7c
                    angles=struct.unpack('<3h',cpu.read(base,6));position=struct.unpack('<3i',cpu.read(base+0x10,12))
                    result.append([*position,*angles,cpu.read(base+0x24+4,1)[0],cpu.read(base+0x44+4,1)[0]])
        return result
    cases=[dict(frame=0,pieces=sample())]
    for frame in range(1,max(frames)+1):
        cpu.write(BUFFER,struct.pack('<I',frame&1));cpu.call(0x800b6f0c if standard else 0x801e7f4c,STATE)
        if frame in frames:cases.append(dict(frame=frame,pieces=sample()))
    return cases


def wave(disc,slow,frames):
    """Wave mesh: depth, and each drawn corner's displaced depth and shade, after each frame."""
    cpu=machine(disc,0);cpu.write(0x801e9680,bytes([slow]));cpu.call(0x801e8df0,STATE);cases=[]
    for frame in range(1,max(frames)+1):
        cpu.write(BUFFER,struct.pack('<I',frame&1));cpu.call(0x801e8964,STATE)
        if frame not in frames:continue
        cpu.state['triangles']=[];cpu.call(0x801e8a64,STATE);corners=[];shades=[]
        for part in range(2):
            for line in range(14):
                for column in range(20):
                    primitive=STATE+0x64+part*0x87a0+line*0x9b0+column*0x7c+4+(frame&1)*0x28
                    shades.extend(cpu.read(primitive+offset,1)[0] for offset in (4,0x10,0x1c))
        for triangle in cpu.state['triangles']:corners.extend(triangle)
        cases.append(dict(frame=frame,depth=cpu.word(STATE+0x54),corners=[list(corner) for corner in corners],shades=shades))
    return cases


def main():
    export=next((argument.split('=',1)[1] for argument in sys.argv if argument.startswith('--export-cases=')),None)
    with XenogearsDisc(sys.argv[1]) as disc:
        frames=(1,2,7,20,43,86)
        cases=dict(schema=1,seed=0x1234abcd,standard=pieces(disc,0x1234abcd,frames),tiles=pieces(disc,0,(1,2,41,82),still=0),still_tiles=pieces(disc,0,(1,2,41,82),still=1),
            spin=wave(disc,0,(1,5,24,25,31,34)),tumble=wave(disc,1,(1,30,66,67,73,82)))
    first=cases['standard'][0]['pieces'];last=cases['standard'][-1]['pieces']
    assert len(first)==560 and first[0][:3]==[(0-155)*32,-0xd60,0x4000] and first[280][:3]==[(0-149)*32,-0xca0,0x4000] and all(piece[6]==piece[7]==255 for piece in first)
    # Shades fall 6 per use of a buffer once the piece's delay has passed; 86 frames use each buffer 43 times.
    assert all(piece[6]<=255-6*37 and piece[7]<=255-6*37 for piece in last) and max(piece[6] for piece in last)<=30
    tiles=cases['tiles'];assert tiles[0]['pieces'][0][:3]==[-0x960,-0x660,0x2000] and tiles[-1]['pieces'][0][2]==0x2000-82*0x40 and tiles[-1]['pieces'][0][6:]==[0x80-41*3]*2
    assert cases['still_tiles'][-1]['pieces'][0][2]==0x2000
    assert cases['spin'][0]['depth']==0x2000-0x4a and cases['tumble'][-1]['depth']==0x2000-82*0x3c
    if export:
        Path(export).parent.mkdir(parents=True,exist_ok=True);Path(export).write_text(json.dumps(cases,separators=(',',':')))
    print('XENO_BATTLE_ENTRY_RETAIL_PASS standard=%d tiles=%d spin=%d tumble=%d'%(len(cases['standard']),len(cases['tiles']),len(cases['spin']),len(cases['tumble'])))


if __name__=='__main__':main()
