"""Compare the attack scene's camera matrix and drawing operands with owned US code."""
import copy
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
from unicorn.mips_const import UC_MIPS_REG_0,UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_GP,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S5,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.field_events import FieldEventCompiler,compile_disc_field


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1]) as disc:
        overlay=unpack(disc.file(36));executable=disc.executable();program=compile_disc_field(disc,287,party=[0,2],reachable_only=True)
        assert hashlib.sha256(overlay).hexdigest()=='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc'
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        load,size=struct.unpack_from('<II',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
        cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0]);cpu.mem_write(0xb0078,struct.pack('<I',0x80120000));cpu.mem_write(0xadc00,struct.pack('<I',0x80140000));cases=[]
        for index,(x,y,z) in enumerate(((0,0,0),(64,0,0),(0,96,0),(0,0,128),(-90,80,60),(256,-512,192))):
            code=bytes.fromhex('fe48')+struct.pack('<3hB',x,z,y,0xe0)+bytes(1)
            cpu.mem_write(0x140000,code);cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x8008b518,0x801fff00,count=1000);native=bytes(cpu.mem_read(0xaf9d0,6));assert struct.unpack('<3h',native)==(x,y,z)
            cpu.mem_write(0x140200,native);cpu.reg_write(UC_MIPS_REG_A0,0x80140200);cpu.reg_write(UC_MIPS_REG_A1,0x80140300);cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x8003f738,0x801fff00,count=10000);matrix=struct.unpack('<9h',cpu.mem_read(0x140300,18))
            header=bytearray(196);struct.pack_into('<I',header,128,1);flow=FieldEventCompiler(bytes(header)+code,287).compile()['flow'];flow['auto_start']=True
            case=copy.deepcopy(program);case['catalog']=[flow];case['actions']={};case['interactions']={};case['world']['entities']={'0':case['world']['entities']['0']};case['world']['requests']={};case['source']['player_actor']=0
            case['world']['encounters'].update(controlled_actor='',buttons=0,dialogues={})
            reflection=(1,-1,-1);case.update(name=f'camera_view_{index}',ticks=1,expected=[],camera_pose=dict(eye=dict(x=0,y=0,z=10),target=dict(x=0,y=0,z=0)),expected_camera_basis=[reflection[row]*matrix[column*3+row]*reflection[column]/4096 for row in range(3) for column in range(3)])
            cases.append(case)
        # Native model UV updates operate on byte coordinates in both drawing
        # buffers. Verify the authored triangle/quad deltas independently.
        cpu.mem_write(0xafd1c,bytes(4));cpu.mem_write(0xafb10,struct.pack('<I',0x80110000));cpu.mem_write(0xadb08,bytes(4))
        cpu.mem_write(0x110000,struct.pack('<I',0x80130000));cpu.mem_write(0x130004,struct.pack('<I',0x80131000));cpu.mem_write(0x130008,struct.pack('<2I',0x80132000,0x80133000));cpu.mem_write(0x131006,struct.pack('<H',1));cpu.mem_write(0x131010,struct.pack('<I',0x80134000))
        uv_cases=0
        for quad in (False,True):
            size=40 if quad else 32;coordinates=((52,0),(83,0),(52,35),(83,35))[:4 if quad else 3]
            for u,v in ((-1,0),(1,0),(0,40),(0,0),(256,-256)):
                primitive=bytearray(range(size))
                for corner,pixel in enumerate(coordinates):primitive[12+corner*8:14+corner*8]=bytes(pixel)
                cpu.mem_write(0x132000,bytes(primitive));cpu.mem_write(0x133000,bytes(primitive));cpu.mem_write(0x134000,struct.pack('<I',0x1002c if quad else 0x10024))
                cpu.mem_write(0x140000,bytes.fromhex('fe1b')+struct.pack('<2h',u,v));cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
                cpu.emu_start(0x8008b5d4,0x801fff00,count=10000)
                expected=bytearray(primitive)
                for corner,(x,y) in enumerate(coordinates):expected[12+corner*8:14+corner*8]=bytes(((x+u)&255,(y+v)&255))
                assert bytes(cpu.mem_read(0x132000,size))==bytes(expected)==bytes(cpu.mem_read(0x133000,size))
                uv_cases+=1
        # FEA7 changes animation upload addresses, while decoded immutable
        # sprite images retain their own pixel data and source frame identity.
        cpu.mem_write(0x110004,struct.pack('<I',0x80135000));cpu.mem_write(0x13507c,struct.pack('<I',0x80136000));cpu.mem_write(0x136018,struct.pack('<I',0x80137000))
        setup=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x8002303c,end=0x8002303c)
        cpu.mem_write(0x140000,bytes.fromhex('fea7')+struct.pack('<4H',0x8018,0x8000,0x8019,0x8000));cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
        cpu.emu_start(0x800889bc,0x801fff00,count=10000);cpu.hook_del(setup)
        assert struct.unpack('<4h',cpu.mem_read(0x137004,8))==(512,256,576,256)
        # FE9F locks the selected canonical party record, preserving other bits.
        cpu.mem_write(0x5a39c,struct.pack('<I',0x80150000))
        for mode in (0,1):
            cpu.mem_write(0x152318,struct.pack('<H',0x1555));cpu.mem_write(0x140000,bytes((0xfe,0x9f,mode,3,0x80)));cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x800883d4,0x801fff00,count=10000)
            assert struct.unpack('<H',cpu.mem_read(0x152318,2))[0]==(0x1555|8 if mode==0 else 0x1555&~8)
        # The DD handler selects a local horizontal sprite cut, retaining the
        # remaining drawing flags. Its ordinate is signed and may be variable.
        for side,height in ((0,0),(1,-17),(2,23),(3,-32768),(5,32767)):
            cpu.mem_write(0x140000,bytes((0xdd,))+struct.pack('<HhB',side,height,0xc0));cpu.mem_write(0x1200cc,bytes(2));cpu.mem_write(0x120134,struct.pack('<I',0xa5a5a59f));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x80091e00,0x801fff00,count=10000)
            assert struct.unpack('<I',cpu.mem_read(0x120134,4))[0]==(0xa5a5a59f&~0x60)|((side&3)<<5)
            assert struct.unpack('<h',cpu.mem_read(0x1200ee,2))[0]==height
            assert struct.unpack('<H',cpu.mem_read(0x1200cc,2))[0]==6
        for position in ((0,0,20,3),(10,18,20,3),(8,12,100,7)):
            x,y,width,height=position;code=bytes((0xcf,x,y,width,height,0));cpu.mem_write(0x140000,code);cpu.mem_write(0x1200cc,bytes(2));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            handler=struct.unpack_from('<I',overlay,0x800ae2a0-0x8006faf0+0xcf*4)[0];cpu.emu_start(handler,0x801fff00,count=1000)
            assert struct.unpack('<2h',cpu.mem_read(0x120088,4))==(x*2,y) and tuple(cpu.mem_read(0x120082,2))==((width*3)&255,height),(position,bytes(cpu.mem_read(0x120080,18)).hex())
        for character in (0,3,10):
            for old in (0,1<<character,65535):
                cpu.mem_write(0x151d30,struct.pack('<H',old));cpu.mem_write(0x140000,bytes((0xba,character)));cpu.mem_write(0x1200cc,bytes(2));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
                handler=struct.unpack_from('<I',overlay,0x800ae2a0-0x8006faf0+0xba*4)[0];cpu.emu_start(handler,0x801fff00,count=1000)
                assert struct.unpack('<H',cpu.mem_read(0x151d30,2))[0]==old|(1<<character)
                assert struct.unpack('<H',cpu.mem_read(0x1200cc,2))[0]==2
        print('XENO_PARTY_AVAILABILITY_SOURCE_PASS cases=9 idempotent=1 preserves_other_members=1')
        for slot,bone in ((0,0),(1,54),(2,52),(7,4095),(15,4095)):
            code=bytes.fromhex('fec5')+struct.pack('<2H',slot|0x8000,bone|0x8000)+bytes(1)
            cpu.mem_write(0x140000,code);cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.mem_write(0x120128,struct.pack('<H',0xffff));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x80086f7c,0x801fff00,count=1000);packed=struct.unpack('<H',cpu.mem_read(0x120128,2))[0]
            assert packed==((slot<<12)|bone)&65535 and struct.unpack('<H',cpu.mem_read(0x1200cc,2))[0]==6
            header=bytearray(196);struct.pack_into('<I',header,128,1);compiled=FieldEventCompiler(bytes(header)+code,62).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands']
            assert compiled==[dict(type='actor.parent',args=dict(actor='0',target=''),**{'await':False})] if packed==65535 else compiled==[dict(type='actor.rig_parent',args=dict(actor='0',slot=packed>>12,bone=packed&4095),**{'await':False})]
        cpu.mem_write(0xafb10,struct.pack('<I',0x80110000));cpu.mem_write(0x5a444,struct.pack('<3I',6,7,255))
        for actor in (6,7):cpu.mem_write(0x110000+actor*92+4,struct.pack('<I',0x80160000))
        cpu.mem_write(0x16007c,struct.pack('<I',0x80161000));writes=[]
        def capture_write(machine,*_):
            writes.append((machine.reg_read(UC_MIPS_REG_A0),machine.reg_read(UC_MIPS_REG_A1)));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        write_hook=cpu.hook_add(UC_HOOK_CODE,capture_write,begin=0x800a3074,end=0x800a3074)
        for slot in (0,1,2):
            for signal in (0,1,2,255):
                writes.clear();cpu.mem_write(0x16100c,struct.pack('<H',signal));cpu.mem_write(0x140000,bytes.fromhex('fec1')+struct.pack('<3H',0x400,0x402,slot|0x8000));cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
                cpu.emu_start(0x80088508,0x801fff00,count=10000)
                assert writes==[(0x400,signal if slot<2 else 0),(0x402,(6,7,0)[slot])],writes
                assert struct.unpack('<H',cpu.mem_read(0x16100c,2))[0]==(signal if slot==2 or signal==1 else 0)
        cpu.hook_del(write_hook)
        for index in (0,1,2,10,255):
            cpu.mem_write(0x140000,bytes((0xa6,))+struct.pack('<H',index|0x8000));cpu.mem_write(0x1200cc,bytes(2));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x80097410,0x801fff00,count=1000);assert struct.unpack('<H',cpu.mem_read(0x1200cc,2))[0]==3+index*3
        cpu.mem_write(0x110004,struct.pack('<I',0x80160000));cpu.mem_write(0x11004c,struct.pack('<I',0x80120000));cpu.mem_write(0xafd1c,bytes(4));cpu.mem_write(0x120004,bytes(4));cpu.mem_write(0x120076,struct.pack('<H',128));cpu.mem_write(0x1200ce,bytes(1))
        def square_vector(machine,*_):
            source=machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff;target=machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff
            values=struct.unpack('<3i',machine.mem_read(source,12));machine.mem_write(target,struct.pack('<3I',*[(((value+32768)&65535)-32768)**2 for value in values]));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        def leading_bits(machine,*_):
            value=machine.reg_read(UC_MIPS_REG_A0)&0xffffffff
            if value&0x80000000:value^=0xffffffff
            machine.reg_write(UC_MIPS_REG_V0,32-value.bit_length());machine.reg_write(UC_MIPS_REG_PC,0x80048c5c)
        square_hook=cpu.hook_add(UC_HOOK_CODE,square_vector,begin=0x8004a414,end=0x8004a414);leading_hook=cpu.hook_add(UC_HOOK_CODE,leading_bits,begin=0x80048c4c,end=0x80048c4c)
        for origin,delta in (((64,-128,192),(32,16,-24)),((-64,128,-192),(-32,-16,24))):
            cpu.mem_write(0x120020,struct.pack('<3i',*[v<<16 for v in origin]));cpu.mem_write(0x120090,bytes(4));cpu.mem_write(0x1200cc,bytes(2));cpu.mem_write(0x140000,bytes((0x50,))+struct.pack('<2hBh',delta[0],delta[2],0xe0,delta[1]));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x800977a4,0x80097d98,count=10000)
            assert tuple(cpu.reg_read(reg) for reg in (UC_MIPS_REG_S5,UC_MIPS_REG_S3,UC_MIPS_REG_S4))==tuple((a+b)&0xffffffff for a,b in zip(origin,delta))
        cpu.hook_del(square_hook);cpu.hook_del(leading_hook)
        alternate_uploads=0
        for packed,vertical in ((14,0),(0x2f,17),(0x10,255)):
            native=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);native.mem_map(0,0x200000)
            native.mem_write(load&0x1fffffff,executable[2048:2048+struct.unpack_from('<I',executable,28)[0]]);native.mem_write(0x6faf0,overlay);native.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
            native.mem_write(0xafb10,struct.pack('<I',0x80110000));native.mem_write(0x110004,struct.pack('<I',0x80120000));native.mem_write(0x12007c,struct.pack('<I',0x80130000));native.mem_write(0x120024,struct.pack('<I',0x80131000));native.mem_write(0x131004,struct.pack('<2H',256,128))
            native.mem_write(0xb0078,struct.pack('<I',0x80140000));native.mem_write(0xadc00,struct.pack('<I',0x80150000));native.mem_write(0x150000,bytes((0xa6,))+struct.pack('<2H',0x8000|packed,0x8000|vertical));allocated=[]
            def allocate(machine,*_):
                allocated.append(machine.reg_read(UC_MIPS_REG_A0));machine.reg_write(UC_MIPS_REG_V0,0x80160000);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
            native.hook_add(UC_HOOK_CODE,allocate,begin=0x80031bdc,end=0x80031bdc);native.reg_write(UC_MIPS_REG_SP,0x801ff000);native.reg_write(UC_MIPS_REG_RA,0x801fff00)
            native.emu_start(0x800888a4,0x801fff00,count=10000)
            assert allocated==[8] and struct.unpack('<4H',native.mem_read(0x160000,8))==(256,128,(packed&15)*64,(packed>>4)*256+vertical),(packed,vertical,allocated,struct.unpack('<4H',native.mem_read(0x160000,8)))
            assert struct.unpack('<H',native.mem_read(0x1400cc,2))[0]==5
            alternate_uploads+=1
        print(f'XENO_ALTERNATE_SPRITE_UPLOAD_PASS cases={alternate_uploads} original_addresses=1 independent_decoded_atlases=1')
        cave=compile_disc_field(disc,65,party=[0,3],reachable_only=True)
        assert not cave['interactions'].get('5',{}).get('interact') and cave['interactions']['8']['interact']
        print('XENO_EMPTY_TALK_TARGETS_PASS companion_empty_action=1 terminal_action=1')
        print('XENO_CAVE_SOURCE_PASS parked_gear_signals=12 computed_branches=5 relative_3d_destinations=2 original_handlers=1')
        cpu.mem_write(0xb2384,bytes(4));offsets=(-10,0,-20,1,-30,2,-40,3)
        for opcode,handler,first in ((0xc8,0x80088cf8,0),(0xc9,0x80088d18,4)):
            cpu.mem_write(0x140000,bytes((0xfe,opcode))+struct.pack('<8hB',*offsets,255));cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(handler,0x801fff00,count=10000)
            assert bytes(cpu.mem_read(0xb02fc+first*4,16))==struct.pack('<8h',*offsets)
        cpu.mem_write(0x140000,bytes.fromhex('fe900080018000800080'));cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
        handler=struct.unpack_from('<I',overlay,0x800ae6a0-0x8006faf0+0x90*4)[0];cpu.emu_start(handler,0x801fff00,count=10000)
        assert bytes(cpu.mem_read(0xb02fc,32))==bytes(32)
        print('XENO_PARTICLE_VIEW_SOURCE_PASS original_offset_banks=2 original_bank_reset=1')
        # The original camera searches from a clamped seed, then follows
        # the last walkmesh's 0x800000 region. The seed box is not a hard limit.
        region=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);region.mem_map(0,0x200000)
        region.mem_write(load&0x1fffffff,executable[2048:2048+struct.unpack_from('<I',executable,28)[0]]);region.mem_write(0x6faf0,overlay)
        for address,fmt,values in ((0xafb54,'<h',(1,)),(0xafb24,'<I',(0x80110000,)),(0xafb34,'<I',(0x80120000,)),(0xafb20,'<I',(0x80130000,)),(0xaf9dc,'<4h',(0,128,128,-128)),(0x110000,'<6hBB',(0,1,2,-1,1,-1,0,0)),(0x11000e,'<6hBB',(2,1,3,0,-1,-1,1,0)),(0x130000,'<2I',(0x800000,0))):region.mem_write(address,struct.pack(fmt,*values))
        for index,(x,z) in enumerate(((0,0),(0,640),(640,0),(640,640))):region.mem_write(0x120000+index*8,struct.pack('<4h',x,0,z,0))
        gte={};seeds=[]
        def camera_hardware(machine,address,*_):
            if address==0x8007b1c4:
                # Bounded single-seed fixture: supply only triangle lookup.
                seeds.append((machine.reg_read(UC_MIPS_REG_A0),machine.reg_read(UC_MIPS_REG_A1)));machine.reg_write(UC_MIPS_REG_V0,0);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA));return
            word=struct.unpack('<I',machine.mem_read(address&0x1fffffff,4))[0];opcode=word>>26;register=(word>>16)&31
            if opcode==0x12 and ((word>>21)&31)==4:
                gte[(word>>11)&31]=machine.reg_read(UC_MIPS_REG_0+register);machine.reg_write(UC_MIPS_REG_PC,address+4)
            elif word==0x4b400006:
                (x0,y0),(x1,y1),(x2,y2)=[struct.unpack('<2h',struct.pack('<I',gte[index]&0xffffffff)) for index in (12,13,14)]
                gte[24]=(x0*y1+x1*y2+x2*y0-x0*y2-x1*y0-x2*y1)&0xffffffff;machine.reg_write(UC_MIPS_REG_PC,address+4)
            elif opcode==0x3a:
                offset=struct.unpack('<h',struct.pack('<H',word&65535))[0];target=machine.reg_read(UC_MIPS_REG_0+((word>>21)&31))+offset
                machine.mem_write(target&0x1fffffff,struct.pack('<I',gte[register]));machine.reg_write(UC_MIPS_REG_PC,address+4)
        region.hook_add(UC_HOOK_CODE,camera_hardware)
        for (x,z),seed,result,edge in (((512,64),(128,64),0,None),((576,576),(128,128),0xffffffff,(0,640,640,0)),((-128,64),(0,64),0xffffffff,(0,0,0,640))):
            region.mem_write(0x140000,struct.pack('<3i',x<<16,0,z<<16));region.reg_write(UC_MIPS_REG_A0,0x80140000);region.reg_write(UC_MIPS_REG_A1,0x80141000);region.reg_write(UC_MIPS_REG_A2,0x80142000);region.reg_write(UC_MIPS_REG_SP,0x801ff000);region.reg_write(UC_MIPS_REG_RA,0x801fff00)
            region.emu_start(0x8007cd80,0x801fff00,count=10000)
            assert region.reg_read(UC_MIPS_REG_V0)==result and seeds[-1]==seed
            if edge is not None:
                vertices=struct.unpack('<8h',region.mem_read(0x141000,16));assert (vertices[0],vertices[2],vertices[4],vertices[6])==edge
                assert struct.unpack('<4h',region.mem_read(0x142000,8))==(x,z,*seed)
        print('XENO_CAMERA_REGION_SOURCE_PASS outside_seed_rectangle=1 polygon_boundaries=2 original_traversal=1 hardware_nclip_supplied=1')
        for progress,expected in ((None,6),(43,0),(96,6)):
            revisit=compile_disc_field(disc,62,initial_progress=progress,party=[0,2],reachable_only=True)
            parents=[command for flow in revisit['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.parent']
            assert len(parents)==expected,(progress,parents)
        print('XENO_TRANSPORT_REVISIT_MODELS_PASS disabled_at_43=6 retained_at_96=6 retained_without_profile=6')
        with tempfile.TemporaryDirectory(prefix='xeno-attack-camera-') as temporary:
            fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
            result=subprocess.run([os.environ.get('GODOT_BIN',str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64')),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/native_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=60)
            assert result.returncode==0 and 'XENO_NATIVE_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
            print(result.stdout.strip())
        print(f'XENO_TRANSPORT_ATTACK_SOURCE_PASS camera_matrices=6 dialog_rectangles=3 local_sprite_clips=5 party_locks=2 model_uv_cases={uv_cases} sprite_upload_addresses=1 bone_parent_operands=5 original_us_handlers=1')


if __name__=='__main__':main()
