"""Execute converted enemy decisions in WoL; optional owned-disc coverage.

No source VM is used: expected plans and RNG states are asserted independently
against the shared WOL command executor and compiled decision code. Retail fixtures
remain temporary.
"""
import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_enemy import BattleEnemyCompiler
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def world(seed=0,enemy=3):
    slots={str(i):dict(filled=i in (0,3,4,5),hidden=False,mounted=False,row=0 if i in (0,4,5) else 1,status7c=0,status84=0,hp=50) for i in range(12)}
    return dict(random_seed=seed,battle_slots=slots,battle_ai=dict(enemies={str(enemy):dict(bytes={str(i):0 for i in range(16)},words={str(i):0 for i in range(8)})}))


def main():
    cases=[]
    def case(name,compiler,state,expected):
        cases.append(dict(name=name,catalog=[compiler.compile()],world=state,configuration=dict(transition_budget=1024),expected=[dict(path=path,value=value) for path,value in expected]))
    state=world();state['battle_event_variables']={'0':0}
    code=bytes.fromhex('64000000 06001e00 2f000100 2f000000 70000100 fdffffff')
    case('scripted_gear_resources_and_event_resume',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','fixed','0'],480),(['battle_slots','3','gear_hp'],480),(['battle_slots','3','gear_max_hp'],480),(['battle_event_variables','0'],1),(['battle_script','combat_active'],0)])
    code=bytes.fromhex('3d 04 fe ff 3d 06 80 10 01 01 09 00 01 02 ff 00 01 03 0b 00 01 00 01 00 fd ff ff ff')
    case('semantic_signed_animation_and_argument',BattleEnemyCompiler(code,0,len(code),3),world(),[(['battle_ai','plan_length'],1),(['battle_ai','plan','0','kind'],'attack'),(['battle_ai','plan','0','damage_record'],9),(['battle_ai','plan','0','animation'],-1),(['battle_ai','plan','0','argument'],-2),(['battle_ai','plan','0','target_mask'],0x1080),(['battle_ai','plan','0','name'],11)])
    code=bytes.fromhex('3d 04 4e 00 01 00 0d 00 fd ff ff ff')
    compiler=BattleEnemyCompiler(code,0,len(code),3)
    case('semantic_queued_ability',compiler,world(),[(['battle_ai','plan_length'],1),(['battle_ai','plan','0','kind'],'prepareability'),(['battle_ai','plan','0','argument'],78)])
    code=bytes.fromhex('3d 04 ff 01 01 00 0e 00 fd ff ff ff')
    case('semantic_delay_uses_low_argument_byte',BattleEnemyCompiler(code,0,len(code),3),world(),[(['battle_ai','plan','0','kind'],'delay'),(['battle_ai','plan','0','argument'],511),(['battle_ai','plan','0','delay'],255)])
    code=bytes.fromhex('3e 00 ff 00 0c 00 04 00 64 00 00 00 52 06 00 00 01 04 08 00 01 00 04 00 fd ff ff ff')
    # LCG seed0 ->12345 ->15-bit result0 ->byte0. Self mask8.
    case('rng_and_context',BattleEnemyCompiler(code,0,len(code),3),world(),[(['random_seed'],12345),(['battle_ai','enemies','3','bytes','0'],0),(['battle_ai','contexts','0','0'],4),(['battle_ai','contexts','0','4'],8),(['battle_ai','contexts','0','6'],8)])
    # Failed first clause skips its own FD, then executes next conditional.
    code=bytes.fromhex('81 00 01 00 01 00 04 00 fd ff ff ff 80 00 00 00 01 00 0e 00 fd ff ff ff')
    case('later_clause',BattleEnemyCompiler(code,0,len(code),3),world(),[(['battle_ai','contexts','0','0'],14)])
    state=world();state['battle_ai']['enemies']['3']['bytes']['0']=1
    case('first_clause',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','contexts','0','0'],4)])
    code=bytes.fromhex('40 00 00 00 52 06 00 00 01 00 02 00 fd ff ff ff')
    # seed2 draws slot2, then0; invalid slot2 draw must not be discarded.
    case('random_target_retry',BattleEnemyCompiler(code,0,len(code),3),world(2),[(['random_seed'],1495354192),(['battle_ai','contexts','0','6'],1)])
    state=world(1)
    for i in range(3):state['battle_slots'][str(i)]['filled']=False
    # All three candidates eventually tested, output remains zero.
    case('no_live_target',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','contexts','0','6'],0)])
    code=bytes.fromhex('2c 00 01 01 3c 02 3b 64 3b 03 3c 32 fd ff ff ff')
    state=world();state['battle_ai']['enemies']['3']['words']['1']=9;state['battle_slots']['0']['hp']=65537
    case('first_masked_hp_and_drops',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','words','0'],1),(['battle_slots','3','primary_drop_class'],2),(['battle_slots','3','primary_drop_item'],59),(['battle_slots','3','primary_drop_chance'],100),(['battle_slots','3','secondary_drop_class'],3),(['battle_slots','3','secondary_drop_item'],60),(['battle_slots','3','secondary_drop_chance'],50)])
    state=world()
    case('empty_mask_hp_uses_sentinel',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','words','0'],0)])
    code=bytes.fromhex('26 00 01 02 52 06 02 00 01 00 0f 00 fd ff ff ff')
    state=world();state['battle_ai']['enemies']['3']['words'].update({'0':0x8001,'1':0x1020})
    case('word_union_retains_both_masks',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','words','2'],0x9021),(['battle_ai','contexts','0','6'],0x21),(['battle_ai','contexts','0','7'],0x90)])
    for destination in (0,1):
        code=bytes([0x26,0,1,destination,0x52,6,destination,0,1,0,15,0,253,255,255,255])
        state=world();state['battle_ai']['enemies']['3']['words'].update({'0':0x8001,'1':0x1020})
        case('word_union_alias_'+str(destination),BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','words',str(destination)],0x9021),(['battle_ai','contexts','0','7'],0x90)])
    code=bytes.fromhex('9b 00 00 00 01 04 00 00 01 00 0e 00 fd ff ff ff 80 00 00 00 01 04 1b 00 01 00 04 00 fd ff ff ff')
    for hidden in (False,True):
        state=world();state['battle_slots']['3']['hidden']=hidden
        case('own_visibility_'+str(hidden),BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','plan_length'],1),(['battle_ai','plan','0','kind'],'delay' if hidden else 'animation'),(['battle_ai','plan','0','argument'],0 if hidden else 27),(['battle_ai','plan','0','animation'],0 if hidden else 27)])
    code=bytes.fromhex('56 00 00 00 fd ff ff ff')
    for hidden,protected,allowed in (((),(),False),((3,),(),False),((3,4,5),(),False),((3,4),(3,),False),((3,4),(3,),True)):
        state=world(2)
        for slot in hidden:state['battle_slots'][str(slot)]['hidden']=True
        for slot in protected:state['battle_slots'][str(slot)]['status84']=32
        candidates=[slot for slot in hidden if allowed or slot not in protected]
        seed=(2*1103515245+12345)&0xffffffff if len(candidates)>1 else 2
        pick=((seed>>16)&255)%len(candidates) if candidates else 0
        selected=1<<candidates[pick] if candidates else 0
        source=bytes((0x56,0,int(allowed),0,253,255,255,255))
        case(f'hidden_allies_{hidden}_{protected}_{allowed}',BattleEnemyCompiler(source,0,len(source),3),state,[(['random_seed'],seed),(['battle_ai','enemies','3','words','0'],selected)])
    for candidates,hidden,dead,stunned in (((),(),(),()),((0,),(),(),()),((0,3,4),(3,),(4,),()),((0,3,4),(),(),()),((0,3),( ),(3,),(0,))):
        state=world(2)
        for slot in candidates:state['battle_slots'][str(slot)]['command_loadout']=9
        for slot in hidden:state['battle_slots'][str(slot)]['hidden']=True
        for slot in dead:state['battle_slots'][str(slot)]['status7c']=0x4000
        for slot in stunned:state['battle_slots'][str(slot)]['status7c']=2
        eligible=[slot for slot in candidates if slot not in hidden and slot not in dead]
        seed=(2*1103515245+12345)&0xffffffff if len(eligible)>1 else 2
        selected=1<<eligible[((seed>>16)&255)%len(eligible)] if eligible else 0
        source=bytes((0x54,0,9,0,253,255,255,255))
        case(f'matching_loadout_{candidates}_{hidden}_{dead}_{stunned}',BattleEnemyCompiler(source,0,len(source),3),state,[(['random_seed'],seed),(['battle_ai','enemies','3','words','0'],selected)])
    for value,increment,expected in ((0,1,1),(254,1,255),(255,1,255),(200,200,255),(255,0,255)):
        state=world();state['battle_ai']['enemies']['3']['bytes']['0']=value
        source=bytes((8,0,increment,0,253,255,255,255))
        case(f'saturating_increment_{value}_{increment}',BattleEnemyCompiler(source,0,len(source),3),state,[(['battle_ai','enemies','3','bytes','0'],expected)])
    if '--owned-disc' in sys.argv:
        root=Path(__file__).resolve().parents[1]
        with XenogearsDisc(next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--disc=')),root/'disc1.bin')) as disc:
            # Independent retail handlers for Gear enemy condition9B and word-OR26.
            import struct
            from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
            from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_PC
            overlay=unpack(disc.file(disc.dirs[1]+14))
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
            cpu.mem_write(0x100000,struct.pack('<I',0x80100100));cpu.mem_write(0x100100,bytes.fromhex('06001e00'));cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,3);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
            cpu.emu_start(0x8007a968,0x801ff000,count=1000)
            assert struct.unpack('<I',cpu.mem_read(0xd3410+3*64,4))[0]==480
            for offset in range(7):
                cpu.mem_write(0xd3420+3*64+4,struct.pack('<H',0x7f23));cpu.mem_write(0x180000,bytes(256));cpu.mem_write(0x100100,bytes((0x52,offset,2,0)))
                for register,value in ((UC_MIPS_REG_A0,0x80100000),(UC_MIPS_REG_A1,0x80180000),(UC_MIPS_REG_A2,3),(UC_MIPS_REG_A3,0),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x8007d148,0x801ff000,count=1000)
                assert bytes(cpu.mem_read(0x180000+offset,2))==bytes((0x23,0x7f))
                state=world();state['battle_ai']['enemies']['3']['words']['2']=0x7f23
                code=bytes((0x52,offset,2,0,253,255,255,255))
                case(f'context_word_destination_{offset}',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','contexts','0',str(offset)],0x23),(['battle_ai','contexts','0',str(offset+1)],0x7f)])
            print('XENO_ENEMY_CONTEXT_WORD_SOURCE_PASS destinations=7 original_byte_writes=1')
            cpu.mem_write(0xd3420+3*64,struct.pack('<H',8))
            for selector,offset in ((1,0x60),(0,0x64)):
                cpu.mem_write(0x100100,bytes((0x2f,0,selector,0)));cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,3);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                cpu.emu_start(0x8007b7b0,0x801ff000,count=1000)
                assert struct.unpack('<I',cpu.mem_read(0xccce8+3*0x170+0xa4+offset,4))[0]==480
            cpu.mem_write(0xd3278,struct.pack('<I',0x80120000));cpu.mem_write(0x100100,bytes.fromhex('70000100'));cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x8007e7c0,0x801ff000,count=1000)
            assert struct.unpack('<h',cpu.mem_read(0x120394,2))[0]==1
            for origin,target,value in ((0,0,0),(2,3,0),(3,2,1),(1,3,255)):
                cpu.mem_write(0xd3364,struct.pack('<I',0x80130000));cpu.mem_write(0x100100,bytes((0x72,origin,target,value)));cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                cpu.emu_start(0x8007e8ac,0x801ff000,count=1000)
                assert cpu.mem_read(0x130140+origin*64+target*8,1)==bytes([value])
                code=bytes((0x72,origin,target,value,253,255,255,255))
                case(f'formation_access_{origin}_{target}_{value}',BattleEnemyCompiler(code,0,len(code),3),world(),[(['battle_layout','accessible',str(origin),str(target)],int(value==0))])
            for opcode,handler in ((0x59,0x8007d610),(0x65,0x8007e234),(0x66,0x8007e334)):
                for body_filter in (0,1,2,255):
                    state=world();selected=[]
                    cpu.mem_write(0x100100,bytes((opcode,0,body_filter,0)));cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,0);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                    for slot in range(11):
                        filled=slot in (0,1,2,3,4,5,8);hidden=slot==3;status=0x8000 if slot==1 else 0x4000 if slot==4 else 2 if slot==2 else 0;mounted=slot in (0,5)
                        state['battle_slots'][str(slot)].update(filled=filled,hidden=hidden,status7c=status,mounted=mounted)
                        cpu.mem_write(0xd2dcc+slot,bytes([int(filled)]));cpu.mem_write(0xc3eb7+slot*28,bytes([128 if hidden else 0]));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',status));cpu.mem_write(0xd32a1+slot*8,bytes([int(mounted)]))
                        if filled and not hidden and status&0xc000==0 and (opcode==0x59 or body_filter not in (1,2) or mounted==(body_filter==1)):selected.append(slot)
                    candidates=range(3) if opcode==0x65 else range(3,11);selected=[slot for slot in selected if slot in candidates]
                    cpu.emu_start(handler,0x801ff000,count=10000)
                    expected=len(selected) if opcode==0x59 else sum(1<<slot for slot in selected)
                    actual=cpu.mem_read(0xd3430 if opcode==0x59 else 0xd3420,1 if opcode==0x59 else 2);assert int.from_bytes(actual,'little')==expected,(opcode,body_filter,actual,expected)
                    code=bytes((opcode,0,body_filter,0,253,255,255,255))
                    case(f'visible_participants_{opcode}_{body_filter}',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','bytes' if opcode==0x59 else 'words','0'],expected)])
            for ability in (0,78,511):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xc3eac,struct.pack('<I',0x80100000));cpu.mem_write(0xd2e60+2*8,struct.pack('<H',ability))
                cpu.reg_write(UC_MIPS_REG_A0,3);cpu.reg_write(UC_MIPS_REG_A1,2);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                cpu.emu_start(0x800791fc,0x801ff000,count=1000)
                assert cpu.mem_read(0xc402f,1)==bytes([244]) and cpu.mem_read(0xc400b,1)==bytes([3]) and struct.unpack('<H',cpu.mem_read(0xc4022,2))[0]==ability and cpu.mem_read(0x1002da,1)==bytes([1])
            # Context4's pose is the low byte of word4, independently of
            # the attack-animation byte2. The retail queue truncates to s8.
            for pose in (0,1,27,127,128,255):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xc3eac,struct.pack('<I',0x80100000));cpu.mem_write(0xd2e5c+2*8+2,bytes((49,)));cpu.mem_write(0xd2e60+2*8,struct.pack('<H',pose))
                cpu.reg_write(UC_MIPS_REG_A0,5);cpu.reg_write(UC_MIPS_REG_A1,2);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                cpu.emu_start(0x80078cec,0x801ff000,count=1000)
                assert cpu.mem_read(0xc402f,1)==bytes((pose,)) and cpu.mem_read(0xc400b,1)==bytes((5,))
                code=bytes((1,2,49,0,1,4,pose,0,1,0,4,0,253,255,255,255));compiled=BattleEnemyCompiler(code,0,len(code),5)
                case('queued_pose_'+str(pose),compiled,world(0,5),[(['battle_ai','plan','0','kind'],'animation'),(['battle_ai','plan','0','animation'],(pose+128)%256-128)])
            print('XENO_ENEMY_POSE_SOURCE_PASS cases=6 argument_word=1 signed_byte_queue=1 independent_attack_animation=1')
            # Source context3 publishes animation -4 and the default-pose word.
            # Execute its real queue handler and finalizer without substitutes.
            for pose in (0,1,6,255):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xc3eac,struct.pack('<I',0x80100000));cpu.mem_write(0xd2e60+2*8,struct.pack('<H',pose))
                cpu.reg_write(UC_MIPS_REG_A0,5);cpu.reg_write(UC_MIPS_REG_A1,2);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                cpu.emu_start(0x80078c9c,0x801ff000,count=1000)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                assert cpu.mem_read(0xc402f,1)==bytes([252]) and cpu.mem_read(0xc400b,1)==bytes([5])
                assert struct.unpack('<H',cpu.mem_read(0xc4022,2))[0]==pose and cpu.mem_read(0x1002da,1)==bytes([1])
                code=bytes((1,4,pose,0,1,0,3,0,253,255,255,255))
                case('default_pose_'+str(pose),BattleEnemyCompiler(code,0,len(code),5),world(0,5),[(['battle_ai','plan','0','kind'],'defaultanimation'),(['battle_ai','plan','0','argument'],pose)])
            # Execute the retail54 filters and candidate ordering; only its
            # shared range RNG and bit-mask return are supplied at this boundary.
            for candidates,hidden,dead in (((),(),()),((0,),(),()),((0,3,4),(3,),(4,)),((0,3,4),(),())):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0x100000,struct.pack('<I',0x80100100));cpu.mem_write(0x100100,bytes((0x54,0,9,0)))
                for slot in candidates:
                    cpu.mem_write(0xd2dcc+slot,bytes([1]));cpu.mem_write(0xccd3e+slot*0x170,bytes([9]))
                for slot in hidden:cpu.mem_write(0xc3eb7+slot*0x1c,bytes([128]))
                for slot in dead:cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',0x4000))
                def range_last(machine,address,size,data):
                    machine.reg_write(UC_MIPS_REG_V0,machine.reg_read(UC_MIPS_REG_A1));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
                def target_bit(machine,address,size,data):
                    machine.reg_write(UC_MIPS_REG_V0,1<<machine.reg_read(UC_MIPS_REG_A0));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
                cpu.hook_add(UC_HOOK_CODE,range_last,begin=0x8001bd40,end=0x8001bd40);cpu.hook_add(UC_HOOK_CODE,target_bit,begin=0x80089c08,end=0x80089c08)
                cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,3);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                cpu.emu_start(0x8007d1dc,0x801ff000,count=10000)
                eligible=[slot for slot in candidates if slot not in hidden and slot not in dead]
                assert struct.unpack('<H',cpu.mem_read(0xd34e0,2))[0]==(1<<eligible[-1] if eligible else 0)
            for destination,source_word in ((0,1),(1,1)):
                for situation in ('normal','dead','hidden','stunned','protected','no_anchor'):
                    state=world();slots=state['battle_slots'];slots['1'].update(filled=True,row=0);slots['2'].update(filled=True,row=1)
                    slots['1']['status7c']=0x4000 if situation=='dead' else 2 if situation=='stunned' else 0
                    slots['1']['hidden']=situation=='hidden';slots['1']['status84']=32 if situation=='protected' else 0
                    mask=0 if situation=='no_anchor' else 1;state['battle_ai']['enemies']['3']['words'][str(source_word)]=mask
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                    cpu.mem_write(0x100000,struct.pack('<I',0x80100100));code=bytes((0x67,destination,source_word,0));cpu.mem_write(0x100100,code);cpu.mem_write(0xd3420+source_word*2,struct.pack('<H',mask))
                    for slot in range(12):
                        row=slots[str(slot)];cpu.mem_write(0xc3eb4+slot*0x1c,bytes([row['row']]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([128 if row['hidden'] else 0]));cpu.mem_write(0xd2dcc+slot,bytes([int(row['filled'])]));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',row['status7c']))
                    cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,0);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
                    cpu.emu_start(0x8007e438,0x801ff000,count=1000)
                    expected=struct.unpack('<H',cpu.mem_read(0xd3420+destination*2,2))[0]
                    code+=bytes.fromhex('fdffffff');case(f'party_row_{destination}_{situation}',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','words',str(destination)],expected)])
            for enemy in range(3,11):
                for hidden in (False,True):
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                    cpu.mem_write(0xc3eb7+enemy*0x1c,bytes([128 if hidden else 0]));cpu.reg_write(UC_MIPS_REG_A0,enemy-3);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                    cpu.emu_start(0x8007ef44,0x801ff000,count=100)
                    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and bool(cpu.reg_read(UC_MIPS_REG_V0))==hidden
            for left,right in ((0,0),(0x8000,1),(65535,0),(0x1234,0xabcd)):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0x100000,struct.pack('<I',0x80100100));cpu.mem_write(0x100100,bytes.fromhex('26 00 01 02'));cpu.mem_write(0xd3420,struct.pack('<2H',left,right))
                cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,0);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                cpu.emu_start(0x8007b310,0x801ff000,count=100)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and struct.unpack('<H',bytes(cpu.mem_read(0xd3424,2)))[0]==left|right
            def machine(code,enemy=0):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0x100000,struct.pack('<I',0x80100100));cpu.mem_write(0x100100,code)
                for register,value in ((UC_MIPS_REG_A0,0x80100000),(UC_MIPS_REG_A1,enemy),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
                return cpu
            def finish(cpu,handler):
                cpu.emu_start(handler,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            # Command dispatcher 8007ef6c: table 8006fc3c + (opcode-1)*4.
            table=lambda opcode:struct.unpack_from('<I',overlay,0x8006fc3c-0x8006faf0+(opcode-1)*4)[0]
            def table_handler(opcode):
                for offset in range(0,16,4):
                    word=struct.unpack_from('<I',overlay,table(opcode)-0x8006faf0+offset)[0]
                    if word>>26==3:return 0x80000000|(word&0x3ffffff)<<2
            assert [table(opcode) for opcode in (0x05,0x2c,0x47,0x58,0x62)]==[0x8007f010,0x8007f31c,0x8007f538,0x8007f690,0x8007f89c]
            # Word literal 05 (8007a92c).
            for index,value in ((0,0),(1,0x10),(7,0xffff),(2,0x1234)):
                code=bytes((5,index,value&255,value>>8));cpu=machine(code);finish(cpu,0x8007a92c)
                assert struct.unpack('<H',cpu.mem_read(0xd3420+index*2,2))[0]==value
                case(f'word_literal_{index}_{value}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,3),world(),[(['battle_ai','enemies','3','words',str(index)],value)])
            # No-operation 62: the table entry is the dispatcher's common exit.
            code=bytes.fromhex('04 00 07 00 62 09 09 09 04 01 08 00 fd ff ff ff')
            case('dispatcher_exit_62',BattleEnemyCompiler(code,0,len(code),3),world(5),[(['random_seed'],5),(['battle_ai','enemies','3','bytes','0'],7),(['battle_ai','enemies','3','bytes','1'],8)])
            # Party survivor count 58 (8007d5b0): status only, no filled or hidden test.
            for statuses,filled,hidden in (((0,0,0),(0,),()),((0x8000,0,0),(0,1,2),()),((2,0x4000,0x3fff),(0,1,2),(2,)),((0xc000,0x8000,0x4000),(0,1,2),()),((0,0,0),(),(0,1,2))):
                code=bytes((0x58,2,0,0));cpu=machine(code);state=world()
                for slot in range(3):
                    cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',statuses[slot]));cpu.mem_write(0xd2dcc+slot,bytes([int(slot in filled)]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([128 if slot in hidden else 0]))
                    state['battle_slots'][str(slot)].update(filled=slot in filled,hidden=slot in hidden,status7c=statuses[slot] if slot in filled else 0)
                if any(statuses[slot] and slot not in filled for slot in range(3)):continue
                cpu.mem_write(0xd3432,bytes([99]));finish(cpu,0x8007d5b0);expected=cpu.mem_read(0xd3432,1)[0]
                assert expected==sum(not status&0xc000 for status in statuses)
                state['battle_ai']['enemies']['3']['bytes']['2']=99
                case(f'party_survivors_{statuses}_{filled}_{hidden}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,3),state,[(['battle_ai','enemies','3','bytes','2'],expected)])
            # Weakest party member 47 (8007c678), with and without the protected filter.
            for points,filled,hidden,statuses,protected in (((50,40,60),(0,1,2),(),(0,0,0),()),((50,50,50),(0,1,2),(),(0,0,0),()),((10,20,30),(0,1,2),(0,),(0,0,0),()),((10,20,5),(0,1),(),(0,0,0),()),
                    ((10,20,30),(0,1,2),(),(2,0x8000,0),()),((10,20,30),(0,1,2),(),(0x4000,0x8000,2),()),((30,20,10),(0,1,2),(),(0,0,0),(1,2)),((0,65535,1),(0,1,2),(),(0,0,0),()),((65535,65535,65535),(0,1),(),(0,0,0),()),((9,9,9),(),(),(0,0,0),())):
                # b==0 adds 8007a628's protected test (+84 bit 20); any other b ignores it.
                for protected_allowed in (1,0,255):
                    code=bytes((0x47,1,protected_allowed,0));cpu=machine(code);state=world()
                    for slot in range(3):
                        cpu.mem_write(0xccd34+slot*0x170,struct.pack('<H',points[slot]));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',statuses[slot]));cpu.mem_write(0xccd6c+slot*0x170,struct.pack('<H',32 if slot in protected else 0))
                        cpu.mem_write(0xd2dcc+slot,bytes([int(slot in filled)]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([128 if slot in hidden else 0]))
                        state['battle_slots'][str(slot)].update(filled=slot in filled,hidden=slot in hidden,status7c=statuses[slot] if slot in filled else 0,status84=32 if slot in protected else 0,hp=points[slot] if slot in filled else 0)
                    cpu.mem_write(0xd3422,struct.pack('<H',0xbeef));finish(cpu,0x8007c678);expected=struct.unpack('<H',cpu.mem_read(0xd3422,2))[0]
                    state['battle_ai']['enemies']['3']['words']['1']=0xbeef
                    case(f'weakest_party_{points}_{filled}_{hidden}_{statuses}_{protected}_{protected_allowed}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,3),state,[(['battle_ai','enemies','3','words','1'],expected)])
            # Word property 2 of 2c (8007b578 -> 8007a280 entry 8007a2f0): status +7c.
            for mask,statuses in ((0x10,{4:0x8000}),(0x10,{4:0}),(0x11,{0:0x2001,4:0x8000}),(0x408,{3:0xffff,10:1}),(0x400,{10:0x4002}),(0,{0:0x8000})):
                code=bytes((0x2c,3,2,1));cpu=machine(code);state=world();cpu.mem_write(0xd3422,struct.pack('<H',mask));cpu.mem_write(0xd3426,struct.pack('<H',0xbeef))
                for slot in range(11):
                    state['battle_slots'][str(slot)].update(filled=True,status7c=statuses.get(slot,0));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',statuses.get(slot,0)))
                finish(cpu,0x8007b578);expected=struct.unpack('<H',cpu.mem_read(0xd3426,2))[0]
                state['battle_ai']['enemies']['3']['words'].update({'1':mask,'3':0xbeef})
                case(f'first_masked_status_{mask}_{sorted(statuses.items())}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,3),state,[(['battle_ai','enemies','3','words','3'],expected)])
            # The other converted words of 2c (table 8006fbdc): +4e, +7e..+8e, +34..+38. An empty mask reads
            # the zeroed sentinel after the eleven combatants.
            for selector,offset in ((0,0x4e),(3,0x7e),(4,0x80),(6,0x84),(11,0x8e),(21,0x34),(23,0x38)):
                name=BattleEnemyCompiler.WORD_PROPERTIES[selector]
                for mask in (0x20,0x408,0):
                    code=bytes((0x2c,3,selector,1));cpu=machine(code);state=world();cpu.mem_write(0xd3422,struct.pack('<H',mask));cpu.mem_write(0xd3426,struct.pack('<H',0xbeef))
                    for slot in range(11):
                        value=(slot*0x1111+selector)&0xffff
                        state['battle_slots'][str(slot)].update(filled=True,**{name:value});cpu.mem_write(0xccce8+slot*0x170+offset,struct.pack('<H',value))
                    finish(cpu,0x8007b578);expected=struct.unpack('<H',cpu.mem_read(0xd3426,2))[0]
                    state['battle_ai']['enemies']['3']['words'].update({'1':mask,'3':0xbeef})
                    case(f'first_masked_word_{selector}_{mask}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,3),state,[(['battle_ai','enemies','3','words','3'],expected)])
            print('XENO_ENEMY_STORY_OPCODE_SOURCE_PASS opcodes=05,2c.0-11.21-23,47,58,62')
            # --- Commands that write encounter state: 28, 29, 2b, 4f, 63, 69, 74.
            # Each dispatcher table entry is a stub whose only call is the handler emulated below.
            assert [table_handler(opcode) for opcode in (0x28,0x29,0x2b,0x4f,0x50,0x63,0x69,0x74)]==[0x8007b3b0,0x8007b3e4,0x8007b4b8,0x8007cea4,0x8007cfb8,0x8007e154,0x8007e674,0x8007e934]
            entity=lambda slot,offset:0xccce8+slot*0x170+offset
            # 28 (8007b3b0 -> 80079ed8): byte property of the acting enemy. 6 is +5a, 9 is +5b.
            for enemy in (3,6,10):
                for selector,field,offset in ((6,'agility',0x5a),(9,'ether',0x5b),(2,'gear_engine_output',0xe0),(4,'attack',0x58),(5,'defence',0x59),(7,'armour',0x2d),(10,'ether_defence',0x5c),(11,'hit',0x5e),(12,'evade',0x5f),(13,'special_accuracy',0x60)):
                    assert BattleEnemyCompiler.BYTE_PROPERTIES[selector]==field
                    for value in (0,3,10,0x2e,255):
                        code=bytes((0x28,selector,value,0x77));cpu=machine(code,enemy-3)
                        before=bytes(cpu.mem_read(entity(enemy,0),0x170));finish(cpu,0x8007b3b0);after=bytes(cpu.mem_read(entity(enemy,0),0x170))
                        assert [index for index in range(0x170) if before[index]!=after[index]]==([offset] if value else []) and after[offset]==value
                        state=world(0,enemy);state['battle_slots'][str(enemy)].update(filled=True,agility=77,ether=88)
                        if field in ('agility','ether'):pass
                        else:
                            case(f'own_byte_property_{enemy}_{selector}_{value}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,enemy),state,[(['battle_slots',str(enemy),field],value),(['battle_slots',str(enemy),'agility'],77)]);continue
                        case(f'own_byte_property_{enemy}_{selector}_{value}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,enemy),state,[(['battle_slots',str(enemy),field],value),(['battle_slots',str(enemy),'ether' if field=='agility' else 'agility'],88 if field=='agility' else 77)])
            # 29 (8007b3e4 -> 8007a280): halfword property. 0 is +4e, 1 is +4c, 3 is +7e.
            for enemy in (3,4):
                for selector,field,offset in ((0,'max_hp',0x4e),(1,'hp',0x4c),(3,'status7e',0x7e),(6,'status84',0x84),(4,'status80',0x80),(23,'status38',0x38)):
                    for value in (0,350,400,0x8000,0xffff):
                        code=bytes((0x29,selector,value&255,value>>8));cpu=machine(code,enemy-3)
                        cpu.mem_write(entity(enemy,0x7c),struct.pack('<H',0x1234));finish(cpu,0x8007b3e4)
                        assert struct.unpack('<H',cpu.mem_read(entity(enemy,offset),2))[0]==value and struct.unpack('<H',cpu.mem_read(entity(enemy,0x7c),2))[0]==0x1234
                        state=world(0,enemy);state['battle_slots'][str(enemy)].update(filled=True,hp=50,max_hp=60,status7e=70,status7c=0x1234)
                        expected={'hp':50,'max_hp':60,'status7e':70};expected[field]=value
                        case(f'own_word_property_{enemy}_{selector}_{value}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,enemy),state,[(['battle_slots',str(enemy),key],number) for key,number in expected.items()])
            # 2b (8007b4b8): byte property b of the first masked entity of word[c] = byte[a].
            for enemy in (3,5):
                for selector,field,offset in ((9,'ether',0x5b),(6,'agility',0x5a)):
                    for value in (0,7,200):
                        code=bytes((0x2b,1,selector,2));cpu=machine(code,enemy-3)
                        cpu.mem_write(0xd3420+(enemy-3)*64+4,struct.pack('<H',1<<enemy));cpu.mem_write(0xd3430+(enemy-3)*64+1,bytes([value]));cpu.reg_write(UC_MIPS_REG_A2,5)
                        cpu.mem_write(entity(enemy,offset),bytes([99]));finish(cpu,0x8007b4b8)
                        assert cpu.mem_read(entity(enemy,offset),1)[0]==value and cpu.reg_read(UC_MIPS_REG_V0)==5 and cpu.mem_read(0xd2e5c,1)[0]==0
                        state=world(0,enemy);state['battle_slots'][str(enemy)].update(filled=True,agility=99,ether=99)
                        program=bytes((0x80,0,0,0,0x64,2,0,0,4,1,value,0))+code+bytes.fromhex('fdffffff')
                        case(f'self_byte_property_{enemy}_{selector}_{value}',BattleEnemyCompiler(program,0,len(program),enemy),state,[(['battle_slots',str(enemy),field],value),(['battle_slots',str(enemy),'ether' if field=='agility' else 'agility'],99)])
            # The two retail paths that stay rejected: a party target publishes context type 0x20 at
            # 800d2e5c and returns the cursor advanced; an empty mask writes the sentinel entity 11.
            for mask,target in ((1,0),(4,2),(0,11)):
                code=bytes((0x2b,1,9,2));cpu=machine(code);cpu.mem_write(0xd3424,struct.pack('<H',mask));cpu.mem_write(0xd3431,bytes([33]));cpu.reg_write(UC_MIPS_REG_A2,5);finish(cpu,0x8007b4b8)
                assert (cpu.mem_read(0xd2e5c,1)[0],cpu.reg_read(UC_MIPS_REG_V0),cpu.mem_read(entity(target,0x5b),1)[0])==((0x20,6,0) if target<3 else (0,5,33))
            # 4f (8007cea4): party twin of 50. Rows, placement bytes, +7c and +84 as 8007a628 reads them.
            for anchor_mask in (0,1,2,0x10,0x420):
                for situation in ('normal','dead','gone','stunned','hidden','withdrawn','protected','other_row','alone'):
                    state=world();slots=state['battle_slots']
                    for slot in (1,2):slots[str(slot)].update(filled=situation!='alone',row=0)
                    slots['2']['row']=1;slots['4']['row']=1;slots['10'].update(filled=True,row=3);slots['11']['row']=0
                    slots['1'].update(status7c={'dead':0x8000,'gone':0x4000,'stunned':2}.get(situation,0x3ffd if situation=='normal' else 0),hidden_state={'hidden':0x80,'withdrawn':1}.get(situation,0),
                                      status84=0x20 if situation=='protected' else 0xffdf if situation=='normal' else 0,row=1 if situation=='other_row' else 0)
                    slots['1']['hidden']=slots['1']['hidden_state']!=0
                    code=bytes((0x4f,5,2,0x99));cpu=machine(code);cpu.mem_write(0xd3424,struct.pack('<H',anchor_mask));cpu.mem_write(0xd3435,bytes([0xee]))
                    for slot in range(12):
                        row=slots[str(slot)];cpu.mem_write(0xc3eb4+slot*0x1c,bytes([row['row']]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([row.get('hidden_state',128 if row['hidden'] else 0)]))
                        if slot<11:cpu.mem_write(0xd2dcc+slot,bytes([int(row['filled'])]));cpu.mem_write(entity(slot,0x7c),struct.pack('<H',row['status7c']));cpu.mem_write(entity(slot,0x84),struct.pack('<H',row['status84']))
                    finish(cpu,0x8007cea4);expected=cpu.mem_read(0xd3435,1)[0]
                    state['battle_ai']['enemies']['3']['words']['2']=anchor_mask;state['battle_ai']['enemies']['3']['bytes']['5']=0xee
                    case(f'party_row_count_{anchor_mask}_{situation}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,3),state,[(['battle_ai','enemies','3','bytes','5'],expected)])
            # 69 (8007e674): the acting enemy's pending packet becomes a miss of amount zero.
            for enemy in (3,7,10):
                cpu=machine(bytes((0x69,9,9,9)),enemy-3);state=world(0,enemy)
                for slot in range(11):
                    cpu.mem_write(0xd2c54+slot*4,struct.pack('<I',1000+slot));cpu.mem_write(0xd2c88+slot,bytes([slot%3]))
                    state['battle_slots'][str(slot)].update(damage_amount=1000+slot,damage_type=slot%3)
                state['battle_slots'][str(enemy)]['filled']=True
                cpu.reg_write(UC_MIPS_REG_A0,enemy-3);finish(cpu,0x8007e674)
                expected=[]
                for slot in range(3,11):
                    amount=struct.unpack('<I',cpu.mem_read(0xd2c54+slot*4,4))[0];kind=cpu.mem_read(0xd2c88+slot,1)[0]
                    assert (amount,kind)==((0,4) if slot==enemy else (1000+slot,slot%3))
                    expected += [(['battle_slots',str(slot),'damage_amount'],amount),(['battle_slots',str(slot),'damage_type'],kind)]
                case(f'miss_packet_{enemy}',BattleEnemyCompiler(bytes.fromhex('69090909fdffffff'),0,8,enemy),state,expected)
            # 63 (8007e154): placement byte, then 800883ac (formation removal) unless bit 0x80 is set.
            # The following retail readers then run on the same machine: survivor count 59
            # (8007d610, any non-zero byte) and condition 9b (8007ef44, bit 0x80 only).
            for enemy,row,member,mounted in ((3,0,0,False),(4,1,2,False),(6,3,1,True),(10,2,3,False)):
                for value in (0,1,0x7f,0x80,0xff):
                    for count in (1,3,0):
                        code=bytes((0x63,value,7,8));cpu=machine(code,enemy-3);state=world(0,enemy);slots=state['battle_slots']
                        slots[str(enemy)].update(filled=True,row=row,member=member,mounted=mounted,hidden_state=0x80,hidden=True)
                        state['battle_formations']={str(index):dict(count=(index*5+1)&255,member_mask=0xff^index) for index in range(32)}
                        state['battle_formations'][str(row+8+(16 if mounted else 0))]=dict(count=count,member_mask=0x0f)
                        for index,cell in state['battle_formations'].items():cpu.mem_write(0xd301c+int(index)*4,bytes((cell['count'],cell['member_mask'])))
                        for slot in range(11):
                            actor=slots[str(slot)];cpu.mem_write(0xd2dcc+slot,bytes([int(actor['filled'])]));cpu.mem_write(0xc3eb4+slot*0x1c,bytes((actor['row'],actor.get('member',0),0,actor.get('hidden_state',128 if actor['hidden'] else 0))))
                            cpu.mem_write(0xd32a1+slot*8,bytes([int(actor['mounted'])]))
                        finish(cpu,0x8007e154)
                        assert cpu.mem_read(0xc3eb7+enemy*0x1c,1)[0]==value and bytes(cpu.mem_read(0xc3eb4+enemy*0x1c,2))==bytes((row,member))
                        expected=[(['battle_slots',str(enemy),'hidden_state'],value)]
                        for index in range(32):
                            cell=cpu.mem_read(0xd301c+index*4,2);expected += [(['battle_formations',str(index),'count'],cell[0]),(['battle_formations',str(index),'member_mask'],cell[1])]
                            changed=index==row+8+(16 if mounted else 0) and not value&0x80
                            assert tuple(cell)==(((count-1)&255,0x0f&~(1<<member)) if changed else (state['battle_formations'][str(index)]['count'],state['battle_formations'][str(index)]['member_mask']))
                        cpu.mem_write(0x100100,bytes((0x59,2,0,0)));cpu.mem_write(0x100000,struct.pack('<I',0x80100100));cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,enemy-3);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);finish(cpu,0x8007d610)
                        visible=cpu.mem_read(0xd3430+(enemy-3)*64+2,1)[0]
                        cpu.reg_write(UC_MIPS_REG_A0,enemy-3);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);finish(cpu,0x8007ef44);reserve=cpu.reg_read(UC_MIPS_REG_V0)
                        assert reserve==value>>7
                        expected += [(['battle_ai','enemies',str(enemy),'bytes','2'],visible),(['battle_ai','enemies',str(enemy),'bytes','3'],reserve)]
                        program=bytes((0x80,0,0,0))+code+bytes((0x59,2,0,0,0x9b,0,0,0,4,3,1,0))+bytes.fromhex('fdffffff 80000000 fdffffff')
                        case(f'placement_{enemy}_{value}_{count}',BattleEnemyCompiler(program,0,len(program),enemy),state,expected)
            # Command 56 (8007d340) chooses only reserve bodies: a placement byte without bit 0x80 is never revealed.
            for placement in (0,1,0x7f,0x80,0x81):
                state=world(2);state['battle_slots']['4'].update(hidden_state=placement,hidden=placement!=0)
                cpu=machine(bytes((0x56,0,0,0)));cpu.mem_write(0xd3420,struct.pack('<H',0xbeef))
                for slot in range(11):
                    actor=state['battle_slots'][str(slot)];cpu.mem_write(0xd2dcc+slot,bytes([int(actor['filled'])]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([actor.get('hidden_state',0)]))
                cpu.hook_add(UC_HOOK_CODE,lambda machine,address,size,data:(machine.reg_write(UC_MIPS_REG_V0,0),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8001bd40,end=0x8001bd40)
                cpu.hook_add(UC_HOOK_CODE,lambda machine,address,size,data:(machine.reg_write(UC_MIPS_REG_V0,1<<machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x80089c08,end=0x80089c08)
                finish(cpu,table_handler(0x56));expected=struct.unpack('<H',cpu.mem_read(0xd3420,2))[0]
                assert expected==(0x10 if placement&0x80 else 0)
                state['battle_ai']['enemies']['3']['words']['0']=0xbeef
                case(f'reserve_choice_{placement}',BattleEnemyCompiler(bytes.fromhex('56000000fdffffff'),0,8,3),state,[(['battle_ai','enemies','3','words','0'],expected),(['random_seed'],2)])
            # 74 (8007e934 -> 80078508 -> 80098af8): reload every slot. Only the kernel rand()
            # at 8003fa38 is supplied. The preceding 28 shows agility feeding the same reload.
            for seed,filled,agility_write in ((0,(0,3),None),(12345,(0,1,2,3,4,5,6,7,8,9,10),None),(7,(0,1,3,5,10),None),(99,(0,3,4),3),(99,(0,3,4),40),(4,(3,),0),(1,(0,1,2,3),255)):
                for mounted_party in (False,True):
                    enemy=3;code=bytes((0x74,1,8,0xb1));cpu=machine(code);state=world(seed);slots=state['battle_slots']
                    cpu.mem_write(0xc34b0,struct.pack('<I',0x800ccce8))
                    order=[(slot*7+3)%11 for slot in range(11)];cpu.mem_write(0xd2dd7,bytes([6]));cpu.mem_write(0xd2dd8,bytes(order));cpu.mem_write(0xd3298,bytes([1]))
                    state['battle_timing']=dict(enabled=True,cursor=6,order=order)
                    for slot in range(11):
                        actor=slots[str(slot)];actor.update(filled=slot in filled,mounted=mounted_party and slot<3,agility=(slot*5+2)%23,gear_agility=(slot*3+11)%19,action_modifier=(slot*2-1) if slot<3 else 0,
                                                            readiness=300+slot,readiness_saved=400+slot,readiness_ready=1 if slot%2 else -1,readiness_half=1)
                        cpu.mem_write(0xd2dcc+slot,bytes([int(actor['filled'])]));cpu.mem_write(entity(slot,0x5a),bytes([actor['agility']]));cpu.mem_write(entity(slot,0x13c),bytes([actor['gear_agility']]))
                        cpu.mem_write(entity(slot,0x15a),bytes([0x80 if actor['mounted'] else 0]))
                        if slot<3:cpu.mem_write(0xccce8+(0x2228+slot*0x690 if actor['mounted'] else 0x1058+slot*0x5f0)+0x27,struct.pack('<b',actor['action_modifier']))
                        cpu.mem_write(0xd2e06+slot*2,struct.pack('<H',300+slot));cpu.mem_write(0xd2df0+slot*2,struct.pack('<H',400+slot));cpu.mem_write(0xd2de4+slot,bytes([actor['readiness_ready']&255]));cpu.mem_write(0xd2e1c+slot*2,struct.pack('<H',1))
                    rng=[seed,0]
                    def rand(machine,address,size,data):
                        rng[0]=(rng[0]*1103515245+12345)&0xffffffff;rng[1]+=1
                        machine.reg_write(UC_MIPS_REG_V0,(rng[0]>>16)&32767);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
                    cpu.hook_add(UC_HOOK_CODE,rand,begin=0x8003fa38,end=0x8003fa38)
                    program=code
                    if agility_write is not None:
                        cpu.mem_write(0x100100,bytes((0x28,6,agility_write,0)));finish(cpu,0x8007b3b0);program=bytes((0x28,6,agility_write,0))+code
                        cpu.mem_write(0x100000,struct.pack('<I',0x80100100));cpu.reg_write(UC_MIPS_REG_A0,0x80100000);cpu.reg_write(UC_MIPS_REG_A1,0);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                    snapshot=bytes(cpu.mem_read(0xc3000,0x11000));finish(cpu,0x8007e934);result=bytes(cpu.mem_read(0xc3000,0x11000))
                    # Everything outside the four readiness arrays and 80098af8's three scratch pointers is unchanged,
                    # including the turn cursor 800d2dd7, the turn order 800d2dd8 and the clock flag 800d3298.
                    written={0xc3000+index for index in range(len(snapshot)) if snapshot[index]!=result[index]}
                    allowed=set(range(0xd2e06,0xd2e06+22))|set(range(0xd2df0,0xd2df0+22))|set(range(0xd2de4,0xd2de4+11))|set(range(0xd2e1c,0xd2e1c+22))|set(range(0xd2d6c,0xd2d70))|set(range(0xc3e00,0xc3e04))|set(range(0xc3dfc,0xc3e00))
                    assert written<=allowed and rng[1]==len(filled),(sorted(hex(address) for address in written-allowed),rng)
                    expected=[(['random_seed'],rng[0]),(['battle_timing','cursor'],6),(['battle_timing','enabled'],1)]+[(['battle_timing','order',str(index)],value) for index,value in enumerate(order)]
                    for slot in range(11):
                        values=(struct.unpack('<H',cpu.mem_read(0xd2e06+slot*2,2))[0],struct.unpack('<H',cpu.mem_read(0xd2df0+slot*2,2))[0],cpu.mem_read(0xd2de4+slot,1)[0],struct.unpack('<H',cpu.mem_read(0xd2e1c+slot*2,2))[0])
                        assert values[2:]==(0,0) and values[0]==values[1] and (slot in filled or values[0]==255)
                        expected += [(['battle_slots',str(slot),key],value) for key,value in zip(('readiness','readiness_saved','readiness_ready','readiness_half'),values)]
                    if agility_write is not None:expected.append((['battle_slots','3','agility'],agility_write))
                    case(f'reload_all_{seed}_{filled}_{agility_write}_{mounted_party}',BattleEnemyCompiler(program+bytes.fromhex('fdffffff'),0,len(program)+4,enemy),state,expected)
            print('XENO_ENEMY_STATE_OPCODE_SOURCE_PASS opcodes=28.2,28.4-7,28.9-13,29.0,29.1,29.3,29.4,29.6,29.23,2b.self,47.protected,4f,63,69,74 readers=56,59,9b')
            # Kislev decisions. Clauses dispatch from 8007f8c0 through 8006fe0c + (opcode-0x80)*4; each
            # predicate returns its truth in v0. A held clause runs the commands behind it (byte 15 = 1),
            # a failed one skips to the next clause (byte 15 = 2).
            executable=disc.executable();load=struct.unpack_from('<I',executable,24)[0]
            def kislev(code,enemy=0):
                cpu=machine(code,enemy);cpu.mem_write(load&0x1fffffff,executable[2048:]);return cpu
            clause=lambda opcode:struct.unpack_from('<I',overlay,0x8006fe0c-0x8006faf0+(opcode-0x80)*4)[0]
            assert [clause(opcode) for opcode in (0x84,0x89,0x93,0x94)]==[0x8007f974,0x8007f9d8,0x8007faa0,0x8007fab4]
            tail=bytes.fromhex('04 0f 01 00 fd ff ff ff 80 00 00 00 04 0f 02 00 fd ff ff ff');clauses=0
            for opcode,handler,bank,literal in ((0x84,0x8007ea08,'words',True),(0x86,0x8007ea84,'words',True),(0x87,0x8007eac8,'bytes',False),(0x88,0x8007eb08,'words',False),(0x89,0x8007eb50,'bytes',False),(0x8a,0x8007eb90,'words',False),
                    (0x8b,0x8007ebd8,'bytes',True),(0x8c,0x8007ec10,'words',True),(0x8d,0x8007ec54,'bytes',False),(0x8e,0x8007ec94,'words',False),(0x91,0x8007ed58,'bytes',False),(0x92,0x8007ed98,'words',False),(0x93,0x8007ede0,'fixed',False),(0x94,0x8007ee28,'fixed',False)):
                limit=255 if bank=='bytes' else 65535
                for left,right in ((0,0),(1,0),(0,1),(7,7),(6,3),(3,6),(limit,limit),(limit,limit-1),(limit-1,limit),(0x80 if bank=='bytes' else 0x8000,1),(0x100&limit,0x100&limit)):
                    if bank=='fixed':
                        # Cells are loaded by 06 (8007a968), which stores its literal shifted left four bits.
                        code=bytes((opcode,1,2,0));prefix=bytes((6,1,left&255,left>>8,6,2,right&255,right>>8));cpu=kislev(code)
                        cpu.mem_write(0xd3410+4,struct.pack('<I',left<<4));cpu.mem_write(0xd3410+8,struct.pack('<I',right<<4));state=world()
                    else:
                        code=bytes((opcode,1,right&255,right>>8)) if literal else bytes((opcode,1,2,0));prefix=b'';cpu=kislev(code);state=world()
                        base,width,form=(0xd3430,1,'<B') if bank=='bytes' else (0xd3420,2,'<H')
                        cpu.mem_write(base+width,struct.pack(form,left));state['battle_ai']['enemies']['3'][bank]['1']=left
                        if not literal:cpu.mem_write(base+width*2,struct.pack(form,right));state['battle_ai']['enemies']['3'][bank]['2']=right
                    finish(cpu,handler);held=cpu.reg_read(UC_MIPS_REG_V0)&255
                    assert held in (0,1)
                    code=prefix+code+tail;clauses+=1
                    case(f'clause_{opcode:02x}_{left}_{right}',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','bytes','15'],1 if held else 2)])
            # Resource cell 2e (8007b6c0): selector 1 reads +104 (Gear HP) of the first masked combatant.
            assert table(0x2e)==0x8007f348 and table(0x4b)==0x8007f588 and table(0x73)==0x8007f864
            for mask,points in ((8,{3:480}),(0x18,{3:320,4:9999}),(0x10,{3:320,4:4800}),(0,{3:320}),(0x400,{10:77}),(1,{0:0})):
                code=bytes((0x2e,3,1,1));cpu=kislev(code);cpu.mem_write(0xd3422,struct.pack('<H',mask));cpu.mem_write(0xd3410+12,struct.pack('<I',0xdeadbeef))
                for slot,value in points.items():cpu.mem_write(0xccce8+slot*0x170+0x104,struct.pack('<I',value))
                finish(cpu,0x8007b6c0);expected=struct.unpack('<I',cpu.mem_read(0xd3410+12,4))[0]
                assert expected==points.get(next((slot for slot in range(11) if mask&(1<<slot)),11),0)
                if any(slot not in (0,3) for slot in points):continue
                # The converted case gives enemy 3 its Gear HP through 06 and 2f, then reads it (or party slot 0) back.
                own=points.get(3,0);state=world();state['battle_ai']['enemies']['3']['words']['1']=mask
                code=bytes((0x64,0,0,0,6,0,(own>>4)&255,own>>12,0x2f,0,1,0,6,3,0xff,0xff))+code+bytes.fromhex('fdffffff')
                case(f'resource_cell_{mask}_{sorted(points.items())}',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_ai','enemies','3','fixed','3'],expected),(['battle_slots','3','gear_hp'],own)])
            for selector in (0,3,255):
                cpu=kislev(bytes((0x2e,3,selector,1)));cpu.mem_write(0xd3410+12,struct.pack('<I',0x1234));cpu.mem_write(0xd3422,struct.pack('<H',8));finish(cpu,0x8007b6c0)
                assert struct.unpack('<I',cpu.mem_read(0xd3410+12,4))[0]==0x1234
                code=bytes((6,3,0x23,0x01,0x2e,3,selector,1,253,255,255,255))
                case(f'resource_cell_selector_{selector}',BattleEnemyCompiler(code,0,len(code),3),world(),[(['battle_ai','enemies','3','fixed','3'],0x1230)])
            # Mounted ally 4b (8007cb20): random mounted enemy passing 8007a628; 8001bd40 draws only between several.
            choices=0
            for seed in (0,1,2,77,0x12345678):
                for mounted,hidden,statuses,protected in (((),(),{},()),((5,),(),{},()),((4,5),(),{},()),((3,4,5,8),(),{},()),((0,1,4),(),{},()),((4,5),(4,),{},()),((4,5,8),(),{5:0x4000},()),((4,5,8),(),{5:2,8:0x8000},()),((4,5,8),(),{},(4,)),((3,4,5,8),(),{},(3,8)),((4,9),(),{},())):
                    for allow in (0,1):
                        code=bytes((0x4b,2,allow,0));cpu=kislev(code);state=world(seed);cpu.mem_write(0x8005a1fc&0x1fffffff,struct.pack('<I',seed));cpu.mem_write(0xd3424,struct.pack('<H',0xbeef))
                        for slot in range(11):
                            filled=slot in (0,1,3,4,5,8)
                            state['battle_slots'][str(slot)].update(filled=filled,hidden=slot in hidden,mounted=slot in mounted and filled,status7c=statuses.get(slot,0) if filled else 0,status84=32 if slot in protected and filled else 0)
                            cpu.mem_write(0xd2dcc+slot,bytes([int(filled)]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([128 if slot in hidden else 0]));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',statuses.get(slot,0)))
                            cpu.mem_write(0xccd6c+slot*0x170,struct.pack('<H',32 if slot in protected else 0));cpu.mem_write(0xd32a1+slot*8,bytes([int(slot in mounted and filled)]))
                        finish(cpu,0x8007cb20);selected=struct.unpack('<H',cpu.mem_read(0xd3424,2))[0];after=struct.unpack('<I',cpu.mem_read(0x8005a1fc&0x1fffffff,4))[0]
                        state['battle_ai']['enemies']['3']['words']['2']=0xbeef;code+=bytes.fromhex('fdffffff');choices+=1
                        case(f'mounted_ally_{seed}_{mounted}_{hidden}_{sorted(statuses.items())}_{protected}_{allow}',BattleEnemyCompiler(code,0,len(code),3),state,[(['random_seed'],after),(['battle_ai','enemies','3','words','2'],selected)])
            # Other-row ally 44 (8007c33c): the 4b loop for unmounted enemies whose row byte (800c3eb4) differs
            # from the acting enemy's (slot 3).
            assert table_handler(0x44)==0x8007c33c
            others=0
            for seed in (0,1,2,77,0x12345678):
                for rows,mounted,hidden,statuses,protected in (({},(),(),{},()),({4:1},(),(),{},()),({4:1,5:1,8:2},(),(),{},()),({4:1,5:1,8:2},(5,),(),{},()),({4:1,5:1,8:2},(),(4,),{},()),
                        ({4:1,5:1,8:2},(),(),{5:2,8:0x4000},()),({4:1,5:1,8:2},(),(),{},(4,8)),({0:1,1:1,4:1},(),(),{},()),({4:0,5:3,8:3},(),(),{},())):
                    for allow in (0,1):
                        code=bytes((0x44,2,allow,0));cpu=kislev(code);state=world(seed);cpu.mem_write(0x8005a1fc&0x1fffffff,struct.pack('<I',seed));cpu.mem_write(0xd3424,struct.pack('<H',0xbeef))
                        for slot in range(11):
                            filled=slot in (0,1,3,4,5,8);row=rows.get(slot,0)
                            state['battle_slots'][str(slot)].update(filled=filled,row=row,hidden=slot in hidden,mounted=slot in mounted and filled,status7c=statuses.get(slot,0) if filled else 0,status84=32 if slot in protected and filled else 0)
                            cpu.mem_write(0xd2dcc+slot,bytes([int(filled)]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([128 if slot in hidden else 0]));cpu.mem_write(0xc3eb4+slot*0x1c,bytes([row]));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',statuses.get(slot,0)))
                            cpu.mem_write(0xccd6c+slot*0x170,struct.pack('<H',32 if slot in protected else 0));cpu.mem_write(0xd32a1+slot*8,bytes([int(slot in mounted and filled)]))
                        finish(cpu,0x8007c33c);selected=struct.unpack('<H',cpu.mem_read(0xd3424,2))[0];after=struct.unpack('<I',cpu.mem_read(0x8005a1fc&0x1fffffff,4))[0]
                        state['battle_ai']['enemies']['3']['words']['2']=0xbeef;code+=bytes.fromhex('fdffffff');others+=1
                        case(f'other_row_ally_{seed}_{sorted(rows.items())}_{mounted}_{hidden}_{sorted(statuses.items())}_{protected}_{allow}',BattleEnemyCompiler(code,0,len(code),3),state,[(['random_seed'],after),(['battle_ai','enemies','3','words','2'],selected)])
            print(f'XENO_ENEMY_OTHER_ROW_ALLY_SOURCE_PASS opcode=44 cases={others}')
            # Weakest enemy 48 (8007c75c): 47 over the enemy slots 3..10.
            assert table_handler(0x48)==0x8007c75c
            weakest=0
            for points,filled,hidden,statuses,protected in (({3:50,4:40,5:60},(3,4,5),(),{},()),({3:50,4:50,8:50},(3,4,8),(),{},()),({3:10,4:20,5:30},(3,4,5),(3,),{},()),
                    ({3:10,4:20,5:30},(3,4,5),(),{3:2,4:0x8000},()),({3:10,4:20,5:30},(3,4,5),(),{3:0x4000},()),({3:30,4:20,10:10},(3,4,10),(),{},(4,10)),({3:0,4:65535},(3,4),(),{},()),({},(),(),{},())):
                for allow in (1,0):
                    code=bytes((0x48,1,allow,0));cpu=kislev(code);state=world()
                    for slot in range(11):
                        isfilled=slot in filled
                        cpu.mem_write(0xccd34+slot*0x170,struct.pack('<H',points.get(slot,0)));cpu.mem_write(0xccd64+slot*0x170,struct.pack('<H',statuses.get(slot,0)));cpu.mem_write(0xccd6c+slot*0x170,struct.pack('<H',32 if slot in protected else 0))
                        cpu.mem_write(0xd2dcc+slot,bytes([int(isfilled)]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([128 if slot in hidden else 0]))
                        if slot>=3:state['battle_slots'][str(slot)].update(filled=isfilled,hidden=slot in hidden,status7c=statuses.get(slot,0) if isfilled else 0,status84=32 if slot in protected and isfilled else 0,hp=points.get(slot,0) if isfilled else 0)
                    if 3 not in filled:continue
                    cpu.mem_write(0xd3422,struct.pack('<H',0xbeef));finish(cpu,0x8007c75c);expected=struct.unpack('<H',cpu.mem_read(0xd3422,2))[0]
                    state['battle_ai']['enemies']['3']['words']['1']=0xbeef;weakest+=1
                    case(f'weakest_enemy_{sorted(points.items())}_{filled}_{hidden}_{sorted(statuses.items())}_{protected}_{allow}',BattleEnemyCompiler(code+bytes.fromhex('fdffffff'),0,8,3),state,[(['battle_ai','enemies','3','words','1'],expected)])
            print(f'XENO_ENEMY_WEAKEST_ENEMY_SOURCE_PASS opcode=48 cases={weakest}')
            # Forced turn 73 (8007e8e0): 800d2dc0 = first masked slot + 1; the selector's use of it is checked
            # against 800723e0 by validate_battle_readiness.py.
            for mask in (1,8,0x18,0x400,0x7ff,0):
                code=bytes((0x73,1,0,0));cpu=kislev(code);cpu.mem_write(0xd3422,struct.pack('<H',mask));finish(cpu,0x8007e8e0);named=cpu.mem_read(0xd2dc0,1)[0]
                assert named==next((slot for slot in range(11) if mask&(1<<slot)),11)+1
                state=world();state['battle_ai']['enemies']['3']['words']['1']=mask;code+=bytes.fromhex('fdffffff')
                case(f'forced_turn_{mask}',BattleEnemyCompiler(code,0,len(code),3),state,[(['battle_turns','forced_actor'],named)])
            print(f'XENO_ENEMY_KISLEV_OPCODE_SOURCE_PASS clauses=84,86..8e,91..94 commands=2e,4b,73 clause_cases={clauses} mounted_ally_cases={choices}')
            source=disc.file(disc.dirs[13]+2)
            package=BattleAssetImporter(disc,15,5).enemy_decisions()
        # Independent behavioral expectations for both original turn routines.
        # This is a battle-specific oracle, not another bytecode interpreter.
        for enemy_type,slot in ((0,3),(1,4)):
            for seed in range(64):
                for situation in ('same_row','other_row','gear','dead','hidden','untargetable'):
                    state=world(seed,slot); slots=state['battle_slots']
                    slots[str(slot)]['row']=0 if situation!='other_row' else 1
                    slots['0']['mounted']=situation=='gear'
                    slots['0']['status7c']=2 if situation=='dead' else 0
                    slots['0']['hidden']=situation=='hidden'
                    slots['0']['status84']=32 if situation=='untargetable' else 0
                    rng=seed
                    def roll(maximum):
                        nonlocal rng
                        rng=(rng*1103515245+12345)&0xffffffff
                        return ((rng>>16)&255)%(maximum+1)
                    def select(mode):
                        tested=set()
                        while len(tested)<3:
                            candidate=roll(2);tested.add(candidate)
                            actor=slots[str(candidate)]
                            if not actor['filled'] or actor['hidden'] or actor['status7c']&0xc002 or actor['status84']&32:continue
                            if actor['mounted']!=(mode=='gear'):continue
                            if mode=='same' and actor['row']!=slots[str(slot)]['row']:continue
                            if mode=='other' and actor['row']==slots[str(slot)]['row']:continue
                            return 1<<candidate
                        return 0
                    plan=[]
                    def context(kind,mask=0,byte1=0,byte2=0,byte3=0,word4=0):
                        plan.append([kind,byte1,byte2,byte3,word4&255,word4>>8,mask&255,mask>>8])
                    if enemy_type==0:
                        same=select('same');other=select('other')
                        row=slots[str((other&-other).bit_length()-1)]['row'] if other else slots['11']['row']
                        count=sum(actor['filled'] and not actor['hidden'] and not actor['status7c']&0xc002 and not actor['status84']&32 and actor['row']==row for key,actor in slots.items() if 3<=int(key)<11)
                        variant=roll(255)%2
                        if same:
                            context(2,same)
                            if variant==0:
                                context(12,byte3=10)
                                for attack in (30,31,31):context(1,same,1,attack)
                            else:context(1,same,2,29)
                        elif count<=3:context(2,other)
                        else:
                            context(15,1<<slot);context(4,1<<slot,word4=8);context(14,word4=5)
                    else:
                        same=select('same');foot=select('foot');gear=select('gear');variant=roll(255)%3
                        if not foot:context(2,gear);context(1,gear,3,31)
                        elif not same:context(14)
                        else:
                            context(2,same)
                            if variant==0:context(12,byte3=11);context(1,same,9,29)
                            else:context(1,same,3,31)
                    expected=[(['random_seed'],rng)]
                    expected += [(['battle_ai','contexts',str(i),str(j)],value) for i,row in enumerate(plan) for j,value in enumerate(row)]
                    expected += [(['battle_ai','contexts',str(len(plan)),'0'],0)]
                    expected += [(['battle_ai','plan_length'],len(plan))]
                    for index,row in enumerate(plan):
                        semantic=dict(kind={1:'attack',2:'approach',4:'animation',12:'show_name',14:'delay',15:'camera'}[row[0]],damage_record=row[1],animation=(row[2]+128)%256-128,name=row[3],argument=((row[4]+row[5]*256+32768)%65536)-32768,target_mask=row[6]+row[7]*256,delay=row[4])
                        expected += [(['battle_ai','plan',str(index),field],value) for field,value in semantic.items()]

                    case(f'mountain_{enemy_type}_{seed}_{situation}',BattleEnemyCompiler.from_enemy_set(source,enemy_type,slot),state,expected)
        # End-turn behavior is independent from selecting an attack. The insect
        # retains injected descriptor bytes and changes its drops only when dead
        # with the exact source descriptor pair. No RNG draw occurs here.
        assert BattleEnemyCompiler.from_enemy_set(source,0,3,program=3) is None
        assert BattleEnemyCompiler.from_enemy_set(source,1,4,program=2) is None
        for hp in (0,1,65535):
            for descriptor in (0,16,17):
                for flags in (0,2,3):
                    state=world(123,4);state['battle_slots']['4']['hp']=hp
                    state['battle_ai']['enemies']['4']['bytes'].update({'9':descriptor,'11':flags})
                    special=hp==0 and descriptor==16 and flags==2
                    expected=[(['random_seed'],123),(['battle_ai','enemies','4','words','1'],hp),(['battle_ai','contexts','0','0'],0 if special else 14)]
                    for drop in ('primary','secondary'):
                        for field,value in (('class',2),('item',59),('chance',100)):
                            key=f'{drop}_drop_{field}';state['battle_slots']['4'][key]=99
                            expected.append((['battle_slots','4',key],value if special else 99))
                    case(f'mountain_end_turn_{hp}_{descriptor}_{flags}',BattleEnemyCompiler.from_enemy_set(source,1,4,program=3),state,expected)
        # Exercise the installer's production catalogue with every enemy present:
        # only the chosen turn runs and publishes a completed action plan.
        for slot in (-1,3,4,5):
            state=world(); state.update(copy.deepcopy(package['initial_world']))
            state['battle_ai']['turn_slot']=slot
            expected=[dict(path=['battle_ai','turn_slot'],value=-1),dict(path=['battle_ai','ready_slot'],value=slot)]
            if slot>=0:
                state['battle_slots'][str(slot)]['row']=0
                expected.append(dict(path=['battle_ai','contexts','0','0'],value=2))
            cases.append(dict(name=f'installed_encounter_turn_{slot}',catalog=package['catalog'],world=state,configuration=package['configuration'],expected=expected))
        state=world();state.update(copy.deepcopy(package['initial_world']));state['battle_ai']['end_turn_slot']=4
        cases.append(dict(name='installed_end_turn_lifecycle',catalog=package['catalog'],world=state,configuration=package['configuration'],expected=[dict(path=['battle_ai','end_turn_slot'],value=-1),dict(path=['battle_ai','turn_slot'],value=-1),dict(path=['battle_ai','ready_slot'],value=4),dict(path=['battle_ai','ready_program'],value='end_turn')]))
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(cases))
        print(f'XENO_ENEMY_DECISIONS_EXPORTED cases={len(cases)}')
        return
    with tempfile.TemporaryDirectory(prefix='xeno-enemy-decisions-') as temporary:
        fixture=Path(temporary)/'enemy-cases.json';fixture.write_text(json.dumps(cases))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--enemy-cases='+str(fixture)],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_NATIVE_ENEMY_DECISIONS_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout,end='')


if __name__=='__main__':main()
