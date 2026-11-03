"""Synthetic sprite timeline contracts without retail images or scripts."""
import struct
import tempfile
import unittest
from unittest.mock import patch
from asset_pipeline.character_assets import CharacterAssetImporter


class CharacterAssetsTests(unittest.TestCase):
    def test_frame_subgroup_translation_preserves_palette_and_anchor(self):
        data=bytearray(256)
        struct.pack_into('<H',data,2,16)
        data[16]=1
        struct.pack_into('<H',data,22,32)
        data[26:32]=bytes([0xe4,3,254,0,0,0])
        data[128:133]=bytes([2,1,0,0,0x21])
        struct.pack_into('<2H',data,206,31,31<<5)
        importer=CharacterAssetImporter.__new__(CharacterAssetImporter)
        importer.data,importer.frames,importer.palette=bytes(data),0,200
        importer.images,importer.frame_count,importer.prebacked={},1,False
        image,metadata=importer.frame(1)
        self.assertEqual([image.getpixel((x,0)) for x in range(2)],[(255,0,0,255),(0,255,0,255)])
        self.assertEqual(metadata['offset'],[4,1.5])
        variant=bytearray(data)
        struct.pack_into('<2H',variant,200,1,1)
        variant.extend(bytes(32))
        struct.pack_into('<2H',variant,238,31<<10,31|(31<<5))
        importer.data,importer.images,importer.palette_variant=bytes(variant),{},1
        image,_=importer.frame(1)
        self.assertEqual([image.getpixel((x,0)) for x in range(2)],[(0,0,255,255),(255,255,0,255)])

    def importer(self,code):
        importer=CharacterAssetImporter.__new__(CharacterAssetImporter)
        data=bytearray(20)+code
        struct.pack_into('<2H',data,0,1,8)
        struct.pack_into('<3H',data,8,0,10,4)
        importer.data,importer.anim,importer.images,importer.frame_count=bytes(data),0,{},10
        return importer

    def test_drawing_scale_is_absolute_and_retained_on_both_frame_encodings(self):
        importer=self.importer(bytes.fromhex('b5 20 be 03 00 30 b5 10 30 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual([sample['scale'] for sample in document['animations']['idle.0']],[2,2,1])
        self.assertEqual([sample['frame'] for sample in document['animations']['idle.0']],[3,3,3])
        for value in (0,128,255):
            importer=self.importer(bytes([0xb5,value,0x03,0x8e]))
            with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'),self.assertRaisesRegex(ValueError,'Nonpositive sprite drawing scale'):
                importer.export(folder,[0])

    def test_profile_axis_is_explicit_asset_metadata(self):
        importer=self.importer(bytes.fromhex('03 8e'));importer.view_axis='x';importer.mirror_positive=True
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual(document['view_axis'],'x');self.assertTrue(document['mirror_positive'])
        with self.assertRaisesRegex(ValueError,'view axis'):CharacterAssetImporter(b'',view_axis='y')

    def test_packed_frame_wait_and_both_flips_survive_native_conversion(self):
        importer=self.importer(bytes.fromhex('be 03 4e 30 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual(document['animations']['idle.0'],[
            dict(frame=3,ticks=10,flip_x=True,flip_y=True),
            dict(frame=3,ticks=1,flip_x=True,flip_y=True)])
        self.assertFalse(document['loops']['idle.0'])

    def test_sprite_ticks_and_field_battle_motion_use_separate_clocks(self):
        for hz,expected in [(30,[0,0,0.32421875,0.32421875]),(60,[0,0.162109375,0.31640625,0.462890625])]:
            importer=self.importer(bytes.fromhex('a1 ad 03 8e'))
            data=bytearray(importer.data)
            struct.pack_into('<H',data,8,0x40)  # Gravity factor 16.
            importer.data,importer.motion_hz=bytes(data),hz
            with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
                document=importer.export(folder,[0])
            self.assertEqual(document['animation_hz'],60)
            self.assertEqual(document['motions']['idle.0'][:4],expected)
            self.assertEqual(document['physics']['animation.0']['hz'],hz)

    def test_external_packed_frame_lookup_cannot_be_silently_ignored(self):
        importer=self.importer(bytes.fromhex('be 01 80 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            with self.assertRaisesRegex(ValueError,'external table'):importer.export(folder,[0])

    def test_relative_animation_call_returns_to_the_caller(self):
        importer=self.importer(bytes.fromhex('e2 05 00 30 8e 00 85'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual([frame['frame'] for frame in document['animations']['idle.0']],[1,1])

    def test_animation_return_requires_an_owned_call(self):
        importer=self.importer(bytes.fromhex('85'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            with self.assertRaisesRegex(ValueError,'underflow'):importer.export(folder,[0])

    def test_attack_voice_callback_requires_explicit_disabled_bank(self):
        importer=self.importer(bytes.fromhex('00 c3 56 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            with self.assertRaisesRegex(ValueError,'Unsupported'):importer.export(folder,[0])
            importer.battle_attack_voice_enabled=False
            self.assertEqual(len(importer.export(folder,[0])['animations']['idle.0']),1)
            importer.battle_attack_voice_enabled=True
            with self.assertRaisesRegex(ValueError,'Unsupported'):importer.export(folder,[0])
