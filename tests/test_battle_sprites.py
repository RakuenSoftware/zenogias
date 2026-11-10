"""Synthetic original-format enemy atlas uploads; no retail fixture data."""
import struct
from pathlib import Path
import tempfile
import unittest
from types import SimpleNamespace
from PIL import Image
from unittest.mock import patch
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.character_assets import CharacterAssetImporter


class BattleSpriteTests(unittest.TestCase):
    def test_panorama_stitches_the_second_texture_page_without_fire_effects(self):
        importer=BattleAssetImporter.__new__(BattleAssetImporter)
        importer.field,importer.battle,importer.arena=15,5,3
        importer.configuration=bytes([0,0,3,0])+bytes([127])*3+bytes([0])+bytes([255])*8+bytes(16)
        config=bytearray(0x514);struct.pack_into('<12H',config,0x370,0,0,320,1,1,0,0,1,1,0,0,0)
        importer.config=bytes(config);importer.raw_model=bytes(1);importer.raw_config=bytes(config)
        importer.disc=SimpleNamespace(dirs=[0]*61,file=lambda _:bytes(8));importer.textures={}
        scale=bytearray(16);struct.pack_into('<h',scale,8,4096)
        importer.data1=[b'',b'',struct.pack('<4h',0,-1,-2,-1),b'',bytes(8)]
        geometry=dict(blocks=[dict(groups=[dict(texture='',vertices=[[0,0,0],[1,0,0],[0,1,0]],uv=[[0,0],[1,0],[0,1]],colors=[[1,1,1,1]]*3)])])
        pages=[]
        def texture(status,clut):
            pages.append(status);key=str(status);importer.textures[key]=Image.new('RGBA',(256,256),'red' if status==128 else 'blue');return key
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'load_textures'),patch.object(importer,'model',return_value=geometry),patch.object(importer,'parts',return_value=[scale]),patch.object(importer,'texture',side_effect=texture):
            document=importer.export(folder)
            with Image.open(Path(folder)/'panorama-0.png') as panorama:
                self.assertEqual(panorama.size,(320,1));self.assertEqual(panorama.getpixel((255,0)),(255,0,0,255));self.assertEqual(panorama.getpixel((256,0)),(0,0,255,255));self.assertEqual(panorama.getpixel((319,0)),(0,0,255,255))
        self.assertEqual(pages,[128,130]);self.assertEqual(document['ambient_particles'],[]);self.assertEqual(document['particle_shapes'],{})
        self.assertEqual(document['objects'][0]['model'],0)

    def test_panorama_origin_inside_a_texture_page_is_sampled_linearly(self):
        # Retail strips start at VRAM word x + texel/2 and u = ((x%64)*2 + texel) & 127
        # of the page holding that word; rows start at y%256. Castle hall: word 544.
        def export(x,y,width,height):
            importer=BattleAssetImporter.__new__(BattleAssetImporter)
            importer.field,importer.battle,importer.arena=133,11,31
            importer.configuration=bytes([0,0,31,0])+bytes([127])*3+bytes([0])+bytes([255])*8+bytes(16)
            config=bytearray(0x514);struct.pack_into('<12H',config,0x370,x,y,width,height,1,0,0,1,1,0,0,0)
            importer.config=bytes(config);importer.raw_model=bytes(1);importer.raw_config=bytes(config)
            importer.disc=SimpleNamespace(dirs=[0]*61,file=lambda _:bytes(8));importer.textures={}
            scale=bytearray(16);struct.pack_into('<h',scale,8,4096)
            importer.data1=[b'',b'',struct.pack('<4h',0,-1,-2,-1),b'',bytes(8)]
            geometry=dict(blocks=[dict(groups=[dict(texture='',vertices=[[0,0,0],[1,0,0],[0,1,0]],uv=[[0,0],[1,0],[0,1]],colors=[[1,1,1,1]]*3)])])
            pages=[]
            def texture(status,clut):
                pages.append(status);key=str(status);page=Image.new('RGBA',(256,256))
                page.putdata([(u,v,status&31,255) for v in range(256) for u in range(256)]);importer.textures[key]=page;return key
            with tempfile.TemporaryDirectory() as folder,patch.object(importer,'load_textures'),patch.object(importer,'model',return_value=geometry),patch.object(importer,'parts',return_value=[scale]),patch.object(importer,'texture',side_effect=texture):
                importer.export(folder)
                with Image.open(Path(folder)/'panorama-0.png') as panorama:return pages,panorama.size,[panorama.getpixel(point) for point in ((0,0),(width-1,height-1),(min(191,width-1),0),(min(192,width-1),0))]
        self.assertEqual(export(544,0,108,200),([136],(108,200),[(64,0,8,255),(171,199,8,255),(171,0,8,255),(171,0,8,255)]))
        self.assertEqual(export(800,0,64,64),([140],(64,64),[(64,0,12,255),(127,63,12,255),(127,0,12,255),(127,0,12,255)]))
        # A wider picture continues in the page two steps on; the second page row adds bit 4.
        self.assertEqual(export(96,260,400,8),([145,147],(400,8),[(64,4,17,255),(207,11,19,255),(255,4,17,255),(0,4,19,255)]))
        for arguments in ((544,56,108,201),(1000,0,108,8),(544,512,8,8)):
            with self.assertRaisesRegex(ValueError,'Invalid battle panorama extent'):export(*arguments)

    def test_party_sprite_mapping_can_address_directory_file_one(self):
        raw=bytearray(32);struct.pack_into('<4I',raw,0,3,16,20,24);struct.pack_into('<H',raw,20,1)
        loaded=[];importer=BattleAssetImporter.__new__(BattleAssetImporter)
        def read(index):loaded.append(index);return bytes(raw)
        importer.disc=SimpleNamespace(dirs=[100]*61,file=read)
        def install(character,destination,identifier,animation_ids):
            self.assertTrue(character.mirror_positive)
            return {'character.'+identifier:dict(file='fixture.json',sha256='fixture')}
        with tempfile.TemporaryDirectory() as folder,patch.object(CharacterAssetImporter,'install',install):
            (Path(folder)/'fixture.json').write_text('{"animations":{}}')
            assets=importer.install_party_sprites(folder,[0,2,3],(0,1))
        self.assertEqual(loaded,[99,102,101])
        self.assertEqual(assets['character.battle-fei']['source']['file_number'],1)
        self.assertEqual(assets['character.battle-citan']['source']['file_number'],4)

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


class EnemyModelTextureTests(unittest.TestCase):
    def test_enemy_model_textures_stay_inside_the_uploaded_atlas(self):
        import numpy as np
        from asset_pipeline.battle_assets import EnemyModelTextures
        words=np.zeros((512,1024),dtype=np.uint16);loaded=np.zeros((512,1024),dtype=bool)
        loaded[256:512,320:384]=True;words[256:260,320:336]=0x7fff
        context=EnemyModelTextures(words,loaded)
        page=(320//64)|(1<<4)
        clut=(256<<6)|(320//16)
        self.assertTrue(context.texture(page,clut,(0,0,64,16)).startswith('texture-'))
        with self.assertRaisesRegex(ValueError,'outside its uploaded sprite atlas'):context.texture(page|(2<<7),clut,(0,0,128,16))
        with self.assertRaisesRegex(ValueError,'outside its uploaded sprite atlas'):context.texture(page,(10<<6)|20,(0,0,16,16))
