"""Compare native readiness ticks with the owned retail BattleTimeProgress."""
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
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def retail_tick(overlay,state):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    from unicorn.mips_const import UC_MIPS_REG_RA,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(0x6faf0,overlay)
    cpu.mem_write(0xd3298,bytes([int(state['battle']['time_enabled'])]))
    for slot in range(11):
        actor=state['battle_slots'][str(slot)]
        cpu.mem_write(0xd2dcc+slot,bytes([int(actor['filled'])]))
        cpu.mem_write(0xd2de4+slot,bytes([actor['readiness_ready']&255]))
        for base,key in ((0xd2e06,'readiness'),(0xd2e1c,'readiness_half')):
            cpu.mem_write(base+slot*2,struct.pack('<H',actor[key]))
        for offset,key in ((0x7c,'status7c'),(0x80,'status80'),(0x84,'status84'),(0x86,'status86')):
            cpu.mem_write(0xccce8+slot*0x170+offset,struct.pack('<H',actor[key]))
        cpu.mem_write(0xccce8+slot*0x170+0x15c,bytes([actor['stop_ticks']]))
    cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    cpu.emu_start(0x8007171c,0x801ff000,count=10000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    result=copy.deepcopy(state)
    for slot in range(11):
        actor=result['battle_slots'][str(slot)]
        actor['readiness_ready']=struct.unpack('<b',cpu.mem_read(0xd2de4+slot,1))[0]
        for base,key in ((0xd2e06,'readiness'),(0xd2e1c,'readiness_half'),(0xccce8+0x7c,'status7c')):
            actor[key]=struct.unpack('<H',cpu.mem_read(base+slot*(0x170 if key=='status7c' else 2),2))[0]
        actor['stop_ticks']=cpu.mem_read(0xccce8+slot*0x170+0x15c,1)[0]
    return result


def retail_reload(overlay,slot,actor,seed):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_V0,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_SP
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0xc34b0,struct.pack('<I',0x800ccce8))
    cpu.mem_write(0xccce8+slot*0x170+0x5a,bytes([actor['agility']]))
    cpu.mem_write(0xccce8+slot*0x170+0x13c,bytes([actor['gear_agility']]))
    cpu.mem_write(0xccce8+slot*0x170+0x15a,bytes([0x80 if actor['mounted'] else 0]))
    if slot<3:
        record=0x2228+slot*0x690 if actor['mounted'] else 0x1058+slot*0x5f0
        cpu.mem_write(0xccce8+record+0x27,struct.pack('<b',actor['action_modifier']))
    draws=0
    def rng(machine,address,size,data):
        nonlocal seed,draws
        seed=(seed*1103515245+12345)&0xffffffff;draws+=1
        machine.reg_write(UC_MIPS_REG_V0,(seed>>16)&32767)
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,rng,begin=0x8003fa38,end=0x8003fa38)
    cpu.reg_write(UC_MIPS_REG_A0,slot);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(0x80098af8,0x801ff000,count=10000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and draws==1
    return cpu.reg_read(UC_MIPS_REG_V0),seed


def retail_initialize(executable,overlay,loader,state):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_V0,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_SP
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    address,size=struct.unpack_from('<2I',executable,0x18)
    cpu.mem_write(address&0x1fffffff,executable[0x800:0x800+size]);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x1e4000,loader)
    cpu.mem_write(0xc34b0,struct.pack('<I',0x800ccce8))
    for slot in range(11):
        actor=state['battle_slots'][str(slot)]
        cpu.mem_write(0xd2dcc+slot,bytes([int(actor['filled'])]))
        cpu.mem_write(0xccce8+slot*0x170+0x5a,bytes([actor['agility']]))
        cpu.mem_write(0xccce8+slot*0x170+0x13c,bytes([actor['gear_agility']]))
        cpu.mem_write(0xccce8+slot*0x170+0x15a,bytes([0x80 if actor['mounted'] else 0]))
        cpu.mem_write(0xccce8+slot*0x170+0x34,struct.pack('<H',actor['status34']))
        if slot<3:
            record=0x2228+slot*0x690 if actor['mounted'] else 0x1058+slot*0x5f0
            cpu.mem_write(0xccce8+record+0x27,struct.pack('<b',actor['action_modifier']))
    seed=state['random_seed']
    def rng(machine,address,size,data):
        nonlocal seed
        seed=(seed*1103515245+12345)&0xffffffff
        machine.reg_write(UC_MIPS_REG_V0,(seed>>16)&32767);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,rng,begin=0x8003fa38,end=0x8003fa38)
    cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(0x801e4e7c,0x801ff000,count=100000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    assertions=[dict(path=['random_seed'],value=seed),dict(path=['battle','turn_cursor'],value=cpu.mem_read(0xd2dd7,1)[0])]
    order=cpu.mem_read(0xd2dd8,11)
    for index,value in enumerate(order):assertions.append(dict(path=['battle','turn_order',str(index)],value=value))
    for slot in range(11):
        for base,key in ((0xd2e06,'readiness'),(0xd2df0,'readiness_saved'),(0xd2e1c,'readiness_half')):
            assertions.append(dict(path=['battle_slots',str(slot),key],value=struct.unpack('<H',cpu.mem_read(base+slot*2,2))[0]))
        assertions.append(dict(path=['battle_slots',str(slot),'readiness_ready'],value=cpu.mem_read(0xd2de4+slot,1)[0]))
    return assertions


def retail_forced_select(overlay,cursor,order,slots,forced):
    """Turn selector 800723e0 with a combatant named in 800d2dc0 (enemy decision 73, 8007e8e0)."""
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_SP
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0xc3eac,struct.pack('<I',0x80100000))
    cpu.mem_write(0xd2dd7,bytes([cursor]));cpu.mem_write(0xd2dd8,bytes(order));cpu.mem_write(0xd2dc0,bytes([forced]))
    cpu.mem_write(0xd2de4,bytes(slots[str(slot)]['readiness_ready']&255 for slot in range(11)))
    for slot in range(11):cpu.mem_write(0xd2e06+slot*2,struct.pack('<H',slots[str(slot)]['readiness']))
    def turn_boundary(machine,address,size,data):machine.emu_stop()
    cpu.hook_add(UC_HOOK_CODE,turn_boundary,begin=0x80071b94,end=0x80071b94)
    cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.emu_start(0x800723e0,0x801ff000,count=10000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x80071b94
    return (cpu.mem_read(0x1002d3,1)[0]-1,cpu.mem_read(0xd2dd7,1)[0],cpu.mem_read(0xd2dc0,1)[0],
        [struct.unpack('<b',cpu.mem_read(0xd2de4+slot,1))[0] for slot in range(11)],[struct.unpack('<H',cpu.mem_read(0xd2e06+slot*2,2))[0] for slot in range(11)])


def retail_select(overlay,cursor,order,slots):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_T0,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0xc3eac,struct.pack('<I',0x80100000))
    cpu.mem_write(0xd2dd7,bytes([cursor]));cpu.mem_write(0xd2dd8,bytes(order))
    cpu.mem_write(0xd2de4,bytes(slots[str(slot)]['readiness_ready']&255 for slot in range(11)))
    def turn_boundary(machine,address,size,data):machine.emu_stop()
    cpu.hook_add(UC_HOOK_CODE,turn_boundary,begin=0x80071b94,end=0x80071b94)
    cpu.reg_write(UC_MIPS_REG_T0,1);cpu.emu_start(0x80072458,0x801ff000,count=10000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x80071b94
    return cpu.mem_read(0x1002d3,1)[0]-1,cpu.mem_read(0xd2dd7,1)[0]


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(root/'disc1.bin') as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));loader=disc.file(disc.dirs[12]+2)
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    package=BattleRulesCompiler.readiness();reload=BattleRulesCompiler.readiness_reload();initialize=BattleRulesCompiler.readiness_initialize();selection=BattleRulesCompiler.turn_selection();cases=[]
    variants=[{},dict(status84=0x8000),dict(status86=0x8000),dict(status7c=0x1000),dict(status7c=0x1000,readiness_half=1),dict(status7c=0x1000,status84=0x8000,readiness_half=1),dict(status7c=0x2000,stop_ticks=1),dict(status7c=0x2000,status84=0x8000,stop_ticks=1),dict(status7c=0x2000,stop_ticks=0),dict(status7c=0x3080,readiness_half=1,stop_ticks=1),dict(status7c=0x80),dict(status80=0x1000),dict(readiness_ready=1),dict(readiness_ready=-1),dict(filled=False)]
    for enabled in (False,True):
        for countdown in (0,1,2,255,32767,32768,65535):
            for variant,changes in enumerate(variants):
                slots={str(slot):dict(filled=True,readiness=countdown,readiness_ready=0,readiness_half=0,stop_ticks=2,status7c=0,status80=0,status84=0,status86=0) for slot in range(11)}
                for slot in (0,3,10):slots[str(slot)].update(changes)
                state=copy.deepcopy(package['initial_world']);state['battle'].update(time_request=1,time_enabled=enabled);state['battle_slots']=slots
                expected=retail_tick(overlay,state);assertions=[dict(path=['battle','time_completed'],value=1)]
                for slot in range(11):
                    for key in ('readiness','readiness_ready','readiness_half','stop_ticks','status7c'):
                        assertions.append(dict(path=['battle_slots',str(slot),key],value=expected['battle_slots'][str(slot)][key]))
                cases.append(dict(name=f'readiness_{enabled}_{countdown}_{variant}',catalog_id='readiness',world=state,expected=assertions,configuration=dict(transition_budget=1024)))
    for slot in (0,2,3,10):
        for mounted in ((False,True) if slot<3 else (False,)):
            for agility in (0,1,18,19,255):
                for modifier in (-128,0,127):
                    for seed in (0,3,11):
                        actor=dict(mounted=mounted,agility=agility,gear_agility=(agility+1)&255,action_modifier=modifier)
                        value,rng=retail_reload(overlay,slot,actor,seed)
                        state=copy.deepcopy(reload['initial_world']);state['battle']['reload_slot']=slot;state.update(random_seed=seed,battle_slots={str(slot):actor})
                        assertions=[dict(path=['battle','reload_slot'],value=-1),dict(path=['battle','reload_completed_slot'],value=slot),dict(path=['battle','reload_value'],value=value),dict(path=['random_seed'],value=rng)]
                        cases.append(dict(name=f'reload_{slot}_{mounted}_{agility}_{modifier}_{seed}',catalog_id='reload',world=state,expected=assertions,configuration=dict(transition_budget=1024)))
    executable_path=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--executable=')),None)
    if executable_path is not None:
        executable=executable_path.read_bytes();assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
        for seed in range(16):
            for roster in ((),(0,3,4),(0,1,3,4,5),tuple(range(11))):
                slots={str(slot):dict(filled=slot in roster,mounted=slot==0 and seed%2==1,agility=18 if seed>=8 else (slot+7)%22,gear_agility=slot+1,action_modifier=-2 if seed%3==0 else 0,status34=0x200 if slot==3 and seed%2==0 else 0) for slot in range(11)}
                state=copy.deepcopy(reload['initial_world']);state['battle'].update(initialize['initial_world']['battle']);state['battle']['initialize_request']=1;state.update(random_seed=seed,battle_slots=slots)
                assertions=retail_initialize(executable,overlay,loader,state)+[dict(path=['battle','initialize_completed'],value=1)]
                cases.append(dict(name=f'initialize_{seed}_{len(roster)}',catalog_id='initialize',world=state,expected=assertions,configuration=dict(transition_budget=4096)))
    for cursor in range(11):
        for order in (list(range(11)),[6,1,10,3,0,8,7,5,9,2,4]):
            for ready in (0,1,1<<10,(1<<3)|(1<<7),2047):
                slots={str(slot):dict(readiness_ready=1 if ready&(1<<slot) else -1 if slot%2 else 0,readiness=100 if ready&(1<<slot) else 0) for slot in range(11)}
                active,following=retail_select(overlay,cursor,order,slots)
                state=copy.deepcopy(selection['initial_world']);state['battle'].update(select_request=1,turn_cursor=cursor,turn_order=order);state['battle_slots']=slots
                assertions=[dict(path=['battle','active_slot'],value=active),dict(path=['battle','turn_cursor'],value=following),dict(path=['battle','select_completed'],value=1)]
                cases.append(dict(name=f'selection_{cursor}_{order[0]}_{ready}',catalog_id='selection',world=state,expected=assertions,configuration=dict(transition_budget=1024)))
    # A combatant named by an enemy decision takes the turn before the order is walked, whoever is ready.
    forced_cases=0
    for cursor in (0,4,10):
        for forced in (0,1,4,8,11):
            for ready in (0,1<<3,(1<<0)|(1<<7),2047):
                slots={str(slot):dict(filled=True,readiness_ready=1 if ready&(1<<slot) else 0,readiness=0 if ready&(1<<slot) else 37+slot) for slot in range(11)}
                order=[6,1,10,3,0,8,7,5,9,2,4]
                active,following,remaining,flags,counters=retail_forced_select(overlay,cursor,order,slots,forced)
                if forced:assert (active,following,remaining)==(forced-1,cursor,0) and flags[forced-1]==1 and counters[forced-1]==0
                state=copy.deepcopy(selection['initial_world']);state['battle'].update(select_request=1,turn_cursor=cursor,turn_order=order,forced_actor=forced);state['battle_slots']=slots
                assertions=[dict(path=['battle','active_slot'],value=active),dict(path=['battle','turn_cursor'],value=following),dict(path=['battle','forced_actor'],value=remaining),dict(path=['battle','select_completed'],value=1)]
                for slot in range(11):assertions+=[dict(path=['battle_slots',str(slot),'readiness_ready'],value=flags[slot]),dict(path=['battle_slots',str(slot),'readiness'],value=counters[slot])]
                cases.append(dict(name=f'forced_selection_{cursor}_{forced}_{ready}',catalog_id='selection',world=state,expected=assertions,configuration=dict(transition_budget=1024)));forced_cases+=1
    print(f'XENO_BATTLE_FORCED_TURN_SOURCE_PASS cases={forced_cases} selector=800723e0 named_byte=800d2dc0')
    export=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--export-cases=')),None)
    if export:
        Path(export).write_text(json.dumps(dict(catalogs=dict(readiness=package['catalog'],reload=reload['catalog'],initialize=reload['catalog']+initialize['catalog'],selection=selection['catalog']),cases=cases)))
        print(f'XENO_READINESS_CASES_EXPORTED cases={len(cases)} retail_initialize={int(executable_path is not None)}')
        return
    with tempfile.TemporaryDirectory(prefix='xeno-readiness-') as temporary:
        path=Path(temporary)/'readiness-cases.json';path.write_text(json.dumps(dict(catalogs=dict(readiness=package['catalog'],reload=reload['catalog'],initialize=reload['catalog']+initialize['catalog'],selection=selection['catalog']),cases=cases)))
        result=subprocess.run(['dotnet','run','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--',str(path)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_TYPED_READINESS_PASS' in result.stdout,result.stdout+result.stderr
    print(f'XENO_BATTLE_READINESS_PASS cases={len(cases)} retail_tick=1 retail_reload=1 retail_selection=1 retail_initialize={int(executable_path is not None)} native_commands=1')


if __name__=='__main__':main()
