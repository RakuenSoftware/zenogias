"""Compare native on-foot circle-menu commands with the owned retail handlers.

Only bounded source menu/Defend routines run in the offline oracle. The game
receives native WoL predicates and effects, never these original instructions.
This is command coverage; campaign encounter installation remains separate.
"""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14))
        encounter=BattleAssetImporter(disc,15,0).native_combat((0,),both_forms=(0,))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    handlers={}
    for menu in (1,2,3,4,7,8,9,10):
        dispatch=struct.unpack_from('<I',overlay,0x8006fe7c-0x8006faf0+(menu-1)*4)[0]
        instruction=struct.unpack_from('<I',overlay,dispatch-0x8006faf0)[0]
        assert instruction>>26==3,(menu,hex(dispatch))
        handlers[menu]=((dispatch+4)&0xf0000000)|((instruction&0x3ffffff)<<2)
    buttons=(0x2000,0x4000,0x8000,0x1000)
    cases=[]
    # Every command mask is isolated; all-disabled covers interaction between
    # primary and alternate routes. Additional pairs exercise each fallback.
    masks=(0,0x400,0x100,0x80,0x40,0x20,0x10,0x5f0,0x440,0x120,0xc0)
    for menu,entry in handlers.items():
        for direction,button in enumerate(buttons):
            for disabled in masks:
                for armed in (0,1):
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                    cpu.mem_write(0xc3eac,struct.pack('<I',0x80150000));cpu.mem_write(0x1502dd,bytes([menu]));cpu.mem_write(0x1502f6,bytes([armed]))
                    cpu.mem_write(0xd3014,bytes([direction]));cpu.mem_write(0xc3e29,bytes([direction]))
                    cpu.mem_write(0x15001c,struct.pack('<16H',*[disabled&(0x8000>>index) for index in range(16)]))
                    cpu.hook_add(UC_HOOK_CODE,lambda machine,address,size,data:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x8008aa74,end=0x8008aa74)
                    for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                    cpu.emu_start(entry,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    selected=cpu.mem_read(0x1502dd,1)[0];latch=cpu.mem_read(0x1502f6,1)[0]
                    # setupTurnRenderLoop clears the latch when the selected
                    # menu changes, before the following source input poll.
                    if selected!=menu:latch=0
                    cases.append(dict(name=f'retail_menu_{menu}_{direction}_{disabled:04x}_{armed}',menu=menu,armed=armed,disabled=disabled,buttons=button,selected=selected,latch=latch))
    for flags in (0,1,2,4,0x10,0x40):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
        cpu.mem_write(0xc34b0,struct.pack('<I',0x80110000));cpu.mem_write(0x11015a,bytes([flags]))
        for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x8009aa44,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        expected_flags=cpu.mem_read(0x11015a,1)[0]
        for button in (0x20,0x80,0x10,0xa0,0x60):
            cases.append(dict(name=f'retail_defend_{flags}_{button:04x}',menu=3,flags=flags,buttons=button,entity_flags=expected_flags,completed=1))
    for button in (0x40,0xc0,0x50):
        cases.append(dict(name=f'defend_cancel_priority_{button:04x}',menu=3,flags=0,buttons=button,entity_flags=0,completed=0))
    fixture=dict(encounter=encounter,cases=cases)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_NATIVE_MENU_EXPORTED cases={len(cases)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-battle-menu-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--menu-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=90)
        assert result.returncode==0 and 'XENO_NATIVE_MENU_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout,end='')
    print(f'XENO_RETAIL_BATTLE_MENU_INPUT_PASS cases={len(cases)} source_handlers=8 command_masks=1 navigation_latch=1 defend=1 native_input=1')


if __name__=='__main__':main()
