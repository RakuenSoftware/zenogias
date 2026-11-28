# SPDX-License-Identifier: AGPL-3.0-only
"""Compare native target-marker clocks with the owned cursor update callback."""
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')) as disc:
        executable=disc.executable();overlay=unpack(disc.file(disc.dirs[1]+14))
    load,size=struct.unpack_from('<2I',executable,24)
    colors=[min(255,((struct.unpack_from('<h',executable,2048+0x800523f0-load+(phase*64)*4)[0]+4096)>>6)+128) for phase in range(64)]
    cases=[]
    for phase in (*range(1,65),127,255,256,257):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
        cpu.mem_write(0x120004,struct.pack('<I',0x80130000));cpu.mem_write(0x130038,struct.pack('<I',0x80140000));cpu.mem_write(0x130054,struct.pack('<I',50))
        for offset,value in ((2,63),(6,-7),(10,-111)):cpu.mem_write(0x140000+offset,struct.pack('<h',value))
        cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x8001f6b0,end=0x8001f6b0)
        for tick in range(phase):
            for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x800bcfac,0x801ff000,count=1000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        position=struct.unpack('<3i',cpu.mem_read(0x13003c,12));assert position==(63,-89,-111)
        raw=cpu.mem_read(0x140028,3);assert raw[0]==raw[1]==raw[2]
        yaw=struct.unpack('<H',cpu.mem_read(0x13004e,2))[0]
        cases.append(dict(phase=phase,height=82/64,angle=(yaw%4096)*6.283185307179586/4096,color=raw[0]/128))
    fixture=dict(colors=colors,cases=cases)
    output=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if output:Path(output).write_text(json.dumps(fixture))
    else:
        with tempfile.TemporaryDirectory(prefix='xeno-target-markers-') as temporary:
            path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
            subprocess.run(['dotnet','run','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--','--marker-cases='+str(path)],check=True,timeout=60)
    print(f'XENO_TARGET_MARKER_CLOCK_SOURCE_PASS cases={len(cases)} original_callback=1 original_cosine=1 wrap=1')


if __name__=='__main__':main()
