"""Execute converted sprite movement and compare owned retail C8/E5 handlers."""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from types import SimpleNamespace

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def retail_movement(executable,overlay,seed,maximum,reset,program=None,audio_result=None,damage_type=None,attachment_result=None,stack_result=None,child_result=None,mirrored=False,parent_fields=None,transform_result=None,frame_result=None,motion_result=None,wait_result=None,jump_result=None,color_result=None,voice_state=None,gravity_result=None,facing_result=None):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_GP
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
    cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
    actor,args=0x80120000,0x80130000
    cpu.mem_write(0x59198,bytes(4));cpu.mem_write(0x120082,struct.pack('<h',0x2000))
    # Retail initialization starts the sixteen-byte stack at16. B8/1 reserves
    # one local below its end; calls can then push pointers without clobbering
    # the actor's external-window pointer at88.
    cpu.mem_write(0x12008c,bytes([15]))
    if damage_type is not None:
        cpu.mem_write(0x120074,struct.pack('<I',0x80150000));cpu.mem_write(0x1500a8,struct.pack('<I',3<<30))
        cpu.mem_write(0xc360c,struct.pack('<I',1));cpu.mem_write(0xc4003,bytes([damage_type]))
    if attachment_result is not None:
        cpu.mem_write(0x120070,struct.pack('<I',0x80160000));cpu.mem_write(0x160000,struct.pack('<3i',229376,-147456,278528))
        cpu.mem_write(0x160020,struct.pack('<I',0x80170000));cpu.mem_write(0x16003c,struct.pack('<I',1));cpu.mem_write(0x16002c,struct.pack('<h',0x2000))
    def rng(machine,address,size,data):
        nonlocal seed
        seed=(seed*1103515245+12345)&0xffffffff
        machine.reg_write(UC_MIPS_REG_V0,(seed>>16)&32767);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,rng,begin=0x8003fa38,end=0x8003fa38)
    if audio_result is not None:
        cpu.mem_write(0x120050,struct.pack('<I',0x80140000));cpu.mem_write(0x140014,struct.pack('<H',7))
        cpu.mem_write(0x5919c,struct.pack('<I',0x80141000));cpu.mem_write(0x141014,struct.pack('<H',1))
        def sound(machine,address,size,data):
            audio_result.append(machine.reg_read(UC_MIPS_REG_A0));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        for address in (0x80039e60,0x80039db8):cpu.hook_add(UC_HOOK_CODE,sound,begin=address,end=address)
    if jump_result is not None:
        def jump(machine,address,size,data):
            core=machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff
            jump_result.append(dict(position=struct.unpack('<3i',machine.mem_read(core,12)),destination=struct.unpack('<3h',machine.mem_read(core+0xa0,6))))
            machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,jump,begin=0x800ba768,end=0x800ba768)
    cpu.mem_write(0x130000,bytes([0,maximum]))
    for pc,a0,a1,a2 in ((0x80021bcc,actor,256,0),(0x8001fbe4,actor,0xe5,args)):
        for register,value in ((UC_MIPS_REG_A0,a0),(UC_MIPS_REG_A1,a1),(UC_MIPS_REG_A2,a2),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
        cpu.emu_start(pc,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    local=cpu.mem_read(0x12009d,1)[0]
    cpu.mem_write(0x130000,program if program is not None else bytes.fromhex('c8a000 '+('8a ' if reset else '')+'c8a500 8e'));cpu.mem_write(0x120064,struct.pack('<I',args))
    if mirrored:cpu.mem_write(0x1200ac,struct.pack('<I',struct.unpack('<I',cpu.mem_read(0x1200ac,4))[0]|4))
    if parent_fields is not None:
        for offset,value in parent_fields.items():cpu.mem_write(0x120000+offset,value)
    if voice_state is not None:
        slot=voice_state['slot'];cpu.mem_write(0xc3622,bytes([int(voice_state['enabled'])]));cpu.mem_write(0xc3626,struct.pack('<H',voice_state['seen']))
        cpu.mem_write(0xc3eb6+slot*28,bytes([voice_state['character']]))
        cpu.mem_write(0x1200a8,struct.pack('<I',(slot&3)<<30));cpu.mem_write(0x1200ac,struct.pack('<I',slot>>2))
    if facing_result is not None:
        cpu.mem_write(0x1200ac,struct.pack('<I',struct.unpack('<I',cpu.mem_read(0x1200ac,4))[0]|12))
        cpu.mem_write(0x12003c,struct.pack('<I',0x18));cpu.mem_write(0x120032,struct.pack('<H',1024))
    allocations=[]
    if child_result is not None:
        cursor=0x80180000
        def allocation(machine,address,size,data):
            nonlocal cursor
            count=machine.reg_read(UC_MIPS_REG_A0);assert count<65536
            result=cursor;cursor+=(count+15)&~15;assert cursor<0x801d0000
            allocations.append(result);machine.reg_write(UC_MIPS_REG_V0,result);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,allocation,begin=0x80031bdc,end=0x80031bdc)
    for register,value in ((UC_MIPS_REG_A0,actor),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_SP,0x801fe000)):cpu.reg_write(register,value)
    cpu.emu_start(0x800c11cc,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    if voice_state is not None:voice_state['result_seen']=struct.unpack('<H',cpu.mem_read(0xc3626,2))[0]
    if facing_result is not None:facing_result.extend((struct.unpack('<H',cpu.mem_read(0x120032,2))[0],struct.unpack('<I',cpu.mem_read(0x1200ac,4))[0]&12,struct.unpack('<I',cpu.mem_read(0x12003c,4))[0]&24))
    if color_result is not None:color_result.extend(cpu.mem_read(0x120028,3))
    if attachment_result is not None:attachment_result.extend(struct.unpack('<3i',cpu.mem_read(0x120000,12)))
    if stack_result is not None:stack_result.extend(cpu.mem_read(0x12008c,18))
    if wait_result is not None:wait_result.append(cpu.mem_read(0x12009e,1)[0])
    if gravity_result is not None:gravity_result.append(struct.unpack('<i',cpu.mem_read(0x12001c,4))[0])
    if motion_result is not None:motion_result.extend(struct.unpack('<3i',cpu.mem_read(0x12000c,12)))
    if frame_result is not None:frame_result.append(struct.unpack('<h',cpu.mem_read(0x120034,2))[0])
    if transform_result is not None:
        transform=struct.unpack('<I',cpu.mem_read(0x120020,4))[0]&0x1fffffff
        transform_result.extend(struct.unpack('<6h',cpu.mem_read(transform,12)))
        transform_result.append(struct.unpack('<h',cpu.mem_read(0x12002c,2))[0])
    if child_result is not None:
        for address in allocations:
            core=(address+0x38)&0x1fffffff
            if struct.unpack('<I',cpu.mem_read(core+0x70,4))[0]!=actor:continue
            transform=struct.unpack('<I',cpu.mem_read(core+0x20,4))[0]&0x1fffffff
            child_result.append(dict(facing=(struct.unpack('<I',cpu.mem_read(core+0xac,4))[0]>>2)&1,direction=struct.unpack('<H',cpu.mem_read(core+0x32,2))[0],flags=struct.unpack('<I',cpu.mem_read(core+0x3c,4))[0],color=list(cpu.mem_read(core+0x28,4)),scale=struct.unpack('<H',cpu.mem_read(core+0x2c,2))[0],velocity=list(struct.unpack('<3i',cpu.mem_read(core+0xc,12))),rotation=list(struct.unpack('<3h',cpu.mem_read(transform,6)))))
    return local,struct.unpack('<i',cpu.mem_read(0x120018,4))[0],seed


def main():
    root=Path(__file__).resolve().parents[1];cases=[];catalogs={}
    executable_path=next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--executable=')),None)
    executable=overlay=None
    if executable_path is not None:
        executable=executable_path.read_bytes();assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
        with XenogearsDisc(next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--disc=')),root/'disc1.bin')) as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    if executable is not None:
        facing=[];retail_movement(executable,overlay,0,0,False,bytes.fromhex('c30f8e'),facing_result=facing)
        assert facing==[0,0,0],facing
    for extent in (0,1,2,3,22,44,255,510):
        attached=[]
        if executable is not None:
            retail_movement(executable,overlay,0,0,False,bytes.fromhex('bc948e'),attachment_result=attached,parent_fields={0x74:struct.pack('<I',0x80160000),0x40038:struct.pack('<H',extent)})
            assert attached==[3*65536,(-3-extent)*65536,4*65536],(extent,attached)
        compiler=BattleEffectCompiler(None,{'3':dict(extent_path=['battle_frames','3','frame_extent'])});compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('bc948e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3')))
        identity='target_extent';catalogs[identity]=compiler.catalog
        state=dict(random_seed=0,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world),battle_slots={'3':dict(extent=extent)});state['battle_effects']['effect']['requested']=1
        cases.append(dict(name=f'target_extent_{extent}',catalog_id=identity,world=state,ticks=8,expected=[dict(path=['battle_effects','effect','attachment_y'],value=extent/64)],expected_command_counts={'actor.attach':1},expected_command_args={'actor.attach':dict(target='3',offset_y=extent/64,position_quantum=1/64,position_rounding=['floor','ceil','floor'])},configuration=dict(transition_budget=1024)))
    for character in (0,2,8,9,10,16):
        for slot in (0,2,7):
            for enabled in (False,True):
                for already_seen in (False,True):
                    bit=1<<slot;seen=bit if already_seen else 0;voice=dict(slot=slot,character=character,enabled=enabled,seen=seen);observed=[];code=bytes.fromhex('c356 c356 8e')
                    mapped={9:2,10:6,8:15}.get(character,character);number=mapped+0x52;played=enabled and not already_seen
                    if executable is not None:
                        retail_movement(executable,overlay,0,0,False,code,audio_result=observed,voice_state=voice)
                        assert observed==([0x10000+number] if played else []),(voice,observed)
                        assert voice['result_seen']==(seen|bit if enabled else seen)
                    compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+code;compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,battle_attack_voice_enabled=True)
                    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(voice_character=character,context=dict(origin=str(slot))))
                    identity=f'voice_{character}_{slot}';catalogs[identity]=compiler.catalog
                    state=dict(random_seed=0,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world));state['battle_effects']['effect']['requested']=1;state['battle_effects']['_voices'].update(enabled=enabled,seen=seen)
                    cases.append(dict(name=f'{identity}_{enabled}_{already_seen}',catalog_id=identity,world=state,ticks=8,expected=[dict(path=['battle_effects','_voices','seen'],value=seen|bit if enabled else seen),dict(path=['battle_effects','effect','completed'],value=1)],expected_command_counts={'sound.play':int(played)},expected_command_args={'sound.play':dict(asset=f'battle.sprite.{number}',channel=-1)},configuration=dict(transition_budget=1024)))
    for initial in (0,1,127,128,254,255):
        for delta in (-128,-127,-1,0,1,126,127):
            colors=[initial,(initial+85)&255,(initial+170)&255]
            code=b''.join(bytes([0xb4,value]) for value in reversed(colors))+bytes.fromhex('c8f100')+bytes([0xf2]+[delta&255]*3)+bytes.fromhex('31 8e')
            compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+code;compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
            identity=f'color_{initial}_{delta}';catalogs[identity]=compiler.catalog
            expected_color=[max(0,min(255,value+delta)) for value in colors]
            if executable is not None:
                observed=[];retail_movement(executable,overlay,0,0,False,code,color_result=observed,parent_fields={0x20:struct.pack('<I',0x80120300)})
                assert observed==expected_color,(initial,delta,observed,expected_color)
            state=dict(random_seed=0,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world));state['battle_effects']['effect']['requested']=1
            expected=[dict(path=['battle_effects','effect','color_bytes',str(index)],value=value) for index,value in enumerate(expected_color)]
            expected.extend(dict(path=['battle_effects','effect','display_color',str(index)],value=value/128) for index,value in enumerate(expected_color))
            expected.append(dict(path=['battle_effects','effect','completed'],value=1))
            cases.append(dict(name=identity,catalog_id=identity,world=state,ticks=8,expected=expected,configuration=dict(transition_budget=1024)))
    for maximum,reset in ((maximum,reset) for maximum in (0,1,64,255) for reset in (False,True)):
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e500')+bytes([maximum])+bytes.fromhex('c8a000 31 '+('8a ' if reset else '')+'c8a500 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        identity=f'{maximum}_{int(reset)}';catalogs[identity]=compiler.catalog
        for seed in range(64):
            rng=(seed*1103515245+12345)&0xffffffff;local=(((rng>>16)&255)*maximum)>>8
            signed=local-256 if local&128 else local;speed=signed*8192*(1 if reset else 2)
            if executable is not None:assert retail_movement(executable,overlay,seed,maximum,reset)==(local,speed,rng)
            world=dict(random_seed=seed,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world));world['battle_effects']['effect']['requested']=1
            expected=[dict(path=['random_seed'],value=rng),dict(path=['battle_effects','effect','scratch'],value=local),dict(path=['battle_effects','effect','move_speed'],value=speed),dict(path=['battle_effects','effect','motion_speed'],value=speed*60/(65536*64)),dict(path=['battle_effects','effect','completed'],value=1),dict(path=['presentation','effects_active'],value=0)]
            cases.append(dict(name=f'indexed_movement_{identity}_{seed}',catalog_id=identity,world=world,ticks=8,expected=expected,configuration=dict(transition_budget=1024)))
    for value in (0,1,127,128,255):
        # Calls push return addresses onto the source animation stack. These
        # routines use immediate operands, independent of local-frame offsets.
        code=bytes([0xa0,value])+bytes.fromhex('e20400 8e')+bytes([0xa5,value,0x85])
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+code
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        identity=f'call_{value}';catalogs[identity]=compiler.catalog
        speed=(value-256 if value&128 else value)*8192*2
        if executable is not None:assert retail_movement(executable,overlay,1,0,False,code)[1]==speed
        world=dict(random_seed=0,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world));world['battle_effects']['effect']['requested']=1
        expected=[dict(path=['battle_effects','effect','move_speed'],value=speed),dict(path=['battle_effects','effect','completed'],value=1),dict(path=['presentation','effects_active'],value=0)]
        cases.append(dict(name=identity,catalog_id=identity,world=world,ticks=8,expected=expected,configuration=dict(transition_budget=1024)))
    for variant,tail,selected in (
        ('locals',bytes.fromhex('c8a000 8e'),0),
        ('loop_counter',bytes.fromhex('b40b c8a000 8e'),None),
        ('local_under_loop',bytes.fromhex('b40b c8a001 8e'),0),
        ('three_byte_call',bytes.fromhex('e20400 8e c8a003 85'),0),
        ('next_local_in_call',bytes.fromhex('e20400 8e c8a004 85'),1),
    ):
        code=bytes.fromhex('b804 e500ff e50144 e50200 e50304')+tail
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e50000')+code;compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        identity='stack_'+variant;catalogs[identity]=compiler.catalog
        for seed in range(32):
            rng=seed;values=[]
            for maximum in (0,255,68,0,4):
                rng=(rng*1103515245+12345)&0xffffffff;values.append((((rng>>16)&255)*maximum)>>8)
            value=11 if selected is None else values[selected+1];speed=(value-256 if value&128 else value)*8192
            if executable is not None:
                stack=[];actual=retail_movement(executable,overlay,seed,0,False,code,stack_result=stack)
                assert actual==(0,speed,rng),(variant,seed,actual,speed,rng)
                assert stack[0]==(10 if variant in ('loop_counter','local_under_loop') else 11),(variant,stack)
            world=dict(random_seed=seed,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world));world['battle_effects']['effect']['requested']=1
            expected=[dict(path=['random_seed'],value=rng),dict(path=['battle_effects','effect','move_speed'],value=speed),dict(path=['battle_effects','effect','completed'],value=1),dict(path=['presentation','effects_active'],value=0)]
            cases.append(dict(name=f'{identity}_{seed}',catalog_id=identity,world=world,ticks=8,expected=expected,configuration=dict(transition_budget=1024)))
    code=bytes.fromhex('cc2000 df810a b901 b040 e20400 8e c8b981 e84f81 85').ljust(34,b'\x00')
    compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+code;compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(sound=dict(kind='character_sound',character=0)))
    if executable is not None:
        sounds=[];retail_movement(executable,overlay,1,0,False,code,sounds)
        assert sounds==[7<<16|1,1<<16|64,7<<16|10,7<<16|10],sounds
    catalogs['audio_calls']=compiler.catalog
    world=dict(random_seed=0,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world));world['battle_effects']['effect']['requested']=1
    cases.append(dict(name='audio_calls',catalog_id='audio_calls',world=world,ticks=8,expected=[dict(path=['battle_effects','effect','completed'],value=1),dict(path=['presentation','effects_active'],value=0)],configuration=dict(transition_budget=1024)))
    for damage in range(12):
        for kind in (0,4,5,128,132,133):
            code=bytes([0xf8,8,0,kind,0xb9,1,0x8e,0xff,0xb9,2,0x8e])
            compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+code;compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(sound=dict(kind='character_sound',character=0),damage_type=damage))
            selected=(damage in (4,7) if kind&127==4 else damage==(kind&127)) ^ bool(kind&128);sound_id=2 if selected else 1
            assert compiler.audio_requests=={('character_sound',sound_id,f'sound/character.0.{sound_id}')}
            if executable is not None:
                sounds=[];retail_movement(executable,overlay,1,0,False,code,sounds,damage)
                assert sounds==[7<<16|sound_id],(damage,kind,sounds)
            identity=f'result_{damage}_{kind}';catalogs[identity]=compiler.catalog
            world=dict(random_seed=0,presentation=dict(effects_active=0),battle_effects=copy.deepcopy(compiler.world));world['battle_effects']['effect']['requested']=1
            cases.append(dict(name=identity,catalog_id=identity,world=world,ticks=8,expected=[dict(path=['battle_effects','effect','completed'],value=1)],configuration=dict(transition_budget=1024)))
    if executable is not None:
        for subgroup in (0,1,7,127):
            attached=[];retail_movement(executable,overlay,1,0,False,bytes([0xbc,subgroup,0x8e]),attachment_result=attached)
            assert attached==[229376,-147456,278528],(subgroup,attached)
    for case in cases:
        state=case['world'];state['vars']={}
        native='battle_slots' in state
        if native:
            case['target_extent']=state.pop('battle_slots')['3']['extent'];state['battle_drawing']=[3]
        case.update(catalog=catalogs[case['catalog_id']],source=dict(variable_signed={},native_combat=native),interactions={})
    with tempfile.TemporaryDirectory(prefix='xeno-effect-movement-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(cases))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/native_effect_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_NATIVE_EFFECT_VALUES_PASS' in result.stdout,result.stdout+result.stderr
    if executable is not None:
        for value in (0,1,127,128,255):
            motion=[];retail_movement(executable,overlay,0,0,False,bytes([0xa1,value,0x8e]),motion_result=motion)
            signed=value-256 if value&128 else value
            assert motion==[0,signed*8192,0],(value,motion)
            compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes([0xa1,value,0x8e]);compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
            commands=[command for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.motion']
            assert commands==[dict(type='actor.motion',args=dict(actor='1000',velocity_y=-motion[1]*60/(65536*64),integration='explicit'))]
        for opcode,multiplier in ((bytes([0xa3]),4096),(bytes([0xec,0x34]),128)):
            for value in (0,1,8,127,128,255):
                gravity=[];retail_movement(executable,overlay,0,0,False,opcode+bytes([value,0x8e]),gravity_result=gravity)
                signed=value-256 if value&128 else value
                assert gravity==[signed*multiplier],(opcode,value,gravity)
                compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+opcode+bytes([value,0x8e]);compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
                commands=[c for f in compiler.catalog for n in f['nodes'].values() for e in n['transitions'] for c in e.get('commands',[]) if c['type']=='actor.motion']
                assert commands==[dict(type='actor.motion',args=dict(actor='1000',acceleration=[0,-gravity[0]*3600/(65536*64),0],integration='explicit'))]
        for value in (0,1,127,128,255):
            motion=[];retail_movement(executable,overlay,0,0,False,bytes([0xa6,value,0x8e]),motion_result=motion,parent_fields={0x10:struct.pack('<i',16384)})
            signed=value-256 if value&128 else value
            assert motion==[0,16384+signed*8192,0],(value,motion)
        for velocity in (-8192,0,8192):
            waited=[];retail_movement(executable,overlay,0,0,False,bytes.fromhex('868e'),wait_result=waited,parent_fields={0x10:struct.pack('<i',velocity)})
            assert waited==[int(velocity<0)],(velocity,waited)
        for floor in (0,-8):
            for source_y in ((floor-1)*65536,floor*65536-1,floor*65536,(floor+1)*65536):
                waited=[];retail_movement(executable,overlay,0,0,False,bytes.fromhex('878e'),wait_result=waited,parent_fields={4:struct.pack('<i',source_y),0x84:struct.pack('<h',floor)})
                assert waited==[int(source_y<floor*65536)],(floor,source_y,waited)
        frames=[];transforms=[]
        retail_movement(executable,overlay,0,0,False,bytes.fromhex('938e'),frame_result=frames,transform_result=transforms,parent_fields={0x20:struct.pack('<I',0x80120300),0x300:struct.pack('<6h',16,32,64,8192,4096,2048),0x24:struct.pack('<I',0x80140000),0x70:struct.pack('<I',0x80160000),0x34:struct.pack('<h',7),0x3c:struct.pack('<I',1),0x40020:struct.pack('<I',0x80170000)})
        assert frames==[7] and transforms[:6]==[16,32,64,8192,4096,2048],(frames,transforms)
        for opcode,expected in ((0,8),(0x20,6),(0x2f,6)):
            frames=[]
            retail_movement(executable,overlay,0,0,False,bytes([opcode,0x8e]),frame_result=frames,parent_fields={0x34:struct.pack('<h',7),0x3c:struct.pack('<I',1),0x20:struct.pack('<I',0x80120300)})
            assert frames==[expected],(opcode,frames)
    print(f'XENO_EFFECT_MOVEMENT_PASS cases={len(cases)} indexed_operations=1 signed_speed=1 low_byte_rng=1 source_calls=1 color_cases=42 voice_cases=72 target_extents=8 absolute_heading_reset=1 retail_handlers={int(executable_path is not None)}')


if __name__=='__main__':main()
