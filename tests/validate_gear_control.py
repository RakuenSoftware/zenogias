"""Compile synthetic Gear control flow and execute it in the native event owner."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
from types import SimpleNamespace

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.gear_events import GearEventCompiler


def main():
    compiler=GearEventCompiler.__new__(GearEventCompiler)
    compiler.code=bytes.fromhex('7000 0a00 6f01 0100 0200 6eff 0100 6d01 0200')
    compiler.rig=SimpleNamespace(default_pose=0,scale=1)
    compiler.action,compiler.actor,compiler.bank=2,'4',None
    compiler.initial_bank,compiler.target=None,'5'
    compiler.id='gear.4.action.2'
    compiler.poses,compiler.extra=[],None
    program=compiler.compile()
    program['world']['rig_resources']['5']={'busy':True}
    program['actions']['target.release']={'effects':[{'op':'set','path':['rig_resources','5','busy'],'value':False}]}
    with tempfile.TemporaryDirectory(prefix='xeno-gear-control-') as temporary:
        path=Path(temporary)/'program.json'
        path.write_text(json.dumps(program))
        result=subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_gear_control.gd','--','--program='+str(path)],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,timeout=30)
        assert result.returncode==0 and 'XENO_GEAR_CONTROL_PASS' in result.stdout and 'SCRIPT ERROR' not in result.stderr,result.stdout+result.stderr
        print(result.stdout.strip())


if __name__=='__main__':main()
