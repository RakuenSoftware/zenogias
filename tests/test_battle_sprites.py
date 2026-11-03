"""Synthetic original-format enemy atlas uploads; no retail fixture data."""
import struct
import tempfile
import unittest
from types import SimpleNamespace
from unittest.mock import patch
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.character_assets import CharacterAssetImporter


class BattleSpriteTests(unittest.TestCase):
    def test_atlas_aliases_reuse_the_loaded_page_and_keep_selected_roster_ids(self):
        control=bytearray(32);struct.pack_into('<4I',control,0,3,16,20,24);struct.pack_into('<H',control,20,0x8001)
        atlas=struct.pack('<IIHHH',1,8,1,1,7)
        data=bytearray(44)+control+atlas+atlas
        struct.pack_into('<BI',data,0,3,0)
        for index,page in enumerate((76,90,0)):struct.pack_into('<2IB',data,8+index*12,44,page,0)
        importer=BattleAssetImporter.__new__(BattleAssetImporter)
        importer.configuration=bytes(8)+bytes([0,1,2])+bytes([255])*5+bytes(16)
        importer.disc=SimpleNamespace(dirs=[0]*61,file=lambda _:bytes(data))
        seen=[]
        def install(character,destination,identifier,animation_ids):
            seen.append((identifier,character.origin,int(character.vram[256,character.origin[0]]),tuple(animation_ids)))
            return {'character.'+identifier:dict(file='fixture.json',sha256='fixture')}
        with tempfile.TemporaryDirectory() as folder,patch.object(CharacterAssetImporter,'install',install):
            assets=importer.install_enemy_sprites(folder,(0,1))
        self.assertEqual(seen,[('enemy-0-0',(320,256),7,(0,1)),('enemy-0-1',(384,256),7,(0,1)),('enemy-0-2',(320,256),7,(0,1))])
        self.assertEqual(assets['character.enemy-0-2']['source']['enemy'],2)
        struct.pack_into('<I',data,8+2*12+4,7)
        with tempfile.TemporaryDirectory() as folder,self.assertRaisesRegex(ValueError,'alias'):
            importer.install_enemy_sprites(folder,(0,1))
