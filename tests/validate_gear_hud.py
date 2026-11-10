"""Compare the native Gear party window rows with the retail per-frame HUD routine.

800742a0 (from the per-frame HUD 80076418) runs offline as the oracle for every party slot,
party size, HP, maximum HP and fuel case; its glyph draws (80076a10) and the HP shade level
handed to 80072938 are compared with GearPartyWindow. The game never runs these instructions.
"""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]));sys.path.insert(0,str(Path(__file__).resolve().parent))
from validate_gear_combat import Retail,ENTITY
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0
    root=Path(__file__).resolve().parents[1]
    disc_path=next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')
    with XenogearsDisc(disc_path) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));kernel=disc.file(disc.dirs[16]+1)
        banks=RigAssetImporter.parts(disc.file(disc.dirs[12]+1));gears=disc.initial_campaign_state()['assigned_gears']
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    base=0x8006faf0
    columns=list(struct.unpack_from('<72h',overlay,0x800c3076-base));offsets=list(struct.unpack_from('<9h',overlay,0x800c3254-base))
    cases=[]
    for slot in range(3):
        machine=Retail(overlay,unpack(banks[16+gears['0']]),slot,0);gear=kernel[0x978+gears['0']*0xa4:0x978+(gears['0']+1)*0xa4]
        log=[];shades=[]
        def draw(cpu,address,size,data):
            log.append((cpu.reg_read(UC_MIPS_REG_A0)&0xffff,cpu.reg_read(UC_MIPS_REG_A2)&0xffff,cpu.reg_read(UC_MIPS_REG_A3)&0xffff))
            cpu.reg_write(UC_MIPS_REG_V0,1);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
        def shade(cpu,address,size,data):
            shades.append((cpu.reg_read(UC_MIPS_REG_A1),cpu.reg_read(UC_MIPS_REG_A2),cpu.reg_read(UC_MIPS_REG_A3)&0xff))
        def kernel_call(cpu,address,size,data):
            cpu.reg_write(UC_MIPS_REG_V0,0);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
        machine.cpu.hook_add(UC_HOOK_CODE,draw,begin=0x80076a10,end=0x80076a10)
        machine.cpu.hook_add(UC_HOOK_CODE,shade,begin=0x80072938,end=0x80072938)
        machine.cpu.hook_add(UC_HOOK_CODE,kernel_call,begin=0x80043c24,end=0x80043c24)
        for size in range(slot+1,4):
            for hp,maximum,fuel in ((1234,5000,345),(0,5000,0),(7,5000,1200),(600,5000,50),(625,5000,1),(626,5000,9),(1250,5000,99),(1251,5000,999),(99999,99999,1000),(100000,200000,10000),(123456,200000,12345),(5,0,9999),(32000,32000,32767)):
                machine.reset(gear,learned=0x1ff0,level=0,maximum=3,fuel=fuel,disabled=0)
                machine.number(0x800c3ea4,0x80170000);machine.number(0x80158000+0x7c+slot,1,'B');machine.number(0x800d3280,size-1,'B')
                entity=ENTITY+slot*0x170;machine.number(entity+0x104,hp);machine.number(entity+0x108,maximum)
                log.clear();shades.clear();machine.call(0x800742a0,count=400000)
                level=shades[0][2] if shades else 0
                assert len(shades)<=1 and (not shades or shades[0][1]-shades[0][0]==sum(1 for glyph,x,y in log if y==16))
                cases.append(dict(slot=slot,size=size,hp=hp,max_hp=maximum,fuel=fuel,glyphs=[[glyph,x,y,level if y==16 else 0] for glyph,x,y in log]))
    fixture=dict(columns=columns,offsets=offsets,cases=cases)
    with tempfile.TemporaryDirectory(prefix='xeno-gear-hud-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--gear-hud-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_GEAR_HUD_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(''.join(line+'\n' for line in result.stdout.splitlines() if line.startswith('XENO_NATIVE_GEAR_HUD_PASS')),end='')
    print(f'XENO_RETAIL_GEAR_HUD_PASS cases={len(cases)} glyphs={sum(len(case["glyphs"]) for case in cases)} source=800742a0')


if __name__=='__main__':main()
