"""Owned-disc integration check of the opening battle environment conversion.

This checks the arena only, not Gear choreography or a playable battle.
Generated retail geometry/textures remain in a temporary directory.
"""
import json
import math
from pathlib import Path
import sys
import tempfile
import struct
import subprocess
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.gear_events import GearEventCompiler
from asset_pipeline.character_assets import CharacterAssetImporter


def main():
    with XenogearsDisc(sys.argv[1]) as disc, tempfile.TemporaryDirectory(prefix='xeno-battle-arena-') as temporary:
        importer = BattleAssetImporter(disc,2,1)
        document = importer.export(temporary)
        assert document == json.loads((Path(temporary)/'arena.json').read_text())
        assert document['source']['arena']==18 and document['source']['event']==1
        assert len(document['objects'])==28 and len(document['models'])==5
        assert len(document['textures'])==5
        smoke=[group for model in document['models'] for block in model['blocks'] for group in block['groups'] if group.get('uv_animation')]
        assert len(smoke)==3 and all(group['blend']=='add' and group['uv_animation']['ticks_per_frame']==8 for group in smoke)
        assert sorted(len(group['uv_animation']['offsets']) for group in smoke)==[2,4,4]
        assert document['background_layers'][0]['texture']=='panorama-0'
        assert document['background_layers'][0]['pixel_size']==[256,96]
        assert len(document['walkmeshes'])==1
        assert len(document['walkmeshes'][0]['vertices'])==31 and len(document['walkmeshes'][0]['triangles'])==37
        # These are original environment placements, with no invented combatants.
        assert {obj['id'] for obj in document['objects']}==set(range(100,128))
        assert document['camera']['target']==[40.625,1.5,31.3125]
        assert document['camera']['eye']==[40.625,25.0,-46.203125]
        assert {obj['depth_mode'] for obj in document['objects']}=={0,1,4}
        for model in document['models']:
            for block in model['blocks']:
                for group in block['groups']:
                    assert len(group['vertices'])%3==0 and group['unshaded']
                    assert all(math.isfinite(axis) for vertex in group['vertices'] for axis in vertex)
                    assert not group['texture'] or group['texture'] in document['textures']
        assert all((Path(temporary)/name).is_file() for name in document['textures'].values())
        # One original projectile effect is a complete packed-frame program.
        # Load its real atlas; a zero-filled atlas would falsely pass timing
        # checks while producing invisible effects.
        atlas=RigAssetImporter.__new__(RigAssetImporter)
        atlas.data1=[disc.file(disc.dirs[44]-1)]
        atlas.relocate=False
        atlas.vram=[0]*(512*1024)
        atlas.load_textures()
        sprite=CharacterAssetImporter(disc.file(disc.dirs[44]),np.asarray(atlas.vram,dtype=np.uint16).reshape(512,1024),(896,256))
        projectile=sprite.export(Path(temporary)/'projectile',[4])
        sequence=projectile['animations']['animation.4.0']
        assert [(frame['frame'],frame['ticks']) for frame in sequence]==[(frame,2) for frame in range(31,44)]
        assert not projectile['loops']['animation.4.0']
        assert all(np.asarray(image)[:,:,3].any() for image,metadata in sprite.images.values())
        assets = importer.install(Path(temporary)/'installed')
        (Path(temporary)/'installed'/'assets.json').write_text(json.dumps(assets))
        assert all('rig.'+name in assets for name in ('battle-2-1-weltall','battle-2-1-enemy0','battle-2-1-enemy2'))
        for name,clip in [('battle-2-1-weltall','bank2_pose64'),('battle-2-1-enemy2','bank220_pose64'),('battle-2-1-enemy2','bank226_pose69')]:
            definition = json.loads((Path(temporary)/'installed'/assets['rig.'+name+'.definition']['file']).read_text())
            assert clip in definition['plans'],clip
        walking=json.loads((Path(temporary)/'installed'/'rig-battle-2-1-weltall.json').read_text())['plans']['pose_2_loop']
        assert walking['root_motion']['ticks_per_sample']==4 and len(walking['root_motion']['deltas'])==22
        installed = json.loads((Path(temporary)/'installed'/assets['battle.2.1']['file']).read_text())
        assert installed['choreography'] in assets
        assert installed['events'] in assets
        assert [entity['id'] for entity in installed['combatants']]==[0,3,4,5,6,7]
        enemies = disc.file(disc.dirs[13]+19)
        control,model = struct.unpack_from('<2I',enemies,8+2*12)
        rig = importer.rig_importers()['battle-2-1-enemy2']
        for action in (22,26,29,30,85):
            program = GearEventCompiler(rig,action,4,226 if action==85 else None).compile()
        # Exact record boundaries from the attacks used by the opening; this
        # checks conversion input only, not completed effect playback.
        for bank,indices in ((2,(64,65,67,68)),(220,(64,)),(226,(69,))):
            poses=RigAssetImporter.parts(RigAssetImporter.parts(RigAssetImporter.parts(disc.file(disc.dirs[42]+bank-2))[0])[0])
            for index in indices:
                effects=GearEventCompiler.pose_events(poses[index-64])
                assert all(effect['type'] in (1,5,7,8) for effect in effects)
                assert bool(effects)==(index!=69)
        (Path(temporary)/'installed'/'gear4-action85.json').write_text(json.dumps(program))
        result = subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_gear_action.gd','--','--content='+str(Path(temporary)/'installed')],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,check=True,timeout=60)
        assert 'XENO_GEAR_ACTION_PASS' in result.stdout and 'SCRIPT ERROR' not in result.stderr,result.stdout+result.stderr
        result = subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_battle_choreography.gd','--','--content='+str(Path(temporary)/'installed')],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,check=True,timeout=60)
        assert 'XENO_BATTLE_CHOREOGRAPHY_PASS' in result.stdout and 'SCRIPT ERROR' not in result.stderr,result.stdout+result.stderr
        result = subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_battle_events.gd','--','--program='+str(Path(temporary)/'installed'/assets[installed['events']]['file'])],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,check=True,timeout=60)
        assert 'XENO_BATTLE_EVENTS_PASS' in result.stdout and 'SCRIPT ERROR' not in result.stderr,result.stdout+result.stderr
        result = subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_battle_scene.gd','--','--content='+str(Path(temporary)/'installed')],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,check=True,timeout=60)
        assert 'XENO_BATTLE_SCENE_PASS' in result.stdout and 'SCRIPT ERROR' not in result.stderr,result.stdout+result.stderr
        result = subprocess.run(['godot','--headless','--audio-driver','Dummy','--path','.', '--script','tests/validate_battle_motion.gd','--','--content='+str(Path(temporary)/'installed')],cwd=Path(__file__).resolve().parents[1],capture_output=True,text=True,check=True,timeout=60)
        assert 'XENO_BATTLE_MOTION_PASS' in result.stdout and 'SCRIPT ERROR' not in result.stderr,result.stdout+result.stderr
    print('XENO_BATTLE_ARENA_PASS: original environment and panorama, authored placements, native Gear action/pose clocks, choreography and sprite resources; full cinematic covered by the route check')


if __name__=='__main__':main()
