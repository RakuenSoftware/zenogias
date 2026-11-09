"""Exercise installed parked Gear drawings with an explicit, non-story boarding fixture."""
import argparse
import hashlib
import struct
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP
import json
from pathlib import Path
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path)
    parser.add_argument('--installation',required=True,type=Path)
    parser.add_argument('--field-assets',required=True,type=Path)
    args=parser.parse_args();root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(args.disc) as disc:
        program=compile_disc_field(disc,278,party=[0,2],reachable_only=True);overlay=unpack(disc.file(36));executable=disc.executable()
    assert hashlib.sha256(overlay).hexdigest()=='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc'
    for slot,mounted,present in ((0,1,True),(1,1,True),(2,1,False),(0,0,True)):
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);load,size=struct.unpack_from('<II',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
        for address,fmt,values in ((0x5a39c,'<I',(0x80120000,)),(0xafb10,'<I',(0x80110000,)),(0x62590,'<3I',(0,3,255)),(0x6f990,'<3I',(1,2,255)),(0x5a444,'<3I',(4,5,255)),(0x4f34c,'<I',(66|0x4000,)),(0xb0078,'<I',(0x801d0000,)),(0xadc00,'<I',(0x80130000,))):cpu.mem_write(address,struct.pack(fmt,*values))
        cpu.mem_write(0x1222b1,bytes((mounted,)*3));cpu.mem_write(0x130000,bytes((0x20,slot)))
        for actor in (1,2,4,5):
            cpu.mem_write(0x110000+actor*92+4,struct.pack('<I',0x80160000+actor*512));cpu.mem_write(0x110000+actor*92+0x4c,struct.pack('<I',0x80140000+actor*512))
            for offset,fmt,values in ((0,'<I',(0xfedcba99 if actor<3 else 0xfedcba98,)),(0x20,'<3i',(actor*100<<16,-64<<16,-320<<16)),(0x10,'<H',(1,)),(0xe6,'<H',(0,)),(0x108,'<H',(1234,))):cpu.mem_write(0x140000+actor*512+offset,struct.pack(fmt,*values))
        animations=[];writes=[]
        def presentation_boundary(machine,address,*_):
            if address==0x800821f4:animations.append((machine.reg_read(UC_MIPS_REG_A0),machine.reg_read(UC_MIPS_REG_A1)))
            elif address==0x800a3074:writes.append((machine.reg_read(UC_MIPS_REG_A0),machine.reg_read(UC_MIPS_REG_A1)))
            else:return
            machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,presentation_boundary)
        cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x800a98e8,end=0x800a98e8)
        cpu.reg_write(UC_MIPS_REG_RA,0x801fff00);cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.emu_start(0x8009fe4c,0x801fff00,count=100000)
        expected=[mounted]*3
        if present and mounted:
            expected[slot]=0;pilot=(4,5)[slot];gear=(1,2)[slot]
            assert struct.unpack('<I',cpu.mem_read(0x110000+pilot*92+4,4))[0]==0x80160000+gear*512
            assert struct.unpack('<I',cpu.mem_read(0x110000+gear*92+4,4))[0]==0x80160000+pilot*512
            for actor in (pilot,gear):assert struct.unpack('<3i',cpu.mem_read(0x140000+actor*512+0x20,12))==(pilot*100<<16,-64<<16,-320<<16)
            assert struct.unpack('<I',cpu.mem_read(0x140000+pilot*512,4))[0]==0xfedca498
            assert struct.unpack('<I',cpu.mem_read(0x140000+gear*512,4))[0]==0xfedca298
            assert animations==[(0x80160000+pilot*512,6),(0x80160000+gear*512,0)]
            assert writes==[(0x2a+slot*6,66|0x4000),(0x2c+slot*6,pilot*100),(0x2e+slot*6,(-320)&0xffffffff)]
        else:assert not animations and not writes
        assert list(cpu.mem_read(0x1222b1,3))==expected and struct.unpack('<H',cpu.mem_read(0x1d00cc,2))[0]==2
    print('XENO_DISEMBARK_SOURCE_PASS cases=4 original_body_exchange=1 original_flags=1 parked_coordinates=1 absent_slot=1 repeated_dismount=1')
    commands=[dict(type='party.graphics',args=dict(gears=True,shadow_scale=1))]
    commands.extend(dict(type='actor.character',args=dict(actor=actor,asset=identity)) for actor,identity in (('4',0),('5',2)))
    commands.extend(dict(type='actor.gear',args=dict(actor=actor,slot=slot)) for slot,actor in enumerate(('1','2')))
    program['catalog']=[dict(id='fixture.initialize',auto_start=True,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=commands,end='complete')]))),dict(id='fixture.board',start_action='field.interact.1.2',repeatable=True,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.board',args=dict(actor='1'))],end='complete')])))]
    for slot in (0,2):
        program['catalog'].append(dict(id=f'fixture.signal.{slot}',repeatable=True,entry='query',nodes=dict(query=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.gear_signal',args=dict(actor='4',slot=slot))],to='read')]),read=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['vars','1024'],value_path=['entities','4','query_value']),dict(op='copy',path=['vars','1026'],value_path=['entities','4','query_target_coordinate'])],end='complete')]))))
    for slot in (0,2):
        program['catalog'].append(dict(id=f'fixture.disembark.{slot}',repeatable=True,entry='leave',nodes=dict(leave=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.disembark',args=dict(actor='4',slot=slot))],end='complete')]))))
    program['interactions']={'1':dict(contact=False,interact=True)};program['actions']={};program['source']['player_actor']=4
    for slot,x in enumerate((128,256)):
        for offset,value in ((0x2a+slot*6,278),(0x2c+slot*6,x),(0x2e+slot*6,100)):
            program['world']['vars'][str(offset)]=value;program['source']['variable_signed'][str(offset)]=offset!=0x2a+slot*6
    with tempfile.TemporaryDirectory(prefix='xeno-field-gears-') as temporary:
        for mounted in (False,True):
            program['world']['mounted']['0']=mounted
            fixture=Path(temporary)/'fixture.json';fixture.write_text(json.dumps(program))
            result=subprocess.run([str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_gears.tscn','--','--assets-root='+str(args.installation),'--assets='+str(args.field_assets),'--fixture='+str(fixture),*(['--initially-mounted'] if mounted else [])],capture_output=True,text=True,timeout=90)
            assert result.returncode==0 and 'XENO_FIELD_GEARS_PASS' in result.stdout,result.stdout+result.stderr
            print('INITIAL_MOUNTED',int(mounted),result.stdout.strip(),flush=True)



if __name__=='__main__':main()
