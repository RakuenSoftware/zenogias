"""Compare native forest distance/jump math with the owner's retail field code.

The offline oracle supplies the GTE leading-bit and vector-square operations;
the original operand readers, branch handler and SDK square-root code execute.
No retail assets or generated expectations are committed.
"""
import hashlib
import json
import math
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import FieldEventCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    disc=XenogearsDisc(sys.argv[1]);executable=disc.executable();overlay=unpack(disc.file(36))
    assert hashlib.sha256(overlay).hexdigest()=='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc'
    load,size=struct.unpack_from('<2I',executable,24)
    roots=list(struct.unpack_from('<192h',executable,2048+0x80056a00-load))
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
    def leading_bits(machine,address,size,data):
        value=machine.reg_read(UC_MIPS_REG_A0)&0xffffffff
        if value&0x80000000:value^=0xffffffff
        machine.reg_write(UC_MIPS_REG_V0,32-value.bit_length());machine.reg_write(UC_MIPS_REG_PC,0x80048c5c)
    def square_vector(machine,address,size,data):
        pointer=machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff;target=machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff
        coordinates=struct.unpack('<3i',machine.mem_read(pointer,12))
        machine.mem_write(target,struct.pack('<3I',*[(((value+32768)&65535)-32768)**2 for value in coordinates]))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,leading_bits,begin=0x80048c4c,end=0x80048c4c)
    cpu.hook_add(UC_HOOK_CODE,square_vector,begin=0x8004a414,end=0x8004a414)
    cpu.mem_write(0xb0078,struct.pack('<I',0x80150000));cpu.mem_write(0xadc00,struct.pack('<I',0x80140000));cpu.mem_write(0xadbf8,struct.pack('<I',0x80160000))
    cpu.mem_write(0xafb10,struct.pack('<I',0x80170000));cpu.mem_write(0xb06b8,struct.pack('<I',0x80170000))
    cpu.mem_write(0x17004c,struct.pack('<I',0x80150000));cpu.mem_write(0x1700a8,struct.pack('<I',0x80152000));cpu.mem_write(0x170004,struct.pack('<I',0x80158000));cpu.mem_write(0x15801c,struct.pack('<I',65536))
    cases=[];initial=disc.initial_campaign_state()
    values=sorted({0,1,2,3,4,63,64,255,256,65535,65536,0x7fffffff,*range(39500,40500,7)})
    for value in values:
        cpu.reg_write(UC_MIPS_REG_A0,value);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x80048c4c,0x801ff000,count=1000)
        expected=cpu.reg_read(UC_MIPS_REG_V0)
        flow=dict(id='sample',auto_start=True,entry='sample',nodes=dict(sample=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['entities','0','query_value'],value=value)],end='complete')])))
        cases.append(dict(name='sqrt_'+str(value),catalog=[flow],expected=[dict(path=['entities','0','query_root'],value=expected)]))
    header=bytearray(0x84+2*64);struct.pack_into('<I',header,0x80,2)
    for x,y,z in ((199,0,0),(200,0,0),(201,0,0),(141,141,0),(142,142,0),(0,199,0),(0,200,0),(0,0,-200),(-200,-1,0),(199.5,0,.5)):
        code=bytes.fromhex('8901c8800a00 87018000 87028000')
        compiled=FieldEventCompiler(bytes(header)+code,field=22).compile()
        cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,bytes(2));cpu.mem_write(0x150020,bytes(12));cpu.mem_write(0x152020,struct.pack('<3i',*[int(value*65536) for value in (x,y,z)]))
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x80095e48,0x801ff000,count=10000)
        pc=struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0];assert pc in (6,10)
        position=dict(x=x/64,y=-y/64,z=z/64)
        cases.append(dict(name=f'range_{x}_{y}_{z}',catalog=[compiled['flow']],variables=compiled['variables'],positions=[dict(x=0,y=0,z=0),position],expected=[dict(path=['vars','0'],value=1 if pc==6 else 2)]))
    for current,target,height in ((-200,-200,10),(-200,-190,10),(-200,-180,10),(-200,-220,10),(0,0,1),(0,1,1),(0,10,10),(100,-100,20)):
        code=bytes((0x57,2))+struct.pack('<hhhhB',100,200,target,-height,0xf0)+bytes.fromhex('578f00')
        compiled=FieldEventCompiler(bytes(header)+code,field=22).compile()
        cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,bytes(2));cpu.mem_write(0x150020,struct.pack('<3i',0,current*65536,0))
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x80099214,0x801ff000,count=20000)
        expected=struct.unpack('<h',cpu.mem_read(0x1500e0,2))[0]
        assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==11
        # Stop the native numerical slice at the same pre-movement boundary.
        compiled['flow']['nodes']['pc.0000.launch']=dict(transitions=[dict(automatic=True,end='launched')])
        del compiled['flow']['nodes']['pc.0000.waiting']
        cases.append(dict(name=f'jump_{current}_{target}_{height}',catalog=[compiled['flow']],variables=compiled['variables'],positions=[dict(x=0,y=-current/64,z=0)],expected=[dict(path=['entities','0','destination_ticks'],value=expected)]))
    for current_x,current_z,target_x,target_z,speed in ((0,0,100,200,16),(100,200,100,200,16),(-100,-200,100,200,15),(99.5,200.25,100,200,1),(0,0,30000,30000,100),(0,0,-30000,-30000,100)):
        code=bytes((0x57,1))+struct.pack('<hhhhB',target_x,target_z,0,speed,0xf0)+bytes.fromhex('578f00')
        compiled=FieldEventCompiler(bytes(header)+code,field=22).compile()
        cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,bytes(2));cpu.mem_write(0x150020,struct.pack('<3i',int(current_x*65536),0,int(current_z*65536)))
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x80099214,0x801ff000,count=20000)
        expected=struct.unpack('<h',cpu.mem_read(0x1500e0,2))[0]
        assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==11
        compiled['flow']['nodes']['pc.0000.launch']=dict(transitions=[dict(automatic=True,end='launched')]);del compiled['flow']['nodes']['pc.0000.waiting']
        cases.append(dict(name=f'speed_jump_{current_x}_{current_z}_{speed}',catalog=[compiled['flow']],variables=compiled['variables'],positions=[dict(x=current_x/64,y=0,z=current_z/64)],expected=[dict(path=['entities','0','destination_ticks'],value=expected)]))
    for name,code in (('absolute_3d',bytes.fromhex('4c4000c000e080ff00')),('interpolated_3d',bytes.fromhex('10004000c00080ffe0100100'))):
        compiled=FieldEventCompiler(bytes(header)+code,field=22).compile()
        cases.append(dict(name=name,catalog=[compiled['flow']],positions=[dict(x=0,y=0,z=0)],ticks=120,expected=[dict(path=['actor_position','0',axis],value=value) for axis,value in zip('xyz',(64,128,192))]))
    for flags in (0,0xb0,0x40b0,0x40b1):
        cpu.mem_write(0x150000,struct.pack('<I',flags))
        cpu.mem_write(0x15008c,bytes([0x55])*64)
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x800a19b0,0x801ff000,count=10000)
        assert struct.unpack('<I',cpu.mem_read(0x150000,4))[0]==flags
        for slot in range(8):
            data=cpu.mem_read(0x15008c+slot*8,8)
            assert data[:2]==b'\xff\xff' and data[2]==0 and data[3]==255
        compiled=FieldEventCompiler(bytes(header)+bytes([0x92]),field=22).compile()
        cases.append(dict(name=f'clear_slots_{flags}',catalog=[compiled['flow']],flags0=flags,expected=[dict(path=['entities','0','flags0'],value=flags),dict(path=['entities','0','script_generation'],value=1)]))
    for case in cases:
        positions=case.pop('positions',[dict(x=0,y=0,z=0)])
        entities={str(actor):dict(initialized=False,enabled=True,update_tick=0,flags0=0,flags4=0,position=position,destination=dict(x=0,y=0,z=0),dialogue_style=dict(x=0,y=0,width=0,height=0,flags=0)) for actor,position in enumerate(positions)}
        entities['0']['flags0']=case.pop('flags0',0);entities['0']['enabled']=(entities['0']['flags0']&1)==0
        case.update(actors=[dict(id=actor,position=[position['x'],position['y'],position['z']],sprite=True) for actor,position in enumerate(positions)],world=dict(initial,vars=case.pop('variables',{}),entities=entities,initialized_count=0,mounted={},random_seed=0),source=dict(field=22,variable_signed={'0':True}),field_rules=dict(square_roots=roots),interactions={})
        case['source']['variable_signed'].update({key:True for key in case['world']['vars']})
    with tempfile.TemporaryDirectory(prefix='xeno-forest-values-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(Path(__file__).resolve().parents[1]),'res://tests/native_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=60)
        assert result.returncode==0 and 'XENO_NATIVE_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_FOREST_SOURCE_VALUES_PASS sqrt_cases={len(values)} distance_cases=10 jump_cases=14 original_sdk_table=1 original_operand_readers=1 clear_slots_cases=4 bound_3d_destinations=2 native_typed_flows=1')


if __name__=='__main__':main()
