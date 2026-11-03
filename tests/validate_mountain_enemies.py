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
            for encounter in (0,3):assets.update(BattleAssetImporter(disc,15,encounter).install_enemy_sprites(folder,(0,1)))
        manifest=folder/'assets.json';manifest.write_text(json.dumps(assets))
        command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
        if os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
        command+=['res://tests/validate_mountain_enemies.tscn','--','--assets='+str(manifest)]
        if os.environ.get('XENO_CAPTURE'):command.append('--capture='+os.environ['XENO_CAPTURE'])
        result=subprocess.run(command,capture_output=True,text=True,timeout=45)
        assert result.returncode==0 and 'XENO_MOUNTAIN_ENEMY_SPRITES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())


if __name__=='__main__':main()
