"""Retail oracle for F9 3A mode 3 (toward grey) on the stage palette: runs the executable's palette transform 80025d4c
under Unicorn (its one GTE instruction, GPF at 80025f2c, and the IR0 load at 80025d84 are supplied) and compares every
15-bit entry with the converted rule the engine's GeometryTint applies in 32 channel levels:
g = (r + g + b) // 3, level = g + floor((level - g) * W / 32), W = 32 - weight.

Retail also masks a negative step per field (80025f44..80025f70), which ORs a carry into the next field's lowest bit;
that artefact is counted and checked separately and is not reproduced by the engine. Mode 0 with zero offsets (the
colour itself as the target) is checked to keep every entry.

Usage: validate_geometry_grey.py --executable=SLUS_006.64
"""
import hashlib
import random
import struct
import sys
from pathlib import Path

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
    """The engine rule in 32 levels; 0 (transparent) is kept. Returns (fields, carry bits retail ORs in)."""
    if color==0:return 0,0
    levels=[(color>>shift)&31 for shift in (0,5,10)];grey=sum(levels)//3
    steps=[((level-grey)*keep)//32 for level in levels]
    word=0x8000|sum((grey+step)<<shift for step,shift in zip(steps,(0,5,10)))
    carry=(0x20 if steps[0]<0 else 0)|(0x400 if steps[1]<0 else 0)
    return word,carry


def main():
    path=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--executable=')),None)
    if path is None:raise SystemExit('--executable= is required')
    executable=path.read_bytes();assert hashlib.sha256(executable).hexdigest()==EXECUTABLE_SHA256
    generator=random.Random(3);cases=0;carried=0
    sets=[(16,list(range(1,32768)))]+[(keep,[generator.randrange(1,65536) for _ in range(2048)]) for keep in range(33)]
    for keep,colors in sets:
        for retail,color in zip(retail_palette(executable,colors,3,keep),colors):
            word,carry=converted(color&0x7fff,keep);word|=color&0x8000 or 0x8000
            assert retail==word|carry,(hex(color),keep,hex(retail),hex(word),hex(carry))
            cases+=1;carried+=retail!=word
    # Mode 0 with zero offsets targets the colour itself: every entry is kept (with the 8000h bit) at every weight.
    own=0
    for keep in (0,16,32):
        colors=list(range(1,32768,7))
        for retail,color in zip(retail_palette(executable,colors,0,keep),colors):
            assert retail==color|0x8000,(hex(color),keep,hex(retail));own+=1
    print(f'XENO_GEOMETRY_GREY_PASS cases={cases} keeps=33 rule=levels32_floor carry_artifact_entries={carried} own_cases={own}')


if __name__=='__main__':main()
