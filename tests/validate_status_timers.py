"""Compare native status duration and on-foot turn expiration with owned code."""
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
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.battle_rules import BattleRulesCompiler
from tests.validate_battle_rules import world


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    cases=[];catalogs={};cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
    pairs=((0,0x2000),(0,0x1000),(2,0x1000),(2,0x800),(5,0x8000),(5,0x4000),(7,0x8000),(7,0x4000),(7,0x1000),(9,0x1000),(9,0x2000),(9,0x4000),(9,0x8000),(9,0x100),(9,0x200),(9,0x400),(9,0x800),(9,0x3000),(5,0xc000),(3,0))
    for group,mask in pairs:
        for duration in (0,1,5,127,128,255):
            name=f'duration.{group}.{mask}.{duration}';catalogs[name]=[BattleRulesCompiler.status_duration(0,2,group,mask,duration,modifier_target=3)]
            for caster in (0,0x2000):
                for tiers in (0,1,2,4,8,15):
                    for recipient in (0,0x40):
                        state=world();state['battle'].update(status_duration=dict(requested=1,completed=0,attacker=0,target=2,modifier_target=3,group=group,mask=mask,duration=duration,value=0,tiers=0))
                        for slot,actor in state['battle_slots'].items():
                            actor.update(status32=recipient if slot=='2' else 0,status88=tiers&5 if slot=='3' else 0,status8a=caster if slot=='0' else tiers&10 if slot=='3' else 0,stop_ticks=19,status_timers={str(i):i+20 for i in range(13)})
                            base=0xccce8+int(slot)*0x170
                            for offset,key in ((0x32,'status32'),(0x88,'status88'),(0x8a,'status8a')):cpu.mem_write(base+offset,struct.pack('<H',actor[key]))
                            cpu.mem_write(base+0x15c,bytes([actor['stop_ticks']]+list(actor['status_timers'].values())))
                        cpu.mem_write(0xc3e04,b'\x00');cpu.mem_write(0xc3e34,struct.pack('<I',0x800ccce8+3*0x170))
                        for register,value in ((UC_MIPS_REG_A0,2),(UC_MIPS_REG_A1,group),(UC_MIPS_REG_A2,mask),(UC_MIPS_REG_A3,duration),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                        cpu.emu_start(0x800995a0,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                        timers=list(cpu.mem_read(0xccce8+2*0x170+0x15c,14))
                        record=state['battle_slots']['2'];state['actors']={'recipient':record};state['battle_slots']['2']={'$ref':['actors','recipient']}
                        cases.append(dict(name=name+f'.{caster}.{tiers}.{recipient}',catalog_id=name,world=state,ticks=2,expected=[dict(path=['actors','recipient','stop_ticks'],value=timers[0]),*[dict(path=['actors','recipient','status_timers',str(i)],value=value) for i,value in enumerate(timers[1:])],dict(path=['battle','status_duration','completed'],value=1)]))
    duration_cases=len(cases)
    entries=((1,'status7c',0x1000,None),(2,'status80',0x1000,None),(3,'status80',0x800,None),(4,'status84',0x8000,'status86'),(5,'status84',0x4000,'status86'),(6,'status84',0x2000,'status86'),(7,'status84',0x1000,'status86'),(8,'status84',0x800,'status86'),(9,'status88',0x8000,'status8a'),(10,'status88',0x4000,'status8a'),(11,'status88',0x1000,'status8a'),(12,'status8c',0xf000,'status8e'),(13,'status8c',0xf00,'status8e'))
    patterns=[]
    for index,status,mask,passive in entries:
        for timer in (0,1,2,255):
            for permanent in (False,True):
                actor=dict(status7c=0x2000,status80=0,status84=0,status86=0,status88=0,status8a=0,status8c=0,status8e=0,commands_enabled=0x35,stop_ticks=87,status_timers={str(i):71 for i in range(13)})
                actor[status]|=mask;actor['status_timers'][str(index-1)]=timer
                if passive and permanent:actor[passive]|=mask
                patterns.append((f'{index}.{timer}.{permanent}',actor))
    for timer in (0,1,2,255):
        for permanent in (False,True):patterns.append((f'all.{timer}.{permanent}',dict(status7c=0x3000,status80=0x1800,status84=0xf800,status86=0xf800 if permanent else 0,status88=0xd000,status8a=0xd000 if permanent else 0,status8c=0xff00,status8e=0xff00 if permanent else 0,commands_enabled=0x35,stop_ticks=87,status_timers={str(i):timer for i in range(13)})))
    for slot in (0,2,3):
        name=f'expiration.{slot}';catalogs[name]=[BattleRulesCompiler.on_foot_status_expiration(slot)]
        for label,values in patterns:
            state=world();actor=state['battle_slots'][str(slot)];actor.update(values,entity_flags=0);base=0xccce8+slot*0x170
            for offset,key in ((0x7a,'commands_enabled'),(0x7c,'status7c'),(0x80,'status80'),(0x84,'status84'),(0x86,'status86'),(0x88,'status88'),(0x8a,'status8a'),(0x8c,'status8c'),(0x8e,'status8e')):cpu.mem_write(base+offset,struct.pack('<H',actor[key]))
            cpu.mem_write(base+0x15a,b'\x00');cpu.mem_write(base+0x15c,bytes([actor['stop_ticks']]+list(actor['status_timers'].values())))
            for register,value in ((UC_MIPS_REG_A0,slot),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x80099890,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            timers=list(cpu.mem_read(base+0x15c,14));expected=[dict(path=['actors','recipient','stop_ticks'],value=timers[0]),*[dict(path=['actors','recipient','status_timers',str(i)],value=value) for i,value in enumerate(timers[1:])]]
            for offset,key in ((0x7a,'commands_enabled'),(0x7c,'status7c'),(0x80,'status80'),(0x84,'status84'),(0x86,'status86'),(0x88,'status88'),(0x8a,'status8a'),(0x8c,'status8c'),(0x8e,'status8e')):expected.append(dict(path=['actors','recipient',key],value=struct.unpack('<H',cpu.mem_read(base+offset,2))[0]))
            state['actors']={'recipient':actor};state['battle_slots'][str(slot)]={'$ref':['actors','recipient']};state['battle']['status_expiration']=dict(requested=1,completed=0,target=slot,expired_mask=0)
            expected += [dict(path=['battle','status_expiration','completed'],value=1),dict(path=['battle','status_expiration','expired_mask'],value=cpu.reg_read(UC_MIPS_REG_V0))]
            cases.append(dict(name=name+'.'+label,catalog_id=name,world=state,ticks=3,expected=expected))
    # Compose the real source initiative, clock, selector and turn lifecycle.
    # The only driver input is the presentation tick; no completion is forged.
    for reverse in (False,True):
        state=world();catalog=[]
        for package in (BattleRulesCompiler.turn_cycle((0,),(3,)),BattleRulesCompiler.readiness_initialize(),BattleRulesCompiler.readiness_reload(),BattleRulesCompiler.readiness(),BattleRulesCompiler.turn_selection()):
            catalog.extend(package['catalog']);state['battle'].update(package['initial_world']['battle'])
        state['presentation']=dict(actor_tick=0)
        for slot,actor in state['battle_slots'].items():
            actor.update(filled=slot in ('0','3'),agility=99 if slot=='0' else 1,action_modifier=0,entity_flags=0,ap_per_turn=3,status_timers={str(i):0 for i in range(13)})
        state['battle_slots']['0'].update(status80=0x800,commands_enabled=0x35)
        state['battle_slots']['0']['status_timers']['2']=1
        state['actors']={'recipient':state['battle_slots']['0']};state['battle_slots']['0']={'$ref':['actors','recipient']}
        if reverse:catalog.reverse()
        cases.append(dict(name=f'turn.expiration.barrier.{reverse}',catalog=catalog,world=state,configuration=dict(transition_budget=32768,reference_roots=[['actors','character_stats','battle_slots']]),
            actions={'battle.start':dict(effects=[dict(op='set',path=['battle','cycle','enabled'],value=True)]),'test.tick':dict(effects=[dict(op='add',path=['presentation','actor_tick'],value=1)])},action='battle.start',dispatches=[dict(action='test.tick') for _ in range(150)],
            expected=[dict(path=['battle','phase'],value='player'),dict(path=['battle','active_slot'],value=0),dict(path=['battle','cycle','turn_requested'],value=1),dict(path=['battle','status_expiration','requested'],value=1),dict(path=['battle','status_expiration','completed'],value=1),dict(path=['battle','status_expiration','expired_mask'],value=0x1000),dict(path=['actors','recipient','status80'],value=0),dict(path=['actors','recipient','commands_enabled'],value=0x15),dict(path=['actors','recipient','status_timers','2'],value=0)]))
    with tempfile.TemporaryDirectory(prefix='xeno-status-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=180)
        assert result.returncode==0,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_STATUS_TIMERS_PASS cases={len(cases)} duration_cases={duration_cases} expiration_cases={len(cases)-duration_cases-2} integrated_turn_cases=2 retail_code=1 canonical_actor=1 byte_wrap=1 passive_masks=1 separate_context_target=1')


if __name__=='__main__':main()
