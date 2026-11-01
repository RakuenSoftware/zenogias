"""Synthetic sprite timeline contracts without retail images or scripts."""
import struct
import tempfile
import unittest
from unittest.mock import patch
from asset_pipeline.character_assets import CharacterAssetImporter


class CharacterAssetsTests(unittest.TestCase):
    def importer(self,code):
        importer=CharacterAssetImporter.__new__(CharacterAssetImporter)
        data=bytearray(20)+code
        struct.pack_into('<2H',data,0,1,8)
        struct.pack_into('<3H',data,8,0,10,4)
        importer.data,importer.anim,importer.images,importer.frame_count=bytes(data),0,{},10
        return importer

    def test_packed_frame_wait_and_both_flips_survive_native_conversion(self):
        importer=self.importer(bytes.fromhex('be 03 4e 30 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual(document['animations']['idle.0'],[
            dict(frame=3,ticks=10,flip_x=True,flip_y=True),
            dict(frame=3,ticks=1,flip_x=True,flip_y=True)])
        self.assertFalse(document['loops']['idle.0'])

    def test_external_packed_frame_lookup_cannot_be_silently_ignored(self):
        importer=self.importer(bytes.fromhex('be 01 80 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            with self.assertRaisesRegex(ValueError,'external table'):importer.export(folder,[0])
