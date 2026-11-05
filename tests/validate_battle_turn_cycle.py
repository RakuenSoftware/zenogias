"""Exercise native normal turn phases with explicit playback acknowledgements.

The leaf playback boundary is deliberately supplied by fixture-only actions.
This proves timer ownership and turn handshakes, not playable encounter combat.
"""
import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import struct
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter
from tests.validate_physical_damage import battle_world,retail_physical
from tests.validate_battle_rules import retail_drain,apply_reference


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        program=BattleRulesCompiler.from_disc(disc,15,0,party=(0,))
        paired=BattleRulesCompiler.from_disc(disc,15,0,party=(0,2))
        targeting=BattleRulesCompiler.from_disc(disc,15,5,party=(0,2))
        party_records={character:unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[4+character]) for character in (0,2)}
        overlay=unpack(disc.file(disc.dirs[1]+14))
        common=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[3])
        from asset_pipeline.battle_assets import BattleAssetImporter
        route_config=BattleAssetImporter(disc,15,0).config
        targeting_config=BattleAssetImporter(disc,15,5).config
    program['configuration']['transition_budget']=8192
    actions=copy.deepcopy(program['actions'])
    actions['test.finish_turn']=dict(effects=[dict(op='copy',path=['battle','cycle','turn_completed'],value_path=['battle','cycle','turn_requested'])])
    actions['test.finish_last_enemy']=dict(effects=actions['test.finish_turn']['effects']+[dict(op='set',path=['battle_slots','3','hp'],value=0)])
    state=copy.deepcopy(program['initial_world']);state.update(random_seed=0,presentation=dict(actor_tick=1))
    state['battle_slots']['0']['agility']=255;state['battle_slots']['3']['agility']=1
    checks=[dict(path=['battle','phase'],value='player'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','turn_slot'],value=0),dict(path=['battle','cycle','turn_requested'],value=1),dict(path=['battle','cycle','turn_completed'],value=0),dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','chain'],value=0)]
    cases=[dict(name='first_player_turn',world=copy.deepcopy(state),expected=checks)]
    for name,source in (('normal',program),('paired',paired)):
        initial=copy.deepcopy(source['initial_world']);initial['random_seed']=0
        expected=[dict(path=['battle','cycle','enabled'],value=True)]
        for slot,character in enumerate(initial['party']):
            expected.extend([dict(path=['battle_slots',str(slot),'current_target'],value=3),dict(path=['actors',str(character),'current_target'],value=3)])
        cases.append(dict(name=f'entry_initializes_canonical_remembered_targets_{name}',catalog_id=name,world=initial,action='battle.enter',actions=source['actions'],configuration=source['configuration'],expected=expected))
    ticks=[dict(action='battle.tick',facts=dict(actor_tick=tick,frame_extents={'0':0,'3':0},frame_heights={'0':0,'3':0},frame_scales={'0':8192,'3':8192})) for tick in range(2,52)]
    frozen=checks+[dict(path=['battle','time_request'],value=1),dict(path=['battle','time_completed'],value=1)]
    cases.append(dict(name='awaiting_playback_freezes_source_timers',world=copy.deepcopy(state),dispatches=ticks,expected=frozen))
    cases.append(dict(name='completion_reloads_and_resumes_source_timers',world=copy.deepcopy(state),dispatches=ticks+[dict(action='test.finish_turn')],expected=[dict(path=['battle','cycle','turn_completed'],value=1),dict(path=['battle','cycle','result'],value=''),dict(path=['battle','time_request'],value=2),dict(path=['battle','time_completed'],value=2),dict(path=['battle_slots','0','readiness_ready'],value=0)]))
    cases.append(dict(name='victory_after_playback_acknowledgement',world=copy.deepcopy(state),dispatches=ticks+[dict(action='test.finish_last_enemy')],expected=[dict(path=['battle','phase'],value='victory'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','result'],value='victory')]))
    enemy=copy.deepcopy(state);enemy['battle_slots']['0']['agility']=1;enemy['battle_slots']['3']['agility']=255
    cases.append(dict(name='enemy_turn_publishes_original_contexts',world=enemy,dispatches=ticks,expected=[dict(path=['battle','phase'],value='enemy'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','turn_slot'],value=3),dict(path=['battle','cycle','turn_requested'],value=1),dict(path=['battle','cycle','turn_completed'],value=0),dict(path=['battle_ai','ready_slot'],value=3),dict(path=['battle_ai','ready_program'],value='turn')]))
    dead=copy.deepcopy(state);dead['battle_slots']['0']['hp']=0
    cases.append(dict(name='defeat_stops_source_timers',world=dead,dispatches=ticks,expected=[dict(path=['battle','phase'],value='defeat'),dict(path=['battle','cycle','result'],value='defeat'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','cycle','turn_requested'],value=0)]))
    actions['test.finish_hit_turn']=dict(effects=actions['test.finish_turn']['effects']+[dict(op='set',path=['battle','player_hit_mask'],value=8)])
    cases.append(dict(name='affected_enemy_script_runs_after_player_turn',world=copy.deepcopy(state),dispatches=[dict(action='test.finish_hit_turn')],expected=[dict(path=['battle','phase'],value='player_end'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','action_queue','sequence_requested'],value=1),dict(path=['battle','action_queue','sequence_completed'],value=0),dict(path=['battle','action_queue','program'],value='end_turn'),dict(path=['battle_ai','ready_program'],value='end_turn')]))
    actions['test.finish_hit_dead_enemy']=dict(effects=actions['test.finish_hit_turn']['effects']+[dict(op='set',path=['battle_slots','3','hp'],value=0)])
    cases.append(dict(name='dead_enemy_with_source_permission_runs_post_turn',world=copy.deepcopy(state),dispatches=[dict(action='test.finish_hit_dead_enemy')],expected=[dict(path=['battle','phase'],value='player_end'),dict(path=['battle','action_queue','sequence_requested'],value=1),dict(path=['battle_ai','ready_program'],value='end_turn')]))
    disallowed=copy.deepcopy(state);disallowed['battle_slots']['3']['status34']=0
    cases.append(dict(name='dead_enemy_without_permission_skips_post_turn',world=disallowed,dispatches=[dict(action='test.finish_hit_dead_enemy')],expected=[dict(path=['battle','phase'],value='victory'),dict(path=['battle','action_queue','sequence_requested'],value=0)]))
    cases.append(dict(name='enemy_turn_ignores_wrong_completion_boundary',world=copy.deepcopy(enemy),dispatches=[dict(action='test.finish_turn')],expected=[dict(path=['battle','phase'],value='enemy'),dict(path=['battle','time_enabled'],value=False),dict(path=['battle','action_queue','sequence_completed'],value=0)]))
    actions['test.play_current']=dict(effects=[dict(op='copy',path=['battle','action_queue','completed'],value_path=['battle','action_queue','requested'])])
    player=copy.deepcopy(state);player['battle_slots']['3'].update(hp=1000,max_hp=1000)
    strike=[dict(action='battle.attack.0.1',facts=dict(target=3))]
    completed=strike+[dict(action='test.play_current')]
    second=completed+[dict(action='battle.attack.0.2',facts=dict(target=3))]
    for name,dispatches,expected in (
        ('player_commit_waits_for_queued_attack',strike,[dict(path=['battle','phase'],value='resolving'),dict(path=['battle','remaining_ap'],value=2),dict(path=['battle','formation_committed'],value=True),dict(path=['battle','action_queue','program'],value='player.attack'),dict(path=['battle','player_finished'],value=0),dict(path=['battle','cycle','turn_completed'],value=0)]),
        ('player_reopens_input_after_partial_ap',completed,[dict(path=['battle','phase'],value='player'),dict(path=['battle','remaining_ap'],value=2),dict(path=['battle','player_finished'],value=1),dict(path=['battle','cycle','turn_completed'],value=0)]),
        ('player_exhausted_ap_waits_for_playback',second,[dict(path=['battle','phase'],value='resolving'),dict(path=['battle','remaining_ap'],value=0),dict(path=['battle','player_finished'],value=1),dict(path=['battle','player_plan','length'],value=1),dict(path=['battle','cycle','turn_completed'],value=0)]),
        ('player_completes_turn_after_final_playback',second+[dict(action='test.play_current')],[dict(path=['battle','phase'],value='player_end'),dict(path=['battle','remaining_ap'],value=0),dict(path=['battle','player_finished'],value=2),dict(path=['battle','cycle','turn_completed'],value=1)]),
    ):cases.append(dict(name=name,world=copy.deepcopy(player),dispatches=dispatches,expected=expected))
    lethal=copy.deepcopy(player);lethal['battle_slots']['3'].update(hp=1,armour=0,defence=0);lethal['battle_slots']['0']['hit']=255
    cases.append(dict(name='target_death_ends_turn_with_unused_ap',world=lethal,dispatches=completed,expected=[dict(path=['battle_slots','3','hp'],value=0),dict(path=['battle','remaining_ap'],value=2),dict(path=['battle','cycle','turn_completed'],value=1),dict(path=['battle','player_finished'],value=1)]))
    cases.append(dict(name='target_selection_previews_approach_without_spending_ap',world=copy.deepcopy(player),dispatches=[dict(action='battle.target.0',facts=dict(target=3))],expected=[dict(path=['battle','phase'],value='player'),dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','player_request'],value=0),dict(path=['battle','formation_committed'],value=False),dict(path=['battle','selected_target'],value=3),dict(path=['battle','action_queue','program'],value='player.approach'),dict(path=['battle','action_queue','sequence_completed'],value=0)]))
    defended=copy.deepcopy(state);defended['battle_slots']['0']['entity_flags']=0x40
    cases.append(dict(name='defend_completes_turn_without_spending_ap',world=defended,dispatches=[dict(action='battle.defend.0')],expected=[dict(path=['battle_slots','0','entity_flags'],value=0x41),dict(path=['battle','cycle','turn_completed'],value=1),dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','player_request'],value=0),dict(path=['battle','phase'],value='waiting')]))
    defended=copy.deepcopy(state);defended['battle_slots']['0']['entity_flags']=1;defended['battle_slots']['3']['entity_flags']=1
    cases.append(dict(name='own_turn_clears_only_own_defend_flag',world=defended,expected=[dict(path=['battle_slots','0','entity_flags'],value=0),dict(path=['battle_slots','3','entity_flags'],value=1),dict(path=['battle','phase'],value='player')]))
    # Independently execute the original end-of-input AP-bank instructions.
    # Include the byte overflow before the cap, not merely min(stock+AP,28).
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_V1,UC_MIPS_REG_S2,UC_MIPS_REG_PC
    actions['test.finish_bank']=dict(effects=[dict(op='copy',path=['battle','cycle','turn_completed'],value_path=['battle','cycle','turn_requested'])])
    for used in (False,True):
        for stock in (0,1,25,27,28,250,255):
            for remaining in (0,1,2,3,7):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xc3eac,struct.pack('<I',0x80150000));cpu.mem_write(0x1502e3,bytes([used]));cpu.mem_write(0x1502d4,bytes([remaining]));cpu.mem_write(0xd32a0,bytes([stock]))
                cpu.reg_write(UC_MIPS_REG_V1,0);cpu.reg_write(UC_MIPS_REG_S2,0)
                cpu.hook_add(UC_HOOK_CODE,lambda machine,address,size,data:machine.emu_stop(),begin=0x80080a24,end=0x80080a24)
                cpu.emu_start(0x800809b8,0x80080a28,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x80080a24,(used,stock,remaining,hex(cpu.reg_read(UC_MIPS_REG_PC)))
                expected_stock=cpu.mem_read(0xd32a0,1)[0]
                initial=copy.deepcopy(state);initial['battle_slots']['0']['ap_stock']=stock
                # Set after battle.start resets the per-turn commitment/AP.
                action=f'test.bank.{used}.{stock}.{remaining}'
                actions[action]=dict(effects=[dict(op='set',path=['battle','formation_committed'],value=used),dict(op='set',path=['battle','remaining_ap'],value=remaining)]+actions['test.finish_bank']['effects'])
                cases.append(dict(name=f'retail_ap_bank_{used}_{stock}_{remaining}',world=initial,dispatches=[dict(action=action)],expected=[dict(path=['battle_slots','0','ap_stock'],value=expected_stock),dict(path=['battle','cycle','turn_completed'],value=1)]))
    # This logic fixture supplies playback receipts explicitly. Mirror the
    # linker's return boundary for cancel; real original travel clips are
    # exercised by validate_basic_attacks --cancel instead.
    player_sequence=next(flow for flow in program['catalog'] if flow['id']=='battle.player_action.0')
    player_sequence['nodes']['program_end']['transitions'].insert(0,dict(automatic=True,when=dict(path=['battle','action_queue','program'],value='player.cancel'),effects=[dict(op='set',path=['battle','action_queue','action'],value=dict(kind='return')),dict(op='add',path=['battle','action_queue','requested'],value=1)],to='test.return'))
    player_sequence['nodes']['test.return']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','action_queue','completed'],value_path=['battle','action_queue','requested']),effects=[dict(op='copy',path=['battle','action_queue','sequence_completed'],value_path=['battle','action_queue','running'])],end='complete')])
    cancel_world=copy.deepcopy(player);cancel_world['battle']['controls'].update(enabled=True,ready=True,menu=5)
    cancel_sequence=completed+[dict(action='input.buttons',facts=dict(buttons=0x40))]
    cases.append(dict(name='cancel_spent_ap_queues_return_without_ending_early',world=copy.deepcopy(cancel_world),dispatches=cancel_sequence,expected=[dict(path=['battle','phase'],value='returning'),dict(path=['battle','remaining_ap'],value=2),dict(path=['battle','action_queue','program'],value='player.cancel'),dict(path=['battle','action_queue','sequence_requested'],value=2),dict(path=['battle','cycle','turn_completed'],value=0),dict(path=['battle_slots','0','ap_stock'],value=0)]))
    cases.append(dict(name='cancel_spent_ap_banks_once_after_return',world=copy.deepcopy(cancel_world),dispatches=cancel_sequence+[dict(action='test.play_current')],expected=[dict(path=['battle','remaining_ap'],value=2),dict(path=['battle','cycle','turn_completed'],value=1),dict(path=['battle_slots','0','ap_stock'],value=2)]))
    cases.append(dict(name='cancel_during_attack_is_consumed_without_buffering',world=copy.deepcopy(cancel_world),dispatches=strike+[dict(action='input.buttons',facts=dict(buttons=0x40)),dict(action='test.play_current')],expected=[dict(path=['battle','phase'],value='player'),dict(path=['battle','action_queue','sequence_requested'],value=1),dict(path=['battle','cycle','turn_completed'],value=0),dict(path=['battle_slots','0','ap_stock'],value=0)]))
    cases.append(dict(name='held_cancel_does_not_queue_second_return',world=copy.deepcopy(cancel_world),dispatches=cancel_sequence+[dict(action='input.buttons',facts=dict(buttons=0x40))],expected=[dict(path=['battle','phase'],value='returning'),dict(path=['battle','action_queue','sequence_requested'],value=2),dict(path=['battle','cycle','turn_completed'],value=0)]))
    cases.append(dict(name='confirm_takes_priority_over_cancel_after_attack',world=copy.deepcopy(cancel_world),dispatches=completed+[dict(action='input.buttons',facts=dict(buttons=0x60))],expected=[dict(path=['battle','phase'],value='player'),dict(path=['battle','remaining_ap'],value=2),dict(path=['battle','action_queue','sequence_requested'],value=1),dict(path=['battle','cycle','turn_completed'],value=0)]))
    for case in cases:
        for key,value in dict(catalog_id='normal',action='battle.start',actions=actions,configuration=program['configuration']).items():case.setdefault(key,value)
    busy=copy.deepcopy(player);busy['battle'].update(phase='player',active_slot=0,remaining_ap=3,chain=0);busy['battle']['action_queue']['sequence_requested']=1
    cases.append(dict(name='queued_sequence_rejects_player_commit',catalog_id='normal',world=busy,action='battle.attack.0.1',facts=dict(target=3),actions=actions,configuration=program['configuration'],expected=[],rejected=True))
    for label,changes in (
        ('committed',{'formation_committed':True}),('busy',{'action_queue':dict(player['battle']['action_queue'],sequence_requested=1)}),('wrong_phase',{'phase':'resolving'}),
    ):
        initial=copy.deepcopy(player);initial['battle'].update(phase='player',active_slot=0,remaining_ap=3,chain=0);initial['battle']['cycle'].update(turn_requested=1,turn_completed=0);initial['battle'].update(changes)
        cases.append(dict(name='defend_rejects_'+label,catalog_id='normal',world=initial,action='battle.defend.0',actions=actions,configuration=program['configuration'],expected=[],rejected=True))
    for label,changes in (('unused',dict(formation_committed=False)),('busy',dict(action_queue=dict(player['battle']['action_queue'],sequence_requested=1))),('wrong_phase',dict(phase='resolving'))):
        initial=copy.deepcopy(player);initial['battle'].update(phase='player',active_slot=0,remaining_ap=2,formation_committed=True);initial['battle']['cycle'].update(turn_requested=1,turn_completed=0);initial['battle'].update(changes)
        cases.append(dict(name='end_attack_rejects_'+label,catalog_id='normal',world=initial,action='battle.end_attack.0',actions=actions,configuration=program['configuration'],expected=[],rejected=True))
    # Retail command bits disable individual AP attacks independently. Rejected
    # input must not consume AP, request playback or alter the previous chain.
    for cost in (1,2,3):
        for bit in (0x8000,0x4000,0x2000):
            masked=copy.deepcopy(player);masked['battle'].update(phase='player',active_slot=0,remaining_ap=3,chain=0)
            masked['battle_slots']['0']['commands_enabled']=bit
            rejected=bit==(0x8000>>(cost-1))
            cases.append(dict(name=f'command_mask_{bit:04x}_attack_{cost}',catalog_id='normal',world=masked,action=f'battle.attack.0.{cost}',facts=dict(target=3),actions=actions,configuration=program['configuration'],expected=[] if rejected else [dict(path=['battle','remaining_ap'],value=3-cost),dict(path=['battle','player_request'],value=1)],rejected=rejected))
    masked=copy.deepcopy(player);masked['battle'].update(phase='player',active_slot=0,remaining_ap=3,chain=0);masked['battle_slots']['0']['commands_enabled']=0x40
    cases.append(dict(name='disabled_attack_menu_rejects_target_approach',catalog_id='normal',world=masked,action='battle.target.0',facts=dict(target=3),actions=actions,configuration=program['configuration'],expected=[],rejected=True))
    # Compare player admission to retail isTargetValid (80083ff4), which
    # differs from enemy script selectors. Route byte zero is accessibility;
    # status bit2 and evasion bit0x20 do not make a player target unselectable.
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0
    for origin in range(4):
        for destination in range(4):
            for status in (0,1,2,0x4000,0x8000,0x2000):
                initial=copy.deepcopy(player);initial['battle'].update(phase='player',active_slot=0,remaining_ap=3,chain=0)
                initial['battle_slots']['0']['row']=origin;initial['battle_slots']['3'].update(row=destination,status7c=status,status84=0x20)
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x100000,route_config);cpu.mem_write(0xd3364,struct.pack('<I',0x80100000))
                cpu.mem_write(0xd2dcc+3,b'\x01');cpu.mem_write(0xc3eb4,bytes([origin]));cpu.mem_write(0xc3eb4+3*0x1c,bytes([destination]));cpu.mem_write(0xccd64+3*0x170,struct.pack('<H',status))
                for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,3),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x80083ff4,0x801ff000,count=500);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                accepted=bool(cpu.reg_read(UC_MIPS_REG_V0))
                cases.append(dict(name=f'retail_player_target_{origin}_{destination}_{status:04x}',catalog_id='normal',world=initial,action='battle.target.0',facts=dict(target=3),actions=actions,configuration=program['configuration'],expected=[dict(path=['battle','selected_target'],value=3)] if accepted else [],rejected=not accepted))
    for cost,button in ((1,0x80),(2,0x10),(3,0x20)):
        input_world=copy.deepcopy(player);input_world['battle'].update(selected_target=3);input_world['battle']['controls']['enabled']=True
        cases.append(dict(name=f'raw_button_attack_{cost}',catalog_id='normal',world=input_world,action='battle.start',dispatches=[dict(action='input.buttons',facts=dict(buttons=button))],actions=actions,configuration=program['configuration'],expected=[dict(path=['battle','remaining_ap'],value=3-cost),dict(path=['battle','player_request'],value=1),dict(path=['battle','controls','seen'],value=1)]))
    input_world=copy.deepcopy(player);input_world['battle'].update(selected_target=3);input_world['battle']['controls']['enabled']=True
    press=dict(action='input.buttons',facts=dict(buttons=0x80));release=dict(action='input.buttons',facts=dict(buttons=0))
    for name,dispatches,requests,ap in (
        ('held_attack_does_not_repeat',[press,dict(action='test.play_current'),press],1,2),
        ('released_attack_can_repeat',[press,dict(action='test.play_current'),release,press],2,1),
        ('busy_attack_is_not_buffered',[press,release,press,dict(action='test.play_current')],1,2),
    ):cases.append(dict(name=name,catalog_id='normal',world=copy.deepcopy(input_world),action='battle.start',dispatches=dispatches,actions=actions,configuration=program['configuration'],expected=[dict(path=['battle','remaining_ap'],value=ap),dict(path=['battle','player_request'],value=requests)]))
    for buttons,disabled,cost in ((0xa0,0,3),(0x90,0,1),(0x30,0,3),(0x60,0,3),(0xc0,0,0),(0x50,0,0),(0x2020,0,0),(0xa0,0x2000,0),(0x90,0x8000,0)):
        input_world=copy.deepcopy(player);input_world['battle'].update(selected_target=3);input_world['battle']['controls']['enabled']=True;input_world['battle_slots']['0']['commands_enabled']=disabled
        input_world['battle_positions']={slot:copy.deepcopy(actor['home']) for slot,actor in input_world['battle_slots'].items() if 'home' in actor}
        cases.append(dict(name=f'raw_button_priority_{buttons:04x}_{disabled:04x}',catalog_id='normal',world=input_world,action='battle.start',dispatches=[dict(action='input.buttons',facts=dict(buttons=buttons))],actions=actions,configuration=program['configuration'],expected=[dict(path=['battle','remaining_ap'],value=3-cost),dict(path=['battle','player_request'],value=int(cost>0))]))
    # Retail target priority preserves slot order within same-row/other-row
    # groups, then swaps the lowest HP of the preferred group into entry zero.
    import random
    randomizer=random.Random(0xface)
    for actor in (0,1):
        for origin in range(4):
            for variant in range(8):
                initial=copy.deepcopy(targeting['initial_world']);initial['random_seed']=0;initial['battle'].update(phase='player',active_slot=actor,remaining_ap=3);initial['battle_slots'][str(actor)]['row']=origin
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x100000,targeting_config);cpu.mem_write(0xd3364,struct.pack('<I',0x80100000))
                for slot in range(11):
                    record=initial['battle_slots'][str(slot)]
                    if slot>=3 and record['filled']:record.update(row=randomizer.randrange(4),hp=randomizer.choice((1,7,7,12,99)),hidden=variant==4 and slot==3,status7c=(0,1,2,0x4000,0,0x8000,0,0)[variant] if slot==4 else 0)
                    cpu.mem_write(0xd2dcc+slot,bytes([record['filled']]));cpu.mem_write(0xc3eb4+slot*0x1c,bytes([record['row']]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([record['hidden']]));cpu.mem_write(0xccd34+slot*0x170,struct.pack('<H',record['hp']));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',record['status7c']))
                for register,value in ((UC_MIPS_REG_A0,actor),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x800841e0,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                count=cpu.mem_read(0xd3274,1)[0];priority=list(struct.unpack('<12b',cpu.mem_read(0xc3e90,12)))
                expected=[dict(path=['battle','target_priority','count'],value=count),dict(path=['battle','target_priority','default'],value=priority[0]),dict(path=['battle','target_priority','completed'],value=1)]
                expected += [dict(path=['battle','target_priority','entries',str(index)],value=target) for index,target in enumerate(priority)]
                cases.append(dict(name=f'retail_target_priority_{actor}_{origin}_{variant}',catalog_id='targeting',world=initial,action='battle.targets',actions=targeting['actions'],configuration=targeting['configuration'],expected=expected))
    locked=copy.deepcopy(player);locked['battle'].update(phase='player',active_slot=0,remaining_ap=2,chain=1,formation_committed=True,attack_target=3)
    cases.append(dict(name='committed_turn_rejects_target_approach',catalog_id='normal',world=locked,action='battle.target.0',facts=dict(target=3),actions=actions,configuration=program['configuration'],expected=[],rejected=True))
    locked=copy.deepcopy(targeting['initial_world']);locked['random_seed']=0;locked['battle'].update(phase='player',active_slot=0,remaining_ap=2,chain=1,formation_committed=True,attack_target=3);locked['battle_slots']['4'].update(filled=True,hidden=False,hp=100,status7c=0,row=locked['battle_slots']['0']['row'])
    cases.append(dict(name='committed_turn_rejects_different_target',catalog_id='targeting',world=locked,action='battle.attack.0.1',facts=dict(target=4),actions=targeting['actions'],configuration=targeting['configuration'],expected=[],rejected=True))
    menu_world=copy.deepcopy(player);menu_world['battle']['controls'].update(enabled=True,menu_enabled=True)
    confirm=dict(action='input.buttons',facts=dict(buttons=0x20))
    for name,dispatches,expected,menus in (
        ('original_attack_menu_before_input',[],[dict(path=['battle','controls','menu'],value=1),dict(path=['battle','selected_target'],value=3),dict(path=['battle','remaining_ap'],value=3)],1),
        ('attack_menu_confirm_only_starts_approach',[confirm],[dict(path=['battle','controls','menu'],value=5),dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','player_request'],value=0),dict(path=['battle','formation_committed'],value=False),dict(path=['battle','action_queue','program'],value='player.approach')],2),
        ('held_menu_confirm_does_not_attack',[confirm,dict(action='test.play_current'),confirm],[dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','player_request'],value=0)],2),
        ('new_press_after_approach_commits_ap',[confirm,dict(action='test.play_current'),dict(action='input.buttons',facts=dict(buttons=0)),dict(action='input.buttons',facts=dict(buttons=0x80))],[dict(path=['battle','remaining_ap'],value=2),dict(path=['battle','player_request'],value=1),dict(path=['battle_slots','0','current_target'],value=3)],2),
    ):cases.append(dict(name=name,catalog_id='normal',world=copy.deepcopy(menu_world),action='battle.start',dispatches=dispatches,actions=actions,configuration=program['configuration'],expected=expected,expected_command_counts={'battle.menu':menus,'camera.fit':1},expected_command_args={'camera.fit':dict(actors={'0':0,'1':3},response=.125,reference_size=[320,224])}))
    cases.append(dict(name='cancel_unused_selection_restores_ring_without_turn_completion',catalog_id='normal',world=copy.deepcopy(menu_world),action='battle.start',dispatches=[confirm,dict(action='test.play_current'),dict(action='input.buttons',facts=dict(buttons=0)),dict(action='input.buttons',facts=dict(buttons=0x40))],actions=actions,configuration=program['configuration'],expected=[dict(path=['battle','phase'],value='player'),dict(path=['battle','controls','menu'],value=1),dict(path=['battle','remaining_ap'],value=3),dict(path=['battle','cycle','turn_completed'],value=0),dict(path=['battle','action_queue','sequence_requested'],value=1),dict(path=['battle','target_markers','mask'],value=8)]))
    cases.append(dict(name='defend_removes_target_feedback',catalog_id='normal',world=copy.deepcopy(menu_world),action='battle.start',dispatches=[dict(action='input.buttons',facts=dict(buttons=0x8000)),dict(action='input.buttons',facts=dict(buttons=0)),confirm],actions=actions,configuration=program['configuration'],expected=[dict(path=['battle','phase'],value='waiting'),dict(path=['battle','target_markers','mask'],value=0)]))
    locked_navigation=copy.deepcopy(menu_world);locked_navigation['battle'].update(phase='player',active_slot=0,remaining_ap=2,formation_committed=True,selected_target=3,attack_target=3);locked_navigation['battle']['cycle']['turn_requested']=1;locked_navigation['battle']['controls'].update(menu=5,ready=True,turn_seen=1)
    cases.append(dict(name='used_ap_locks_target_navigation',catalog_id='normal',world=locked_navigation,action='input.buttons',facts=dict(buttons=0x2000),actions=actions,configuration=program['configuration'],expected=[dict(path=['battle','selected_target'],value=3),dict(path=['battle','target_navigation','requested'],value=0)]))
    targeting['actions']['test.menu']=dict()
    for previous_hidden in (False,True):
        initial=copy.deepcopy(targeting['initial_world']);initial['random_seed']=0;initial['battle'].update(phase='player',active_slot=0,remaining_ap=3);initial['battle']['cycle']['turn_requested']=1;initial['battle']['controls'].update(enabled=True,menu_enabled=True);initial['battle_slots']['0']['current_target']=3
        for target in (3,4,5):initial['battle_slots'][str(target)].update(row=initial['battle_slots']['0']['row'],hp=20 if target==3 else 1 if target==4 else 9,status7c=0,hidden=target==3 and previous_hidden)
        cases.append(dict(name=f'menu_remembers_valid_previous_target_{previous_hidden}',catalog_id='targeting',world=initial,action='test.menu',actions=targeting['actions'],configuration=targeting['configuration'],expected=[dict(path=['battle','target_priority','default'],value=4),dict(path=['battle','selected_target'],value=4 if previous_hidden else 3),dict(path=['battle','controls','menu'],value=1)]))
    for status,disabled,menu in ((0,0x40,4),(2,0,2)):
        initial=copy.deepcopy(menu_world);initial['battle_slots']['0'].update(status7c=status,commands_enabled=disabled);initial['battle'].update(phase='player',active_slot=0);initial['battle']['cycle']['turn_requested']=1
        menu_actions=dict(actions,**{'test.menu':dict()})
        cases.append(dict(name=f'menu_source_initial_selection_{menu}',catalog_id='normal',world=initial,action='test.menu',actions=menu_actions,configuration=program['configuration'],expected=[dict(path=['battle','controls','menu'],value=menu)]))
    sequence=BattleRulesCompiler.action_sequence((3,));own=['battle','action_queue']
    queue_world=copy.deepcopy(sequence['initial_world']);queue_world.update(presentation=dict(actor_tick=0),battle_ai=dict(ready_slot=3,ready_program='turn',end_turn_slot=-1,plan_length=2,plan={'0':dict(kind='delay',delay=2),'1':dict(kind='attack',damage_record=3,animation=31,target_mask=1)}));queue_world['battle'].update(phase='enemy',cycle=dict(turn_slot=3,turn_requested=1,turn_completed=0));queue_world['battle']['action_queue'].update(sequence_requested=1,expected_actor='3',expected_program='turn')
    queue_actions={'test.start':dict(),'test.calculate':dict(effects=[dict(op='copy',path=own+['plan_completed'],value_path=own+['plan_requested'])]),'test.played':dict(effects=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])]),'test.tick':dict(effects=[dict(op='copy',path=['presentation','actor_tick'],scope='facts',value_path=['actor_tick'])]),'test.change_source':dict(effects=[dict(op='set',path=['battle_ai','plan','0','delay'],value=99)])}
    queue_actions['test.end_turn']=dict(effects=[dict(op='set',path=['battle','phase'],value='player_end'),dict(op='set',path=own+['expected_program'],value='end_turn'),dict(op='add',path=own+['sequence_requested'],value=1),dict(op='set',path=['battle_ai','end_turn_slot'],value=3)])
    end_turn=dict(id='test.end_turn',auto_start=True,repeatable=True,when=dict(path=['battle_ai','end_turn_slot'],value=3),entry='done',nodes={'done':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['battle_ai','plan'],value={'0':dict(kind='delay',delay=0)}),dict(op='set',path=['battle_ai','plan_length'],value=1),dict(op='set',path=['battle_ai','ready_slot'],value=3),dict(op='set',path=['battle_ai','ready_program'],value='end_turn'),dict(op='set',path=['battle_ai','end_turn_slot'],value=-1)],end='complete')])})
    first=[dict(action='test.change_source'),dict(action='test.calculate')];second=first+[dict(action='test.tick',facts=dict(actor_tick=tick)) for tick in (1,2,3)];own_end=second+[dict(action='test.played')];end=own_end+[dict(action='test.end_turn')];last=end+[dict(action='test.calculate')]
    for name,dispatches,expected,hold in (
        ('plan_snapshot_precedes_calculation',[dict(action='test.change_source')],[dict(path=own+['actions','0','delay'],value=2),dict(path=own+['plan_requested'],value=1),dict(path=own+['requested'],value=0)],0),
        ('delay_preserves_two_updates',first+[dict(action='test.tick',facts=dict(actor_tick=tick)) for tick in (1,2)],[dict(path=own+['requested'],value=1),dict(path=own+['completed'],value=0),dict(path=own+['deadline'],value=3)],0),
        ('attack_waits_for_playback',second,[dict(path=own+['requested'],value=2),dict(path=own+['completed'],value=1),dict(path=own+['action','kind'],value='attack'),dict(path=['battle','cycle','turn_completed'],value=0)],0),
        ('own_enemy_turn_does_not_request_end_turn',own_end,[dict(path=own+['sequence_completed'],value=1),dict(path=['battle_ai','end_turn_slot'],value=-1),dict(path=own+['program'],value='turn')],0),
        ('post_player_turn_waits_for_calculation',end,[dict(path=own+['program'],value='end_turn'),dict(path=own+['plan_requested'],value=2),dict(path=own+['plan_completed'],value=1),dict(path=own+['requested'],value=2)],0),
        ('zero_delay_needs_next_actor_update',last,[dict(path=own+['requested'],value=3),dict(path=own+['completed'],value=2),dict(path=own+['deadline'],value=4),dict(path=['battle','cycle','turn_completed'],value=0)],0),
        ('paused_actor_clock_holds_delay',last,[dict(path=own+['completed'],value=2),dict(path=['battle','cycle','turn_completed'],value=0)],100),
        ('explicit_post_player_program_completes_sequence',last+[dict(action='test.tick',facts=dict(actor_tick=4))],[dict(path=own+['completed'],value=3),dict(path=own+['sequence_completed'],value=2)],0),
    ):
        cases.append(dict(name=name,catalog_id='sequence',action='test.start',actions=queue_actions,world=copy.deepcopy(queue_world),dispatches=dispatches,ticks=hold,expected=expected,configuration=dict(transition_budget=4096)))
    named_world=copy.deepcopy(queue_world)
    named_world['battle_ai'].update(plan_length=3,plan={'0':dict(kind='show_name',name=10),'1':dict(kind='hide_name',name=0),'2':dict(kind='attack',damage_record=1,animation=30,target_mask=1)})
    for name,dispatches,expected in (
        ('name_show_waits_for_source_update',[dict(action='test.calculate')],[dict(path=own+['requested'],value=1),dict(path=own+['completed'],value=0),dict(path=own+['name_next'],value=2),dict(path=own+['name_slot'],value=1)]),
        ('name_hide_waits_for_source_update',[dict(action='test.calculate'),dict(action='test.tick',facts=dict(actor_tick=1))],[dict(path=own+['requested'],value=2),dict(path=own+['completed'],value=1),dict(path=own+['name_slot'],value=1)]),
        ('name_operations_reach_following_attack',[dict(action='test.calculate'),dict(action='test.tick',facts=dict(actor_tick=1)),dict(action='test.tick',facts=dict(actor_tick=2))],[dict(path=own+['requested'],value=3),dict(path=own+['completed'],value=2),dict(path=own+['action','kind'],value='attack')]),
        ('name_slots_retire_with_turn',[dict(action='test.calculate'),dict(action='test.tick',facts=dict(actor_tick=1)),dict(action='test.tick',facts=dict(actor_tick=2)),dict(action='test.played')],[dict(path=own+['sequence_completed'],value=1),dict(path=own+['name_next'],value=1)]),
    ):
        cases.append(dict(name=name,catalog_id='sequence',action='test.start',actions=queue_actions,world=copy.deepcopy(named_world),dispatches=dispatches,expected=expected,configuration=dict(transition_budget=4096)))
    deaths_world=copy.deepcopy(targeting['initial_world']);deaths_world['random_seed']=0;deaths_world['presentation']['effects_active']=0
    deaths_world['battle']['action_queue'].update(sequence_requested=1,sequence_completed=0)
    for slot in (3,5):deaths_world['battle_slots'][str(slot)].update(hp=0,status7c=0x8000)
    death_actions={'test.deaths':dict(),'test.queue_done':dict(effects=[dict(op='set',path=['battle','action_queue','sequence_completed'],value=1)]),'test.effects_done':dict(effects=[dict(op='set',path=['presentation','effects_active'],value=0)])}
    for slot in (3,5):death_actions[f'test.death.{slot}']=dict(effects=[dict(op='copy',path=['battle','deaths','slots',str(slot),'completed'],value_path=['battle','deaths','slots',str(slot),'requested'])])
    queued=[dict(action='test.queue_done')]
    for name,dispatches,expected in (
        ('death_waits_for_queued_hits',[],[dict(path=['battle','deaths','requested'],value=0)]),
        ('death_batch_launches_all_bodies',queued,[dict(path=['battle','deaths','requested'],value=1),dict(path=['battle','deaths','completed'],value=0),dict(path=['battle','deaths','slots','3','requested'],value=1),dict(path=['battle','deaths','slots','5','requested'],value=1),dict(path=['battle','deaths','slots','4','requested'],value=0)]),
        ('death_batch_waits_for_last_body',queued+[dict(action='test.death.3')],[dict(path=['battle','deaths','completed'],value=0)]),
        ('death_batch_retires_once',queued+[dict(action='test.death.3'),dict(action='test.death.5'),dict(action='test.deaths')],[dict(path=['battle','deaths','requested'],value=1),dict(path=['battle','deaths','completed'],value=1)]),
    ):
        cases.append(dict(name=name,catalog_id='deaths',action='test.deaths',world=copy.deepcopy(deaths_world),actions=death_actions,dispatches=dispatches,expected=expected,configuration=dict(transition_budget=4096)))
    returning_deaths=copy.deepcopy(deaths_world);returning_deaths['battle']['action_queue']['action']=dict(kind='return')
    cases.append(dict(name='death_batch_precedes_return_home',catalog_id='deaths',action='test.deaths',world=returning_deaths,actions=death_actions,expected=[dict(path=['battle','deaths','requested'],value=1),dict(path=['battle','action_queue','sequence_completed'],value=0)],configuration=dict(transition_budget=4096)))
    busy_deaths=copy.deepcopy(deaths_world);busy_deaths['battle']['action_queue']['sequence_completed']=1;busy_deaths['presentation']['effects_active']=2
    cases.append(dict(name='death_waits_for_hit_effect_cleanup',catalog_id='deaths',action='test.deaths',world=busy_deaths,actions=death_actions,expected=[dict(path=['battle','deaths','requested'],value=0)],configuration=dict(transition_budget=4096)))
    cases.append(dict(name='death_starts_after_hit_effect_cleanup',catalog_id='deaths',action='test.deaths',world=copy.deepcopy(busy_deaths),actions=death_actions,dispatches=[dict(action='test.effects_done')],expected=[dict(path=['battle','deaths','requested'],value=1)],configuration=dict(transition_budget=4096)))
    # Queue preparation is compared to the bounded retail arithmetic handlers,
    # including changed HP seen by later attacks and per-target RNG order.
    templates=[]
    for target in (0,1):
        for record_id in (1,9):
            record=common[record_id*40:(record_id+1)*40]
            core=(BattleRulesCompiler.physical if record_id==1 else BattleRulesCompiler.drain)(record,3,target,record_id)
            core['on_end']=[dict(op='copy',path=['battle','calculation_completed'],value_path=['battle','attack_request'])]
            templates.extend((core,BattleRulesCompiler.post_attack(record,3,target,record_id)))
    templates+=BattleRulesCompiler.damage_application()['catalog']
    calculation=BattleRulesCompiler.action_plan_calculation(templates,(3,),(0,1))
    for seed in (0,1,17):
        for label,plans,alterations in (
            ('successive_hits',[(1,1),(1,1)],{}),
            ('multitarget_then_drain',[(1,3),(9,1)],{}),
            ('drain_then_hit',[(9,1),(1,1)],{}),
            ('drain_miss',[(9,3)],{'3':dict(special_accuracy=0)}),
            ('reflection',[(1,3),(1,1)],{'0':dict(status32=0x20),'1':dict(status32=0x20)}),
            ('lethal_first_hit',[(1,1),(1,1)],{'0':dict(hp=1)}),
        ):
            initial=battle_world();initial['random_seed']=seed
            initial['battle'].update(copy.deepcopy(calculation['initial_world']['battle']))
            initial['battle'].update(attack_request=0,attack_completed=0,calculation_completed=0)
            for slot,values in alterations.items():initial['battle_slots'][slot].update(values)
            queue=dict(actor='3',plan_requested=1,plan_completed=0,length=len(plans),actions={str(i):dict(kind='attack',damage_record=record,target_mask=mask) for i,(record,mask) in enumerate(plans)})
            initial['battle']['action_queue']=queue
            expected=copy.deepcopy(initial);assertions=[]
            for index,(record_id,mask) in enumerate(plans):
                record=common[record_id*40:(record_id+1)*40]
                for slot in range(11):
                    for field in ('hp','ep','status7c'):assertions.append(dict(path=['battle','action_queue','actions',str(index),'before',str(slot),field],value=expected['battle_slots'][str(slot)][field]))
                aggregate={str(slot):dict(type=-1,amount=0) for slot in range(11)}
                for target in (0,1):
                    if not mask&(1<<target):continue
                    if record_id==1:expected=retail_physical(overlay,record,expected,3,target,post=True)
                    else:expected['random_seed'],expected['battle']['damage']=retail_drain(overlay,record,expected,3,target)
                    for slot,row in expected['battle']['damage'].items():
                        if row['type']!=-1:aggregate[slot]=copy.deepcopy(row)
                expected['battle']['damage']=aggregate;expected=apply_reference(expected)
                for slot in range(11):
                    for field in ('hp','ep','status7c'):assertions.append(dict(path=['battle','action_queue','actions',str(index),'after',str(slot),field],value=expected['battle_slots'][str(slot)][field]))
                    for field,value in aggregate[str(slot)].items():assertions.append(dict(path=['battle','action_queue','actions',str(index),'damage',str(slot),field],value=value))
            for slot in range(11):
                for field in ('hp','ep','status7c','status80','commands_enabled','kill_tracker'):assertions.append(dict(path=['battle_slots',str(slot),field],value=expected['battle_slots'][str(slot)][field]))
            assertions.extend((dict(path=['random_seed'],value=expected['random_seed']),dict(path=['battle','action_queue','plan_completed'],value=1),dict(path=['battle','inline_calculation'],value=False)))
            cases.append(dict(name=f'prepared_{label}_{seed}',catalog_id='calculation',action='field.test',actions={'field.test':dict()},configuration=dict(transition_budget=32768),world=initial,expected=assertions))
    for actor,character in ((0,0),(1,2)):
        for records in [(record,) for record in range(7)]+[(0,1,2)]:
            for seed in (0,17,99):
                initial=copy.deepcopy(paired['initial_world']);initial['random_seed']=seed
                plan={str(index):dict(kind='attack',damage_record=record,animation=record,target_mask=8) for index,record in enumerate(records)}
                initial['battle']['player_plan']=dict(actions=plan,length=len(plan))
                initial['battle']['action_queue'].update(expected_actor=str(actor),expected_program='player.attack',sequence_requested=1)
                expected=copy.deepcopy(initial);assertions=[]
                for index,record_id in enumerate(records):
                    for slot in range(11):
                        for field in ('hp','ep','status7c'):assertions.append(dict(path=['battle','action_queue','actions',str(index),'before',str(slot),field],value=expected['battle_slots'][str(slot)][field]))
                    record=party_records[character][record_id*40:(record_id+1)*40]
                    expected=apply_reference(retail_physical(overlay,record,expected,actor,3,post=True))
                    for slot in range(11):
                        for field in ('hp','ep','status7c'):assertions.append(dict(path=['battle','action_queue','actions',str(index),'after',str(slot),field],value=expected['battle_slots'][str(slot)][field]))
                        for field,value in expected['battle']['damage'][str(slot)].items():assertions.append(dict(path=['battle','action_queue','actions',str(index),'damage',str(slot),field],value=value))
                for slot in range(11):
                    for field in ('hp','ep','status7c','status80','commands_enabled','kill_tracker'):assertions.append(dict(path=['battle_slots',str(slot),field],value=expected['battle_slots'][str(slot)][field]))
                assertions.extend((dict(path=['random_seed'],value=expected['random_seed']),dict(path=['battle','action_queue','plan_completed'],value=1),dict(path=['battle','action_queue','actor'],value=str(actor)),dict(path=['battle','action_queue','requested'],value=1),dict(path=['battle','action_queue','completed'],value=0)))
                cases.append(dict(name=f'player_prepared_{character}_{records}_{seed}',catalog_id='paired',action='field.test',actions={'field.test':dict()},configuration=paired['configuration'],world=initial,expected=assertions))
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_PC
    actions['field.test']=dict()
    for owner,target_slot,offset in ((3,0,8),(0,3,0)):
        for origin,target in ((0,0),(0,1),(1,0),(1,1)):
            for mask in ((0,) if origin==target else (0,1,5,15)):
                for member in ((0,4) if owner>=3 else (0,2)):
                    for delay in (0,1):
                        initial=copy.deepcopy(program['initial_world']);initial.update(random_seed=0)
                        actor=initial['battle_slots'][str(owner)];actor.update(row=origin,member=member,home=copy.deepcopy(initial['battle_layout']['positions'][str(origin)][member+(3 if owner>=3 else 0)]))
                        initial['battle_slots'][str(target_slot)]['row']=target
                        for row in initial['battle_formations'].values():row.update(count=0,member_mask=0)
                        initial['battle_formations'][str(origin+offset)]=dict(count=1,member_mask=1<<member)
                        if origin!=target:initial['battle_formations'][str(target+offset)]=dict(count=mask.bit_count(),member_mask=mask)
                        queue=initial['battle']['action_queue'];queue.update(actor=str(owner),plan_requested=1,length=1,actions={'0':dict(kind='approach' if owner>=3 else 'relocate',target_mask=1<<target_slot,delay=delay)})
                        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
                        cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x100000,route_config);cpu.mem_write(0xd3364,struct.pack('<I',0x80100000))
                        for slot in range(11):
                            stats=initial['battle_slots'][str(slot)];base=0xc3eb0+slot*0x1c
                            cpu.mem_write(base+4,bytes([stats['row'],stats['member']]));home=stats.get('home',dict(x=0,z=0));cpu.mem_write(base+0xe,struct.pack('<2h',round(home['x']*64),round(home['z']*64)))
                        for row,values in initial['battle_formations'].items():cpu.mem_write(0xd301c+int(row)*4,bytes([values['count'],values['member_mask']]))
                        if delay!=1:
                            cpu.reg_write(UC_MIPS_REG_A0,owner);cpu.reg_write(UC_MIPS_REG_A1,target_slot);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                            cpu.emu_start(0x80087edc,0x801ff000,count=5000)
                            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                        new_row,new_member=cpu.mem_read(0xc3eb0+owner*0x1c+4,2);home_x,home_z=struct.unpack('<2h',cpu.mem_read(0xc3eb0+owner*0x1c+0xe,4))
                        assertions=[dict(path=['battle_slots',str(owner),'row'],value=new_row),dict(path=['battle_slots',str(owner),'member'],value=new_member),dict(path=['battle_slots',str(owner),'home','x'],value=home_x/64),dict(path=['battle_slots',str(owner),'home','z'],value=home_z/64),dict(path=['battle','action_queue','actions','0','home','x'],value=home_x/64),dict(path=['battle','action_queue','actions','0','start_home','x'],value=actor['home']['x']),dict(path=['battle','action_queue','plan_completed'],value=1)]
                        for row in range(32):
                            count,bits=cpu.mem_read(0xd301c+row*4,2)
                            assertions.extend((dict(path=['battle_formations',str(row),'count'],value=count),dict(path=['battle_formations',str(row),'member_mask'],value=bits)))
                        for index,waypoint in enumerate(initial['battle_layout']['routes'][str(origin)][str(target)]):
                            assertions.append(dict(path=['battle','action_queue','actions','0','route',str(index),'animation'],value=waypoint['animation']))
                            for axis in ('x','y','z'):assertions.append(dict(path=['battle','action_queue','actions','0','route',str(index),'position',axis],value=waypoint['position'][axis]))
                        cases.append(dict(name=f'approach_rows_{owner}_{origin}_{target}_{mask}_{member}_{delay}',catalog_id='normal',action='field.test',actions=actions,world=initial,configuration=program['configuration'],expected=assertions))
    with tempfile.TemporaryDirectory(prefix='xeno-turn-cycle-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=dict(normal=program['catalog'],paired=paired['catalog'],targeting=targeting['catalog'],sequence=sequence['catalog']+[end_turn],deaths=[flow for flow in targeting['catalog'] if flow['id']=='battle.deaths'],calculation=calculation['catalog']),cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
    print(f'XENO_BATTLE_TURN_CYCLE_PASS cases={len(cases)} native_scheduler=1 action_handshakes=1 queue_snapshot=1 end_turn=1 actor_delay=1 source_timers=1 explicit_playback_boundary=1 retail_prepared_results=1 retail_row_changes=1 shared_player_queue=1 player_ap=1 retail_ap_stock=1 cancel_return=1 enemy_contexts=1 victory=1 defeat=1')


if __name__=='__main__':main()
