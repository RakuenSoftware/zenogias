"""Owned-disc pose/audio timeline check; generated content stays private."""
import array
import json
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.gear_events import GearEventCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    with XenogearsDisc(sys.argv[1]) as disc,tempfile.TemporaryDirectory(prefix='xeno-battle-pose-') as temporary:
        folder=Path(temporary)
        assets=BattleAssetImporter(disc).install(folder)
        rig=RigAssetImporter(disc,'battle-weltall',model_data=disc.file(disc.dirs[41]),animation_data=disc.file(disc.dirs[41]+1),poses_only=True)
        program=GearEventCompiler.pose_program(rig,2,0,loop=True,sound_variant=0)
        requests=[tuple(request) for request in program['audio_requests']]+[('gear_base_sound',1,'sound/alternate-step')]
        assets.update(AudioAssetImporter.install(disc,folder,requests))
        assert assets['sound/alternate-step']==assets['sound/gear.base.battle-weltall.1']
        for key in ('sound/gear.base.battle-weltall.1','sound/gear.base.battle-weltall.2'):
            audio=folder/assets[key]['file']
            decoded=subprocess.check_output(['ffmpeg','-nostdin','-hide_banner','-loglevel','error','-i',str(audio),'-f','f32le','-'])
            samples=array.array('f',decoded)
            assert samples and max(map(abs,samples))>0.01,'A timed Gear sound resolved to silence'
        (folder/'assets.json').write_text(json.dumps(assets))
        (folder/'pose.json').write_text(json.dumps(program))
        result=subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_battle_pose.gd','--','--content='+str(folder)],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,timeout=30)
        assert result.returncode==0 and 'XENO_BATTLE_POSE_PASS' in result.stdout and 'SCRIPT ERROR' not in result.stderr,result.stdout+result.stderr
        print(result.stdout.strip())


if __name__=='__main__':main()
