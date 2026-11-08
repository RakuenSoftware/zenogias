"""Verify native target direction selection against the owned retail routine."""
import argparse
import copy
import hashlib
import json
import os
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    root=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',nargs='?',type=Path,default=root/'disc1.bin');parser.add_argument('--executable',type=Path,default=root/'.cache/main-retail.exe');args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));physical=BattleRulesCompiler.from_disc(disc,15,5,party=(0,));encounter=BattleAssetImporter(disc,15,5).native_combat()
    executable=args.executable.read_bytes()
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
    base,size=struct.unpack_from('<2I',executable,0x18);table=struct.unpack_from('<1025h',executable,0x80057030-base+0x800)
    assert table.index(512)==1023 and table[-1]==512
    package=BattleRulesCompiler.target_navigation();cases=[];catalogs={'navigation':package['catalog'],'physical':[flow for flow in physical['catalog'] if flow['id'] in ('battle.player_attack_input','battle.target_navigation','battle.target_priority.0')]}
    layouts=[]
    for scale in (1,2,1023,1024):
        for origin in ((0,0),(8192,8192),(65535,65535)):
            # Exactly on each diagonal and on either side of quantized sectors.
            points=[origin]+[((origin[0]+dx)&65535,(origin[1]+dz)&65535) for dx,dz in ((scale,scale),(scale,scale-1),(scale-1,scale),(scale,-scale),(scale,1-scale),(scale-1,-scale),(-scale,scale),(1-scale,scale),(-scale,scale-1),(-scale,-scale))]
            layouts.append((points,list(range(11))))
    for seed in range(32):
        rng=random.Random(seed);points=[(rng.randrange(65536) if seed&1 else rng.randrange(4000),rng.randrange(65536) if seed&1 else rng.randrange(4000)) for _ in range(11)];order=list(range(11));rng.shuffle(order)
        if seed%3==0:order=[index if rng.randrange(3) else -1 for index in order]
        if seed==0:points=[(1024,1024)]*11
        if seed==1:order=[-1]*11
        layouts.append((points,order))
    for layout,(points,order) in enumerate(layouts):
        for current in (0,2,3,10):
            for direction in range(4):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(base&0x1fffffff,executable[0x800:0x800+size]);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xc3e90,bytes(index if index>=0 else 255 for index in order))
                for index,(x,z) in enumerate(points):cpu.mem_write(0xc3ebe+index*0x1c,struct.pack('<HH',x,z))
                for register,value in ((UC_MIPS_REG_A0,current),(UC_MIPS_REG_A1,direction),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x80084854,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                selected=cpu.reg_read(UC_MIPS_REG_V0)
                state=copy.deepcopy(package['initial_world']);state['battle']['target_navigation'].update(requested=1,current=current,direction=direction,order=order)
                state['battle_positions']={str(i):dict(x=x/64,y=0,z=z/64) for i,(x,z) in enumerate(points)}
                cases.append(dict(name=f'navigation.{layout}.{current}.{direction}',catalog_id='navigation',world=state,ticks=3,expected=[dict(path=['battle','target_navigation','selected'],value=selected),dict(path=['battle','target_navigation','completed'],value=1)],configuration=dict(transition_budget=4096)))
    # Exercise the owning Attack input flow with original encounter placement
    # and priority selection, rather than a direct navigation-job request.
    for current in (3,4,5):
        for direction,button in enumerate((0x2000,0x4000,0x8000,0x1000)):
            state=copy.deepcopy(physical['initial_world']);state['battle'].update(phase='player',active_slot=0,selected_target=current,remaining_ap=3)
            state['battle']['controls'].update(enabled=True,menu_enabled=True,ready=True,menu=5)
            state['battle']['cycle'].update(turn_requested=1,turn_completed=0)
            state['battle_positions']={slot:copy.deepcopy(actor['home']) for slot,actor in state['battle_slots'].items() if actor['filled']}
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(base&0x1fffffff,executable[0x800:0x800+size]);cpu.mem_write(0x6faf0,overlay)
            cpu.mem_write(0xc3e90,bytes([3,4,5]+[255]*8))
            for slot,point in state['battle_positions'].items():cpu.mem_write(0xc3ebe+int(slot)*0x1c,struct.pack('<HH',int(point['x']*64)&65535,int(point['z']*64)&65535))
            for register,value in ((UC_MIPS_REG_A0,current),(UC_MIPS_REG_A1,direction),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x80084854,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            selected=cpu.reg_read(UC_MIPS_REG_V0)
            checks=[dict(path=['battle','selected_target'],value=selected),dict(path=['battle','target_navigation','completed'],value=1),dict(path=['battle','controls','ready'],value=True),dict(path=['battle','controls','menu'],value=5),dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','cycle','turn_completed'],value=0)]
            checks += [dict(path=['battle','target_priority','entries',str(i)],value=slot) for i,slot in enumerate((3,4,5))]
            if selected!=current:checks += [dict(path=['battle','controls','camera_actors','0'],value=0),dict(path=['battle','controls','camera_actors','1'],value=selected)]
            cases.append(dict(name=f'physical.input.{current}.{direction}',catalog_id='physical',world=state,actions={key:physical['actions'][key] for key in ('battle.targets','input.buttons')},action='battle.targets',dispatches=[dict(action='input.buttons',facts=dict(buttons=button))],expected=checks,expected_command_counts={'camera.fit':int(selected!=current)},configuration=dict(transition_budget=4096)))
    with tempfile.TemporaryDirectory(prefix='xeno-target-navigation-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=catalogs,cases=cases,encounter=encounter)))
        result=subprocess.run(['dotnet','run','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--','--navigation-cases='+str(path)],capture_output=True,text=True,timeout=180)
        assert result.returncode==0 and 'XENO_NATIVE_NAVIGATION_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_TARGET_NAVIGATION_PASS cases={len(cases)} retail_direction=1 retail_atan=1 unsigned_coordinates=1 signed_distance_wrap=1 diagonal_boundaries=1 source_order=1 fixed_origin=1 physical_input=1 camera=1')


if __name__=='__main__':main()
