"""Drive a converted global sprite pause through native events and presentation."""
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


if __name__=='__main__':main()
