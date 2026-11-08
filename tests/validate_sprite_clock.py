"""Drive a converted global sprite pause through native events and presentation."""
import json
import hashlib
import math
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from types import SimpleNamespace

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_effects import BattleEffectCompiler


def main():
    root=Path(__file__).resolve().parents[1]
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('a001 31 a781 a002 31 8e')
    compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
    compiler.roots=['effect'];compiler.link_timelines()
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
    program=dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world)
    with tempfile.TemporaryDirectory(prefix='xeno-sprite-clock-') as temporary:
        path=Path(temporary)/'program.json';path.write_text(json.dumps(program))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())
    for seed in (0,13,64):
        # Reserve four locals, then a loop counter above them. The wait reads
        # local3 through selector4 while F2 saturates the runtime RGB values.
        code=bytearray.fromhex('b804 e500ff e50144 e50200 e50304 c8f100 b402')
        loop=len(code);code.extend(bytes.fromhex('f2fcf800 31 c8a704'))
        branch=len(code);code.append(0xe4);code.extend(struct.pack('<h',loop-branch));code.append(0x8e)
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+code;compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        compiler.roots=['effect'];compiler.link_timelines()
        rng=seed;values=[]
        for maximum in (255,68,0,4):
            rng=(rng*1103515245+12345)&0xffffffff;values.append((((rng>>16)&255)*maximum)>>8)
        period=values[3]+4;end=1+3*period;samples=[]
        for tick in range(end+1):
            cycles=min(3,1+(tick-1)//period) if tick else 0
            color=[max(0,values[0]-4*cycles)/128,max(0,values[1]-8*cycles)/128,0,1] if tick else [1,1,1,1]
            samples.append(dict(color=color,completed=int(tick>=end)))
        world=dict(random_seed=seed,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
        with tempfile.TemporaryDirectory(prefix='xeno-sprite-random-clock-') as temporary:
            path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)))
            result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
            assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(seed,result.stdout+result.stderr)
    print('XENO_SPRITE_RUNTIME_VALUES_PASS seeds=3 stacked_locals=4 loop_relative_wait=1 saturated_rgb=1 actor_clock=1')
    # A literal fade is a native drawing clip, with the same saturated source
    # colour at every original actor tick and no RGB event arithmetic.
    for hold,turn in ((hold,turn) for hold in (1,2,4) for turn in (None,"before","after")):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        loop=(bytes((0xa8,8)) if turn=='before' else b'')+bytes((0xf2,252,8,128))+(bytes((0xa8,8)) if turn=='after' else b'')+bytes((0x30+hold-1,))
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes((0xb4,3))+loop+bytes((0xe4,))+struct.pack('<h',-len(loop))+bytes((0x8e,))
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        compiler.roots=['effect'];compiler.link_timelines()
        world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
        samples=[]
        for tick in range(max(9,4*hold+2)):
            count=0 if tick==0 else min(4,1+(tick-1)//hold)
            samples.append(dict(color=[(128-4*count)/128,(128+8*count)/128,max(0,128-128*count)/128,1],heading=count*math.tau/32 if turn is not None else 0,completed=int(tick>=4*hold+1)))
        with tempfile.TemporaryDirectory(prefix='xeno-sprite-literal-fade-') as temporary:
            path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)))
            result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
            assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(hold,result.stdout+result.stderr)
    print('XENO_SPRITE_LITERAL_FADE_PASS holds=3 turn_positions=3 original_ticks=1 saturation=1 native_clip=1')
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e50000 c8a700 a781 a701 8e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
    compiler.roots=['effect'];compiler.link_timelines()
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
    samples=[dict(color=[1]*4,actor_tick=clock,completed=int(tick==9)) for tick,clock in enumerate((0,1,2,3,3,3,4,5,6,7))]
    with tempfile.TemporaryDirectory(prefix='xeno-sprite-retained-pause-') as temporary:
        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_SPRITE_RETAINED_PAUSE_PASS random_wait=1 global_pause=1 fixed_wait=1 actor_clock=1')
    # One protected task survives a sibling's clear, then drops protection
    # without being retroactively removed. The unprotected task ends early.
    source=bytearray(struct.pack('<3H',0x500,4,0))+bytearray.fromhex('e00000 e00000 31 e00000 a70c 8e')
    for call,body in ((6,'bca4 a704 bca5 a702 8e'),(9,'a001 a710 f1ff0000 30 8e'),(13,'96 8e')):
        header=len(source);struct.pack_into('<h',source,call+1,header-call-1)
        source.extend(struct.pack('<3H',0x500,4,0)+bytes.fromhex(body))
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick']);compiler.sources[None]=bytes(source);compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{});compiler.roots=['effect'];compiler.link_timelines()
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
    samples=[]
    for tick in range(18):
        active=1 if tick==0 else 3 if tick<3 else 4 if tick==3 else 2 if tick<12 else 1 if tick<17 else 0
        expected=[dict(path=['presentation','effects_active'],value=active),dict(path=['battle_effects','effect.child.1','completed'],value=int(tick>=12)),dict(path=['battle_effects','effect.child.2','completed'],value=int(tick>=4)),dict(path=['battle_effects','effect.child.4','completed'],value=int(tick>=4))]
        samples.append(dict(color=[1]*4,completed=int(tick>=17),world=expected))
    with tempfile.TemporaryDirectory(prefix='xeno-sprite-owned-cancel-') as temporary:
        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_SPRITE_OWNED_CANCEL_PASS native_sustain=1 protected_survives=1 unprotect_after_clear=1 receipts_retired=1')
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('a1f8 a320 86 a706 8e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{});compiler.roots=['effect'];compiler.link_timelines()
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
    samples=[dict(color=[1]*4,completed=int(tick==25)) for tick in range(26)]
    with tempfile.TemporaryDirectory(prefix='xeno-sprite-apex-') as temporary:
        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_SPRITE_APEX_BARRIER_PASS signed_impulse=1 native_motion=1 exact_apex=1 source_wait_continues=1')
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('c31f a1f8 a320 86 87 a706 8e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{});compiler.roots=['effect'];compiler.link_timelines()
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
    samples=[dict(color=[1]*4,completed=int(tick==42)) for tick in range(43)]
    layers=[dict(vertices=[[-10,0,-10],[10,0,-10],[0,0,10]],triangles=[dict(vertices=[0,1,2],neighbours=[-1,-1,-1])])]
    with tempfile.TemporaryDirectory(prefix='xeno-sprite-landing-') as temporary:
        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples,walkmeshes=layers)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_SPRITE_LANDING_BARRIER_PASS native_surface=1 apex=1 exact_landing=1 source_wait_continues=1')
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('e00300 8e')+struct.pack('<3H',0x500,4,0)+bytes.fromhex('a7048e')
    compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(origin='0')))
    compiler.controller('second',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(origin='0')))
    compiler.roots=['effect','second'];compiler.link_timelines();assert len(compiler.actors)==2
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world)
    for key in ('effect','second'):world['battle_effects'][key]['requested']=1
    samples=[]
    for tick in range(17):
        samples.append(dict(color=[1]*4,completed=int(tick>=1),world=[dict(path=['battle_effects','_pool','main','owner'],value='effect' if tick<8 else 'second' if tick<16 else ''),dict(path=['battle_effects','second','completed'],value=int(tick>=9))]))
    with tempfile.TemporaryDirectory(prefix='xeno-sprite-serial-pool-') as temporary:
        program=dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)
        compiler.finalize(program,compact_identifiers=False);assert len(program['catalog'])==4
        path=Path(temporary)/'program.json';path.write_text(json.dumps(program))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_SPRITE_SERIAL_POOL_PASS actor_reuse=1 queued_roots=1 compact_child_timelines=1 final_child_barrier=1')
    disc_path=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--disc=')),None)
    if disc_path is not None:
        from asset_pipeline.xenogears_disc import XenogearsDisc
        from asset_pipeline.xenogears_disc import unpack
        from asset_pipeline.rig_assets import RigAssetImporter
        from tests.validate_effect_movement import retail_movement
        with XenogearsDisc(disc_path) as disc:
            executable_path=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--executable=')),None)
            if executable_path is not None:
                overlay=unpack(disc.file(disc.dirs[1]+14));executable=Path(executable_path).read_bytes()
                assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
                from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
                from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0
                for previous,distance,wait,animation in ((100,32,7,0),(32,31,7,0),(31,32,7,0),(55,55,7,0),(55,55,0,0),(55,55,7,1)):
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
                    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
                    cpu.mem_write(0x16000c,struct.pack('<I',0x801ff080));cpu.mem_write(0x16001c,struct.pack('<I',0x80120000));cpu.mem_write(0x160024,struct.pack('<4I',0,previous,32,0x80170000))
                    cpu.mem_write(0x120064,struct.pack('<I',0x80170100));cpu.mem_write(0x12009e,struct.pack('<H',wait));cpu.mem_write(0x1200af,bytes([animation]));deleted=[]
                    def source_callback(machine,address,size,data):
                        if address==0x800b57e4:machine.reg_write(UC_MIPS_REG_V0,distance)
                        else:deleted.append(True)
                        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
                    for address in (0x800b57e4,0x801ff080):cpu.hook_add(UC_HOOK_CODE,source_callback,begin=address,end=address)
                    cpu.reg_write(UC_MIPS_REG_A0,0x80160000);cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x800b5854,0x801ff000,count=10000)
                    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    triggered=distance>previous or distance<32
                    assert struct.unpack('<I',cpu.mem_read(0x120064,4))[0]==(0x80170000 if triggered else 0x80170100)
                    assert struct.unpack('<H',cpu.mem_read(0x12009e,2))[0]==(1 if triggered else wait)
                    assert bool(deleted)==(triggered or wait==0 or animation!=0)
                    assert struct.unpack('<I',cpu.mem_read(0x160028,4))[0]==distance
                print('XENO_SPRITE_APPROACH_RETAIL_PASS cases=6 strict_radius=1 increasing_distance=1 deferred_callback=1 owner_retirement=1')
                roster=disc.file(disc.dirs[13]+3)
                for enemy_type in (0,1):
                    control=struct.unpack_from('<I',roster,8+enemy_type*12)[0];bank=RigAssetImporter.parts(roster[control:])[0]
                    for animation in (3,4):
                        header=struct.unpack_from('<H',bank,2+animation*2)[0];flags=struct.unpack_from('<H',bank,header)[0]
                        views=BattleEffectCompiler(None,clock_path=['presentation','actor_tick']);views.sources['enemy']=bank;views.sprites['enemy']=SimpleNamespace(frame=lambda number:None,frame_count=511)
                        views.controller('movement','enemy',header,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='0',origin='3'),sound=dict(kind='sprite_sound')))
                        drawing=next(row for row in views.frame_styles['enemy'].values() if isinstance(row,list))
                        for angle in range(0,4096,256):
                            sector=((angle+(1536 if flags&3==1 else 1280))//(1024 if flags&3==1 else 512))&((3 if flags&3==1 else 7))
                            view=2 if flags&3==0 else (0,2,4,2)[sector] if flags&3==1 else sector if sector<=4 else 8-sector
                            mirror=((angle+1024)&4095)>2048 if flags&3==0 else sector==3 if flags&3==1 else sector>4
                            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
                            load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x150000,bank)
                            for offset,value in ((0x20,0x80120300),(0x3c,1),(0x48,0x80150000),(0x58,0x80150000+header),(0xa8,(flags&3)<<20),(0xac,256<<7)):cpu.mem_write(0x120000+offset,struct.pack('<I',value))
                            def source_replay(machine,address,size,data):machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
                            cpu.hook_add(UC_HOOK_CODE,source_replay,begin=0x80022660,end=0x80022660)
                            cpu.reg_write(UC_MIPS_REG_A0,0x80120000);cpu.reg_write(UC_MIPS_REG_A1,angle);cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x800223b0,0x801ff000,count=10000)
                            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                            table=struct.unpack('<I',cpu.mem_read(0x120054,4))[0];entry=struct.unpack('<H',cpu.mem_read(table&0x1fffffff,2))[0]
                            facing=bool(struct.unpack('<I',cpu.mem_read(0x1200ac,4))[0]&4)
                            assert drawing[view]['frame']==entry&511,(enemy_type,animation,angle,drawing[view],entry)
                            assert (drawing[view]['flip_x']^mirror)==(bool(entry&512)^facing),(enemy_type,animation,angle,flags,view,mirror,drawing[view],entry,facing)
                print('XENO_SPRITE_DIRECTION_TABLE_RETAIL_PASS cases=64 enemy_banks=2 movement_programs=2 world_views=1 table_flip=1')
                for scalar in (4096,8192,12288):
                    for offset in (-64,-7,0,7,64):
                        for mirrored in (False,True):
                            jumps=[]
                            retail_movement(executable,overlay,0,0,False,bytes([0xc2,offset&255,0x8e]),mirrored=mirrored,jump_result=jumps,parent_fields={0x2c:struct.pack('<h',scalar),0x74:struct.pack('<I',0x80150000),0x84:struct.pack('<h',-4),0x30000:struct.pack('<3i',80<<16,-7<<16,-144<<16)})
                            assert jumps==[dict(position=(0,-5<<16,0),destination=(80+math.trunc(offset*scalar/4096)*(1 if mirrored else -1),0,-144))],jumps
                print('XENO_SPRITE_TARGET_JUMP_RETAIL_PASS cases=30 separate_x_z=1 scalar_offsets=1 source_facing=1 floor_takeoff=1')
                for mode in (0,0x500,0x4100):
                    for inherited in (0,0x3800):
                        for mirrored in (False,True):
                            children=[];flags=mode|inherited
                            retail_movement(executable,overlay,1,0,False,bytes.fromhex('e00300 8e')+struct.pack('<3H',flags,4,0)+b'\x8e',child_result=children,mirrored=mirrored,parent_fields={0x20:struct.pack('<I',0x80120300),0x300:struct.pack('<6h',64,128,256,4096,4096,4096),0x32:struct.pack('<H',0x300),0xc:struct.pack('<3i',8192,-16384,24576)})
                            assert len(children)==1 and children[0]['facing']==int(mirrored) and children[0]['direction']==768
                            assert children[0]['velocity']==([8192,-16384,24576] if inherited&0x800 else [0,0,0])
                            assert children[0]['rotation']==([64,128,256] if inherited&0x1000 and mode!=0x4100 else [0,0,0])
                for packed in (8,0x1fb,0x1008):
                    for mirrored in (False,True):
                        source=bytes.fromhex('cf0800 cd0d00 ce1200')+b''.join(bytes([opcode])+struct.pack('<H',packed) for opcode in (0xcd,0xce,0xcf))
                        rotations=[];retail_movement(executable,overlay,0,0,False,source+b'\x8e',transform_result=rotations,mirrored=mirrored,parent_fields={0x20:struct.pack('<I',0x80120300)})
                        angle=-rotations[2]*math.tau/4096
                        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
                        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+source+bytes.fromhex('a7068e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
                        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{});compiler.roots=['effect'];compiler.link_timelines()
                        world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
                        samples=[dict(color=[1]*4,angle=angle if tick else 0,tilt=[-rotations[0]*math.tau/4096,rotations[1]*math.tau/4096] if tick else [0,0],completed=int(tick==9)) for tick in range(10)]
                        with tempfile.TemporaryDirectory(prefix='xeno-sprite-rotation-') as temporary:
                            path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples,initial_mirror=mirrored)))
                            result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
                            assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(packed,mirrored,result.stdout+result.stderr)
                for mirrored in (False,True):
                    positions=[];source=bytes.fromhex('a9f0 aa04 ab05')
                    retail_movement(executable,overlay,0,0,False,source+b'\x8e',attachment_result=positions,mirrored=mirrored,parent_fields={0x2c:struct.pack('<h',8192)})
                    target=[positions[0]/(65536*64),-positions[1]/(65536*64),positions[2]/(65536*64)]
                    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick']);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+source+bytes.fromhex('a7068e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
                    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{});compiler.roots=['effect'];compiler.link_timelines()
                    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
                    samples=[dict(color=[1]*4,position=target if tick else [0,0,0],completed=int(tick==9)) for tick in range(10)]
                    with tempfile.TemporaryDirectory(prefix='xeno-sprite-offset-') as temporary:
                        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples,initial_mirror=not mirrored,initial_transform_mirror=mirrored)))
                        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
                        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(mirrored,target,result.stdout+result.stderr)
                print('XENO_RETAIL_SPRITE_OFFSET_PASS axes=3 mirrors=2 drawing_facing_independent=1')
                for code in ('e7ffff','e70100','e9ff7f','ea0080','b51f'):
                    transforms=[]
                    retail_movement(executable,overlay,0,0,False,bytes.fromhex(code+'8e'),transform_result=transforms,parent_fields={0x20:struct.pack('<I',0x80120300),0x300:struct.pack('<6h',0,0,0,8192,8192,8192),0x2c:struct.pack('<h',8192),0x3c:struct.pack('<I',1)})
                    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
                    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code+'a7068e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
                    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{});compiler.roots=['effect'];compiler.link_timelines()
                    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
                    samples=[dict(color=[1]*4,scale=[value/4096 for value in transforms[3:6]] if tick else [2]*3,completed=int(tick==9)) for tick in range(10)]
                    with tempfile.TemporaryDirectory(prefix='xeno-sprite-scale-') as temporary:
                        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)))
                        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
                        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(code,transforms,result.stdout+result.stderr)
                print('XENO_RETAIL_SPRITE_SCALE_PASS cases=5 signed_deltas=1 doubled_operands=1 short_wrap=1 native_scene=1')
                print('XENO_RETAIL_SPRITE_ROTATION_PASS rotations=6 axes=3 child_cases=12 inherited_facing=1 header_motion_flags=1 header_rotation_flags=1')
            data=RigAssetImporter.parts(disc.file(disc.dirs[45]+16))[0]
            assert hashlib.sha256(data).hexdigest()=='dffd64d69036182793c525f0d1a2d9195c14f4682df6c4504b73a8ceb130cf10'
            for seed in (0,13,64):
                compiler=BattleEffectCompiler(disc,clock_path=['presentation','actor_tick']);compiler.sources['character.0']=data
                compiler.controller('effect','character.0',0xa0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
                compiler.roots=['effect'];compiler.link_timelines()
                rng=seed;values=[]
                for maximum in (255,68,0,4):
                    rng=(rng*1103515245+12345)&0xffffffff;values.append((((rng>>16)&255)*maximum)>>8)
                end=30+values[3];samples=[]
                for tick in range(end+1):
                    cycles=min(12,(tick-4)//2+1) if tick>=4 else 0
                    color=[max(0,values[0]-4*cycles)/255,max(0,values[1]-8*cycles)/255,0,1] if tick else [128/255]*3+[1]
                    samples.append(dict(color=color,completed=int(tick>=end)))
                # AC and C4 consume two more source draws for direction.
                for draw in range(2):rng=(rng*1103515245+12345)&0xffffffff
                world=dict(random_seed=seed,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
                with tempfile.TemporaryDirectory(prefix='xeno-retail-hit-particle-') as temporary:
                    path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples,expected_random_seed=rng)))
                    result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
                    assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(seed,result.stdout+result.stderr)
        print('XENO_RETAIL_HIT_PARTICLE_PASS seeds=3 original_controller=1 twelve_fade_steps=1 random_final_wait=1 source_rng=1')

    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('be0000 f1ff0000 be0008 f100ff00 be0000 f10000ff be0000 8e')
    compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.owner_by_actor['1']='test.owner'
    compiler.controller('effect',None,0,'1',dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
    assert any(name.startswith('drawing.') for name in compiler.frame_styles[None]),'Literal drawing steps did not become a native clip.'
    compiler.actors.append(dict(id=1,model=-1,sprite=True,position=[0,0,0]));compiler.roots=['effect'];compiler.link_timelines()
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
    colors=([1,1,1,1],[1,1,1,1],[255/128,0,0,1],[255/128,0,0,1],[0,255/128,0,1],[0,0,255/128,1],[0,0,255/128,1])
    samples=[dict(color=color,completed=int(tick>=6)) for tick,color in enumerate(tuple(colors)+(colors[-1],colors[-1]))]
    with tempfile.TemporaryDirectory(prefix='xeno-native-drawing-') as temporary:
        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_NATIVE_DRAWING_SEQUENCE_PASS original_frames=1 original_tint_ticks=1 actor_clock=1 completion=1')
    for seed in (0,13,64):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b803 e500ff e501ff e502ff c8f100 be0000 a808 f2fc0800 b510 be0000 a808 f1ff0000 b520 be0000 a808 f2fc0800 b530 be0000 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None);compiler.owner_by_actor['1']='test.owner'
        compiler.controller('effect',None,0,'1',dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        assert any(name.startswith('drawing.') for name in compiler.frame_styles[None]),'Random-initialized drawing did not become a native clip.'
        compiler.actors.append(dict(id=1,model=-1,sprite=True,position=[0,0,0]));compiler.roots=['effect'];compiler.link_timelines()
        rng=seed;initial=[]
        for channel in range(3):rng=(rng*1103515245+12345)&0xffffffff;initial.append((((rng>>16)&255)*255)>>8)
        faded=[max(0,min(255,value+delta)) for value,delta in zip(initial,(-4,8,0))]
        colors=([128]*3,initial,faded,[255,0,0],[251,8,0])
        samples=[]
        for tick in range(9):
            sample=dict(color=[value/128 for value in colors[min(tick,4)]]+[1],heading=max(0,min(3,tick-1))*math.tau/32,scale=[2 if tick<2 else min(3,tick-1)]*3,completed=int(tick>=5))
            if tick>=5:sample['world']=[dict(path=['battle_effects','effect','color_bytes',str(index)],value=value) for index,value in enumerate((251,8,0))]
            samples.append(sample)
        world=dict(random_seed=seed,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
        with tempfile.TemporaryDirectory(prefix='xeno-dynamic-drawing-') as temporary:
            path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(source=dict(variable_signed={}),interactions={},catalog=compiler.catalog,actors=compiler.actors,drawing_clips={str(bank):styles for bank,styles in compiler.frame_styles.items()},world=world,samples=samples,expected_random_seed=rng)))
            result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
            assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(seed,result.stdout+result.stderr)
    print('XENO_DYNAMIC_DRAWING_SEQUENCE_PASS seeds=3 source_rng=1 original_tint_ticks=1 scale=1 heading=1 final_color_state=1')


if __name__=='__main__':main()
