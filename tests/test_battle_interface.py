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


class BattleInterfaceTests(unittest.TestCase):
    def test_original_quads_keep_offsets_flips_and_cropped_palette_pixels(self):
        font=struct.pack('<IH2H6h7H2B',1,6,1,0,2,52,2,1,-3,4,4,0,0,128,498,960,52,1,0)
        palette=bytearray(32);struct.pack_into('<2H',palette,2,31,31<<5)
        sprites=struct.pack('<3I',2,12,60)+struct.pack('<I6H',0x1101,128,498,0,0,16,1)+palette+struct.pack('<I6HH',0x1100,960,52,0,0,1,1,0x2100)
        importer=BattleAssetImporter.__new__(BattleAssetImporter);importer.disc=SimpleNamespace(dirs={12:0},file=lambda index:b'container');importer.relocate=False
        with tempfile.TemporaryDirectory() as directory,patch.object(importer,'parts',return_value=[font,sprites]),patch('asset_pipeline.xenogears_disc.unpack',side_effect=lambda data:data):
            assets=importer.install_interface(directory);root=Path(directory)
            document=json.loads((root/assets['battle.interface']['file']).read_text());quad=document['glyphs']['0']['quads'][0]
            self.assertEqual((quad['offset'],quad['uv'],quad['size'],quad['flip_x'],quad['flip_y']),([-3,4],[2,52],[2,1],True,False))
            with Image.open(root/assets[quad['texture']]['file']) as image:self.assertEqual([image.getpixel((x,0)) for x in range(image.width)],[(255,0,0,255),(0,255,0,255)])
            for record in assets.values():self.assertEqual(record['sha256'],hashlib.sha256((root/record['file']).read_bytes()).hexdigest())
            self.assertEqual(document['source']['font_sha256'],hashlib.sha256(font).hexdigest())


if __name__=='__main__':unittest.main()
