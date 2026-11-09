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
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_GP,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP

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
        with tempfile.TemporaryDirectory(prefix='xeno-attack-camera-') as temporary:
            fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
            result=subprocess.run([os.environ.get('GODOT_BIN',str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64')),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/native_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=60)
            assert result.returncode==0 and 'XENO_NATIVE_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
            print(result.stdout.strip())
        print(f'XENO_TRANSPORT_ATTACK_SOURCE_PASS camera_matrices=6 dialog_rectangles=3 local_sprite_clips=5 party_locks=2 model_uv_cases={uv_cases} sprite_upload_addresses=1 original_us_handlers=1')


if __name__=='__main__':main()
