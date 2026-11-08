"""Compare native encounter flows with the owner's retail US timer/selection routines."""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import FieldEventCompiler,compile_disc_field
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        executable=disc.executable();overlay=unpack(disc.file(36));bundle=disc.field(15)
        encounter_data=unpack(bundle[struct.unpack_from('<I',bundle,0x148)[0]:]);weights=list(encounter_data[0x200:0x210])
        assert weights==[1,4,1,1,4,8,8,6]+[0]*8
        assert BattleAssetImporter(disc,15,0).encounter_weights==tuple(weights)
        package=FieldEventCompiler.encounter_rules(weights,4);cases=[]
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        load,size=struct.unpack_from('<II',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
        # Retail halfword timer storage and the moving destination pointer.
        assert struct.unpack_from('<I',overlay,0x8008e7f8-0x8006faf0)[0]==0x26310002
        for period,count in ((0,0),(240,0),(0,1),(31,32),(240,1),(240,2),(240,8),(32767,32)):
            for seed in (0,1,17,0x80000000,0xffffffff):
                cpu.mem_write(0x5a1fc,struct.pack('<I',seed));cpu.mem_write(0xb2298,struct.pack('<II',period,count));cpu.mem_write(0xb22a0,struct.pack('<32H',*([0x1234]*32)))
                cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x8008e718,0x801ff000,count=1000000)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                expected_countdown,expected_period=struct.unpack('<ii',cpu.mem_read(0xb2294,8));timers=list(struct.unpack('<32H',cpu.mem_read(0xb22a0,64)));expected_seed=struct.unpack('<I',cpu.mem_read(0x5a1fc,4))[0]
                world=dict(encounters=copy.deepcopy(package['world']),encounters_enabled=True,battle_transition=dict(pending=False),random_seed=seed)
                world['encounters'].update(period=period,count=count,reset_requested=True,timers=[0x1234]*32)
                cases.append(dict(name=f'initialize_{period}_{count}_{seed}',catalog_id='encounters',world=world,expected=[dict(path=['encounters','timers'],value=timers),dict(path=['encounters','period'],value=expected_period),dict(path=['encounters','countdown'],value=expected_countdown),dict(path=['random_seed'],value=expected_seed)]))
        cpu.mem_write(0x5a1fc,struct.pack('<I',17));cpu.mem_write(0xb2298,struct.pack('<II',240,2))
        for address in (0x8008e718,0x8003fa38):
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(address,0x801ff000,count=1000000)
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        source=FieldEventCompiler(bytes(header)+bytes.fromhex('f7f0800280 430004 00'),field=15).compile()
        world=dict(encounters=copy.deepcopy(package['world']),encounters_enabled=True,battle_transition=dict(pending=False),random_seed=17,vars=source['variables'],entities={'0':dict(initialized=False)},initialized_count=0)
        cases.append(dict(name='configure_finishes_before_next_source_random',catalog=package['catalog']+[source['flow']],world=world,expected=[dict(path=['vars','1024'],value=cpu.reg_read(UC_MIPS_REG_V0)),dict(path=['random_seed'],value=struct.unpack('<I',cpu.mem_read(0x5a1fc,4))[0]),dict(path=['encounters','timers'],value=list(struct.unpack('<32H',cpu.mem_read(0xb22a0,64))))]))
        for opcode in (0x14,0x15):
            address=struct.unpack_from('<I',overlay,0x800ae2a0-0x8006faf0+opcode*4)[0]
            cpu.mem_write(0xb0078,struct.pack('<I',0x801c0000));cpu.mem_write(0xadbdc,struct.pack('<I',1));cpu.mem_write(0xadbe4,struct.pack('<I',1));cpu.mem_write(0xb2176,struct.pack('<h',-1 if opcode==0x14 else 0))
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(address,0x801ff000,count=1000)
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            source=FieldEventCompiler(bytes(header)+bytes([opcode,0]),field=17).compile()
            world=dict(encounters_enabled=opcode!=0x14,vars=source['variables'],entities={'0':dict(initialized=False)},initialized_count=0)
            cases.append(dict(name=f'retail_enable_opcode_{opcode}',catalog=[source['flow']],world=world,expected=[dict(path=['encounters_enabled'],value=struct.unpack('<h',cpu.mem_read(0xb2176,2))[0]==0)]))
        selected=set();zero_rolls=0
        for seed in (*range(160),0x80000000,0xffffffff):
            for countdown in (1,37):
                for gate in ('enabled','disabled','no_buttons','dialogue','other_actor') if seed in (0,1,17) else ('enabled',):
                    timers=[1,73]+[65535]*30;period=240;count=2
                    cpu.mem_write(0x5a1fc,struct.pack('<I',seed));cpu.mem_write(0xb2294,struct.pack('<iii',countdown,period,count));cpu.mem_write(0xb22a0,struct.pack('<32H',*timers));cpu.mem_write(0x65adc,bytes(weights));cpu.mem_write(0x59508,b'\xff')
                    for address,value in ((0xadbdc,1),(0xadbe4,1),(0xadbec,1),(0x4f308,0),(0xadb2c,0),(0x4f370,1),(0xc268c,1)):cpu.mem_write(address,struct.pack('<I',value))
                    cpu.mem_write(0xadb04,b'\x01');cpu.mem_write(0xb2176,struct.pack('<h',-1 if gate=='disabled' else 0))
                    # Dpad/dialogue/player gates are in OP_UPDATE_CHARACTER,
                    # before the call to the routine under test.
                    if gate in ('enabled','disabled'):
                        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x80079288,0x801ff000,count=1000000)
                        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    choice=cpu.mem_read(0x59508,1)[0];triggered=choice!=255
                    if triggered:selected.add(choice)
                    expected_seed=struct.unpack('<I',cpu.mem_read(0x5a1fc,4))[0];expected_timers=list(struct.unpack('<32H',cpu.mem_read(0xb22a0,64)));expected_countdown=struct.unpack('<i',cpu.mem_read(0xb2294,4))[0]
                    if gate=='enabled' and countdown!=1 and not triggered:zero_rolls+=1
                    world=dict(encounters=copy.deepcopy(package['world']),encounters_enabled=gate!='disabled',battle_transition=dict(pending=False),random_seed=seed)
                    world['encounters'].update(period=period,count=count,countdown=countdown,timers=timers,requested=1,buttons=0 if gate=='no_buttons' else 0x4000,controlled_actor='2' if gate=='other_actor' else '1',dialogues={'2':True} if gate=='dialogue' else {})
                    case=dict(name=f'check_{seed}_{countdown}_{gate}',catalog_id='encounters',world=world,expected=[dict(path=['encounters','timers'],value=expected_timers),dict(path=['encounters','countdown'],value=expected_countdown),dict(path=['random_seed'],value=expected_seed),dict(path=['battle_transition','pending'],value=triggered)],expected_command_counts={'battle.play':int(triggered)})
                    if triggered:case['expected_command_args']={'battle.play':dict(asset=choice,resume=True)}
                    else:case['expected'].append(dict(path=['encounters','completed'],value=1))
                    cases.append(case)
        assert selected==set(range(8)),selected
        assert zero_rolls>0
        # A boundary reached on the same update cannot retire the field under
        # an outstanding returning battle. It resumes after that exact receipt.
        exit_flow=dict(id='field.test_exit',auto_start=True,entry='exit',nodes={'exit':dict(transitions=[dict(automatic=True,when=dict(path=['battle_transition','pending'],value=False),commands=[dict(type='field.change',args=dict(field=17,entry=0),**{'await':True})],end='handoff')])})
        for complete in (False,True):
            world=dict(encounters=copy.deepcopy(package['world']),encounters_enabled=True,battle_transition=dict(pending=False),random_seed=1)
            world['encounters'].update(period=240,count=2,countdown=37,timers=[1,73]+[65535]*30,requested=1,buttons=0x4000,controlled_actor='1')
            cases.append(dict(name=f'boundary_waits_for_battle_{complete}',catalog=package['catalog']+[exit_flow],world=world,receipts=[dict(type='battle.play')] if complete else [],expected_command_counts={'battle.play':0 if complete else 1,'field.change':int(complete)},expected=[dict(path=['battle_transition','pending'],value=not complete)]))
        program=compile_disc_field(disc,15)
        assert not program['errors']
        ids=[flow['id'] for flow in program['catalog']]
        assert ids.index('field.encounters.initialize')<ids.index('field.encounters.check')
        assert 'field.encounter_input' in program['actions']
        assert any('.encounter.' in node for f in program['catalog'] for node in f['nodes'])
        for case in cases:case.update(actions={'field.test':{}},configuration=dict(transition_budget=16384,journal_lifecycle=False))
        for case in cases:
            state=case['world'];state.setdefault('vars',{});state.setdefault('entities',{});state.setdefault('initialized_count',0);state.setdefault('random_seed',0)
            state.update(character_stats={str(i):dict(hp=1,max_hp=1,ep=0,max_ep=0) for i in range(11)},available_party=[0],assigned_gears={},mounted={},party=[0],gold=0,inventory={},inventory_slots={str(category):[-1]*capacity for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS})
            for actor_id in range(4):state['entities'].setdefault(str(actor_id),dict(initialized=False))
            for actor in state['entities'].values():actor.update(enabled=True,update_tick=0,flags0=0,flags4=0,destination=dict(x=0,z=0),dialogue_style=dict(x=0,y=0,width=0,height=0,flags=0))
            case.update(source=dict(field=15,variable_signed={name:True for name in state['vars']}),interactions={},actors=[dict(id=i,position=[i,3,0],sprite=True) for i in range(4)],ticks=0)
            if 'catalog_id' in case:case['catalog']=package['catalog']
        with tempfile.TemporaryDirectory(prefix='xeno-field-encounters-') as temporary:
            path=Path(temporary)/'cases.json';path.write_text(json.dumps(cases))
            result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/native_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=120)
            assert result.returncode==0 and 'XENO_NATIVE_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
            print(result.stdout.strip())
        print(f'XENO_FIELD_ENCOUNTER_ORACLE_PASS cases={len(cases)} active_formations=8 unique_timer_draws=1 halfword_timers=1 refill_order=1 zero_roll_misses={zero_rolls} retail_rng=1 native_handoffs=1 overlay_sha256={hashlib.sha256(overlay).hexdigest()}')


if __name__=='__main__':main()
