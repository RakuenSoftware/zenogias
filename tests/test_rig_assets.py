"""Synthetic Gear records: absolute samples, escaped deltas and native bases."""
import struct
import unittest
import numpy as np
from asset_pipeline.rig_assets import RigAssetImporter


class RigAssetsTests(unittest.TestCase):
    def test_native_pose_samples_retain_the_retail_thirty_hertz_clock(self):
        importer=RigAssetImporter.__new__(RigAssetImporter)
        importer.native={'accessors':[],'bufferViews':[]}
        importer.binary=bytearray()
        importer.mesh_nodes={}
        sample=(np.zeros((1,3)),np.zeros((1,3)))
        duration=importer.animation('fixture',[sample,sample,sample])
        np.testing.assert_allclose(np.frombuffer(importer.binary,dtype='<f4',count=3),[0,1/30,2/30])
        self.assertAlmostEqual(duration,2/30)

    def test_absolute_rotations_and_escaped_translation_deltas(self):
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
