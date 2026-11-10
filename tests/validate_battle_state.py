"""Compare owned enemy record loading with the retail battle loader.

This bounded probe supplies memcpy/bzero and formation selection inputs. It
does not claim to execute the complete battle initialization or player UI.
"""
import hashlib
import copy
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_V0,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_PC,UC_MIPS_REG_S3,UC_MIPS_REG_S5,UC_MIPS_REG_FP
    root=Path(__file__).resolve().parents[1];cases=0;checked=0
    fields=((0x4c,'hp','H'),(0x4e,'max_hp','H'),(0x50,'ep','H'),(0x52,'max_ep','H'),(0x2d,'armour','B'),(0x56,'command_loadout','B'),(0x58,'attack','B'),(0x59,'defence','B'),(0x5a,'agility','B'),(0x5b,'ether','B'),(0x5c,'ether_defence','B'),(0x5e,'hit','B'),(0x5f,'evade','B'),(0x60,'special_accuracy','B'),(0x3a,'kill_tracker','H'),(0x7a,'commands_enabled','H'))
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        loader=disc.file(disc.dirs[12]+2)
        assert hashlib.sha256(loader).hexdigest()=='4300fdd99d19805a7a68ded0b21db49e1261688e90bf58e10dead9b978b52885'
        for field,encounter in [(15,index) for index in range(6)]+[(53,index) for index in range(4)]:
            importer=BattleAssetImporter(disc,field,encounter);state=importer.battle_state([0,2])
            source=disc.file(disc.dirs[13]+importer.configuration[0]*2)
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
            cpu.mem_write(0x1e4000,loader);cpu.mem_write(0x100000,source);cpu.mem_write(0xc3dd0,struct.pack('<I',0x80100000))
            for slot in range(3,11):cpu.mem_write(0xc3eb0+slot*0x1c+6,bytes([importer.configuration[8+slot-3]&127]))
            def memory_operation(machine,address,size,context):
                destination=machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff
                if address==0x8003f99c:
                    origin=machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff;count=machine.reg_read(UC_MIPS_REG_A2)
                    machine.mem_write(destination,bytes(machine.mem_read(origin,count)))
                else:machine.mem_write(destination,bytes(machine.reg_read(UC_MIPS_REG_A1)))
                machine.reg_write(UC_MIPS_REG_V0,destination|0x80000000);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
            for address in (0x8003f99c,0x8003f8e8):cpu.hook_add(UC_HOOK_CODE,memory_operation,begin=address,end=address)
            cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
            cpu.emu_start(0x801e4870,0x801ff000,count=50000)
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            for slot in range(3,11):
                actor=state['battle_slots'][str(slot)];raw=bytes(cpu.mem_read(0xccce8+slot*0x170,0x170))
                for offset,name,encoding in fields:
                    expected=struct.unpack_from('<'+encoding,raw,offset)[0]
                    assert actor[name]==expected,(encounter,slot,name,actor[name],expected);checked+=1
                for offset in (0x32,0x34,0x36,0x38,0x7c,0x7e,0x80,0x82,0x84,0x86,0x88,0x8a,0x8c,0x8e):
                    assert actor[f'status{offset:x}']==struct.unpack_from('<H',raw,offset)[0];checked+=1
                assert actor['entity_flags']==raw[0x15a];checked+=1
                assert actor['stop_ticks']==raw[0x15c];checked+=1
                if not actor['filled']:assert raw==bytes(0x170)
            cases+=1
        overlay=unpack(disc.file(disc.dirs[1]+14));route_cases=0
        assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
        # Retail initJumpData800877e0 reads row-pair routes and emits native
        # waypoint records. Verify mountain and desert rows, including the central jump waypoint,
        # and the tournament (arena 8), castle hall (31) and Lahan (18) copies of the shared
        # route template whose selectors 85 address slots past the four formation rows.
        for field,encounter in ((15,5),(53,0),(131,0),(133,11),(152,14)):
            importer=BattleAssetImporter(disc,field,encounter);state=importer.battle_state([0,2])
            for origin in range(4):
                for target in range(4):
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
                    cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x100000,importer.config);cpu.mem_write(0xd3364,struct.pack('<I',0x80100000))
                    cpu.mem_write(0xc3eb0+3*0x1c+4,bytes([origin]));cpu.mem_write(0xc3eb4,bytes([target]));cpu.mem_write(0xc3eb0+3*0x1c+0xe,struct.pack('<2h',-37,61))
                    cpu.reg_write(UC_MIPS_REG_A0,3);cpu.reg_write(UC_MIPS_REG_A1,0);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                    cpu.emu_start(0x800877e0,0x801ff000,count=2000)
                    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    route=state['battle_layout']['routes'][str(origin)][str(target)]
                    expected=[(-37,61,0)]+[(round(item['position']['x']*64),round(item['position']['z']*64),128 if item['animation']==3 else 0) for item in route]
                    expected += [(-1,-1,0)]*(9-len(expected))
                    for index,(x,z,flag) in enumerate(expected):
                        actual=struct.unpack('<2hB',cpu.mem_read(0xc48ec+index*6,5))
                        assert actual==(x,z,flag),(origin,target,index,actual,(x,z,flag))
                    route_cases+=1
        party=state['battle_slots']
        assert (party['0']['hp'],party['0']['max_hp'],party['0']['attack'],party['0']['agility'])==(50,50,15,11)
        assert (party['1']['hp'],party['1']['max_hp'],party['1']['attack'],party['1']['agility'])==(200,200,18,13)
        native_encounter=BattleAssetImporter(disc,15,5).native_combat()
        program=BattleRulesCompiler.from_disc(disc,15,5,party=[0,2]);world=copy.deepcopy(program['initial_world'])
        world['random_seed']=0;world['actors']['0'].update(hp=7,ep=3,attack=22,status7c=0x1000,abilities_0=0x15,abilities_1=0x42,abilities_2=0x123,abilities_3=0x456)
        world['actors']['2'].update(hp=123,ep=17,defence=19,commands_enabled=0x1234,abilities_0=0x24,abilities_1=0x81,abilities_2=0x321,abilities_3=0x654)
        expected=[dict(path=['battle_slots',slot,name],value=value) for slot,stats in (('0',world['actors']['0']),('1',world['actors']['2'])) for name,value in stats.items()]
        expected.extend(dict(path=['battle_slots',slot,'commands_default'],value=world['actors'][character]['commands_enabled']) for slot,character in (('0','0'),('1','2')))
        expected.extend([dict(path=['battle_slots','3','hp'],value=14),dict(path=['battle_slots','4','hp'],value=15),dict(path=['battle_formations','8','count'],value=2)])
        fixture=[dict(name='live_campaign_battle_entry',catalog=program['catalog'],actions=program['actions'],action='battle.enter',world=world,configuration=program['configuration'],expected=expected)]
        reference=((1,5,7),(2,6,7),(3,5,7),(4,6,7),(1,5,7),(2,6,7),(3,5,7),(1,5,7))
        for slot in (0,1):
            for previous in range(8):
                for cost in (1,2,3):
                    world=copy.deepcopy(program['initial_world']);world['random_seed']=0
                    world['battle'].update(phase='player',active_slot=slot,remaining_ap=3,chain=previous)
                    expected=[dict(path=['battle',key],value=value) for key,value in dict(phase='resolving',remaining_ap=3-cost,chain=reference[previous][cost-1],attack_id=reference[previous][cost-1]-1,attack_actor=slot,attack_target=3,attack_request=1,attack_completed=1).items()]
                    fixture.append(dict(name=f'player_chain_{slot}_{previous}_{cost}',catalog=program['catalog'],actions=program['actions'],action=f'battle.attack.{slot}.{cost}',facts=dict(target=3),world=world,configuration=program['configuration'],expected=expected))
        for invalid,change in (('busy',dict(phase='resolving')),('other_actor',dict(active_slot=1)),('insufficient_ap',dict(remaining_ap=1)),('bad_chain',dict(chain=8)),('target_dead',{}),('target_hidden',{}),('target_status_dead',{}),('target_status_bit1',{}),('target_unreachable',{}),('target_missing',{}),('target_party',{}),('actor_missing',{}),('actor_dead',{}),('actor_status_dead',{}),('actor_mounted',{})):
            world=copy.deepcopy(program['initial_world']);world['random_seed']=0;world['battle'].update(dict(phase='player',active_slot=0,remaining_ap=3,chain=0)|change)
            if invalid=='target_dead':world['battle_slots']['3']['hp']=0
            if invalid=='target_hidden':world['battle_slots']['3']['hidden']=True
            if invalid=='target_status_dead':world['battle_slots']['3']['status7c']=0x8000
            if invalid=='target_status_bit1':world['battle_slots']['3']['status7c']=1
            if invalid=='target_unreachable':world['battle_slots']['3']['row']=2
            if invalid=='actor_missing':world['battle_slots']['0']['filled']=False
            if invalid=='actor_dead':world['battle_slots']['0']['hp']=0
            if invalid=='actor_status_dead':world['battle_slots']['0']['status7c']=0x8000
            if invalid=='actor_mounted':world['battle_slots']['0']['mounted']=True
            target=6 if invalid=='target_missing' else 0 if invalid=='target_party' else 3
            fixture.append(dict(name='rejected_'+invalid,catalog=program['catalog'],actions=program['actions'],action='battle.attack.0.3',facts=dict(target=target),world=world,configuration=program['configuration'],rejected=True))
        executable_path=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--executable=')),None)
        executable=None
        if executable_path is not None:
            executable=executable_path.read_bytes();assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
        for raw in (0,1,2,22,127,255):
            for scale in (1,2048,4096,8192,12288,32767):
                expected_extent=raw*scale//4096
                if executable is not None:
                    for begin,end,core_register,frame_register in ((0x8001d5e4,0x8001d60c,UC_MIPS_REG_S5,UC_MIPS_REG_A0),(0x8001dce0,0x8001dd0c,UC_MIPS_REG_S3,UC_MIPS_REG_FP)):
                        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size])
                        cpu.mem_write(0x12002c,struct.pack('<h',scale));cpu.mem_write(0x130001,bytes([raw]));cpu.reg_write(core_register,0x80120000);cpu.reg_write(frame_register,0x80130000)
                        # Unicorn may report the last store's PC at this
                        # bounded block boundary; assert its written result.
                        cpu.emu_start(begin,end,count=64);assert cpu.reg_read(UC_MIPS_REG_PC) in (end,end-4) and struct.unpack('<H',cpu.mem_read(0x120038,2))[0]==expected_extent,(raw,scale,hex(begin),hex(cpu.reg_read(UC_MIPS_REG_PC)),struct.unpack('<H',cpu.mem_read(0x120038,2))[0],expected_extent)
                    for begin,end,core_register,frame_register in ((0x8001d588,0x8001d5e4,UC_MIPS_REG_S5,UC_MIPS_REG_A0),(0x8001dc98,0x8001dce0,UC_MIPS_REG_S3,UC_MIPS_REG_FP)):
                        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size])
                        cpu.mem_write(0x12002c,struct.pack('<h',scale));cpu.mem_write(0x130003,bytes([255-raw]));cpu.reg_write(core_register,0x80120000);cpu.reg_write(frame_register,0x80130000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                        cpu.emu_start(begin,end,count=64);assert struct.unpack('<H',cpu.mem_read(0x120036,2))[0]==(255-raw)*scale//4096,(raw,scale,hex(begin))
                world=copy.deepcopy(program['initial_world']);world['battle_slots']['0']['source_scale']=scale
                frame_facts=dict(frame_extents={str(slot):raw for slot in (0,1,3,4,5)},frame_heights={str(slot):255-raw for slot in (0,1,3,4,5)})
                fixture.append(dict(name=f'frame_extent_{raw}_{scale}',catalog=program['catalog'],actions=program['actions'],action='battle.frames',facts=frame_facts,world=world,configuration=program['configuration'],expected=[dict(path=['battle_frames','0','frame_header_extent'],value=raw),dict(path=['battle_frames','0','frame_extent_scale'],value=scale),dict(path=['battle_frames','0','frame_extent'],value=expected_extent),dict(path=['battle_frames','0','frame_header_height'],value=255-raw),dict(path=['battle_frames','0','frame_height'],value=(255-raw)*scale//4096)]))
        for bad in (-1,256):
            fixture.append(dict(name=f'rejected_frame_extent_{bad}',catalog=program['catalog'],actions=program['actions'],action='battle.frames',facts=dict(frame_extents={str(slot):bad for slot in (0,1,3,4,5)},frame_heights={str(slot):0 for slot in (0,1,3,4,5)}),world=copy.deepcopy(program['initial_world']),configuration=program['configuration'],rejected=True))
        for bad in (-1,256):
            fixture.append(dict(name=f'rejected_frame_height_{bad}',catalog=program['catalog'],actions=program['actions'],action='battle.frames',facts=dict(frame_extents={str(slot):37 for slot in (0,1,3,4,5)},frame_heights={str(slot):bad for slot in (0,1,3,4,5)}),world=copy.deepcopy(program['initial_world']),configuration=program['configuration'],rejected=True))
        with tempfile.TemporaryDirectory(prefix='xeno-battle-entry-') as temporary:
            for case in fixture:case.pop('catalog');case['catalog_id']='mountain'
            path=Path(temporary)/'case.json';path.write_text(json.dumps(dict(encounter=native_encounter,cases=fixture)))
            result=subprocess.run(['dotnet','run','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--','--entry-cases='+str(path)],capture_output=True,text=True,timeout=120)
            assert result.returncode==0 and 'XENO_NATIVE_BATTLE_ENTRY_PASS' in result.stdout,result.stdout+result.stderr
    print(f'XENO_RETAIL_BATTLE_STATE_PASS encounters={cases} field_assertions={checked} original_enemy_loader=1 raw_current_hp=1 party_kernel_stats=1')
    print(f'XENO_BATTLE_ROUTES_PASS cases={route_cases} retail_initializer=1 intermediate_waypoints=1 landing_pose=1')
    print('XENO_BATTLE_ENTRY_PASS native_events=1 live_campaign_stats=1 enemy_records_preserved=1 source_vm=0')
    print(f'XENO_BATTLE_FRAME_EXTENTS_PASS cases=36 retail_paths={2 if executable is not None else 0} rejected=2 native_fixed_point=1')
    print(f'XENO_BATTLE_FRAME_HEIGHTS_PASS cases=36 retail_paths={2 if executable is not None else 0} distinct_from_extent=1 rejected=2 native_fixed_point=1')
    print('XENO_PLAYER_BASIC_SELECTION_PASS valid_chains=48 rejected_actions=15 original_ap_table=1 native_transactions=1')


if __name__=='__main__':main()
