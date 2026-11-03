"""Synthetic disc inputs verify dialogue metadata and asymmetric TIM bindings."""
import struct
import tempfile
import unittest
from pathlib import Path
from PIL import Image
from asset_pipeline.text import DialoguePortraitImporter, messages


class DialogueAssetTests(unittest.TestCase):
    def test_message_preserves_original_box_dimensions(self):
        message=messages(struct.pack('<IH2B',0,8,24,3)+bytes([32,0]))[0]
        self.assertEqual(message['text'],'A')
        self.assertEqual(message['dimensions'],dict(width=24,height=3))

    def test_asymmetric_portraits_keep_separate_source_images(self):
        class Importer(DialoguePortraitImporter):
            mapping=((3,4),)
        class Disc:
            dirs=[0,0,0,0,100]
            def file(self,index):
                color=31 if index==100+0x46+3-2 else 31<<10
                return struct.pack('<2II4H2H',16,9,16,0,0,2,1,0,color)+struct.pack('<I4H',4108,0,0,32,64)+bytes([1])*4096
        with tempfile.TemporaryDirectory() as temporary:
            assets=Importer.install(Disc(),temporary)
            for side,color in [('left',(255,0,0,255)),('right',(0,0,255,255))]:
                path=Path(temporary)/assets[f'graphics/dialogue.portrait.0.{side}']['file']
                with Image.open(path) as image:self.assertEqual(image.getpixel((0,0)),color)
