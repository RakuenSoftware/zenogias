"""Decode owned Item effects and verify their camera-wait callback boundary."""
from pathlib import Path
import copy
import json
import os
import struct
import subprocess
import sys
import tempfile
from types import SimpleNamespace
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    root=Path(__file__).resolve().parents[1];banks=set();frames=0
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        executable=disc.executable();overlay=unpack(disc.file(disc.dirs[1]+14))
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        for identifier in (*range(1,21),*range(25,33)):banks.add(struct.unpack_from('<H',items,identifier*16+14)[0]&0x1ff)
        banks.add(0xc2)
        compiler=BattleEffectCompiler(disc)
        for bank in sorted(banks):
            data=compiler.source(f'ability.{bank}');sprite=compiler.sprites[f'ability.{bank}'];visible=False
            assert data and sprite.frame_count>0,(bank,'empty effect source')
            for frame in range(1,sprite.frame_count+1):
                image,metadata=sprite.frame(frame);assert image.size==tuple(metadata['size']),(bank,frame,'frame dimensions');visible|=image.getbbox() is not None;frames+=1
            assert visible,(bank,'entire effect is transparent')
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_V0,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP
    load,size=struct.unpack_from('<2I',executable,24)
    assert struct.unpack_from('<I',overlay,0x80070850-0x8006faf0+(0x67-1)*4)[0]==0x800b4350
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
    # Supply the GTE's vector square and leading-zero instructions. The SDK
    # SquareRoot0 table, callback comparisons, wait increment and rewind remain
    # original instructions; these bounded inputs cannot saturate the GTE.
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.mem_write(machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff,struct.pack('<3i',*(value*value for value in struct.unpack('<3i',machine.mem_read(machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff,12))))),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8004a414,end=0x8004a414)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,address,*_:machine.reg_write(UC_MIPS_REG_PC,address+4),begin=0x80048c4c,end=0x80048c4c)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,address,*_:(machine.reg_write(UC_MIPS_REG_V0,32-(machine.reg_read(UC_MIPS_REG_A0)&0xffffffff).bit_length()),machine.reg_write(UC_MIPS_REG_PC,address+4)),begin=0x80048c58,end=0x80048c58)
    errors=((0,0,0),(3,0,0),(4,0,0),(-4,0,0),(2,2,2),(2,2,3),(3,1,1),(0,-3,3),(8,0,0));wait_cases=0
    for eye in errors:
        for target in errors:
            for prior_wait in (0,65535):
                for address,error in ((0xd3354,eye),(0xd335c,target)):cpu.mem_write(address,struct.pack('<3h',*(base+offset for base,offset in zip((123,-49,77),error))))
                for address in (0xd30a0,0xd30a8):cpu.mem_write(address,struct.pack('<3h',123,-49,77))
                cpu.mem_write(0x120064,struct.pack('<I',0x80121102));cpu.mem_write(0x12009e,struct.pack('<H',prior_wait))
                for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_A1,0x67),(UC_MIPS_REG_A2,0x80121000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                cpu.emu_start(0x800b3f04,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                waiting=sum(value*value for value in eye)>=16 or sum(value*value for value in target)>=16
                assert struct.unpack('<I',cpu.mem_read(0x120064,4))[0]==0x80121102-2*waiting,(eye,target)
                assert struct.unpack('<H',cpu.mem_read(0x12009e,2))[0]==(prior_wait+1)&65535
                wait_cases+=1
    selected=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(selected.append(machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x800bc404,end=0x800bc404)
    cpu.mem_write(0x120074,struct.pack('<I',0x80130000))
    for slot in range(11):
        cpu.mem_write(0x1300a8,struct.pack('<2I',(slot&3)<<30,slot>>2))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_A1,7),(UC_MIPS_REG_A2,0x80121000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800b3f04,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert selected[-1]==1<<slot,(slot,selected[-1])
    target_cases=len(selected);group_masks=(0,1,7,0x401,0x7ff,0xffff)
    for mask in group_masks:
        cpu.mem_write(0xd3634,struct.pack('<H',mask))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_A1,0x65),(UC_MIPS_REG_A2,0x80121000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800b3f04,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert selected[-1]==mask
    scaling_cases=0
    for distance in (0,511,512,513,1024,8192,32767,32768,65535):
        cpu.mem_write(0x59454,struct.pack('<H',distance));cpu.mem_write(0x12003a,struct.pack('<H',75))
        for offset,value in ((0x3c,0x40000008),(0x40,0xa5a502c9),(0xb0,0x12340000)):cpu.mem_write(0x120000+offset,struct.pack('<I',value))
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_A1,0x64),(UC_MIPS_REG_A2,0x80121000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800b3f04,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        changed=512<distance<32768
        assert struct.unpack('<H',cpu.mem_read(0x12003a,2))[0]==(distance if changed else 75)
        assert struct.unpack('<I',cpu.mem_read(0x12003c,4))[0]==0x40000008|(0x10000000 if changed else 0)
        assert struct.unpack('<I',cpu.mem_read(0x120040,4))[0]==((0xa5a502c9&0xffffe0ff)|0x300 if changed else 0xa5a502c9)
        assert struct.unpack('<I',cpu.mem_read(0x1200b0,4))[0]==0x12340200
        scaling_cases+=1
    # Camera scaling applies to displacement, not stored velocity or gravity.
    # Execute the retail movement routine with terrain sampling disabled by its
    # original airborne flag. Include negative subpixel velocities and multiply
    # overflow: replacing this with a floating-point scale changes the result.
    movement_cases=0
    for distance in (0,75,513,1024,8192,32767,65535):
        for velocity in (-0x80000000,-1048593,-17,-16,-1,0,1,15,16,17,1048593,0x7fffffff):
            initial=(0x12345,-0x23456,0x34567);speeds=(velocity,velocity,-velocity if velocity!=-0x80000000 else 0x7fffffff);gravity=123
            cpu.mem_write(0x120000,struct.pack('<3i',*initial));cpu.mem_write(0x12000c,struct.pack('<3i',*speeds))
            cpu.mem_write(0x12001c,struct.pack('<i',gravity));cpu.mem_write(0x12003a,struct.pack('<H',distance));cpu.mem_write(0x12003c,struct.pack('<I',1<<26))
            for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x80022cdc,0x801ff000,count=1000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            expected=[]
            for position,speed in zip(initial,speeds):
                delta=speed>>4
                if distance:
                    product=(delta*distance)&0xffffffff
                    if product&0x80000000:product-=0x100000000
                    delta=(product+(1023 if product<0 else 0))>>10
                value=(position+delta*16)&0xffffffff
                expected.append(value-0x100000000 if value&0x80000000 else value)
            assert tuple(expected)==struct.unpack('<3i',cpu.mem_read(0x120000,12)),(distance,velocity)
            expected_vertical=(velocity+gravity)&0xffffffff
            assert struct.unpack('<3I',cpu.mem_read(0x12000c,12))==(speeds[0]&0xffffffff,expected_vertical,speeds[2]&0xffffffff)
            assert struct.unpack('<i',cpu.mem_read(0x12001c,4))[0]==gravity
            movement_cases+=1
    # The emitter supplies a live path, rather than freezing the group when the
    # effect is requested. Exercise that binding through the actual event runtime
    # after changing recipients during the authored first source tick.
    group=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    group.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('c365 8e')
    group.sprites[None]=SimpleNamespace(frame=lambda number:None)
    effect=group.controller('group.camera',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(camera_mode='fit',camera_actors_path=['recipients']))
    group.roots=['group.camera'];group.link_timelines()
    actions={'test.start':dict(effects=[dict(op='add',path=effect['request'],value=1)]),'test.emit':dict(effects=[dict(op='copy',path=['recipients'],scope='facts',value_path=['actors']),dict(op='set',path=['presentation','actor_tick'],value=1)])}
    cases=[]
    for mask in group_masks:
        actors={str(slot):slot for slot in range(11) if mask&(1<<slot)}
        cases.append(dict(name=f'live_group_{mask}',catalog_id='group',world=dict(battle_effects=copy.deepcopy(group.world),presentation=dict(actor_tick=0,effects_active=0),recipients={'10':10}),actions=actions,action='test.start',dispatches=[dict(action='test.emit',facts=dict(actors=actors))],expected=[dict(path=['presentation','effects_active'],value=0)],expected_command_counts={'camera.fit':1},expected_command_args={'camera.fit':dict(actors=actors,allow_empty=True)}))
    with tempfile.TemporaryDirectory(prefix='xeno-item-camera-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(dict(catalogs={'group':group.catalog},cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=60)
        assert result.returncode==0,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_ITEM_EFFECT_ASSETS_PASS banks={len(banks)} frames={frames} owned_images=1 authored_vram=1 shared_decoder=1 native_frames=1 playback_unverified=1')
    print(f'XENO_ITEM_CAMERA_WAIT_SOURCE_PASS cases={wait_cases} original_callback=1 original_sqrt=1 strict_distance=4 eye_and_target=1 rewind=1 wait_wrap=1')
    print(f'XENO_ITEM_TARGET_CAMERA_SOURCE_PASS cases={target_cases} original_callback=1 target_core=1 single_slot_mask=1')
    print(f'XENO_ITEM_GROUP_CAMERA_SOURCE_PASS cases={len(group_masks)} original_callback=1 live_packet_mask=1')
    print(f'XENO_ITEM_GROUP_CAMERA_NATIVE_PASS cases={len(cases)} live_recipient_binding=1 native_events=1 empty_group=1')
    print(f'XENO_ITEM_CAMERA_SCALING_CAPTURE_SOURCE_PASS cases={scaling_cases} signed_threshold=512 capture=1 preserve_other_flags=1 child_inheritance_flag=1 renderer_and_motion_unverified=1')
    print(f'XENO_ITEM_CAMERA_SCALING_MOVEMENT_SOURCE_PASS cases={movement_cases} original_movement=1 signed_rounding=1 overflow=1 stored_velocity_unscaled=1 gravity_unscaled=1 native_motion_unverified=1')


if __name__=='__main__':main()
