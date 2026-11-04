"""Verify native defeat barriers and the owned resident title/reset dispatch."""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_GP, UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_SP

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.field_events import compile_disc_title
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root = Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv) > 1 else root/'disc1.bin') as disc:
        rules = BattleRulesCompiler.from_disc(disc, 15, 3, character_library=(0, 2))
        title = compile_disc_title(disc)
        volume = disc.read(16, 2048); directory = disc.read(struct.unpack_from('<I',volume,158)[0], struct.unpack_from('<I',volume,166)[0]); cursor = 0; executable = None
        while cursor < len(directory) and directory[cursor]:
            record = directory[cursor:cursor+directory[cursor]]; cursor += record[0]
            if record[33:33+record[32]].startswith(b'SLUS_006.64'):
                executable = disc.read(struct.unpack_from('<I',record,2)[0], struct.unpack_from('<I',record,10)[0])
    assert executable is not None and hashlib.sha256(executable).hexdigest() == 'dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000)
    load, size = struct.unpack_from('<2I', executable, 24); cpu.mem_write(load & 0x1fffffff, executable[2048:2048+size])
    cpu.mem_write(0x5917c, struct.pack('<I',0x80110000)); cpu.mem_write(0x110000, bytes.fromhex('ffffffff'))
    cpu.mem_write(0x6f94e, struct.pack('<4H',17,4,5,6)); cpu.mem_write(0xc48ea, bytes([0x81]))
    calls = {'reset':0, 'module':None}
    def boundary(machine, address, size, context):
        if address == 0x8001996c:
            calls['module'] = machine.reg_read(UC_MIPS_REG_A0); machine.emu_stop(); return
        if address == 0x8001ac94: calls['reset'] += 1
        machine.reg_write(UC_MIPS_REG_PC, machine.reg_read(UC_MIPS_REG_RA))
    for address in (0x80028a60,0x80028470,0x8001b844,0x80070f40,0x8001ac94,0x8001996c): cpu.hook_add(UC_HOOK_CODE,boundary,begin=address,end=address)
    cpu.reg_write(UC_MIPS_REG_SP,0x801fe000); cpu.reg_write(UC_MIPS_REG_GP,0x80059170); cpu.reg_write(UC_MIPS_REG_RA,0x801ff000); cpu.emu_start(0x8001b6c4,0x801ff000,count=5000)
    assert cpu.reg_read(UC_MIPS_REG_PC) == 0x8001996c and calls == {'reset':1,'module':1}
    assert struct.unpack('<4H',cpu.mem_read(0x6f94e,8)) == (0x1ea,0,0,0)
    flow = next(flow for flow in rules['catalog'] if flow['id'] == 'battle.defeat')
    world = copy.deepcopy(rules['initial_world']); world['battle']['phase'] = 'defeat'; world['battle']['defeat']['enabled'] = True
    world['battle']['action_queue'].update(sequence_requested=1, sequence_completed=1)
    world['battle']['deaths'].update(requested=1, completed=1)
    world['battle_slots']['0'].update(filled=True, mounted=False, hp=0, status7c=0x8000)
    for slot in ('1','2'): world['battle_slots'][slot]['filled']=False
    world['battle']['deaths']['slots']['0']['scheduled'] = True
    cases=[]
    for name, patch in (
        ('ready', {}), ('effects', {('presentation','effects_active'):1}),
        ('playback', {('battle','action_queue','sequence_completed'):0}),
        ('death', {('battle','deaths','completed'):0}),
        ('unscheduled', {('battle','deaths','slots','0','scheduled'):False}),
        ('disabled', {('battle','defeat','enabled'):False}), ('alive_phase', {('battle','phase'):'player'}),
    ):
        state=copy.deepcopy(world)
        for path,value in patch.items():
            target=state
            for part in path[:-1]: target=target[part]
            target[path[-1]]=value
        ready=name=='ready'
        expected=[dict(path=['battle','defeat','return_requested'],value=ready),dict(path=['battle','results','result_code'],value=0x81 if ready else 1)]
        for field in ('requested','levels_applied','delivered','finalized'): expected.append(dict(path=['battle','results',field],value=False))
        cases.append(dict(name='defeat_'+name,catalog=[flow],world=state,actions={'test.begin':{}},action='test.begin',ticks=3,dispatches=[dict(action='test.begin')],expected=expected,expected_command_counts={'battle.script_return':int(ready)},expected_command_args={'battle.script_return':dict(result=0x81)}))
    for extra in (False,True):
        state=copy.deepcopy(title['world']);state['extra_amv_next']=extra
        cases.append(dict(name='defeat_title_entry_'+str(extra),catalog=title['catalog'],actions=title['actions'],world=state,action='title.return',expected=[dict(path=['boot_done'],value=True),dict(path=['extra_amv_next'],value=extra)],expected_command_counts={'title.show':1,'movie.play':0}))
    with tempfile.TemporaryDirectory(prefix='xeno-defeat-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(cases))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=90)
        assert result.returncode==0,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_DEFEAT_RULES_PASS cases={len(cases)} retail_reset=1 retail_title_field=490 barriers=1 no_rewards=1 one_return=1 no_boot_replay=1')


if __name__ == '__main__': main()
