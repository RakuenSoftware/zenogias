"""Convert owned-disc mountain enemy idle/walk sprites and present them natively."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory(prefix='xeno-enemy-sprites-') as temporary:
        folder=Path(temporary);assets={}
        with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
            assets.update(BattleAssetImporter(disc,15,0).install_interface(folder))
            for encounter in (0,3):assets.update(BattleAssetImporter(disc,15,encounter).install_enemy_sprites(folder,(0,1)))
            if os.environ.get('XENO_ARENA_TEST')=='1':
                document=BattleAssetImporter(disc,15,5).export(folder)
                assert len(document['enemy_characters'])==3 and not document['ambient_particles']
                assert document['background_layers'][0]['pixel_size']==[320,192]
                assets.update(BattleAssetImporter(disc,15,5).install_party_sprites(folder,[0],(0,1)))
                document['characters']=document['enemy_characters']+[dict(id=0,asset='battle-fei',position=document['party_slots'][0]['position'])]
                document['objects'].extend(dict(id=item['id'],model=-1,sprite=True,position=item['position']) for item in document['characters'])
                (folder/'arena.json').write_text(json.dumps(document));assets['arena']=dict(file='arena.json')
        manifest=folder/'assets.json';manifest.write_text(json.dumps(assets))
        command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
        if os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
        command+=['res://tests/validate_mountain_enemies.tscn','--','--assets='+str(manifest)]
        if os.environ.get('XENO_CAPTURE'):command.append('--capture='+os.environ['XENO_CAPTURE'])
        result=subprocess.run(command,capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_MOUNTAIN_ENEMY_SPRITES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())


if __name__=='__main__':main()
