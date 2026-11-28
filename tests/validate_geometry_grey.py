# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for F9 3A mode 3 (toward grey). Runs, under Unicorn:
- the executable's stage palette transform 80025d4c (its GTE instruction GPF at 80025f2c and the IR0 load at 80025d84
  are supplied) and compares every 15-bit entry exactly with the rule the engine's GeometryTint applies in 32 packed
  levels: g = (r + g + b) // 3, step = floor((level - g) * W / 32), W = 32 - weight; a negative step is masked to its
  field (80025f44..80025f70) and its borrow sets the next field's lowest bit (red -> green, green -> blue);
- the battle overlay's background colour transform 800a6884 (mode 3, mean at 800a697c) on 8-bit colours, compared
  exactly with c' = g + trunc((c - g) * W / 32).
Mode 0 with zero offsets (the colour itself as the target) is checked to keep every palette entry.
--cases-out=PATH writes retail input/output samples for wol-engine's geometry tint contract (-- --retail-cases=PATH, run
in the engine's own project), which checks GeometryTint.Desaturate and DesaturateColor against them.

Usage: validate_geometry_grey.py --executable=SLUS_006.64 --disc=disc1.bin [--cases-out=cases.json]
"""
import hashlib
import json
import random
import struct
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))

EXECUTABLE_SHA256='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'


def retail_palette(executable,colors,mode,keep):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_GP
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size])
    cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
    ir0=0
    def load_ir0(machine,address,*_):
        nonlocal ir0
        ir0=machine.reg_read(UC_MIPS_REG_V0)&0xffff;machine.reg_write(UC_MIPS_REG_PC,address+4)
    def gpf(machine,*_):
        # lwc2 IR1..IR3 from sp, GPF sf=1 lm=0 (MAC = IR0 * IR >> 12, IR saturated to 16 bits), swc2 back.
        sp=machine.reg_read(UC_MIPS_REG_SP)&0x1fffffff;values=struct.unpack('<3i',machine.mem_read(sp,12))
        signed=lambda value:((value&0xffff)^0x8000)-0x8000
        results=[max(-0x8000,min(0x7fff,(signed(ir0)*signed(value))>>12)) for value in values]
        machine.mem_write(sp,struct.pack('<3i',*results));machine.reg_write(UC_MIPS_REG_PC,0x80025f3c)
    cpu.hook_add(UC_HOOK_CODE,load_ir0,begin=0x80025d84,end=0x80025d84)
    cpu.hook_add(UC_HOOK_CODE,gpf,begin=0x80025f18,end=0x80025f18)
    palette=0x80100000;cpu.mem_write(palette&0x1fffffff,struct.pack(f'<{len(colors)}H',*colors))
    sp=0x801fe000;cpu.mem_write((sp+16)&0x1fffffff,struct.pack('<5i',0,0,0,mode,keep))
    # 800a6c90: the source, delta source and destination are the same working copy.
    for register,value in ((UC_MIPS_REG_A0,len(colors)),(UC_MIPS_REG_A1,palette),(UC_MIPS_REG_A2,palette),(UC_MIPS_REG_A3,palette),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,sp)):cpu.reg_write(register,value)
    cpu.emu_start(0x80025d4c,0x801ff000,count=200*len(colors)+1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    return struct.unpack(f'<{len(colors)}H',cpu.mem_read(palette&0x1fffffff,2*len(colors)))


def converted(color,keep):
    """The engine rule in 32 packed levels; 0 (transparent) is kept; the 8000h bit is always set."""
    if color==0:return 0
    levels=[(color>>shift)&31 for shift in (0,5,10)];grey=sum(levels)//3;word=0x8000;borrow=False
    for level,shift in zip(levels,(0,5,10)):
        step=((level-grey)*keep)//32;field=(grey+(step&31))&31
        if borrow:field|=1
        borrow=step<0;word|=field<<shift
    return word


def retail_background(executable,overlay,colors,keep):
    """800a6884(a0=out, a1=slot 0, a2=colour) with slot 0 at 800c3aac: enabled, mode 3, weight byte keep, offsets 0."""
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_GP
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
    cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
    cpu.mem_write(0xc3aac,bytes((1,3,keep,0,0,0)));results=[]
    for color in colors:
        cpu.mem_write(0x100000,bytes(color)+bytes(5))
        for register,value in ((UC_MIPS_REG_A0,0x80100010),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_A2,0x80100000),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800a6884,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        results.append(tuple(cpu.mem_read(0x100010,3)))
    return results


def converted_background(color,keep):
    grey=sum(color)//3
    return tuple(grey+int((value-grey)*keep/32) for value in color)


def main():
    path=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--executable=')),None)
    if path is None:raise SystemExit('--executable= is required')
    executable=path.read_bytes();assert hashlib.sha256(executable).hexdigest()==EXECUTABLE_SHA256
    from oracle.xenogears_disc import XenogearsDisc,unpack
    disc_path=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--disc=')),None)
    if disc_path is None:raise SystemExit('--disc= is required')
    with XenogearsDisc(disc_path) as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    generator=random.Random(3);cases=0;samples=dict(palette=[],background=[])
    sets=[(16,list(range(1,32768)))]+[(keep,[generator.randrange(1,65536) for _ in range(2048)]) for keep in range(33)]
    for keep,colors in sets:
        for retail,color in zip(retail_palette(executable,colors,3,keep),colors):
            assert retail==converted(color&0x7fff,keep),(hex(color),keep,hex(retail),hex(converted(color&0x7fff,keep)))
            cases+=1
            if generator.random()<0.02:samples['palette'].append([color&0x7fff,keep,retail])
    # Mode 0 with zero offsets targets the colour itself: every entry is kept (with the 8000h bit) at every weight.
    own=0
    for keep in (0,16,32):
        colors=list(range(1,32768,7))
        for retail,color in zip(retail_palette(executable,colors,0,keep),colors):
            assert retail==color|0x8000,(hex(color),keep,hex(retail));own+=1
    background=0
    for keep in range(33):
        colors=[tuple(generator.randrange(256) for _ in range(3)) for _ in range(256)]+([(255,0,0),(0,0,255),(0,1,2),(255,255,0)] if keep==16 else [])
        for retail,color in zip(retail_background(executable,overlay,colors,keep),colors):
            assert retail==converted_background(color,keep),(color,keep,retail,converted_background(color,keep));background+=1
            if generator.random()<0.1:samples['background'].append([list(color),keep,list(retail)])
    out=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--cases-out=')),None)
    if out is not None:out.write_text(json.dumps(samples))
    print(f'XENO_GEOMETRY_GREY_PASS palette_cases={cases} keeps=33 rule=levels32_floor_packed_borrow exact=1 own_cases={own} background_cases={background} background_rule=bytes_trunc samples={len(samples["palette"])}+{len(samples["background"])}')


if __name__=='__main__':main()
