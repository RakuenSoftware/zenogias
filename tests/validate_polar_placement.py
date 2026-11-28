# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for C3 20's polar placement: runs the update callback 800b5cc0 (installed by 800b5dc4) under Unicorn.
The program step 80023210 is skipped and the GTE ApplyMatrix 80049cec is supplied (rows of the matrix times the vector,
each shifted right 12); the rotation 8003f738 and the radius scale 80022cac run as retail code. Each case compares the
new integer position (+2/+6/+a) with the rule the engine's ActorPolarPlacement applies in fixed point (4096 steps,
one = 4096): radius = +0c >> 13, yaw = +10 >> 13, roll = +14 >> 13 around the destination +a0/+a2/+a4, with +3a = 0
(only C3 64, 800b4008, sets +3a, and the converter rejects it before a polar placement).

Usage: validate_polar_placement.py --executable=SLUS_006.64 --disc=disc1.bin [--cases-out=cases.json]
"""
import hashlib
import json
import math
import random
import struct
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))

EXECUTABLE_SHA256='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'


def floor_div(value,divisor):return value//divisor


def engine_offset(radius,yaw,roll,one=4096,steps=4096):
    """Mirror of ActorPolarPlacement.SourceOffset in fixed point."""
    def sin(step):return int(math.floor(one*math.sin(math.tau*(step%steps)/steps)+0.5)) if one*math.sin(math.tau*(step%steps)/steps)>=0 else -int(math.floor(-one*math.sin(math.tau*(step%steps)/steps)+0.5))
    def cos(step):return sin(step+steps//4)
    x=floor_div(cos(yaw)*cos(roll),one);z=floor_div(-sin(yaw)*cos(roll),one)
    return floor_div(x*radius,one),floor_div(sin(roll)*radius,one),floor_div(z*radius,one)


def retail_place(executable,overlay,registers,destination):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_GP
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
    cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
    def skip(machine,*_):machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    def apply(machine,*_):
        matrix=struct.unpack('<9h',machine.mem_read(machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff,18));point=struct.unpack('<3h',machine.mem_read(machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff,6))
        machine.mem_write(machine.reg_read(UC_MIPS_REG_A2)&0x1fffffff,struct.pack('<3i',*(sum(matrix[row*3+column]*point[column] for column in range(3))>>12 for row in range(3))));skip(machine)
    cpu.hook_add(UC_HOOK_CODE,skip,begin=0x80023210,end=0x80023210)
    cpu.hook_add(UC_HOOK_CODE,apply,begin=0x80049cec,end=0x80049cec)
    task,core=0x80140000,0x80150000
    cpu.mem_write(task&0x1fffffff,struct.pack('<2I',0,core))
    cpu.mem_write((core+0x0c)&0x1fffffff,struct.pack('<3i',*registers))
    cpu.mem_write((core+0x3a)&0x1fffffff,struct.pack('<H',0))
    cpu.mem_write((core+0x64)&0x1fffffff,struct.pack('<I',1))
    cpu.mem_write((core+0xa0)&0x1fffffff,struct.pack('<3h',*destination))
    for register,value in ((UC_MIPS_REG_A0,task),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
    cpu.emu_start(0x800b5cc0,0x801ff000,count=20000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    return tuple(value>>16 for value in struct.unpack('<3i',cpu.mem_read(core&0x1fffffff,12)))


def main():
    from oracle.xenogears_disc import XenogearsDisc,unpack
    executable=Path(next(arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--executable='))).read_bytes()
    assert hashlib.sha256(executable).hexdigest()==EXECUTABLE_SHA256
    with XenogearsDisc(next(arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--disc='))) as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    generator=random.Random(5);cases=[]
    # Citan's Deathblow row 2 orbit (radius 64, yaw stepping by -191, roll 0) and random registers.
    samples=[((64<<13,(-191*step)<<13,0),(100,-40,250)) for step in range(40)]
    samples+=[((generator.randrange(-1<<20,1<<20)<<generator.randrange(0,12),generator.randrange(-1<<31,1<<31),generator.randrange(-1<<31,1<<31)),tuple(generator.randrange(-3000,3000) for _ in range(3))) for _ in range(3000)]
    for registers,destination in samples:
        retail=retail_place(executable,overlay,registers,destination)
        radius,yaw,roll=(value>>13 for value in registers)
        if abs(radius)>=1<<15:continue  # 80022cac takes a 16-bit radius into the GTE vector (sh at 800b5d18)
        offset=engine_offset(radius,yaw,roll)
        expected=tuple(((point+value)+0x8000)%0x10000-0x8000 for point,value in zip(destination,offset))
        assert retail==expected,(registers,destination,retail,expected)
        cases.append(dict(radius=radius,yaw=yaw,roll=roll,offset=list(offset)))
    out=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--cases-out=')),None)
    if out is not None:out.write_text(json.dumps(cases[:600]))
    print(f'XENO_POLAR_PLACEMENT_PASS cases={len(cases)} handler=800b5cc0 rotation=8003f738 rule=fixed4096_floor orbit_steps=40')


if __name__=='__main__':main()
