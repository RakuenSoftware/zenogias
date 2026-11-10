"""Compare native Result award preparation with bounded owned-disc MIPS routines.

This checks totals, reward eligibility and Physical/Ether gain preparation.
It checks level growth and raw drop rolls too. Ability unlocks, inventory
commit, Result UI and campaign return remain separate integration boundaries.
"""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.battle_enemy import BattleEnemyCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_V0,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_PC,UC_MIPS_REG_LO,UC_MIPS_REG_HI,UC_MIPS_REG_V1,UC_MIPS_REG_S3


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        result=disc.file(disc.dirs[16]+2)
        assert hashlib.sha256(result+bytes(26624-len(result))).hexdigest()=='c0ae90d4db9f81edfe4b856ac234308614c12dd3a9dd7212be92cb4c5b9d14e8'
        battle=unpack(disc.file(disc.dirs[1]+14))
        growth=unpack(RigAssetImporter.parts(disc.file(disc.dirs[18]))[0])
        campaign=disc.initial_campaign_state()
        normal=BattleRulesCompiler.from_disc(disc,15,0,character_library=(0,2))
        volume=disc.read(16,2048);directory=disc.read(struct.unpack_from('<I',volume,158)[0],struct.unpack_from('<I',volume,166)[0]);cursor=0;executable=None
        while cursor<len(directory) and directory[cursor]:
            record=directory[cursor:cursor+directory[cursor]];cursor+=record[0]
            if record[33:33+record[32]].startswith(b'SLUS_006.64'):
                executable=disc.read(struct.unpack_from('<I',record,2)[0],struct.unpack_from('<I',record,10)[0])
        assert executable is not None and hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
    program=BattleRulesCompiler.result_awards();cases=[]
    for index in range(160):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        cpu.mem_write(0x1de000,result);cpu.mem_write(0x6faf0,battle)
        state=copy.deepcopy(program['initial_world']);state['battle']['phase']='victory';state['gold']=9999980 if index%5==0 else 123
        slots={str(slot):dict(filled=False,character=slot,status7c=0,status32=0,reward_excluded=False,reward_visual_excluded=False,exp_reward=0,gold_reward=0,physical_exp_weight=0,ether_exp_weight=0) for slot in range(11)}
        state['battle_slots']=slots
        awards=state['battle']['results'];awards['quarter_step']=(0,1,2,3,4,-1)[index%6];awards['standard_progression']=bool(index%2)
        for slot in range(3):slots[str(slot)].update(filled=slot<(index%3)+1,character=(0,2,1)[slot],status7c=0x8000 if index%7==0 and slot==1 else 0,status32=(0,0x1000,0x2000,0x3000)[(index+slot)%4],physical_exp_weight=(0,1,2,7)[(index+slot)%4],ether_exp_weight=(0,1,3)[(index+slot)%3])
        for slot in range(3,11):
            enemy=slots[str(slot)];enemy.update(filled=(index+slot)%4!=0,status7c=0x8000 if (index+slot)%5 else 0,reward_excluded=(index+slot)%9==0,reward_visual_excluded=(index+slot)%11==0,exp_reward=(index*17+slot*3)%401,gold_reward=slot*3)
            base=0xccce8+slot*0x170
            cpu.mem_write(0xd2dcc+slot,bytes([enemy['filled']]))
            cpu.mem_write(0xc3eb7+slot*0x1c,bytes([enemy['reward_visual_excluded']]))
            cpu.mem_write(0xc3d1b+(slot-3)*4,bytes([enemy['reward_excluded']]))
            cpu.mem_write(base+0x7c,struct.pack('<H',enemy['status7c']));cpu.mem_write(base+0x14c,struct.pack('<I',enemy['exp_reward']));cpu.mem_write(base+0x156,struct.pack('<H',enemy['gold_reward']))
        cpu.mem_write(0x6ef58,struct.pack('<I',state['gold']))
        # Keep the retail aggregation/bitmask/cap instructions; omit only
        # animation settling, progression and rendering, tested separately.
        def boundary(machine,address,size,context):
            machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        for address in (0x800bcd98,0x801e2794,0x801e1fb8):cpu.hook_add(UC_HOOK_CODE,boundary,begin=address,end=address)
        cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801e2280,0x801ff000,count=8000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        exp=struct.unpack('<I',cpu.mem_read(0xd2c84,4))[0];mask=struct.unpack('<H',cpu.mem_read(0xd2c9c,2))[0];gold_after=struct.unpack('<I',cpu.mem_read(0x6ef58,4))[0]
        checks=[dict(path=['battle','results',key],value=value) for key,value in dict(ready=True,exp=exp,enemy_mask=mask,gold_after=gold_after).items()]
        active={actor['character']:slot for slot in range(3) if (actor:=slots[str(slot)])['filled']};survivors=sum(not slots[str(slot)]['status7c']&0xc000 for slot in active.values());adjusted=(exp-exp//4*awards['quarter_step'])&0xffffffff
        for character in range(11):
            slot=active.get(character);terminal=slot is not None and slots[str(slot)]['status7c']&0xc000
            if terminal:gains=(0,0)
            else:
                share=adjusted//survivors if slot is not None else adjusted//3
                cpu.mem_write(0x1e44c4,struct.pack('<I',0x80100000));cpu.mem_write(0x1e44c8,struct.pack('<I',0x80110000));cpu.mem_write(0x1e44ec,struct.pack('<I',0x80120000))
                cpu.mem_write(0x1022b6,struct.pack('<H',0x8000 if awards['standard_progression'] else 0))
                if slot is not None:
                    actor=slots[str(slot)];cpu.mem_write(0x110000+slot*0x170+0x158,bytes([actor['physical_exp_weight'],actor['ether_exp_weight']]));cpu.mem_write(0x120032,struct.pack('<H',actor['status32']))
                cpu.reg_write(UC_MIPS_REG_A0,share);cpu.reg_write(UC_MIPS_REG_A1,slot if slot is not None else 255);cpu.reg_write(UC_MIPS_REG_A2,0 if slot is not None else 1);cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                cpu.emu_start(0x801e2eb0,0x801ff000,count=2000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                gains=struct.unpack('<2I',cpu.mem_read(0x1e44f0,8))
            checks += [dict(path=['battle','results','gains',str(character),track],value=value) for track,value in zip(('physical','ether'),gains)]
        checks += [dict(path=['gold'],value=state['gold'])]
        cases.append(dict(name=f'retail_result_{index}',catalog_id='awards',world=state,action='battle.prepare_results',actions=program['actions'],expected=checks))
    for code,cancelled,mode in ((0x40,False,0),(0x81,False,0),(0x21,False,0),(1,True,0),(1,False,3)):
        state=copy.deepcopy(cases[0]['world']);state['battle']['results'].update(result_code=code,cancelled=cancelled,exit_mode=mode)
        cases.append(dict(name=f'reward_exempt_{code}_{cancelled}_{mode}',catalog_id='awards',world=state,action='battle.prepare_results',actions=program['actions'],expected=[dict(path=['battle','results',key],value=value) for key,value in dict(ready=True,exp=0,gold=0,enemy_mask=0).items()]))
    levels=BattleRulesCompiler.result_levels(growth)
    for index in range(96):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x1de000,result)
        state=copy.deepcopy(program['initial_world']);state['battle']['results'].update(copy.deepcopy(levels['initial_world']['battle']['results']));state['actors']=copy.deepcopy(campaign['character_stats']);state['random_seed']=index*1234567
        own=state['battle']['results'];own['ready']=True;own['standard_progression']=bool(index%2)
        character=index%11;actor=state['actors'][str(character)];physical=(1,2,10,30,98,99,100,120)[index%8];ether=(1,4,98,99,100,120)[index%6]
        if index>=64:physical=(1,2,3,8)[index%4];ether=(1,3,8,10)[index%4]
        actor.update(level=physical,ether_level=ether,physical_exp_remaining=1+index%7,ether_exp_remaining=1+index%5)
        physical_gain=(0,1,2,17,31,100,401,1400)[index%8];ether_gain=(0,3,1,90,300,1400)[index%6]
        if index>=64:physical_gain=(1000,10000,50000)[index%3];ether_gain=(1000,10000,50000)[(index+1)%3]
        own['gains'][str(character)].update(physical=physical_gain,ether=ether_gain,eligible=True)
        record=bytearray(0xa4)
        for field,(offset,encoding) in XenogearsDisc.CHARACTER_STATS.items():struct.pack_into('<'+encoding,record,offset,actor[field])
        cpu.mem_write(0x120000,bytes(record));cpu.mem_write(0x130000,growth)
        cpu.mem_write(0x1e44c4,struct.pack('<I',0x80100000));cpu.mem_write(0x1e44ec,struct.pack('<I',0x80120000));cpu.mem_write(0x1e44e8,struct.pack('<I',0x80130000));cpu.mem_write(0x1e44f0,struct.pack('<2I',physical_gain,ether_gain))
        cpu.mem_write(0x1022b6,struct.pack('<H',0x8000 if own['standard_progression'] else 0));cpu.mem_write(0x5a1fc,struct.pack('<I',state['random_seed']))
        cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        # Unicorn's MIPS backend returns the dividend on div-by-zero,
        # unlike R3000A. Supply only that architectural corner; all ordinary
        # divisions and the resident PS1 RNG execute unchanged.
        def ps1_division_zero(machine,address,size,context):
            if machine.reg_read(UC_MIPS_REG_V1)==0:
                numerator=machine.reg_read(UC_MIPS_REG_A1)
                machine.reg_write(UC_MIPS_REG_LO,1 if numerator&0x80000000 else 0xffffffff)
                machine.reg_write(UC_MIPS_REG_HI,numerator)
                machine.reg_write(UC_MIPS_REG_PC,address+4)
        cpu.hook_add(UC_HOOK_CODE,ps1_division_zero,begin=0x801e398c,end=0x801e398c)
        cpu.emu_start(0x801e308c,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        checks=[dict(path=['battle','results','levels_applied'],value=True),dict(path=['random_seed'],value=struct.unpack('<I',cpu.mem_read(0x5a1fc,4))[0])]
        for field in ('physical_exp','ether_exp','physical_exp_remaining','ether_exp_remaining','level','ether_level','max_hp','max_ep','attack','defence','hit','evade','ether','ether_defence','hp','ep'):
            offset,encoding=XenogearsDisc.CHARACTER_STATS[field];expected=struct.unpack('<'+encoding,cpu.mem_read(0x120000+offset,struct.calcsize('<'+encoding)))[0]
            checks.append(dict(path=['actors',str(character),field],value=expected))
        cases.append(dict(name=f'retail_level_growth_{index}',catalog_id='levels',world=state,action='battle.apply_result_levels',actions=levels['actions'],expected=checks,configuration=dict(transition_budget=32768)))
    drops=BattleRulesCompiler.result_drops()
    for index in range(48):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x1de000,result)
        state=copy.deepcopy(program['initial_world']);state['battle']['results'].update(copy.deepcopy(drops['initial_world']['battle']['results']));state['battle_slots']=copy.deepcopy(cases[index]['world']['battle_slots']);state['random_seed']=index*987654
        own=state['battle']['results'];own.update(levels_applied=True,survivors=1,enemy_mask=(index*37)&255)
        slots=state['battle_slots'];slots['1']['status32']=0x800 if index%3==0 else 0
        cpu.mem_write(0x1e44c8,struct.pack('<I',0x80110000));cpu.mem_write(0x115fb4,struct.pack('<H',own['enemy_mask']));cpu.mem_write(0x5a1fc,struct.pack('<I',state['random_seed']))
        for slot in range(3):cpu.mem_write(0x110000+slot*0x170+0x32,struct.pack('<H',slots[str(slot)]['status32']))
        for slot in range(3,11):
            actor=slots[str(slot)]
            for priority,shift in (('primary',0),('secondary',1)):
                for field,offset,value in (('chance',0x150,(index*13+slot*11+shift)%101),('item',0x152,(slot*3+shift)%49),('class',0x154,(index+slot+shift)%5)):
                    actor[priority+'_drop_'+field]=value;cpu.mem_write(0x110000+slot*0x170+offset+shift,bytes([value]))
        cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801e42c4,0x801ff000,count=15000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        checks=[dict(path=['battle','results','drops_ready'],value=True),dict(path=['random_seed'],value=struct.unpack('<I',cpu.mem_read(0x5a1fc,4))[0])]
        for lane in range(8):
            checks += [dict(path=['battle','results','drops',str(lane),'item'],value=cpu.mem_read(0x111014+lane,1)[0]),dict(path=['battle','results','drops',str(lane),'class'],value=cpu.mem_read(0x11100c+lane,1)[0])]
        cases.append(dict(name=f'retail_drop_rolls_{index}',catalog_id='drops',world=state,action='battle.prepare_result_drops',actions=drops['actions'],expected=checks))
    ap=BattleRulesCompiler.result_ap_levels(growth)
    for index in range(24):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x1de000,result)
        state=copy.deepcopy(program['initial_world']);state['battle']['results'].update(copy.deepcopy(ap['initial_world']['battle']['results']));state['actors']=copy.deepcopy(campaign['character_stats']);own=state['battle']['results'];own.update(levels_applied=True,advanced_deathblows=bool(index%2))
        cpu.mem_write(0x1e44c4,struct.pack('<I',0x80100000));cpu.mem_write(0x1e44e8,struct.pack('<I',0x80130000));cpu.mem_write(0x130000,growth);cpu.mem_write(0x6f8ea,struct.pack('<H',0x4000 if own['advanced_deathblows'] else 0))
        for character in range(11):
            actor=state['actors'][str(character)];actor.update(ap_per_turn=(index+character)%9,level=(0,4,5,10,20,49,50,70,99)[(index+character)%9])
            cpu.mem_write(0x100000+0x26c+character*0xa4+0x62,bytes([actor['level']]));cpu.mem_write(0x100000+0x16c0+character*0x20+0x17,bytes([actor['ap_per_turn']]))
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e403c,0x801ff000,count=4000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        checks=[dict(path=['battle','results','ap_levels_applied'],value=True)]
        for character in range(11):checks.append(dict(path=['actors',str(character),'ap_per_turn'],value=cpu.mem_read(0x100000+0x16c0+character*0x20+0x17,1)[0]))
        cases.append(dict(name=f'retail_ap_growth_{index}',catalog_id='ap',world=state,action='battle.apply_result_ap_levels',actions=ap['actions'],expected=checks))
    unlocks=BattleRulesCompiler.result_unlocks(growth,character_library=tuple(range(11)))
    for index in range(264):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x1de000,result)
        state=copy.deepcopy(program['initial_world']);state['battle']['results'].update(copy.deepcopy(unlocks['initial_world']['battle']['results']));own=state['battle']['results'];own.update(levels_applied=True,advanced_deathblows=bool(index%2))
        # Every character id of the dispatcher (801e3a78..801e3ba8); Chu-Chu's Gear 7 rebuild reads max HP and attack.
        character=index%11;slot=index%3;actor=copy.deepcopy(campaign['character_stats'][str(character)]);actor.update(character=character,filled=True,level=(1,4,10,20,40,60,99)[index%7],ether_level=99-index%50,status7c=0x8000 if index%13==0 else 0,max_hp=(35,999,6553,9999)[index//11%4],attack=(0,10,99,255)[index//7%4],gear_id=campaign['assigned_gears'][str(character)])
        for word in range(4):actor[f'abilities_{word}']=(0,0x8000,0xf000,0xffe0)[(index//2+word)%4]
        for proficiency in range(7):actor[f'proficiency_{proficiency}']=(0,100,999,65000)[(index//4+proficiency)%4]
        state['battle_slots']={str(i):(actor if i==slot else dict(filled=False,status7c=0x8000)) for i in range(3)}
        cpu.mem_write(0x1e44c4,struct.pack('<I',0x8006d634));cpu.mem_write(0x1e44c8,struct.pack('<I',0x80110000));cpu.mem_write(0x1e44e8,struct.pack('<I',0x80130000));cpu.mem_write(0x130000,growth);cpu.mem_write(0x6f8ea,struct.pack('<H',0x4000 if own['advanced_deathblows'] else 0))
        for member in range(3):cpu.mem_write(0x110000+member*0x170+0x7c,struct.pack('<H',0x8000))
        record=bytearray(0xa4)
        for field,(offset,encoding) in XenogearsDisc.CHARACTER_STATS.items():struct.pack_into('<'+encoding,record,offset,actor[field])
        cpu.mem_write(0x110000+slot*0x170,bytes(record));cpu.mem_write(0xccce8+slot*0x170,bytes(record));cpu.mem_write(0x6d634+0x26c+character*0xa4,bytes(record))
        for word in range(4):cpu.mem_write(0x6d634+0x16c0+character*0x20+word*2,struct.pack('<H',actor[f'abilities_{word}']))
        cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e3a18,0x801ff000,count=20000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e41b4,0x801ff000,count=2000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        checks=[dict(path=['battle','results','unlocks_applied'],value=True)]
        for word in range(4):checks.append(dict(path=['battle_slots',str(slot),f'abilities_{word}'],value=struct.unpack('<H',cpu.mem_read(0x6d634+0x16c0+character*0x20+word*2,2))[0]))
        gear=0x6d634+0x978+7*0xa4
        if character==7:checks += [dict(path=['battle_slots',str(slot),'gear.'+name],value=struct.unpack_from('<'+encoding,cpu.mem_read(gear+offset,4))[0]) for name,offset,encoding in (('max_hp',0x64,'I'),('engine_output',0x3c,'B'),('armour',0x70,'H'),('ether_defence',0x72,'H'))]
        checks += [dict(path=['battle','results','unlocks',str(slot),'physical'],value=cpu.mem_read(0x11101c+slot,1)[0]),dict(path=['battle','results','unlocks',str(slot),'ether'],value=cpu.mem_read(0x11101f+slot,1)[0])]
        cases.append(dict(name=f'retail_ability_unlocks_{index}',catalog_id='unlocks',world=state,action='battle.apply_result_unlocks',actions=unlocks['actions'],expected=checks))
    for index in range(72):
        actor=index%3;record=index%9;state=dict(battle_slots={str(actor):dict(learning_rate=(0,1,255)[index//3%3],learning_modifier=(0,7,255)[index//9%3],**{f'proficiency_{i}':(0,64999,65000,65535)[index%4] for i in range(7)})},battle=dict(action_calculation=dict(action=dict(damage_record=record))))
        # Exercise the public command boundary rather than extracting an
        # internal graph node. An empty target mask isolates source training
        # arithmetic while retaining the normal plan/application pipeline.
        stats=state['battle_slots'][str(actor)]
        state=copy.deepcopy(normal['initial_world']);state['battle_slots'][str(actor)].update(stats)
        state['battle']['action_queue'].update(actor=str(actor),plan_requested=1,plan_completed=0,length=1,actions={'0':dict(kind='attack',damage_record=record,target_mask=0)})
        catalog=[dict(id='training',auto_start=True,entry='resolve',nodes=dict(resolve=dict(transitions=[dict(automatic=True,effects=[dict(op='combat',path=['battle'],command='xenogears.plan.calculate',arguments=dict(actor=actor,targets=[],profiles={'*':{str(record):{}}}))],end='complete')])))]
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,battle)
        cpu.mem_write(0xc34b0,struct.pack('<I',0x80110000));cpu.mem_write(0x115fc2,bytes([record]));cpu.mem_write(0xc3e04,bytes([actor]));cpu.mem_write(0xc3e00,struct.pack('<I',0x80110000+actor*0x170))
        stats=state['battle_slots'][str(actor)]
        cpu.mem_write(0x110000+actor*0x170+0x55,bytes([stats['learning_rate']]));cpu.mem_write(0x110000+actor*0x170+0xa1,bytes([stats['learning_modifier']]))
        for proficiency in range(7):cpu.mem_write(0x110000+actor*0x170+0x90+proficiency*2,struct.pack('<H',stats[f'proficiency_{proficiency}']))
        cpu.emu_start(0x8009465c,0x800946d0,count=100);assert cpu.reg_read(UC_MIPS_REG_PC) in (0x800946cc,0x800946d0),(index,hex(cpu.reg_read(UC_MIPS_REG_PC)))
        checks=[dict(path=['battle_slots',str(actor),f'proficiency_{i}'],value=struct.unpack('<H',cpu.mem_read(0x110000+actor*0x170+0x90+i*2,2))[0]) for i in range(7)]
        cases.append(dict(name=f'retail_action_proficiency_{index}',catalog=catalog,world=state,expected=checks))
    delivery=BattleRulesCompiler.result_delivery()
    for index in range(40):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x1de000,result)
        state=copy.deepcopy(program['initial_world']);state['battle']['results'].update(copy.deepcopy(delivery['initial_world']['battle']['results']));own=state['battle']['results'];own.update(drops_ready=True,unlocks_applied=True,ap_levels_applied=True,gold_after=12345,silent_result=index%11==0)
        own['drops']={str(lane):dict(item=(1,240,7,0)[(index+lane)%4],**{'class':(index+lane)%5}) for lane in range(8)}
        state.update(gold=3000,inventory={},inventory_slots={})
        for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS:
            ids=[i+1 for i in range(capacity)] if index%4 in (1,2) else [1,7]+[0]*(capacity-2)
            if index%4==2:ids[3]=0
            quantities=[(0,1,98,99)[(index+i)%4] if item else 0 for i,item in enumerate(ids)]
            state['inventory_slots'][str(category)]=[category*256+item if item else -1 for item in ids]
            state['inventory'].update({str(category*256+item):quantities[i] for i,item in enumerate(ids) if item})
            cpu.mem_write(0x140000+category*512,bytes(ids));cpu.mem_write(0x140100+category*512,bytes(quantities))
        for raw in own['drops'].values():
            if raw['item']==0:continue
            category=XenogearsDisc.DROP_CATEGORIES[raw['class']];state['inventory'].setdefault(str(category*256+raw['item']),0)
            if own['silent_result']:continue
            cpu.reg_write(UC_MIPS_REG_A0,raw['item']);cpu.reg_write(UC_MIPS_REG_A1,1);cpu.reg_write(UC_MIPS_REG_A2,0x80140000+category*512);cpu.reg_write(UC_MIPS_REG_A3,0x80140100+category*512);cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.mem_write(0x1ef010,struct.pack('<I',XenogearsDisc.INVENTORY_BANKS[category][3]))
            cpu.emu_start(0x801e1370,0x801ff000,count=12000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        checks=[dict(path=['battle','results','delivered'],value=True),dict(path=['gold'],value=12345)]
        quantities={key:0 for key in state['inventory']}
        for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS:
            ids=cpu.mem_read(0x140000+category*512,capacity);counts=cpu.mem_read(0x140100+category*512,capacity)
            for slot,item in enumerate(ids):
                checks.append(dict(path=['inventory_slots',str(category),str(slot)],value=category*256+item if item else -1))
                if item:quantities[str(category*256+item)]=counts[slot]
        checks += [dict(path=['inventory',item],value=quantity) for item,quantity in quantities.items()]
        cases.append(dict(name=f'retail_inventory_delivery_{index}',catalog_id='delivery',world=state,action='battle.deliver_results',actions=delivery['actions'],configuration=dict(transition_budget=32768),expected=checks))
    for opcode,offset,encoding,address in ((0x39,0x14c,'I',0x8007bae8),(0x3a,0x156,'H',0x8007bb2c)):
        for value in (0,1,255,256,0x1234,65535):
            slot=3+value%8;instruction=bytes([opcode,value&255,value>>8,0]);source=instruction+bytes.fromhex('fdffffff')
            flow=BattleEnemyCompiler(source,0,len(source),slot).compile()
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,battle)
            cpu.mem_write(0x140000,struct.pack('<I',0x80141000));cpu.mem_write(0x141000,instruction)
            cpu.reg_write(UC_MIPS_REG_A0,0x80140000);cpu.reg_write(UC_MIPS_REG_A1,slot-3);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
            cpu.emu_start(address,0x801ff000,count=100);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            expected=struct.unpack('<'+encoding,cpu.mem_read(0xccce8+slot*0x170+offset,struct.calcsize('<'+encoding)))[0]
            state=dict(battle_slots={str(slot):dict(exp_reward=0,gold_reward=0)},battle_ai={})
            cases.append(dict(name=f'retail_enemy_reward_opcode_{opcode}_{value}',catalog=[flow],world=state,expected=[dict(path=['battle_slots',str(slot),'exp_reward' if opcode==0x39 else 'gold_reward'],value=expected)]))
    notices=BattleRulesCompiler.result_notices()
    for index in range(32):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,battle);cpu.mem_write(0x1de000,result)
        cpu.mem_write(0xd2d28,struct.pack('<I',0x80100000));cpu.mem_write(0xd334c,struct.pack('<I',0x801a0000));cpu.mem_write(0x1000b1,b'\x01')
        state=copy.deepcopy(notices['initial_world']);own=state['battle']['results'];own.update(unlocks_applied=True,display_initialized=True,display={});state['battle_slots']={};ordered=[]
        def notice_boundary(machine,address,size,user):
            if address==0x80033784:
                ordered.append(dict(slot=current_slot[0],kind=0,character=machine.reg_read(UC_MIPS_REG_A0),ability=machine.reg_read(UC_MIPS_REG_A1)));machine.reg_write(UC_MIPS_REG_V0,0x80190000)
            elif address==0x80033908:
                value=machine.reg_read(UC_MIPS_REG_A0);ordered.append(dict(slot=current_slot[0],kind=1,character=value//16,ability=value%16));machine.reg_write(UC_MIPS_REG_V0,0x80190000)
            elif address==0x8008ac00:machine.reg_write(UC_MIPS_REG_V0,0x80180000)
            elif address==0x80034eac:machine.reg_write(UC_MIPS_REG_V0,48)
            elif address==0x80076a10:machine.reg_write(UC_MIPS_REG_V0,1)
            machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        for address in (0x80033784,0x80033908,0x8008ac00,0x80034eac,0x80076a10,0x80076d58,0x80076c78,0x800769e8,0x801e0a4c,0x8008f8f4):cpu.hook_add(UC_HOOK_CODE,notice_boundary,begin=address,end=address)
        count=3 if index==0 else 1+(index%3);characters=(0,2,1)
        for slot,character in enumerate(characters):
            present=slot<count;old=[0,0] if index==0 else [(index*0x1237+slot*0x55aa+word*0x2111)&65535 for word in range(2)];new=[65535 if index==0 else (index*0x3211+slot*0x1111+word*0x80ff)&65535 for word in range(2)]
            state['battle_slots'][str(slot)]=dict(filled=present,character=character,abilities_0=new[0],abilities_1=new[1]);own['display'][str(slot)]=dict(abilities_0=old[0],abilities_1=old[1])
            cpu.mem_write(0xd2d24+slot,bytes([character if present else 255]));cpu.mem_write(0xc3e0c+slot*4,struct.pack('<2H',*old));cpu.mem_write(0x6d634+0x16c0+character*32,struct.pack('<2H',*new))
        current_slot=[0]
        for slot in range(count):
            current_slot[0]=slot;cpu.reg_write(UC_MIPS_REG_A0,slot);cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e0acc,0x801ff000,count=200000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        cases.append(dict(name=f'retail_result_notice_order_{index}',catalog=notices['catalog'],actions=notices['actions'],action='battle.prepare_result_notices',world=state,expected=[dict(path=['battle','results','notices'],value=ordered),dict(path=['battle','results','notice_count'],value=len(ordered)),dict(path=['battle','results','notices_ready'],value=True)]))
    display_counter=BattleRulesCompiler.result_exp_display()
    for index in range(64):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,battle);cpu.mem_write(0x1de000,result)
        cpu.mem_write(0xd2d28,struct.pack('<I',0x80100000));cpu.mem_write(0x1000a0,b'\x01');cpu.mem_write(0xd2d24,bytes([0,2,255]))
        state=copy.deepcopy(display_counter['initial_world']);state['presentation']=dict(actor_tick=1);own=state['battle']['results'];own.update(countup_running=True,countup_skip=index%11==0,standard_progression=bool(index%2),summary_requested=0,display={});state['battle_slots']={}
        for slot in range(3):
            present=slot<2;character=(0,2,255)[slot];base=0x110000+slot*0x1600
            physical=(index+slot)%5 if present else 0;ether=(index//3+slot)%7 if present else 0
            old=((0xfffffffe if index%7==0 else 123)+slot)&0xffffffff;old_ether=456+slot
            row=dict(filled=present,physical_exp=old,ether_exp=old_ether,physical_gain=physical,ether_gain=ether,physical_done=not present or index%9==0,ether_done=not present or index%13==0)
            own['display'][str(slot)]=row
            state['battle_slots'][str(slot)]=dict(physical_exp=(old+physical)&0xffffffff,ether_exp=old_ether+ether,level=2)
            cpu.mem_write(0xd32f8+slot*4,struct.pack('<I',base|0x80000000));cpu.mem_write(base+0x15fa,bytes([row['physical_done'],row['ether_done']]))
            cpu.mem_write(0xcdcb8+slot*8,struct.pack('<2I',old,old_ether));cpu.mem_write(0xcdcd0+slot*8,struct.pack('<2I',physical,ether))
            if present:cpu.mem_write(0x6d634+0x26c+character*0xa4+0x3c,struct.pack('<2I',(old+physical)&0xffffffff,old_ether+ether))
        cpu.mem_write(0x1115f8,bytes([not own['standard_progression'],1]))
        def skip_display_packets(machine,address,size,user):machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        for address in (0x801df270,0x801df4c0):cpu.hook_add(UC_HOOK_CODE,skip_display_packets,begin=address,end=address)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_S3,1)
        if not own['countup_skip']:cpu.emu_start(0x8008a818,0x8008a9a0,count=5000);assert cpu.reg_read(UC_MIPS_REG_PC) in (0x8008a99c,0x8008a9a0),(index,hex(cpu.reg_read(UC_MIPS_REG_PC)))
        finished=own['countup_skip'] or cpu.mem_read(0x1115f9,1)[0]==0
        if finished:cpu.emu_start(0x801e1b34,0x801e1bec,count=5000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801e1bec
        expected=[dict(path=['battle','results','countup_running'],value=not finished),dict(path=['battle','results','countup_complete'],value=finished)]
        for slot in range(2):
            physical,ether=struct.unpack('<2I',cpu.mem_read(0xcdcb8+slot*8,8));pg,eg=struct.unpack('<2I',cpu.mem_read(0xcdcd0+slot*8,8))
            expected += [dict(path=['battle','results','display',str(slot),name],value=value) for name,value in (('physical_exp',physical),('ether_exp',ether),('physical_gain',pg),('ether_gain',eg))]
        cases.append(dict(name=f'retail_result_countup_{index}',catalog=display_counter['catalog'],world=state,expected=expected))
    conditions=tuple(name for name in XenogearsDisc.CHARACTER_STATS if name.startswith('status'))+('commands_enabled',)
    finalize=BattleRulesCompiler.result_finalize(conditions=conditions)
    for index in range(48):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x1de000,result)
        cpu.mem_write(0x1e44c4,struct.pack('<2I',0x80100000,0x80110000));cpu.mem_write(0xd2d24,bytes([0,2,255]))
        state=copy.deepcopy(finalize['initial_world']);state['battle']['results']['delivered']=True;state['battle']['entry_conditions']={};state['battle_slots']={};expected=[]
        for slot,character in enumerate((0,2)):
            maximum=50+character*75;maximum_ep=10+character*15
            actor=copy.deepcopy(normal['initial_world']['actors'][str(character)])
            actor.update(filled=True,character=character,hp=(0,maximum-1,maximum,60000)[(index+slot)%4],max_hp=maximum,ep=(0,maximum_ep-1,maximum_ep,65535)[(index//4+slot)%4],max_ep=maximum_ep,status7c=(0,0x4000,0x8000,0xc000,0x1000,0x2000)[index%6])
            entry={name:(index*17+slot*3)&65535 for name in conditions};actor.update({name:0xf000 for name in conditions if name!='status7c'})
            state['battle_slots'][str(slot)]=actor;state['battle']['entry_conditions'][str(slot)]=entry
            persistent=bytearray(0xa4);live=bytearray(0x170)
            for name,(offset,encoding) in XenogearsDisc.CHARACTER_STATS.items():
                if name in actor:struct.pack_into('<'+encoding,live,offset,actor[name])
                if name in entry:struct.pack_into('<'+encoding,persistent,offset,entry[name])
            struct.pack_into('<H',persistent,0x4e,maximum);struct.pack_into('<H',persistent,0x52,maximum_ep)
            live[0x56]=character;live[0xa0]=255
            cpu.mem_write(0x100000+0x26c+character*0xa4,bytes(persistent));cpu.mem_write(0x110000+slot*0x170,bytes(live))
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e2888,0x801ff000,count=5000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        for slot,character in enumerate((0,2)):
            raw=bytes(cpu.mem_read(0x100000+0x26c+character*0xa4,0xa4))
            for name in ('hp','ep','kill_tracker',*(f'proficiency_{i}' for i in range(7)),*conditions):
                offset,encoding=XenogearsDisc.CHARACTER_STATS[name];expected.append(dict(path=['battle_slots',str(slot),name],value=struct.unpack_from('<'+encoding,raw,offset)[0]))
        cases.append(dict(name=f'retail_result_resources_{index}',catalog=finalize['catalog'],actions=finalize['actions'],world=state,action='battle.finalize_results',expected=expected+[dict(path=['battle','results','finalized'],value=True)]))
    for name,catalog,actions,patch,action in (
        ('early_notices',notices['catalog'],notices['actions'],dict(unlocks_applied=False,display_initialized=True),'battle.prepare_result_notices'),
        ('repeat_notices',notices['catalog'],notices['actions'],dict(unlocks_applied=True,display_initialized=True,notice_preparation_requested=True),'battle.prepare_result_notices'),
        ('early_finalize',finalize['catalog'],finalize['actions'],dict(delivered=False),'battle.finalize_results'),
        ('repeat_finalize',finalize['catalog'],finalize['actions'],dict(delivered=True,finalize_requested=True),'battle.finalize_results'),
        ('repeat_awards',program['catalog'],program['actions'],dict(requested=True),'battle.prepare_results'),
        ('repeat_levels',levels['catalog'],levels['actions'],dict(ready=True,apply_levels_requested=True),'battle.apply_result_levels'),
        ('early_levels',levels['catalog'],levels['actions'],dict(ready=False),'battle.apply_result_levels'),
        ('repeat_drops',drops['catalog'],drops['actions'],dict(levels_applied=True,survivors=1,drops_requested=True),'battle.prepare_result_drops'),
        ('early_drops',drops['catalog'],drops['actions'],dict(levels_applied=False,survivors=1),'battle.prepare_result_drops'),
        ('repeat_ap',ap['catalog'],ap['actions'],dict(levels_applied=True,apply_ap_requested=True),'battle.apply_result_ap_levels'),
        ('early_ap',ap['catalog'],ap['actions'],dict(levels_applied=False),'battle.apply_result_ap_levels')):
        state=copy.deepcopy(cases[0]['world'])
        for stage in (levels,drops,ap,finalize,notices):state['battle']['results'].update(copy.deepcopy(stage['initial_world']['battle']['results']))
        state['battle']['results'].update(patch)
        cases.append(dict(name=name,catalog=catalog,actions=actions,world=state,action=action,rejected=True))
    export=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--export-cases=')),None)
    if export:
        Path(export).write_text(json.dumps(dict(catalogs=dict(awards=program['catalog'],levels=levels['catalog'],drops=drops['catalog'],ap=ap['catalog'],unlocks=unlocks['catalog'],delivery=delivery['catalog']),cases=cases)))
        print(f'XENO_RESULT_CASES_EXPORTED cases={len(cases)}')
        return
    with tempfile.TemporaryDirectory(prefix='xeno-result-awards-') as temporary:
        path=Path(temporary)/'result-cases.json';path.write_text(json.dumps(dict(catalogs=dict(awards=program['catalog'],levels=levels['catalog'],drops=drops['catalog'],ap=ap['catalog'],unlocks=unlocks['catalog'],delivery=delivery['catalog']),cases=cases)))
        completed=subprocess.run(['dotnet','run','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--',str(path)],capture_output=True,text=True,timeout=120)
        assert completed.returncode==0 and 'XENO_TYPED_REWARDS_PASS' in completed.stdout,completed.stdout+completed.stderr
    for line in completed.stdout.splitlines():
        if line.startswith('XENO_TYPED_REWARDS_PASS'):print(line)
    print(f'XENO_RESULT_REFERENCE_CASES_GENERATED cases={len(cases)} native_arithmetic_cases=637 native_countup_cases=64 lifecycle_qualification=native_encounter')


if __name__=='__main__':main()
