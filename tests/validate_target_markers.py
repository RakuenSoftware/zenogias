"""Compare native target-marker clocks with the owned cursor update callback."""
import copy
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        executable=disc.executable();overlay=unpack(disc.file(disc.dirs[1]+14))
    load,size=struct.unpack_from('<2I',executable,24)
    colors=[min(255,((struct.unpack_from('<h',executable,2048+0x800523f0-load+(phase*64)*4)[0]+4096)>>6)+128) for phase in range(64)]
    package=BattleRulesCompiler.target_markers(colors,(0,3));state=copy.deepcopy(package['initial_world']);state['presentation']=dict(actor_tick=0)
    state['battle']['target_markers'].update(enabled=True,ready=True)
    state['battle_slots']={'0':dict(filled=True),'3':dict(filled=True)};state['battle_frames']={'0':dict(frame_height=74),'3':dict(frame_height=50)}
    actions=dict(package['actions']);actions['test.height']=dict(effects=[dict(op='set',path=['battle_frames','3','frame_height'],value=100)]);actions['battle.tick']=dict(effects=[dict(op='copy',path=['presentation','actor_tick'],scope='facts',value_path=['actor_tick'])])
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
        own=['battle','target_markers','slots','3']
        cases.append(dict(name=f'cursor_{phase}',catalog_id='markers',world=copy.deepcopy(state),action='battle.target_markers',facts=dict(mask=8),dispatches=[dict(action='battle.tick',facts=dict(actor_tick=phase-1))],expected=[dict(path=own+['age'],value=phase),dict(path=own+['offset'],value=82/64),dict(path=own+['angle'],value=(yaw%4096)*6.283185307179586/4096,tolerance=1e-12),dict(path=own+['color'],value=raw[0]/128),dict(path=own+['visible'],value=True),dict(path=['battle','target_markers','slots','0','visible'],value=False)]))
    cases.append(dict(name='group_independent_captured_heights',catalog_id='markers',world=copy.deepcopy(state),action='battle.target_markers',facts=dict(mask=9),expected=[dict(path=['battle','target_markers','slots',str(slot),name],value=value) for slot,height in ((0,74),(3,50)) for name,value in (('visible',True),('age',1),('offset',(height+32)/64))]))
    cases.append(dict(name='cancel_retires_marker',catalog_id='markers',world=copy.deepcopy(state),action='battle.target_markers',facts=dict(mask=8),dispatches=[dict(action='battle.tick',facts=dict(actor_tick=20)),dict(action='battle.target_markers',facts=dict(mask=0))],expected=[dict(path=['battle','target_markers','slots','3','visible'],value=False)],expected_command_counts={'actor.visible':2,'actor.attach':2,'actor.model_rotation':2,'sprite.style':3}))
    own=['battle','target_markers','slots','3']
    cases.append(dict(name='height_is_captured_once',catalog_id='markers',world=copy.deepcopy(state),action='battle.target_markers',facts=dict(mask=8),dispatches=[dict(action='test.height'),dict(action='battle.tick',facts=dict(actor_tick=20))],expected=[dict(path=own+['offset'],value=82/64),dict(path=own+['age'],value=21)]))
    cases.append(dict(name='reselection_captures_new_height_and_resets_phase',catalog_id='markers',world=copy.deepcopy(state),action='battle.target_markers',facts=dict(mask=8),dispatches=[dict(action='test.height'),dict(action='battle.tick',facts=dict(actor_tick=20)),dict(action='battle.target_markers',facts=dict(mask=0)),dict(action='battle.target_markers',facts=dict(mask=8))],expected=[dict(path=own+['offset'],value=132/64),dict(path=own+['age'],value=1),dict(path=own+['visible'],value=True)]))
    cases.append(dict(name='same_mask_does_not_restart_or_redraw',catalog_id='markers',world=copy.deepcopy(state),action='battle.target_markers',facts=dict(mask=8),dispatches=[dict(action='battle.target_markers',facts=dict(mask=8))],expected=[dict(path=own+['age'],value=1)],expected_command_counts={'actor.visible':1,'actor.attach':1,'actor.model_rotation':1,'sprite.style':1}))
    for mask in (-1,2048):cases.append(dict(name=f'invalid_mask_{mask}',catalog_id='markers',world=copy.deepcopy(state),action='battle.target_markers',facts=dict(mask=mask),rejected=True,expected=[]))
    actions['test.ready']=dict(effects=[dict(op='set',path=['battle','target_markers','ready'],value=True)])
    awaiting=copy.deepcopy(state);awaiting['battle']['target_markers']['ready']=False
    cases.append(dict(name='wait_for_authored_frame_dimensions',catalog_id='markers',world=copy.deepcopy(awaiting),action='battle.target_markers',facts=dict(mask=8),expected=[dict(path=own+['visible'],value=False),dict(path=own+['age'],value=0)],expected_command_counts={'actor.visible':0,'actor.attach':0,'actor.model_rotation':0,'sprite.style':0}))
    cases.append(dict(name='first_frame_publishes_dimensions_before_creation',catalog_id='markers',world=awaiting,action='battle.target_markers',facts=dict(mask=8),dispatches=[dict(action='test.height'),dict(action='test.ready')],expected=[dict(path=own+['visible'],value=True),dict(path=own+['age'],value=1),dict(path=own+['offset'],value=132/64)]))
    for case in cases:case['actions']=actions
    with tempfile.TemporaryDirectory(prefix='xeno-target-markers-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs={'markers':package['catalog']},cases=cases)))
        subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],check=True,timeout=60)
    print(f'XENO_TARGET_MARKER_CLOCK_PASS cases={len(cases)} original_callback=1 original_cosine=1 creation_update=1 wrap=1 skipped_ticks=1 group=1 cancellation=1')


if __name__=='__main__':main()
