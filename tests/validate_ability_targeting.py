"""Compare native ability target initialization with the owned Item selector."""
import copy
import hashlib
import json
import os
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from tests.validate_battle_rules import world


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    cases=[];catalogs={}
    for descriptor in (high|low for high in range(0,0x10000,0x1000) for low in (0,1)):
        for caster in (0,2):
            package=BattleRulesCompiler.ability_targeting(descriptor,caster);name=f'targets.{descriptor}.{caster}';catalogs[name]=package['catalog']
            for seed in range(32):
                rng=random.Random(seed);state=world();state['battle'].update(copy.deepcopy(package['initial_world']['battle']))
                state['battle']['ability_targeting'].update(requested=1,actor=caster,descriptor=descriptor)
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                for slot,entity in state['battle_slots'].items():
                    index=int(slot);occupied=rng.choice((True,True,False));hidden=rng.choice((False,False,True));mounted=rng.choice((False,True));status=rng.choice((0,1,0x4000,0x8000,0xc001,0x100))
                    if seed==0:occupied=True;hidden=False;status=0
                    if seed==1:occupied=True;hidden=False;status=0x8000
                    if seed==2:occupied=False;hidden=False;status=0
                    if seed==3:occupied=True;hidden=True;status=0x8000
                    entity.update(filled=occupied,hidden=hidden,mounted=mounted,status7c=status if not mounted else 0,gear_status7c=status if mounted else 0)
                    cpu.mem_write(0xd2dcc+index,bytes([occupied]));cpu.mem_write(0xc3eb7+index*0x1c,bytes([hidden]));cpu.mem_write(0xd32a1+index*8,bytes([mounted]));base=0xccce8+index*0x170
                    cpu.mem_write(base+0x7c,struct.pack('<H',entity['status7c']));cpu.mem_write(base+0x120,struct.pack('<H',entity['gear_status7c']))
                cpu.mem_write(0x1fe010,b'\x00')
                for register,value in ((UC_MIPS_REG_A0,descriptor),(UC_MIPS_REG_A1,descriptor),(UC_MIPS_REG_A2,caster),(UC_MIPS_REG_A3,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x80084de4,0x801ff000,count=3000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                default=cpu.mem_read(0xc3e2c,1)[0];order=[value if value!=255 else -1 for value in cpu.mem_read(0xc3e90,11)]
                expected=[dict(path=['battle','ability_targeting','completed'],value=1),dict(path=['battle','ability_targeting','default'],value=default if default!=255 else -1),dict(path=['battle','ability_targeting','mask'],value=struct.unpack('<H',cpu.mem_read(0xc3d64,2))[0]),dict(path=['battle','ability_targeting','candidate_count'],value=cpu.mem_read(0xd3274,1)[0]),dict(path=['battle','ability_targeting','count'],value=sum(i!=-1 for i in order))]
                expected += [dict(path=['battle','ability_targeting','order',str(index)],value=value) for index,value in enumerate(order)]
                state['actors']={slot:state['battle_slots'][slot] for slot in ('2','3')}
                for slot in ('2','3'):state['battle_slots'][slot]={'$ref':['actors',slot]}
                cases.append(dict(name=f'{name}.{seed}',catalog_id=name,world=state,ticks=3,expected=expected,configuration=dict(transition_budget=4096,reference_roots=[['actors','character_stats','battle_slots']])))
    with tempfile.TemporaryDirectory(prefix='xeno-ability-targeting-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=180)
        assert result.returncode==0,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_ABILITY_TARGETING_PASS cases={len(cases)} retail_initializer=1 canonical_aliases=1 both_sides=1 self_only=1 revival_filter=1 last_fallen_default=1 hidden=1 mounted=1')


if __name__=='__main__':main()
