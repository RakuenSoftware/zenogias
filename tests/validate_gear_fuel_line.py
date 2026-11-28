# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the native Gear command panel fuel line with retail 800898f0.

The routine (called by the Gear turn setup 8007ff14 at 800800a0) runs offline on the owned battle
overlay for each party slot and a range of fuel / maximum fuel halfwords (entity +dch/+deh); its glyph
draws (80076a10: glyph, x, y in call order) are compared with GearFuelLine. 8008aaa0 runs as retail
code. The game never runs these instructions.
"""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack

ENTITY=0x800ccce8


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_SP
    root=Path(__file__).resolve().parents[1]
    disc_path=next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')
    with XenogearsDisc(disc_path) as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    log=[]
    def draw(machine,address,size,data):
        log.append([machine.reg_read(UC_MIPS_REG_A0)&0xffff,machine.reg_read(UC_MIPS_REG_A2)&0xffff,machine.reg_read(UC_MIPS_REG_A3)&0xffff])
        machine.reg_write(UC_MIPS_REG_V0,1);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,draw,begin=0x80076a10,end=0x80076a10)
    cases=[]
    values=(0,1,9,10,99,100,999,1000,1200,1176,4321,9999,10000,10005,12345,32767,32768,50000,65535)
    for slot in range(3):
        for fuel in values:
            for maximum in (0,7,1200,9999,10000,65535):
                cpu.mem_write(0,bytes(0x200000));cpu.mem_write(0x8006faf0&0x1fffffff,overlay)
                cpu.mem_write(0x800d2db4&0x1fffffff,struct.pack('<I',0x80160000))
                entity=ENTITY+slot*0x170;cpu.mem_write((entity+0xdc)&0x1fffffff,struct.pack('<HH',fuel,maximum))
                log.clear()
                cpu.reg_write(UC_MIPS_REG_A0,slot);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                cpu.emu_start(0x800898f0,0x801ff000,count=200000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                cases.append(dict(slot=slot,fuel=fuel,max_fuel=maximum,glyphs=[list(entry) for entry in log]))
    with tempfile.TemporaryDirectory(prefix='xeno-gear-fuel-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(cases=cases)))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--gear-fuel-line-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_GEAR_FUEL_LINE_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(''.join(line+'\n' for line in result.stdout.splitlines() if line.startswith('XENO_NATIVE_GEAR_FUEL_LINE_PASS')),end='')
    print(f'XENO_RETAIL_GEAR_FUEL_LINE_PASS cases={len(cases)} glyphs={sum(len(case["glyphs"]) for case in cases)} source=800898f0')


if __name__=='__main__':main()
