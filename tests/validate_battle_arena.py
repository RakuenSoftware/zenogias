"""Owned-disc integration check of the opening battle environment conversion.

This checks the arena only, not Gear choreography or a playable battle.
Generated retail geometry/textures remain in a temporary directory.
"""
import json
import math
from pathlib import Path
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    with XenogearsDisc(sys.argv[1]) as disc, tempfile.TemporaryDirectory(prefix='xeno-battle-arena-') as temporary:
        importer = BattleAssetImporter(disc,2,1)
        document = importer.export(temporary)
        assert document == json.loads((Path(temporary)/'arena.json').read_text())
        assert document['source']['arena']==18 and document['source']['event']==1
        assert len(document['objects'])==28 and len(document['models'])==5
        assert len(document['textures'])==3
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
    print('XENO_BATTLE_ARENA_PASS: original environment, authored placements, native geometry/textures; cinematic not implemented')


if __name__=='__main__':main()
