"""Synthetic Gear records: absolute samples, escaped deltas and native bases."""
import struct
import unittest
import numpy as np
from asset_pipeline.rig_assets import RigAssetImporter


class RigAssetsTests(unittest.TestCase):
    def test_tim_palette_and_pixel_uploads_use_authored_vram_coordinates(self):
        importer=RigAssetImporter.__new__(RigAssetImporter);importer.relocate=False;importer.vram=[0]*(1024*512)
        palette=struct.pack('<I4H2H',16,16,480,2,1,31,31<<5)
        pixels=struct.pack('<I4HH',14,32,12,1,1,0x0100)
        tim=struct.pack('<2I',16,9)+palette+pixels
        importer.load_textures(struct.pack('<2I',1,8)+tim)
        self.assertEqual(importer.texture_words[480,16:18].tolist(),[31,31<<5])
        self.assertEqual(int(importer.texture_words[12,32]),0x0100)
        invalid=bytearray(tim);struct.pack_into('<H',invalid,8+6,512)
        with self.assertRaisesRegex(ValueError,'bounds'):importer.load_textures(struct.pack('<2I',1,8)+invalid)
        importer.relocate=True
        with self.assertRaisesRegex(ValueError,'authored VRAM'):importer.load_textures(struct.pack('<2I',1,8)+tim)

    def test_native_pose_samples_retain_the_retail_thirty_hertz_clock(self):
        importer=RigAssetImporter.__new__(RigAssetImporter)
        importer.native={'accessors':[],'bufferViews':[]}
        importer.binary=bytearray()
        importer.mesh_nodes={}
        sample=(np.zeros((1,3)),np.zeros((1,3)))
        duration=importer.animation('fixture',[sample,sample,sample])
        np.testing.assert_allclose(np.frombuffer(importer.binary,dtype='<f4',count=3),[0,1/30,2/30])
        self.assertAlmostEqual(duration,2/30)

    def test_s16_rotations_and_escaped_translations_are_absolute(self):
        header = bytearray(24)
        struct.pack_into('<4H',header,0,1,1,0,0)
        struct.pack_into('<2H',header,12,1,1)
        descriptors = struct.pack('<hh2B',-1,-1,0,0)+struct.pack('<hh2B',0,6,0,1)
        initial = struct.pack('<6h',100,200,300,5,6,7)
        stream = struct.pack('<3h',400,500,600)+bytes([1,128,16,0,254])
        importer = RigAssetImporter.__new__(RigAssetImporter)
        samples = importer.keyframes(bytes(header)+descriptors+initial+stream,np.zeros((1,3),dtype=np.int32),np.zeros((1,3),dtype=np.int32),True)
        self.assertEqual(samples[0][0].tolist(),[[100,200,300]])
        self.assertEqual(samples[1][0].tolist(),[[400,500,600]])
        self.assertEqual(samples[1][1].tolist(),[[6,16,5]])

    def test_full_turn_boundary_uses_the_nearby_quaternion_hemisphere(self):
        importer=RigAssetImporter.__new__(RigAssetImporter)
        importer.native={'accessors':[],'bufferViews':[]}
        importer.binary=bytearray()
        importer.mesh_nodes={}
        samples=[(np.array([[0,angle,0]]),np.zeros((1,3))) for angle in (4090,4)]
        importer.animation('wrap',samples)
        accessor=importer.native['accessors'][1]
        view=importer.native['bufferViews'][accessor['bufferView']]
        values=np.frombuffer(importer.binary,dtype='<f4',count=8,offset=view['byteOffset']).reshape(2,4)
        self.assertGreater(float(values[0]@values[1]),0.999)
        self.assertLess(float(np.linalg.norm(values[1]-values[0])),0.02)

    def test_root_motion_retains_gear_scale_local_basis_and_sample_clock(self):
        header=bytearray(24)
        struct.pack_into('<3H',header,2,2,3,0)
        descriptors=struct.pack('<hh2B',-1,0,255,0x32)
        data=bytes(header)+descriptors+struct.pack('<2h',64,128)
        importer=RigAssetImporter.__new__(RigAssetImporter)
        importer.scale=0.5
        motion=importer.root_motion(data,True)
        self.assertEqual(motion['deltas'],[[0,0,0.5],[0,0,1.0]])
        self.assertEqual(motion['ticks_per_sample'],2)
        self.assertTrue(motion['loop'])
        self.assertEqual(importer.root_motion(data)['deltas'],[[0,0,0.5]])
        importer.PRESENTATION_RATE=30
        self.assertEqual(importer.root_motion(data,True)['ticks_per_sample'],1)
        importer.PRESENTATION_RATE=60
        importer.ANIMATION_RATE=15
        paced=importer.root_motion(data,True)
        self.assertEqual(paced['deltas'],motion['deltas'])
        self.assertEqual(paced['ticks_per_sample'],4)
        with self.assertRaisesRegex(ValueError,'Truncated Gear root translation sample'):
            importer.root_motion(data[:-1],True)

    def test_root_motion_cannot_discard_unknown_root_tracks(self):
        importer=RigAssetImporter.__new__(RigAssetImporter)
        importer.scale=1.0
        header=bytearray(24)
        struct.pack_into('<3H',header,2,2,3,0)
        for descriptor in [struct.pack('<hh2B',0,-1,0,255),struct.pack('<hh2B',-1,0,255,0)]:
            with self.assertRaisesRegex(ValueError,'Untranslated Gear root'):
                importer.root_motion(bytes(header)+descriptor)

    def test_duplicate_offsets_preserve_empty_keyframe_slots(self):
        resource = struct.pack('<4I',3,16,20,20)+b'ABCD'+b'EFGH'
        self.assertEqual(RigAssetImporter.parts(resource),[b'ABCD',b'',b'EFGH'])
        with self.assertRaisesRegex(ValueError,'offsets'):
            RigAssetImporter.parts(struct.pack('<3I',2,16,12)+bytes(8))


class RigBattleRelocationTests(unittest.TestCase):
    def test_null_animation_slot_preserves_the_preceding_script_extent(self):
        data = struct.pack('<4I',3,16,0,20)+b'ABCD'+b'EFGH'
        self.assertEqual(RigAssetImporter.parts(data),[b'ABCD',b'',b'EFGH'])

    def test_relocation_into_header_or_past_resource_is_rejected(self):
        for offset in (4,100):
            with self.assertRaises(ValueError):RigAssetImporter.parts(struct.pack('<3I',1,offset,0))
