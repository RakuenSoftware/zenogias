"""Verify returning field battles against the owned retail handlers and native flows."""
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.field_events import FieldEventCompiler,compile_disc_field


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    from unicorn.mips_const import UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        overlay=unpack(disc.file(36));program=compile_disc_field(disc,2,initial_progress=16,party=[0],reachable_only=True)
    assert hashlib.sha256(overlay).hexdigest()=='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc'
    assert struct.unpack_from('<I',overlay,0x800ae2a0-0x8006faf0+0x71*4)[0]==0x80093568
    assert struct.unpack_from('<I',overlay,0x800ae6a0-0x8006faf0+0x7f*4)[0]==0x8008a244
    source_handoffs=[command for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='battle.play' and command['args'].get('resume')]
    assert {command['args']['asset'] for command in source_handoffs}=={2,3}
    for blocked in (None,0xadbdc,0xadbe4,0xadbec):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
        for address,value in {0xb0078:0x80120000,0xadc00:0x80130000,0xadbdc:1,0xadbe4:1,0xadbec:1}.items():cpu.mem_write(address,struct.pack('<I',0 if address==blocked else value))
        cpu.mem_write(0x130000,bytes.fromhex('710280'));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fe000)
        cpu.emu_start(0x80093568,0x801fe000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801fe000
        assert cpu.mem_read(0x59508,1)[0]==(2 if blocked is None else 0)
        assert struct.unpack('<I',cpu.mem_read(0xadb88,4))[0]==int(blocked is None)
        assert struct.unpack('<H',cpu.mem_read(0x1200cc,2))[0]==(3 if blocked is None else 0)
        for pending in (0,1):
            cpu.mem_write(0xadb88,struct.pack('<I',pending));cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.mem_write(0xb00c0,bytes(4))
            cpu.emu_start(0x8008a244,0x801fe000,count=10000)
            assert struct.unpack('<H',cpu.mem_read(0x1200cc,2))[0]==(0 if pending else 2)
            assert struct.unpack('<I',cpu.mem_read(0xb00c0,4))[0]==1
    header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
    compiled=FieldEventCompiler(bytes(header)+bytes.fromhex('710280 fe7f 3500044d0040 00'),field=2).compile();cases=[]
    for completed in (False,True):
        world=dict(battle_transition=dict(pending=False),vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0)
        expected=[dict(path=['battle_transition','pending'],value=not completed),dict(path=['vars','1024'],value=77 if completed else 0),dict(path=['initialized_count'],value=int(completed))]
        cases.append(dict(name='returning_battle_'+str(completed),catalog=[compiled['flow']],world=world,ticks=8 if completed else 0,receipts=[dict(type='battle.play',args=dict(asset=2,resume=True))] if completed else [],expected=expected))
    polling=FieldEventCompiler(bytes(header)+bytes.fromhex('fe7f 3500044d0040 00'),field=2).compile()
    for pending in (False,True):
        cases.append(dict(name='pending_wait_'+str(pending),catalog=[polling['flow']],world=dict(battle_transition=dict(pending=pending),vars=polling['variables'],entities={'0':dict(initialized=False)},initialized_count=0),ticks=8,expected=[dict(path=['vars','1024'],value=0 if pending else 77),dict(path=['initialized_count'],value=int(not pending))]))
    with tempfile.TemporaryDirectory(prefix='xeno-field-battle-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(cases))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        assets_root=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--assets-root=')),None)
        if assets_root is not None:
            path=Path(temporary)/'program.json';path.write_text(json.dumps(compiled))
            command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
            if os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
            command+=['res://tests/validate_battle_resume.tscn','--','--program='+str(path),'--assets-root='+assets_root]
            if os.environ.get('XENO_CAPTURE'):command.append('--capture='+os.environ['XENO_CAPTURE'])
            result=subprocess.run(command,capture_output=True,text=True,timeout=90)
            assert result.returncode==0 and 'XENO_BATTLE_RESUME_PASS' in result.stdout,result.stdout+result.stderr
            print(result.stdout.strip())
    print('XENO_FIELD_BATTLE_HANDOFF_PASS retail_gates=4 pending_waits=8 native_handoff=1 resume_continuation=1 burning_profile16=1')


if __name__=='__main__':main()
