"""Drive a converted global sprite pause through native events and presentation."""
import json
import hashlib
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
    program=dict(catalog=compiler.catalog,actors=compiler.actors,world=world)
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
            path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(catalog=compiler.catalog,actors=compiler.actors,world=world,samples=samples)))
            result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
            assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(seed,result.stdout+result.stderr)
    print('XENO_SPRITE_RUNTIME_VALUES_PASS seeds=3 stacked_locals=4 loop_relative_wait=1 saturated_rgb=1 actor_clock=1')
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e50000 c8a700 a781 a701 8e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
    compiler.roots=['effect'];compiler.link_timelines()
    world=dict(random_seed=0,presentation=dict(effects_active=0,actor_tick=0),battle_effects=compiler.world);world['battle_effects']['effect']['requested']=1
    samples=[dict(color=[1]*4,actor_tick=clock,completed=int(tick==9)) for tick,clock in enumerate((0,1,2,3,3,3,4,5,6,7))]
    with tempfile.TemporaryDirectory(prefix='xeno-sprite-retained-pause-') as temporary:
        path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(catalog=compiler.catalog,actors=compiler.actors,world=world,samples=samples)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,result.stdout+result.stderr
    print('XENO_SPRITE_RETAINED_PAUSE_PASS random_wait=1 global_pause=1 fixed_wait=1 actor_clock=1')
    disc_path=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--disc=')),None)
    if disc_path is not None:
        from asset_pipeline.xenogears_disc import XenogearsDisc
        from asset_pipeline.rig_assets import RigAssetImporter
        with XenogearsDisc(disc_path) as disc:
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
                    path=Path(temporary)/'program.json';path.write_text(json.dumps(dict(catalog=compiler.catalog,actors=compiler.actors,world=world,samples=samples,expected_random_seed=rng)))
                    result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_sprite_clock.tscn','--','--program='+str(path)],capture_output=True,text=True,timeout=45)
                    assert result.returncode==0 and 'XENO_SPRITE_CLOCK_PASS' in result.stdout,(seed,result.stdout+result.stderr)
        print('XENO_RETAIL_HIT_PARTICLE_PASS seeds=3 original_controller=1 twelve_fade_steps=1 random_final_wait=1 source_rng=1')


if __name__=='__main__':main()
