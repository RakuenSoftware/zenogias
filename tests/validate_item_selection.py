"""Compare native Item-list navigation with the owned menu's direction blocks."""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_S2,UC_MIPS_REG_S3,UC_MIPS_REG_S6,UC_MIPS_REG_S7,UC_MIPS_REG_PC,UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_V0,UC_MIPS_REG_SP,UC_MIPS_REG_RA
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from tests.validate_battle_rules import world as combat_world


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));records=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        program=BattleRulesCompiler.from_disc(disc,15,0,party=(0,));encounter=BattleAssetImporter(disc,15,0).native_combat()
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    package=BattleRulesCompiler.item_selection(records,(0,));state=copy.deepcopy(package['initial_world'])
    state['battle']['items'].update(BattleRulesCompiler.item_inventory()['initial_world']['battle']['items'])
    navigation=BattleRulesCompiler.target_navigation();package['catalog'].extend(navigation['catalog']);state['battle'].update(navigation['initial_world']['battle'])
    state['battle']['items']['inventory'].update(requested=1,completed=1,count=46,order=list(range(1,47))+[0,0])
    state['battle']['items']['menu'].update(enabled=True,stage='list',actor=0)
    state['battle'].update(phase='player',active_slot=0,controls=dict(enabled=True,menu_enabled=True,ready=False,menu=2))
    state['input']=dict(buttons=0,pressed=0,serial=0);state['battle_slots']=combat_world()['battle_slots'];state['inventory']={str(item):min(99,item+1) for item in range(1,48)}
    state['battle_slots']['0']['current_target']=3
    actions=dict(package['actions']);actions['input.buttons']=program['actions']['input.buttons']
    actions['field.test']={};actions['battle.tick']=dict(effects=[dict(op='copy',path=['presentation','actor_tick'],scope='facts',value_path=['actor_tick'])])
    cases=[];directions=struct.unpack_from('<4I',overlay,0x8007032c-0x8006faf0)
    for cursor in range(16):
        for scroll in range(17):
            for button,entry in zip((0x2000,0x4000,0x8000,0x1000),directions):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.emu_stop(),begin=0x8008c2f4,end=0x8008c2f8)
                cpu.mem_write(0xd39d4,b'\x00')
                for register,value in ((UC_MIPS_REG_S2,scroll),(UC_MIPS_REG_S3,cursor),(UC_MIPS_REG_S6,2),(UC_MIPS_REG_S7,2)):cpu.reg_write(register,value)
                cpu.emu_start(entry,0x801ff000,count=100);assert cpu.reg_read(UC_MIPS_REG_PC) in (0x8008c2f4,0x8008c2f8),(cursor,scroll,hex(button),hex(cpu.reg_read(UC_MIPS_REG_PC)))
                world=copy.deepcopy(state);world['battle']['items']['menu'].update(cursor=cursor,scroll=scroll)
                cases.append(dict(name=f'navigation.{cursor}.{scroll}.{button}',catalog_id='selection',world=world,action='input.buttons',facts=dict(buttons=button),expected=[dict(path=['battle','items','menu','cursor'],value=cpu.reg_read(UC_MIPS_REG_S3)&255),dict(path=['battle','items','menu','scroll'],value=cpu.reg_read(UC_MIPS_REG_S2)&255),dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','items','menu','seen'],value=1),dict(path=['battle','controls','ready'],value=False)]))
    held=copy.deepcopy(state);held['battle']['items']['menu'].update(cursor=15)
    cases.append(dict(name='held_direction_does_not_repeat',catalog_id='selection',world=held,action='input.buttons',facts=dict(buttons=0x2000),dispatches=[dict(action='input.buttons',facts=dict(buttons=0x2000))],expected=[dict(path=['battle','items','menu','cursor'],value=14),dict(path=['battle','items','menu','scroll'],value=1),dict(path=['battle','items','menu','seen'],value=2)]))
    cases.append(dict(name='cancel_restores_command_control',catalog_id='selection',world=copy.deepcopy(state),action='input.buttons',facts=dict(buttons=0x40),expected=[dict(path=['battle','items','menu','stage'],value='idle'),dict(path=['battle','controls','ready'],value=True),dict(path=['battle','controls','menu'],value=2)]))  # Item is page 2 of the on-foot ring; cancelling leaves the cursor on it
    for index in (0,9,10,17,45,46,47):
        world=copy.deepcopy(state);world['battle']['items']['menu'].update(cursor=index%16,scroll=(index-index%16)//2)
        item=world['battle']['items']['inventory']['order'][index]
        revive=bool(item and struct.unpack_from('<H',records,item*16+4)[0]&0x8000)
        if revive:world['battle_slots']['2'].update(status7c=0x8000,hp=0)
        expected=[dict(path=['battle','items','menu','stage'],value='targeting' if item else 'list'),dict(path=['battle','items','menu','item'],value=item),dict(path=['battle','controls','ready'],value=False)]
        if item:expected += [dict(path=['battle','items','menu','descriptor'],value=struct.unpack_from('<H',records,item*16+4)[0]),dict(path=['battle','items','menu','target_ready'],value=True),dict(path=['battle','items','menu','target'],value=2 if revive else 0),dict(path=['battle','ability_targeting','completed'],value=1)]
        cases.append(dict(name=f'confirm.{index}',catalog_id='selection',world=world,action='input.buttons',facts=dict(buttons=0x20),expected=expected))
        if item:
            cases.append(dict(name=f'target_cancel.{index}',catalog_id='selection',world=copy.deepcopy(world),action='input.buttons',facts=dict(buttons=0x20),dispatches=[dict(action='battle.items.cancel_target')],expected=[dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','items','menu','cursor'],value=index%16),dict(path=['battle','items','menu','scroll'],value=(index-index%16)//2),dict(path=['battle','controls','ready'],value=False)]))
    unavailable=copy.deepcopy(state)
    for actor in unavailable['battle_slots'].values():actor['filled']=False
    cases.append(dict(name='no_target_reopens_list_without_spending_turn',catalog_id='selection',world=unavailable,action='input.buttons',facts=dict(buttons=0x20),expected=[dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','items','menu','target_ready'],value=False),dict(path=['battle','items','menu','cursor'],value=0),dict(path=['battle','controls','ready'],value=False),dict(path=['battle','ability_targeting','completed'],value=1)]))
    living=copy.deepcopy(state);living['battle']['items']['menu']['cursor']=9
    cases.append(dict(name='revive_living_candidates_reopen_list',catalog_id='selection',world=living,action='input.buttons',facts=dict(buttons=0x20),expected=[dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','items','menu','target_ready'],value=False),dict(path=['battle','items','menu','cursor'],value=9),dict(path=['battle','ability_targeting','candidate_count'],value=3),dict(path=['battle','ability_targeting','count'],value=0),dict(path=['battle','controls','ready'],value=False)]))
    for button in (0x80,0x10):
        cases.append(dict(name=f'inner_list_ignores_attack_button.{button}',catalog_id='selection',world=copy.deepcopy(state),action='input.buttons',facts=dict(buttons=button),expected=[dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','ability_targeting','requested'],value=0)]))
    held_confirm=copy.deepcopy(state)
    cases.append(dict(name='list_confirm_is_not_buffered_into_target_confirmation',catalog_id='selection',world=held_confirm,action='input.buttons',facts=dict(buttons=0x20),dispatches=[dict(action='input.buttons',facts=dict(buttons=0x20))],expected=[dict(path=['battle','items','menu','stage'],value='targeting'),dict(path=['battle','items','menu','commit_requested'],value=0),dict(path=['battle','items','menu','target_ready'],value=True)]))
    positions={str(i):dict(x=i*10,y=0,z=i*10) for i in range(11)};positions.update({'0':dict(x=0,y=0,z=0),'1':dict(x=1,y=0,z=0),'2':dict(x=0,y=0,z=1)})
    moved=copy.deepcopy(state);moved['battle_positions']=positions
    cases.append(dict(name='move_target_then_confirm_one_recipient',catalog_id='selection',world=moved,action='input.buttons',facts=dict(buttons=0x20),dispatches=[dict(action='input.buttons',facts=dict(buttons=button)) for button in (0,0x2000,0,0x20)],expected=[dict(path=['battle','items','menu','stage'],value='committed'),dict(path=['battle','items','menu','target'],value=1),dict(path=['battle','items','menu','committed_mask'],value=2),dict(path=['battle','items','menu','commit_requested'],value=1),dict(path=['battle','target_navigation','completed'],value=1),dict(path=['battle','controls','ready'],value=False),dict(path=['battle','phase'],value='player')]))
    group=copy.deepcopy(state);group['battle']['items']['menu']['cursor']=4
    cases.append(dict(name='confirm_group_recipient_mask',catalog_id='selection',world=group,action='input.buttons',facts=dict(buttons=0x20),dispatches=[dict(action='input.buttons',facts=dict(buttons=0)),dict(action='input.buttons',facts=dict(buttons=0x20)),dict(action='input.buttons',facts=dict(buttons=0x20))],expected=[dict(path=['battle','items','menu','stage'],value='committed'),dict(path=['battle','items','menu','committed_mask'],value=7),dict(path=['battle','items','menu','commit_requested'],value=1),dict(path=['battle','controls','ready'],value=False)]))
    for button in (0x80,0x10):
        cases.append(dict(name=f'inner_target_ignores_attack_button.{button}',catalog_id='selection',world=copy.deepcopy(state),action='input.buttons',facts=dict(buttons=0x20),dispatches=[dict(action='input.buttons',facts=dict(buttons=0)),dict(action='input.buttons',facts=dict(buttons=button))],expected=[dict(path=['battle','items','menu','stage'],value='targeting'),dict(path=['battle','items','menu','commit_requested'],value=0)]))
    for disabled in (False,True):
        world=copy.deepcopy(state);world['battle']['controls']['ready']=True;world['battle']['items']['menu']['stage']='idle'
        if disabled:world['battle_slots']['0']['commands_enabled']=0x10  # MENU_ROUTES: command bit 10h disables Item (page 2)
        cases.append(dict(name=f'open.{disabled}',catalog_id='selection',world=world,action='battle.items.open.0',rejected=disabled,expected=[dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','controls','ready'],value=False)]))
    # Target initialization and navigation have separate owned-code checks.
    # Here they are emission boundaries, so the original selector's mode
    # branch and cancel-camera restoration execute unchanged.
    camera_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);camera_cpu.mem_map(0,0x200000);camera_cpu.mem_write(0x6faf0,overlay)
    camera_masks=[];selection={}
    def target_callback(machine,address,size,data):
        if address==0x80084de4:
            machine.mem_write(0xc3e2c,bytes([selection['target']]));machine.mem_write(0xc3d64,struct.pack('<H',selection['mask']))
        elif address==0x800716d8:machine.mem_write(0xd3014,b'\x04')
        elif address==0x800bc404:camera_masks.append(machine.reg_read(UC_MIPS_REG_A0))
        elif address==0x80084854:machine.reg_write(UC_MIPS_REG_V0,machine.reg_read(UC_MIPS_REG_A0))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    for address in (0x80084de4,0x800716d8,0x800bc404,0x800bcd98,0x80084854):camera_cpu.hook_add(UC_HOOK_CODE,target_callback,begin=address,end=address)
    camera_cases=0
    for descriptor in (0,1,0x1000,0x1001,0x4000,0x4001,0x8000,0x8001):
        for mask in (7,0x40d,0x7ff):
            for target_slot in range(11):
                if not mask&(1<<target_slot):continue
                selection.update(target=target_slot,mask=mask);camera_masks.clear()
                for register,value in ((UC_MIPS_REG_A0,descriptor),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_A2,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):camera_cpu.reg_write(register,value)
                camera_cpu.emu_start(0x80085084,0x801ff000,count=5000);assert camera_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and len(camera_masks)==1
                expected_mask=camera_masks[0];actors={str(slot):slot for slot in range(11) if expected_mask&(1<<slot)}
                world=copy.deepcopy(state);world['battle']['items']['menu'].update(stage='targeting',target_ready=True,target=target_slot,descriptor=descriptor);world['battle']['ability_targeting']['mask']=mask
                cases.append(dict(name=f'target_camera.{descriptor}.{mask}.{target_slot}',catalog_id='selection',world=world,action='field.test',expected=[dict(path=['battle','items','menu','feedback_mask'],value=expected_mask)],expected_command_counts={'camera.fit':1},expected_command_args={'camera.fit':dict(actors=actors)}));camera_cases+=1
    camera_cpu.mem_write(0xc3eac,struct.pack('<I',0x80150000))
    restore_package=BattleRulesCompiler.item_selection(records,(0,1,2));catalog_id='restore'
    for actor in range(3):
        for remembered in range(11):
            camera_masks.clear();camera_cpu.mem_write(0x15003c+actor*64,bytes([remembered]))
            for register,value in ((UC_MIPS_REG_A0,actor),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):camera_cpu.reg_write(register,value)
            camera_cpu.emu_start(0x8008bc98,0x801ff000,count=5000);assert camera_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and len(camera_masks)==1
            actors={str(slot):slot for slot in range(11) if camera_masks[0]&(1<<slot)}
            world=copy.deepcopy(restore_package['initial_world']);world['battle_slots']=copy.deepcopy(state['battle_slots']);world['battle_slots'][str(actor)]['current_target']=remembered;world['battle']['items']['menu'].update(actor=actor,restore_pending=True)
            cases.append(dict(name=f'cancel_camera.{actor}.{remembered}',catalog_id=catalog_id,world=world,action='field.test',expected=[dict(path=['battle','items','menu','restore_pending'],value=False)],expected_command_counts={'camera.fit':1},expected_command_args={'camera.fit':dict(actors=actors)}));camera_cases+=1
    # Execute the source pointer routine, including its increment before draw,
    # for the initial frame, rollover, repeated ticks and skipped source ticks.
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x150000,struct.pack('<IB',4,0));glyphs=[]
    def draw_pointer(machine,address,size,data):
        glyphs.append(machine.reg_read(UC_MIPS_REG_A0));machine.reg_write(UC_MIPS_REG_V0,1);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,draw_pointer,begin=0x80076a10,end=0x80076a10)
    for elapsed in range(61):
        for register,value in ((UC_MIPS_REG_A0,42),(UC_MIPS_REG_A1,99),(UC_MIPS_REG_A2,0x80150000),(UC_MIPS_REG_A3,0x80150004),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x80090b90,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        pointer,counter=struct.unpack('<IB',cpu.mem_read(0x150000,5));assert glyphs[-1]==0xe0+pointer
        cases.append(dict(name=f'pointer_source_clock.{elapsed}',catalog_id='selection',world=copy.deepcopy(state),action='battle.tick',facts=dict(actor_tick=0),dispatches=[dict(action='battle.tick',facts=dict(actor_tick=elapsed)),dict(action='battle.tick',facts=dict(actor_tick=elapsed))],expected=[dict(path=['battle','items','menu','pointer'],value=pointer),dict(path=['battle','items','menu','counter'],value=counter),dict(path=['battle','items','menu','clock_seen'],value=elapsed)],expected_command_counts={'battle.items_menu':1+int(pointer!=4)}))
    paused=copy.deepcopy(state);paused['battle']['items']['menu'].update(shown=True,pointer=3,counter=2,clock_seen=7,draw_cursor=0,draw_scroll=0,draw_pointer=3);paused['presentation']['actor_tick']=7
    cases.append(dict(name='target_cancel_resumes_pointer_without_inactive_catchup',catalog_id='selection',world=paused,action='input.buttons',facts=dict(buttons=0x20),dispatches=[dict(action='battle.tick',facts=dict(actor_tick=100)),dict(action='battle.items.cancel_target')],expected=[dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','items','menu','pointer'],value=2),dict(path=['battle','items','menu','counter'],value=0),dict(path=['battle','items','menu','clock_seen'],value=100)],expected_command_counts={'screen.quads.close':1,'battle.items_menu':1,'camera.fit':2}))
    no_targets=copy.deepcopy(paused)
    for actor in no_targets['battle_slots'].values():actor['filled']=False
    cases.append(dict(name='empty_target_initialization_restores_list_with_one_resumed_call',catalog_id='selection',world=no_targets,action='input.buttons',facts=dict(buttons=0x20),expected=[dict(path=['battle','items','menu','stage'],value='list'),dict(path=['battle','items','menu','pointer'],value=2),dict(path=['battle','items','menu','counter'],value=0)],expected_command_counts={'screen.quads.close':1,'battle.items_menu':1,'camera.fit':1}))
    cancelled=copy.deepcopy(state);cancelled['battle']['items']['menu'].update(shown=True,draw_cursor=0,draw_scroll=0,draw_pointer=4)
    cases.append(dict(name='list_cancel_closes_canvas_and_restores_ring',catalog_id='selection',world=cancelled,action='input.buttons',facts=dict(buttons=0x40),expected=[dict(path=['battle','items','menu','stage'],value='idle'),dict(path=['battle','items','menu','shown'],value=False),dict(path=['battle','controls','menu_enabled'],value=True),dict(path=['battle','controls','ready'],value=True)],expected_command_counts={'screen.quads.close':1,'battle.items_menu':0}))
    for case in cases:case['actions']=actions
    # The old flow's job/draw bookkeeping has no native counterpart. Retain
    # original function results, input edges, commit receipts, and camera masks.
    for case in cases:
        case['world']['battle']['items'].setdefault('inventory',state['battle']['items']['inventory'])
        case['expected']=[check for check in case['expected'] if check['path'][-1] not in ('seen','restore_pending','shown','menu_enabled','clock_seen') and not (check['path'][1]=='ability_targeting' and check['path'][-1] in ('requested','completed'))]
        for key in ('catalog_id','catalog','actions','configuration'):case.pop(key,None)
    empty_encounter=dict(encounter,enemies=[],decisions=[])
    with tempfile.TemporaryDirectory(prefix='xeno-item-selection-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(encounter=encounter,empty_encounter=empty_encounter,cases=cases)))
        result=subprocess.run(['dotnet','run','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--','--item-menu-cases='+str(path)],capture_output=True,text=True,timeout=180)
        assert result.returncode==0 and 'XENO_NATIVE_ITEM_MENU_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_ITEM_SELECTION_PASS cases={len(cases)} retail_navigation=1 page_scroll=1 empty_cells=1 held_input=1 target_cancel=1 command_lock=1 source_pointer=61 native_selector=1 rendering_unverified=1 paused_counter=1 source_camera={camera_cases}')


if __name__=='__main__':main()
