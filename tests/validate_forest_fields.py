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
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_S0,UC_MIPS_REG_S1,UC_MIPS_REG_S4,UC_MIPS_REG_S3,UC_MIPS_REG_S6,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0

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
    profile=bytes.fromhex('fe88 0000 a00f a00f a00f f401 f401 f401 a00f ff')
    anchor=bytes.fromhex('fe89 0000 59fc d800 21ff f0 00')
    for code,handler in ((profile,0x80089bf0),(anchor,0x80089dcc)):
        cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,struct.pack('<H',1))
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(handler,0x801ff000,count=10000)
        assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==len(code)
    assert struct.unpack('<3h',cpu.mem_read(0xb22e8,6))==(4000,4000,4000)
    assert struct.unpack('<3h',cpu.mem_read(0xb2300,6))==(500,500,500)
    assert struct.unpack('<I',cpu.mem_read(0xb2318,4))[0]==4000
    assert struct.unpack('<3h',cpu.mem_read(0xb2324,6))==(-935,-223,216)
    assert struct.unpack('<h',cpu.mem_read(0xb22e2,2))[0]==0
    for offset in (0,2000,4000):
        cpu.mem_write(0x150020,struct.pack('<3i',(-935+offset)*65536,-223*65536,216*65536))
        cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_A1,0x80150020);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x80086a1c,0x801ff000,count=10000)
        actual=struct.unpack('<h',cpu.mem_read(0xb223c,2))[0]
        assert abs(actual-(4000-500)*(1-offset/4000))<=4,(offset,actual)
    for mode in (0,1,255):
        cpu.mem_write(0x140000,bytes((0xfe,0x46,mode)));cpu.mem_write(0x1500cc,struct.pack('<H',1));cpu.mem_write(0x150004,struct.pack('<I',0x10020000))
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x8008ae5c,0x801ff000,count=1000)
        assert struct.unpack('<I',cpu.mem_read(0x150004,4))[0]==(0x10020000 if mode==0 else 0x10000000)
        assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==3
    # Execute the field mecha overlay's original OP1D track constructor and
    # its linear interpolation slice, independently of the offline converter.
    mecha=disc.file(disc.dirs[4]+0x6b9-2)
    assert hashlib.sha256(mecha).hexdigest()=='18d35e7640a0763cdea5feaf485b8865854d0831bbf28fb3d86d0d1996f1756f'
    cpu.mem_write(0x1dc000,mecha)
    for selected in (0,1,2):
        for flags in (0,1,128,129):
            cpu.mem_write(0x150004,struct.pack('<I',0x80160000));cpu.mem_write(0x160000,bytes(6*0x7c));cpu.mem_write(0x16000a,struct.pack('<H',6))
            for bone,parent in enumerate((-1,-1,1,2,-1,1)):
                cpu.mem_write(0x160000+bone*0x7c,struct.pack('<I',0 if parent<0 else 0x80160000+parent*0x7c));cpu.mem_write(0x160007+bone*0x7c,bytes([1-(flags&1)]))
            for register,value in ((UC_MIPS_REG_A0,0x80150000),(UC_MIPS_REG_A1,0x80160000+selected*0x7c),(UC_MIPS_REG_A2,flags),(UC_MIPS_REG_SP,0x801fc000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x801e6d94,0x801ff000,count=10000)
            changed=({1,2,3,5} if selected==1 else {2,3} if selected==2 else {0}) if flags&128 else {selected}
            assert [cpu.mem_read(0x160007+bone*0x7c,1)[0] for bone in range(6)]==[flags&1 if bone in changed else 1-(flags&1) for bone in range(6)]
    def allocate_track(machine,address,size,data):
        machine.reg_write(UC_MIPS_REG_V0,0x80180000);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,allocate_track,begin=0x801df6f0,end=0x801df6f0)
    for selector,initial,operand,ticks in ((0x20,(300,-500,100),(600,700,-900),100),(0x20,(0,0,0),(0,1024,-1024),1),(0x60,(300,-500,100),(600,700,-900),100),(0x60,(300,-500,100),(0,-409,0),30)):
        target=tuple(a+b for a,b in zip(initial,operand)) if selector==0x60 else operand
        cpu.mem_write(0x160000,bytes(0x100));cpu.mem_write(0x160054,struct.pack('<3h',*initial));cpu.mem_write(0x180000,bytes(32))
        stack=0x801fc000;cpu.mem_write((stack+16)&0x1fffffff,struct.pack('<10i',0,5,0,0,0,0,*operand,ticks))
        for register,value in ((UC_MIPS_REG_A0,0x80150000),(UC_MIPS_REG_A1,0x80170000),(UC_MIPS_REG_A2,0x80160000),(UC_MIPS_REG_A3,selector),(UC_MIPS_REG_SP,stack),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x801e6974,0x801ff000,count=10000)
        assert tuple(cpu.mem_read(0x180000,4))==(1,0,3,5)
        assert struct.unpack('<3h',cpu.mem_read(0x180004,6))==initial
        assert struct.unpack('<3h',cpu.mem_read(0x18000a,6))==tuple(b-a for a,b in zip(initial,target))
        assert struct.unpack('<h',cpu.mem_read(0x180012,2))[0]==ticks
        for elapsed in sorted({0,ticks//2,ticks-1}):
            cpu.mem_write(0x180010,struct.pack('<h',elapsed));cpu.reg_write(UC_MIPS_REG_S0,0x80180000);cpu.reg_write(UC_MIPS_REG_S1,0x80160004)
            cpu.emu_start(0x801ddeb8,0x801de308,count=1000)
            actual=struct.unpack('<3h',cpu.mem_read(0x160054,6))
            expected=tuple(a+int((b-a)*(elapsed+1)/ticks) for a,b in zip(initial,target))
            assert actual==expected,(initial,target,ticks,elapsed,actual,expected)
    def identity_matrix(machine,address,size,data):
        vector=machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff;target=machine.reg_read(UC_MIPS_REG_A2)&0x1fffffff
        machine.mem_write(target,struct.pack('<3i',*struct.unpack('<3h',machine.mem_read(vector,6))));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,identity_matrix,begin=0x80049cec,end=0x80049cec)
    for speed,acceleration in ((-500,120),(0,120),(32760,120)):
        cpu.mem_write(0x150000,bytes(0x100));cpu.mem_write(0x150004,struct.pack('<I',0x80160000));cpu.mem_write(0x15001c,struct.pack('<h',320))
        cpu.mem_write(0x15007c,struct.pack('<3h',0,speed,0));cpu.mem_write(0x150082,struct.pack('<3h',0,acceleration,0));cpu.mem_write(0x160000,bytes(0x100));cpu.mem_write(0x16004c,struct.pack('<3h',4096,4096,4096))
        height=0
        for sample in range(12):
            cpu.reg_write(UC_MIPS_REG_S4,0x80150000);cpu.reg_write(UC_MIPS_REG_SP,0x801fc000);cpu.mem_write(0x1fc068,bytes(4));cpu.mem_write(0x1fc0d8,struct.pack('<I',1))
            cpu.emu_start(0x801e3a5c,0x801e3c2c,count=1000)
            speed=(speed+acceleration+32768)%65536-32768;height+=math.floor(speed*320/4096)
            assert struct.unpack('<i',cpu.mem_read(0x160060,4))[0]==height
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
    for jump_mode in (1,0x81):
        for current_x,current_z,target_x,target_z,speed in ((0,0,100,200,16),(100,200,100,200,16),(-100,-200,100,200,15),(99.5,200.25,100,200,1),(0,0,30000,30000,100),(0,0,-30000,-30000,100)):
            code=bytes((0x57,jump_mode))+struct.pack('<hhhhB',target_x,target_z,0,speed,0xf0)+bytes.fromhex('578f00')
            compiled=FieldEventCompiler(bytes(header)+code,field=22).compile()
            cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,bytes(2));cpu.mem_write(0x150020,struct.pack('<3i',int(current_x*65536),0,int(current_z*65536)))
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x80099214,0x801ff000,count=20000)
            expected=struct.unpack('<h',cpu.mem_read(0x1500e0,2))[0]
            assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==11
            compiled['flow']['nodes']['pc.0000.launch']=dict(transitions=[dict(automatic=True,end='launched')]);del compiled['flow']['nodes']['pc.0000.waiting']
            cases.append(dict(name=f'speed_jump_{jump_mode}_{current_x}_{current_z}_{speed}',catalog=[compiled['flow']],variables=compiled['variables'],positions=[dict(x=current_x/64,y=0,z=current_z/64)],expected=[dict(path=['entities','0','destination_ticks'],value=expected)]))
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
    dispatch=overlay.index(struct.pack('<I',0x800947b0))-0xfa*4
    rotation_cases=[bytes((0x58,0x11,0x80,axis)) for axis in range(3)]+[bytes((opcode,0x11,0x80)) for opcode in range(0xbd,0xc3)]+[bytes((0xfa,mode,0xfb,0x11,0x80)) for mode in range(6)]
    rotation_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x80072254,end=0x80072254)
    for code in rotation_cases:
        cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,bytes(2));cpu.mem_write(0xafd1c,bytes(4));cpu.mem_write(0x170050,struct.pack('<3h',100,200,300))
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(struct.unpack_from('<I',overlay,dispatch+code[0]*4)[0],0x801ff000,count=10000)
        native=struct.unpack('<3h',cpu.mem_read(0x170050,6));assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==len(code)
        compiled=FieldEventCompiler(bytes(header)+code+bytes(1),field=35).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        actual=[value*sign*math.tau/4096 for value,sign in zip((100,200,300),(-1,1,-1))];axis='xyz'.index(compiled['args']['axis'])
        if compiled['type']=='actor.rotation':actual[axis]=compiled['args']['radians']
        else:actual[axis]+=compiled['args']['radians']
        assert all(abs(value-angle*sign*math.tau/4096)<1e-10 for value,angle,sign in zip(actual,native,(-1,1,-1))),(code.hex(),actual,native)
    cpu.hook_del(rotation_hook)
    projected=[0,0];visibility_cases=0
    projection_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.mem_write(machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff,struct.pack('<i',projected[0])),machine.mem_write(machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff,struct.pack('<i',projected[1])),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x80095a7c,end=0x80095a7c)
    for code,handler,rectangle,pc in ((bytes.fromhex('8a000800')+bytes(5),0x80095c00,(1,1,319,223),0),(bytes.fromhex('fe02000900')+bytes(5),0x80095b3c,(33,33,255,159),1)):
        compiled=FieldEventCompiler(bytes(header)+code,field=53).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        assert compiled['args']['rectangle']==list(rectangle)
        for x,y in ((0,0),(1,1),(319,223),(320,224),(32,33),(33,33),(287,191),(288,192),(159,111)):
            projected[:]=x,y;cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,struct.pack('<H',pc));cpu.mem_write(0xadc18,bytes(4))
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(handler,0x801ff000,count=1000)
            inside=rectangle[0]<=x<rectangle[0]+rectangle[2] and rectangle[1]<=y<rectangle[1]+rectangle[3]
            assert struct.unpack('<H',cpu.mem_read(0x1500cc,2))[0]==(4+pc if inside else 8+pc)
            visibility_cases+=1
    cpu.hook_del(projection_hook)
    # Original background renderer's second anchor, before GTE projection.
    # FE82's first layout operand scales both distance and absolute height.
    gradient_cases=0
    for scale in (0,40,128,256):
        cpu.mem_write(0x180000,bytes(0x350));cpu.mem_write(0x180340,struct.pack('<h',4096));cpu.mem_write(0x18033e,struct.pack('<h',512));cpu.mem_write(0x180346,struct.pack('<h',scale));cpu.mem_write(0x190000,struct.pack('<3h',1000,0,2000))
        cpu.mem_write(0x1fc040,struct.pack('<3h',4096,0,0));cpu.reg_write(UC_MIPS_REG_SP,0x801fc000);cpu.reg_write(UC_MIPS_REG_S1,0x80180000)
        from unicorn.mips_const import UC_MIPS_REG_S2
        cpu.reg_write(UC_MIPS_REG_S2,0x80190000);cpu.emu_start(0x800276b0,0x80027770,count=1000)
        assert struct.unpack('<3h',cpu.mem_read(0x1fc038,6))==(1000+4096*scale//256,512*scale//256,2000)
        gradient_cases+=1
    sound_fades=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(sound_fades.append(tuple(machine.reg_read(register) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2))),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8003a450,end=0x8003a450)
    for volume,channel,ticks in ((0,0,0),(127,3,1000),(64,7,19)):
        code=bytes.fromhex('fe8c')+struct.pack('<3H',volume|0x8000,channel|0x8000,ticks|0x8000)
        cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,struct.pack('<H',1))
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x8008f3d0,0x801ff000,count=10000)
        assert sound_fades[-1]==(channel*2,volume,ticks)
        compiled=FieldEventCompiler(bytes(header)+code+bytes(1),field=24).compile()
        assert compiled['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]['args']==dict(channel=channel,volume=volume/127,ticks=ticks)
    camera_queries=0
    for opcode,handler,address,component in ((0xa8,0x80090a10,0xaf890,'target'),(0xa9,0x80090a94,0xaf880,'eye')):
        for coordinates in ((0,32768,-32768),(199*65536+32768,-200*65536+32768,300*65536),(-32768*65536,32767*65536,65535)):
            code=bytes((0xfe,opcode))+struct.pack('<3H',0x400,0x402,0x404)
            cpu.mem_write(0x140000,code);cpu.mem_write(0x1500cc,struct.pack('<H',1));cpu.mem_write(address,struct.pack('<3i',*coordinates))
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(handler,0x801ff000,count=10000)
            actual=struct.unpack('<3h',cpu.mem_read(0xc3e68,6));assert actual==tuple(coordinates[index]>>16 for index in (0,2,1))
            compiled=FieldEventCompiler(bytes(header)+code+bytes(1),field=55).compile()
            position=dict(x=coordinates[0]/65536/64,y=-coordinates[1]/65536/64,z=coordinates[2]/65536/64)
            cases.append(dict(name=f'camera_{opcode}_{camera_queries}',catalog=[compiled['flow']],variables=compiled['variables'],camera_pose=dict(eye=position if component=='eye' else dict(x=1,y=2,z=3),target=position if component=='target' else dict(x=4,y=5,z=6)),ticks=0,expected=[dict(path=['vars',str(0x400+index*2)],value=value) for index,value in enumerate(actual)]));camera_queries+=1
    # Battle OP39 captures m88's authored destination even when its invocation
    # target is a carried Gear. Execute the original leaf and track constructor.
    battle=unpack(disc.file(disc.dirs[1]+14));cpu.mem_write(0x6faf0,battle)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.reg_write(UC_MIPS_REG_V0,0x80150000),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x800a2330,end=0x800a2330)
    for anchor in ((4634,-1022,4049),(0,0,0),(-400,200,800)):
        for options in (0x0101,0x2040):
            cpu.mem_write(0x110000,bytes(0xb0));cpu.mem_write(0x110004,struct.pack('<I',0x80120000));cpu.mem_write(0x110088,struct.pack('<3h',*anchor))
            cpu.mem_write(0x120000,bytes(0x78));cpu.mem_write(0x12005c,struct.pack('<3i',1250,-2392,1230));cpu.mem_write(0x150000,bytes(24))
            cpu.mem_write(0x130000,struct.pack('<H',options));cpu.mem_write(0x1fd130,bytes(4))
            for register,value in ((UC_MIPS_REG_S3,0x80130000),(UC_MIPS_REG_S4,0x80110000),(UC_MIPS_REG_S6,6),(UC_MIPS_REG_SP,0x801fd000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x800ac930,0x800adebc,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x800adebc
            assert struct.unpack('<I',cpu.mem_read(0x120070,4))[0]==0x80150000
            assert struct.unpack('<3h',cpu.mem_read(0x15000a,6))==anchor
            assert struct.unpack('<2H',cpu.mem_read(0x150006,4))==(6,options&255)
            assert struct.unpack('<H',cpu.mem_read(0x150012,2))[0]==options>>8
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
    print(f'XENO_FOREST_SOURCE_VALUES_PASS sqrt_cases={len(values)} distance_cases=10 jump_cases=20 original_sdk_table=1 original_operand_readers=1 clear_slots_cases=4 bound_3d_destinations=2 heading_modes=3 procedural_tracks=4 root_motion_samples=36 gear_anchor_tracks=6 recursive_visibility=12 sound_fades={len(sound_fades)} axis_rotations={len(rotation_cases)} viewport_branches={visibility_cases} gradient_anchors={gradient_cases} live_camera_queries={camera_queries} native_typed_flows=1')


if __name__=='__main__':main()
