"""Run synthetic source scheduling examples through native shared flows."""
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_events import BattleEventCompiler


def main():
    # Each actor table names eight routines. Unspecified routines are idle.
    examples={
        'budget':[{0:bytes.fromhex('21 21 21 21 21 00')}],
        'holes':[{0:bytes.fromhex('03 01 e2 2b 64 80 03 01 03 00')},{2:bytes.fromhex('21 00'),3:bytes.fromhex('21 2b 64 80 00')}],
        'duplicate':[{0:bytes.fromhex('03 01 e2 03 01 02 00')},{2:bytes.fromhex('21 00')}],
        'self':[{0:bytes.fromhex('03 00 02 21 00'),2:bytes.fromhex('21 21 21 00')}],
    }
    with tempfile.TemporaryDirectory(prefix='xeno-battle-scheduler-') as temporary:
        for name,actors in examples.items():
            header=bytearray(0x44+16*len(actors))
            struct.pack_into('<I',header,0x40,len(actors))
            code=bytearray(b'\x00')
            for actor,routines in enumerate(actors):
                for routine,body in routines.items():
                    struct.pack_into('<H',header,0x44+actor*16+routine*2,len(code))
                    code.extend(body)
            program=BattleEventCompiler.from_source(bytes(header+code),[])
            if name=='holes':program['world']['actors']['1']['slots']['2']['routine']=3
            (Path(temporary)/(name+'.json')).write_text(json.dumps(program))
        subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_battle_scheduler.gd','--','--fixtures='+temporary],check=True,timeout=60,cwd=Path(__file__).resolve().parents[1])


if __name__=='__main__':main()
