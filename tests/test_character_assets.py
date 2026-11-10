"""Synthetic sprite timeline contracts without retail images or scripts."""
import struct
import tempfile
import unittest
from unittest.mock import patch, Mock
from types import SimpleNamespace
import numpy as np
from asset_pipeline.character_assets import CharacterAssetImporter


class CharacterAssetsTests(unittest.TestCase):
    def test_frame_subgroup_translation_preserves_palette_and_anchor(self):
        data=bytearray(256)
        struct.pack_into('<H',data,2,16)
        data[16]=1;data[17]=37;data[19]=53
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
        self.assertEqual(metadata['source_extent'],37)
        self.assertEqual(metadata['source_height'],53)
        self.assertEqual(metadata['anchors'][4],[3/64,2/64])
        variant=bytearray(data)
        struct.pack_into('<2H',variant,200,1,1)
        variant.extend(bytes(32))
        struct.pack_into('<2H',variant,238,31<<10,31|(31<<5))
        importer.data,importer.images,importer.palette_variant=bytes(variant),{},1
        image,_=importer.frame(1)
        self.assertEqual([image.getpixel((x,0)) for x in range(2)],[(0,0,255,255),(255,255,0,255)])

    def layered_importer(self,layers):
        # Animation 0 shows frame 1 for one tick (be 0100, 80). Frame 1 has two pieces: subgroup 3 (control c3) at x=0
        # with pixels red/green, then subgroup 4 (control c4) at x=2 with pixels red/red.
        data=bytearray(256)
        struct.pack_into('<2H',data,0,1,8);struct.pack_into('<3H',data,8,0,10,4);data[20:24]=bytes.fromhex('be010080')
        frames=64;struct.pack_into('<H',data,frames+2,16);base=frames+16
        data[base]=2;struct.pack_into('<H',data,base+6,32);struct.pack_into('<H',data,base+10,34)
        data[base+14:base+22]=bytes([0xc3,0,0,0,0xc4,0,2,0])
        data[frames+128:frames+133]=bytes([2,1,0,0,0x21]);data[frames+136:frames+141]=bytes([2,1,0,0,0x11])
        struct.pack_into('<2H',data,206,31,31<<5)
        importer=CharacterAssetImporter.__new__(CharacterAssetImporter)
        importer.data,importer.anim,importer.frames,importer.palette=bytes(data),0,frames,200
        importer.images,importer.frame_count,importer.prebacked,importer.frame_aliases=({},1,False,())
        importer.drawing_layers=layers
        return importer

    def test_layered_animation_frames_split_by_subgroup_on_the_frame_canvas(self):
        # 8001e3d8 draws a piece only when table 8004faf8 (1 << subgroup) and the part mask +3d share no bit.
        layers=dict(animations=(0,),layers=[dict(subgroups=(4,),tint='primary',depth_anchor=[0,0,0],depth_bias=4.0),dict(subgroups=(3,),tint='secondary',depth_anchor=[0,-3.515625,0],depth_bias=-0.5)])
        importer=self.layered_importer(layers)
        image,_=importer.frame(1)
        red,green,clear=(255,0,0,255),(0,255,0,255),(0,0,0,0)
        self.assertEqual([image.getpixel((x,0)) for x in range(4)],[red,green,red,red])
        self.assertEqual([importer.layer_frame(1,(4,)).getpixel((x,0)) for x in range(4)],[clear,clear,red,red])
        self.assertEqual([importer.layer_frame(1,(3,)).getpixel((x,0)) for x in range(4)],[red,green,clear,clear])
        with tempfile.TemporaryDirectory() as folder:
            document=importer.export(folder,[0])
            self.assertEqual(document['layered_animations'],sorted(f'{name}.{view}' for name in ('animation.0','idle') for view in range(5)))
            self.assertEqual(document['drawing_layers'],[dict(tint='primary',depth_anchor=[0,0,0],depth_bias=4.0),dict(tint='secondary',depth_anchor=[0,-3.515625,0],depth_bias=-0.5)])
            self.assertEqual(document['frames']['1']['layer_files'],['frame-001-layer-0.png','frame-001-layer-1.png'])
        # Without layered animations the document is unchanged.
        plain=self.layered_importer(None)
        with tempfile.TemporaryDirectory() as folder:
            document=plain.export(folder,[0])
        self.assertNotIn('drawing_layers',document);self.assertNotIn('layer_files',document['frames']['1'])

    def test_special_animation_layers_follow_the_retail_sprite_pass(self):
        from asset_pipeline.character_assets import SPECIAL_ANIMATION_LAYERS
        # 80076118: +e8 complemented 0x20/0x21; masks 0xef / 0xf7 keep subgroups 4 / 3; 16 entries of SZ/16 nearer;
        # the point (0, 0x12c, 0) of the 3/4-scaled model matrix, two entries past an ordinary drawing there.
        self.assertEqual(SPECIAL_ANIMATION_LAYERS['animations'],(0x20,0x21))
        self.assertEqual([(layer['subgroups'],layer['tint'],layer['depth_bias']) for layer in SPECIAL_ANIMATION_LAYERS['layers']],[((4,),'primary',16*16/64),((3,),'secondary',-2*16/64)])
        self.assertEqual(SPECIAL_ANIMATION_LAYERS['layers'][1]['depth_anchor'],[0,-0x12c*3/4/64,0])

    def importer(self,code):
        importer=CharacterAssetImporter.__new__(CharacterAssetImporter)
        data=bytearray(20)+code
        struct.pack_into('<2H',data,0,1,8)
        struct.pack_into('<3H',data,8,0,10,4)
        importer.data,importer.anim,importer.images,importer.frame_count=bytes(data),0,{},10
        importer.frame_aliases=()
        return importer

    def test_launch_animation_exports_takeoff_velocity_gravity_and_speed(self):
        # Gear bank animation 4 in miniature: a0 70, a5 10 (speed 128), a3 02 (gravity 2), a 6-tick frame, a1 c8
        # (-56), a5 f6 after each 6-tick frame, 87 until landed. Animation 1 walks at a0 18 (24).
        importer=CharacterAssetImporter.__new__(CharacterAssetImporter)
        data=bytearray(20)+bytes.fromhex('a018 05 82')+bytes.fromhex('a070 a510 a302 05 a1c8 a5f6 05 a5f6 05 87 80')
        struct.pack_into('<4H',data,0,3,8,8,14)
        struct.pack_into('<3H',data,8,0x40,10,0)
        struct.pack_into('<3H',data,14,0x40,8,0)
        importer.data,importer.anim,importer.images,importer.frame_count,importer.frame_aliases=bytes(data),0,{},10,()
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[1,2])
        launch=document['locomotion']['launches']['animation.2']
        self.assertEqual((launch['hz'],launch['takeoff_ticks'],launch['velocity_per_tick'],launch['gravity_per_tick']),(30,3,.21875,.0078125))
        self.assertEqual(launch['speed'],[128,128,128,118,118,118,108])
        self.assertEqual(launch['speed_scale'],[value/24 for value in launch['speed']])
        self.assertEqual(document['physics']['animation.2']['gravity_per_tick'],.0078125)
        self.assertNotIn('jump',document['locomotion'])
        # Without the walk animation there is no reference speed and no launch.
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            self.assertNotIn('launches',importer.export(folder,[2])['locomotion'])

    def test_native_back_edge_retains_the_intro_before_its_repeated_drawing(self):
        importer=self.importer(bytes.fromhex('be010030be020030e1fcff'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual([sample['frame'] for sample in document['animations']['idle.0']],[1,1,2,2,2])
        self.assertEqual(document['loop_starts']['idle.0'],3)
        self.assertTrue(document['loops']['idle.0'])
        importer=self.importer(bytes.fromhex('e10000'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'),self.assertRaisesRegex(ValueError,'no drawing duration'):
            importer.export(folder,[0])

    def test_modeled_children_become_native_tracks_and_zero_time_spawn_cues(self):
        importer=self.importer(bytes.fromhex('96 e0 0a00 81'))
        data=bytearray(importer.data);data.extend(bytes(128-len(data)))
        struct.pack_into('<4H',data,32,0x200,6,4,0)
        data[40:54]=bytes.fromhex('8d f5 3a0000 94 a300 a601 e7 1400 34')
        data[54]=0x8e
        original_words=np.zeros((512,1024),dtype=np.uint16)
        context=SimpleNamespace(texture_words=original_words,textures={},model=Mock(return_value=dict(blocks=[dict(groups=[{}])])))
        importer.model_context=context;importer.data=bytes(data);importer.origin=(0,0)
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertIs(context.texture_words,original_words)
        child=document['model_effects']['children']['0020'];track=child['track']
        self.assertEqual(track['positions'][:3],[[0,0,0],[0,0,0],[0,-1/256,0]])
        self.assertEqual(track['scales'],[4136/4096]*6)
        self.assertTrue(track['hide_on_end']);self.assertEqual(track['loop_from'],-1)
        self.assertTrue(child['inherit_heading']);self.assertEqual(child['model'],0)
        self.assertIn('idle.0',document['instant_animations']);self.assertEqual(document['completion']['idle.0'],'hold')
        self.assertEqual([v['command']['type'] for v in document['events']['idle.0']],['actor.clear_owned','actor.visible','actor.transform_track','actor.protect'])
        self.assertTrue(document['model_effects']['models'][0]['blocks'][0]['groups'][0]['unshaded'])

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

    def test_prebacked_pages_use_the_actor_page_table(self):
        # Bank origin (960,0): page 1 would wrap to x=0 (8001d934..8001d97c); fe a7 places it at (320,256).
        data=bytearray(96)
        struct.pack_into('<4I',data,0,3,16,24,48)        # anim 16 (no animations), frames 24, palette 48
        struct.pack_into('<2H',data,24,0x8001,4)          # prebacked, one frame at frames+4
        data[28]=1;struct.pack_into('<H',data,32,16)     # one piece; its tile at frames+16
        data[34:37]=bytes([0,0,0])                        # piece: flags 0, x 0, y 0
        data[40:45]=bytes([2,0,0,1,1])                    # tile: page 1, 4-bit, u0 v0, 1x1
        struct.pack_into('<4H',data,48,1,0,0,31)          # one palette: colour 1 red
        vram=np.zeros((512,1024),dtype=np.uint16);vram[256,320]=1
        importer=CharacterAssetImporter(bytes(data),vram,(960,0),page_origins={'1':(320,256)})
        self.assertEqual(importer.frame(1)[0].getpixel((0,0)),(255,0,0,255))
        with self.assertRaisesRegex(ValueError,'past VRAM x=1024'):CharacterAssetImporter(bytes(data),vram,(960,0)).frame(1)

    def test_sprite_colour_shows_while_modulation_is_on(self):
        # Field 243 bank 3: f1 a0 96 3c stores the colour (80020f4c), 91 turns modulation on (80020de8).
        importer=self.importer(bytes.fromhex('f1 a0963c 91 01 92 01 81'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual([(event['tick'],event['command']['args']) for event in document['events']['idle.0']],
            [(0,dict(red=1.25,green=150/128,blue=60/128)),(2,dict(red=1.0,green=1.0,blue=1.0))])
        for code,message in (('91 01 81','before its colour'),('f1 808080 01 81','modulation state is unknown')):
            importer=self.importer(bytes.fromhex(code))
            with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'),self.assertRaisesRegex(ValueError,message):importer.export(folder,[0])

    def test_counter_past_the_frame_count_keeps_the_previous_drawing(self):
        # Retail 8001db54..8001db68: the builder leaves the drawing unchanged when the counter is past the
        # bank's frames, and the counter is not reset (special 107 steps 1..5 over four frames, then back).
        importer=self.importer(bytes.fromhex('00 01 02 20 20 81'))
        importer.frame_count=2
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual([(sample['frame'],sample['ticks']) for sample in document['animations']['idle.0']],[(1,1),(2,2),(2,3),(2,1),(1,1)])
        importer=self.importer(bytes.fromhex('be 05 00 81'))
        importer.frame_count=2
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'),self.assertRaisesRegex(ValueError,'before any drawing'):
            importer.export(folder,[0])

    def test_packed_frame_wait_and_both_flips_survive_native_conversion(self):
        importer=self.importer(bytes.fromhex('be 03 4e 30 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            document=importer.export(folder,[0])
        self.assertEqual(document['animations']['idle.0'],[
            dict(frame=3,ticks=10,flip_x=True,flip_y=True),
            dict(frame=3,ticks=1,flip_x=True,flip_y=True)])
        self.assertFalse(document['loops']['idle.0'])

    def test_idle_altitude_uses_the_source_drawing_scale(self):
        for prefix,expected in ((b'',2),(bytes.fromhex('b5 10'),1)):
            importer=self.importer(prefix+bytes.fromhex('ee c0ff 01 81'))
            with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
                document=importer.export(folder,[0])
            self.assertEqual(document['motions']['idle.0'],[expected,expected])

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

    def test_packed_frame_alias_uses_the_drawing_owners_standard_frame_table(self):
        for code in ('be 01 80 8e','cc 00 00 be 01 80 8e'):
            importer=self.importer(bytes.fromhex(code));importer.frame_aliases=(7,2)
            with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
                document=importer.export(folder,[0])
            self.assertEqual(document['animations']['idle.0'][0]['frame'],7)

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

    def test_source_position_offsets_become_timed_actor_cues(self):
        importer=self.importer(bytes.fromhex('03 a9 10 aa f8 ab 04 00 81'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            definition=importer.export(folder,[0])
        self.assertEqual(definition['events']['animation.0.0'],[
            dict(tick=4,type='command',command=dict(type='actor.offset',args=dict(offset=dict(x=.5,y=0,z=0),mirror_x=True))),
            dict(tick=4,type='command',command=dict(type='actor.offset',args=dict(offset=dict(x=0,y=.25,z=0)))),
            dict(tick=4,type='command',command=dict(type='actor.offset',args=dict(offset=dict(x=0,y=0,z=.125)))),
        ])

    def test_party_death_voice_cue_retains_its_original_drawing_tick(self):
        importer=self.importer(bytes.fromhex('03 c356 00 81'))
        data=bytearray(importer.data);data.extend(bytes(46-len(data)));struct.pack_into('<H',data,44,8);importer.data=bytes(data)
        importer.battle_voice_character=0
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            for enabled in (False,True):
                importer.battle_attack_voice_enabled=enabled
                definition=importer.export(folder,[21])
                for view in range(5):
                    self.assertEqual(definition['events'][f'animation.21.{view}'],[dict(tick=4,type='marker',name='battle.voice.82')])
                    self.assertEqual(definition['completion'][f'animation.21.{view}'],'hold')
                    self.assertEqual(sum(sample['ticks'] for sample in definition['animations'][f'animation.21.{view}']),5)

    def test_attack_voice_callback_requires_explicit_disabled_bank(self):
        importer=self.importer(bytes.fromhex('00 c3 56 8e'))
        with tempfile.TemporaryDirectory() as folder,patch.object(importer,'frame'):
            with self.assertRaisesRegex(ValueError,'Unsupported'):importer.export(folder,[0])
            importer.battle_attack_voice_enabled=False
            self.assertEqual(len(importer.export(folder,[0])['animations']['idle.0']),1)
            importer.battle_attack_voice_enabled=True
            with self.assertRaisesRegex(ValueError,'Unsupported'):importer.export(folder,[0])
