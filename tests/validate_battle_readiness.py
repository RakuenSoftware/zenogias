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


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(root/'disc1.bin') as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    package=BattleRulesCompiler.readiness();cases=[]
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
    with tempfile.TemporaryDirectory(prefix='xeno-readiness-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=dict(readiness=package['catalog']),cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
    print(f'XENO_BATTLE_READINESS_PASS cases={len(cases)} retail_tick=1 native_graphs=1')


if __name__=='__main__':main()
