"""Synthetic original-format battle glyphs, without retail pictures or text."""
import hashlib
import json
from pathlib import Path
import struct
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch
from PIL import Image
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.text import DialogueFontImporter


class BattleInterfaceTests(unittest.TestCase):
    def test_installed_label_preserves_font_ink_outline_advance_and_source_limit(self):
        raw=struct.pack('<7H11H',16,14,0,0,1,0,16,0x80,*([0]*10))
        disc=SimpleNamespace(dirs={1:0},file=lambda index:raw)
        with tempfile.TemporaryDirectory() as directory,patch('asset_pipeline.xenogears_disc.unpack',side_effect=lambda data:data):
            document=DialogueFontImporter.export(disc,directory,labels={'single':bytes([16]),'long':bytes([16])*29,'empty':b''})
            self.assertEqual(document['labels']['single']['width'],8)
            self.assertEqual(document['labels']['long']['width'],224)
            self.assertNotIn('empty',document['labels'])
            with Image.open(Path(directory)/document['labels']['single']['file']) as image:
                self.assertEqual(image.size,(8,13))
                self.assertEqual(image.getpixel((1,1)),(238,238,238,255))
                self.assertEqual(image.getpixel((0,0)),(49,33,132,255))
                self.assertEqual(image.getpixel((3,0)),(0,0,0,0))
            with self.assertRaisesRegex(ValueError,'Untranslated control'):
                DialogueFontImporter.export(disc,directory,labels={'control':bytes([15,0,1])})

    def test_extended_label_consumes_prefix_and_uses_extended_bitmap(self):
        raw=struct.pack('<7H',19,14,18,0,1,0,16)+bytes(22)+struct.pack('<11H',0x80,*([0]*10))+bytes(44)
        disc=SimpleNamespace(dirs={1:0},file=lambda index:raw)
        with tempfile.TemporaryDirectory() as directory,patch('asset_pipeline.xenogears_disc.unpack',side_effect=lambda data:data):
            document=DialogueFontImporter.export(disc,directory,labels={'extended':bytes((18,1))})
            self.assertEqual(document['labels']['extended']['width'],12)
            with Image.open(Path(directory)/document['labels']['extended']['file']) as image:
                self.assertEqual(image.getpixel((1,1)),(238,238,238,255))
            with self.assertRaisesRegex(ValueError,'Truncated extended'):
                DialogueFontImporter.export(disc,directory,labels={'truncated':bytes((18,))})
            with self.assertRaisesRegex(ValueError,'exceeds original font'):
                DialogueFontImporter.export(disc,directory,labels={'outside':bytes((18,250))})

    def test_original_quads_keep_offsets_flips_and_cropped_palette_pixels(self):
        font=struct.pack('<IH2H6h7H2B',1,6,1,0,2,52,2,1,-3,4,4,0,0,128,498,960,52,1,0)
        palette=bytearray(32);struct.pack_into('<2H',palette,2,31,31<<5)
        sprites=struct.pack('<3I',2,12,60)+struct.pack('<I6H',0x1101,128,498,0,0,16,1)+palette+struct.pack('<I6HH',0x1100,960,52,0,0,1,1,0x2100)
        # Menu parsing uses the same typed layout with a synthetic verified
        # boundary; source-build verification is covered by the owned-disc run.
        base=0x8006faf0;overlay=bytearray(0x60000);layout=0x800c4000;template=0x800c4020
        struct.pack_into('<19I',overlay,0x800c2f4c-base,*([layout]*19));struct.pack_into('<19I',overlay,0x800c20f0-base,*([template]*19))
        struct.pack_into('<8h',overlay,layout-base,0,128,72,0x2009,-1,0,0,0)
        for index in range(26):struct.pack_into('<4B',overlay,0x800c2f98-base+index*4,0,255,0,255)
        digest=hashlib.sha256
        importer=BattleAssetImporter.__new__(BattleAssetImporter);importer.disc=SimpleNamespace(dirs={12:0,1:100},file=lambda index:overlay if index==114 else b'container');importer.relocate=False
        with tempfile.TemporaryDirectory() as directory,patch.object(importer,'parts',return_value=[font,sprites]),patch('asset_pipeline.xenogears_disc.unpack',side_effect=lambda data:data),patch('asset_pipeline.battle_assets.hashlib.sha256',side_effect=lambda data:SimpleNamespace(hexdigest=lambda:'1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291') if data==overlay else digest(data)):
            assets=importer.install_interface(directory);root=Path(directory)
            document=json.loads((root/assets['battle.interface']['file']).read_text());quad=document['glyphs']['0']['quads'][0]
            self.assertEqual((quad['offset'],quad['uv'],quad['size'],quad['flip_x'],quad['flip_y']),([-3,4],[2,52],[2,1],True,False))
            with Image.open(root/assets[quad['texture']]['file']) as image:self.assertEqual([image.getpixel((x,0)) for x in range(image.width)],[(255,0,0,255),(0,255,0,255)])
            for record in assets.values():self.assertEqual(record['sha256'],hashlib.sha256((root/record['file']).read_bytes()).hexdigest())
            self.assertEqual(document['source']['font_sha256'],hashlib.sha256(font).hexdigest())
            self.assertEqual(document['menus']['layouts']['0'],[dict(glyph=0,position=[128,72],flags=0x2009)])
            self.assertEqual(len(document['menus']['states']),26)
            self.assertEqual(document['menus']['command_loadouts'],[[0]*8]*16)


if __name__=='__main__':unittest.main()
