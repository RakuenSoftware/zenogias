"""Verify the native ordinary-item view against the owned battle loader."""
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
from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_RA
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:loader=disc.file(disc.dirs[12]+2)
    assert hashlib.sha256(loader).hexdigest()=='4300fdd99d19805a7a68ded0b21db49e1261688e90bf58e10dead9b978b52885'
    package=BattleRulesCompiler.item_inventory();cases=[]
    for seed in range(32):
        rng=random.Random(seed);identities=list(range(1,151));rng.shuffle(identities)
        if seed==0:identities=list(range(1,151))
        if seed==1:identities=list(range(150,0,-1))
        if seed==2:identities=[0]*150
        quantities=[rng.choice((0,1,2,99,100,128,255)) if identifier else 0 for identifier in identities]
        if seed in (0,1):quantities=[255]*150
        if seed==3:
            identities=[0]*100+list(range(1,49))+[0]*2;quantities=[1]*150
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x1e4000,loader)
        cpu.mem_write(0x6f5c4,bytes(quantities));cpu.mem_write(0x6f65a,bytes(identities));cpu.mem_write(0xc3eac,struct.pack('<I',0x80100000))
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e4cd0,0x801ff000,count=30000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        ordered=list(cpu.mem_read(0xd2ce0,48));after_ids=list(cpu.mem_read(0x6f65a,150));after_quantities=list(cpu.mem_read(0x6f5c4,150))
        state=copy.deepcopy(package['initial_world']);state['inventory']={str(identifier):quantity for identifier,quantity in zip(identities,quantities) if identifier}
        state['inventory_slots']={'0':[identifier or -1 for identifier in identities]};state['battle']['items']['inventory']['requested']=1
        expected=[dict(path=['battle','items','inventory','order',str(i)],value=value) for i,value in enumerate(ordered)]
        expected += [dict(path=['inventory',str(identifier)],value=quantity) for identifier,quantity in zip(identities,after_quantities) if identifier]
        expected += [dict(path=['inventory_slots','0',str(i)],value=identifier or -1) for i,identifier in enumerate(after_ids)]
        expected += [dict(path=['battle','items','inventory','completed'],value=1),dict(path=['battle','items','inventory','count'],value=sum(bool(i) for i in ordered))]
        cases.append(dict(name=f'inventory.{seed}',catalog_id='inventory',world=state,expected=expected,ticks=3,configuration=dict(transition_budget=4096)))
        # Reopening must retain the same identity view and use current quantities;
        # a consumed final stack disappears without moving other campaign slots.
        next_state=copy.deepcopy(state);next_state['inventory_slots']['0']=[i or -1 for i in after_ids]
        next_state['inventory']={str(identifier):quantity for identifier,quantity in zip(identities,after_quantities) if identifier}
        next_state['battle']['items']['inventory'].update(requested=2,completed=1,order=ordered,count=sum(bool(i) for i in ordered))
        if ordered[0]:
            consumed=ordered[0];index=after_ids.index(consumed);next_state['inventory'][str(consumed)]=0
            cpu.mem_write(0x6f5c4+index,b'\x00')
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e4cd0,0x801ff000,count=30000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        reopened=list(cpu.mem_read(0xd2ce0,48));reopened_slots=list(cpu.mem_read(0x6f65a,150))
        reopened_checks=[dict(path=['battle','items','inventory','order',str(i)],value=value) for i,value in enumerate(reopened)]
        reopened_checks += [dict(path=['inventory_slots','0',str(i)],value=identifier or -1) for i,identifier in enumerate(reopened_slots)]
        reopened_checks += [dict(path=['inventory',identifier],value=quantity) for identifier,quantity in next_state['inventory'].items()]
        reopened_checks += [dict(path=['battle','items','inventory','completed'],value=2),dict(path=['battle','items','inventory','count'],value=sum(bool(i) for i in reopened))]
        cases.append(dict(name=f'inventory.reopen.{seed}',catalog_id='inventory',world=next_state,expected=reopened_checks,ticks=3,configuration=dict(transition_budget=4096)))
    with tempfile.TemporaryDirectory(prefix='xeno-item-inventory-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs={'inventory':package['catalog']},cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=180)
        assert result.returncode==0,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_ITEM_INVENTORY_PASS cases={len(cases)} retail_loader=1 canonical_quantities=1 source_order=1 sparse_bank=1 quantity_cap=1 repeat_request=1')


if __name__=='__main__':main()
