"""Synthetic Gear records: absolute samples, escaped deltas and native bases."""
import struct
import unittest
from unittest.mock import patch
import tempfile
from pathlib import Path
import numpy as np
from asset_pipeline.rig_assets import RigAssetImporter


class RigAssetsTests(unittest.TestCase):
    def test_procedural_rotation_uses_a_live_pose_transition_and_only_its_bone(self):
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,1,1)
        code=bytes.fromhex('0c00 1d01 2000 0500')+struct.pack('<7h',0,0,0,0,0,-1024,100)+bytes.fromhex('2105 0000')
        rig=RigAssetImporter.__new__(RigAssetImporter)
        rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
        rig.resource=4;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30
        rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
        self.assertEqual(rig.native['extras']['animation_plans']['0'],dict(clips=['0_0'],loop=False,pose_steps=[dict(target='0_0',ticks=100,limit=100,relative=False,rotation_order='xyz')]))
        animation=rig.native['animations'][0]
        self.assertEqual([channel['target'] for channel in animation['channels']],[dict(node=1,path='rotation')])
        accessor=rig.native['accessors'][animation['samplers'][0]['output']]
        view=rig.native['bufferViews'][accessor['bufferView']]
        quaternion=np.frombuffer(rig.binary,dtype='<f4',count=4,offset=view['byteOffset'])
        np.testing.assert_allclose(quaternion,[0,0,2**-.5,2**-.5],atol=1e-6)

    def test_bone_scale_writes_and_tracks_grow_then_loop(self):
        # Rig 57 animation 7 shape: OP1E 1, OP62 mode 2 collapses bone 1, then a scale track grows it over
        # 4 ticks (group 3), a wait on that group, and a repeating 2-tick track loops at the program end.
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,1,1)
        track=lambda start,target,ticks,repeat:bytes.fromhex('1d01')+bytes((2,0,3,repeat))+struct.pack('<7h',*(start,)*3,*(target,)*3,ticks)
        code=bytes.fromhex('1e01 6202 0100')+struct.pack('<3h',1,1,1)+track(1,4096,4,0)+bytes.fromhex('2103')+track(4000,4096,2,1)+bytes.fromhex('0000')
        rig=RigAssetImporter.__new__(RigAssetImporter)
        rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
        rig.resource=4;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30
        rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
        self.assertEqual(rig.native['extras']['animation_plans']['0'],dict(clips=['0_0','0_1'],loop=True))
        def scales(clip):
            animation=next(item for item in rig.native['animations'] if item['name']==clip)
            channel=next(channel for channel in animation['channels'] if channel['target']==dict(node=1,path='scale'))
            accessor=rig.native['accessors'][animation['samplers'][channel['sampler']]['output']]
            view=rig.native['bufferViews'][accessor['bufferView']]
            return np.frombuffer(rig.binary,dtype='<f4',count=accessor['count']*3,offset=view['byteOffset']).reshape(-1,3)[:,0]*4096
        np.testing.assert_allclose(scales('0_0'),[1,1024.75,2048.5,3072.25,4096],atol=.01)
        np.testing.assert_allclose(scales('0_1'),[4000,4048,4096],atol=.01)
        # Rig 48 animation 6 hands the initial refresh mode back right before it ends.
        rig.native['animations']=[]
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code[:-2]+bytes.fromhex('1e00 0000')] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
        for program,message in ((bytes.fromhex('1e00 0100 0000 0000'),'matrix refresh'),(bytes.fromhex('6200 0900')+struct.pack('<3h',1,1,1)+bytes.fromhex('0000'),'outside the rig'),(bytes.fromhex('6261 0000')+struct.pack('<3h',1,1,1)+bytes.fromhex('0000'),'root write mode'),(track(1,4096,4,1)+bytes.fromhex('2103 0000'),'never ends')):
            rig.native['animations']=[]
            with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data,program=program:[b'poses',program] if data==b'animation' else [bytes(pose)]),self.assertRaisesRegex(ValueError,message):rig.export(Path(folder))

    def test_accelerating_track_becomes_a_plan_node_track(self):
        # Rig 11 animation 2 shape: a pose, then OP1D kind 2 on bone 2 with a velocity of -100 per update, no
        # acceleration and repeat: a constant spin the plan starts as an engine node track.
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,2,0,1);struct.pack_into('<2H',pose,12,1,1)
        code=bytes.fromhex('0800 1000 1d02')+bytes((0,2,0,1))+struct.pack('<7h',0,-100,0,0,0,0,1)+bytes.fromhex('0000')
        rig=RigAssetImporter.__new__(RigAssetImporter)
        rig.data1=[b'',b'',struct.pack('<4h',-1,-1,-1,0)];rig.data2=[b'animation',b'']
        rig.resource=11;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=60
        rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[bytes(pose),code] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
        track=rig.native['extras']['animation_plans']['0']['node_tracks'][0]
        self.assertEqual((track['node'],track['channel'],track['curve'],track['steps'],track['period'],track['continue']),('Bone1','rotation','accelerate',1,2,True))
        np.testing.assert_allclose(track['start'],[0,-100*2*np.pi/4096,0]);np.testing.assert_allclose(track['end'],[0,0,0])
        late=bytes.fromhex('0100 0100 1d02')+bytes((0,2,0,1))+struct.pack('<7h',0,-100,0,0,0,0,1)+bytes.fromhex('0000')
        rig.native['animations']=[]
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[bytes(pose),late] if data==b'animation' else [bytes(pose)]),self.assertRaisesRegex(ValueError,'accelerating track'):rig.export(Path(folder))

    def test_relative_spin_loop_becomes_continuing_node_tracks(self):
        # Rig 10 animation 1 shape: 0a 0c 08, one-tick relative tracks on two bones in groups 0 and 1, a wait on
        # group 0 and OP32 jumping back to the first track; OP09 is a two-byte no-op.
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,2,0,1);struct.pack_into('<2H',pose,12,1,1)
        track=lambda bone,group,target:bytes((0x1d,bone,0x60,0,group,0))+struct.pack('<7h',0,0,0,*target,1)
        body=track(1,0,(0,-300,0))+track(2,1,(0,0,300))+bytes.fromhex('2100')
        code=bytes.fromhex('0a00 0c00 0800')+body+bytes.fromhex('3200')+struct.pack('<h',-len(body))+bytes.fromhex('0000')
        self.assertEqual(RigAssetImporter.relative_spin(code),[(1,(0,-300,0)),(2,(0,0,300))])
        self.assertIsNone(RigAssetImporter.relative_spin(code.replace(bytes.fromhex('2100'),bytes.fromhex('2105'))))
        rig=RigAssetImporter.__new__(RigAssetImporter)
        rig.data1=[b'',b'',struct.pack('<4h',-1,-1,-1,0)];rig.data2=[b'animation',b'']
        rig.resource=10;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,1);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=60
        rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
        noop=bytes.fromhex('0900 0000')
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[bytes(pose),code,noop] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
        plans=rig.native['extras']['animation_plans']
        tracks=plans['0']['node_tracks']
        self.assertEqual([(track['node'],track['curve'],track['steps'],track['period'],track['continue']) for track in tracks],[('Bone0','accelerate',1,2,True),('Bone1','accelerate',1,2,True)])
        np.testing.assert_allclose(tracks[0]['start'],[0,-300*2*np.pi/4096,0]);np.testing.assert_allclose(tracks[1]['start'],[0,0,-300*2*np.pi/4096])
        self.assertNotIn('node_tracks',plans['1'])
        rig.animation_ids=(0,);rig.native['animations']=[]
        unknown=bytes.fromhex('3300 0000')
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[bytes(pose),unknown] if data==b'animation' else [bytes(pose)]),self.assertRaisesRegex(ValueError,'animation command 0x33'):rig.export(Path(folder))

    def test_backward_jump_repeats_the_clips_since_its_target_as_one_loop(self):
        # Rig 15 animation 5 shape: waits after the target, then OP32 back to it with the pose state unchanged.
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,1,1)
        def export(code):
            rig=RigAssetImporter.__new__(RigAssetImporter)
            rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
            rig.resource=15;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30
            rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
            with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
            return rig
        rig=export(bytes.fromhex('0c00 0100 0000 0100 0100 0100 0200 3200 f8ff 0000'))
        self.assertEqual(rig.native['extras']['animation_plans']['0'],dict(clips=['0_0','0_loop'],loop=True))
        loop=next(item for item in rig.native['animations'] if item['name']=='0_loop')
        self.assertEqual(rig.native['accessors'][loop['samplers'][0]['input']]['count'],6)
        for code in ('0c00 3200 0400 0000 0000','0c00 0100 0000 4101 0000 0004 0000 3200 f6ff 0000'):
            with self.assertRaisesRegex(ValueError,'field Gear (jump|loop state)'):export(bytes.fromhex(code))

    def test_procedural_root_track_is_a_timed_root_turn(self):
        # OP1D on record 0 turns the model root, as OP41 does: from the live
        # root angle to the absolute target (selector 20) over its ticks.
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,1,1)
        def export(target):
            code=bytes.fromhex('0c00 1d00 2000 0100')+struct.pack('<7h',0,0,0,*target,4)+bytes.fromhex('0000')
            rig=RigAssetImporter.__new__(RigAssetImporter)
            rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
            rig.resource=12;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30
            rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
            with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else [bytes(pose)]),patch.object(rig,'animation',wraps=rig.animation) as animation:
                rig.export(Path(folder))
            return animation.call_args.kwargs['root_samples']
        samples=export((0,1024,0))
        self.assertEqual([sample[0] for sample in samples],[0]*5)
        np.testing.assert_allclose([sample[1] for sample in samples],[0,np.pi/8,np.pi/4,3*np.pi/8,np.pi/2])
        self.assertTrue(all(sample[2:]==(0,0) for sample in samples))
        # Field 70's machine rolls its root by +/-512 units on Z.
        rolled=export((0,0,512))
        np.testing.assert_allclose([sample[3] for sample in rolled],[0,np.pi/16,np.pi/8,3*np.pi/16,np.pi/4])
        rig=RigAssetImporter.__new__(RigAssetImporter);rig.model_yaw=np.pi
        quaternion=rig.root_rotations([rolled[-1]])[0]
        # Model yaw about Y, then the root roll in the bones' convention.
        roll=RigAssetImporter.rotation([0,0,512])
        expected=[np.cos(np.pi/2)*roll[0]+np.sin(np.pi/2)*roll[2],np.cos(np.pi/2)*roll[1]+np.sin(np.pi/2)*roll[3],np.cos(np.pi/2)*roll[2]-np.sin(np.pi/2)*roll[0],np.cos(np.pi/2)*roll[3]-np.sin(np.pi/2)*roll[1]]
        np.testing.assert_allclose(quaternion,expected,atol=1e-9)
        np.testing.assert_allclose(np.linalg.norm(quaternion),1,atol=1e-9)
        self.assertEqual(rig.root_rotations([(0,0.5,0,0)])[0],[0,np.sin((np.pi+0.5)/2),0,np.cos((np.pi+0.5)/2)])

    def test_relative_track_retains_the_interrupted_live_blend_as_its_origin(self):
        poses=[]
        for angle in (0,512):
            pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,1,1)
            struct.pack_into('<3h',pose,24,0,angle,0);poses.append(bytes(pose))
        code=bytes.fromhex('130001000064 01001e00 0800 1d01 60000500')+struct.pack('<7h',0,0,0,0,-409,0,30)+bytes.fromhex('2105 0000')
        rig=RigAssetImporter.__new__(RigAssetImporter)
        rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
        rig.resource=5;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30
        rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else poses):rig.export(Path(folder))
        self.assertEqual(rig.native['extras']['animation_plans']['0'],dict(clips=['0_0','0_1'],loop=False,pose_steps=[
            dict(target='0_0_target',ticks=100,limit=31,rotation_order='xyz'),
            dict(target='0_1',ticks=30,limit=30,relative=True,rotation_order='xyz')]))
        self.assertEqual([a['name'] for a in rig.native['animations']],['0_0','0_1','0_0_target'])

    def test_sector_image_stream_uses_the_base_texture_decoder(self):
        data=bytearray(6144)
        struct.pack_into('<H2x6H',data,0,0x1200,7,10,2,3,2,2);struct.pack_into('<H',data,18,2);struct.pack_into('<2H',data,28,1,1)
        struct.pack_into('<2H',data,2048,31,31<<5);struct.pack_into('<2H',data,4096,31<<10,32767)
        importer=RigAssetImporter.__new__(RigAssetImporter);importer.data1=[bytes(data)];importer.relocate=False;importer.vram=[0]*(512*1024)
        importer.load_textures()
        np.testing.assert_array_equal(importer.texture_words[13:15,9:11],[[31,31<<5],[31<<10,32767]])
        self.assertEqual(np.count_nonzero(importer.texture_words),4)
        struct.pack_into('<H',data,28,3)
        with self.assertRaisesRegex(ValueError,'texture upload'):importer.load_textures(bytes(data))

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

    def test_field_wait_can_interrupt_a_transition_without_waiting_for_its_end(self):
        # Independent source expectations: field counter > 1 advances two
        # 30 Hz samples, then track release freezes halfway through a four-
        # sample blend. Completion-wait instead reaches its original endpoint.
        for code,expected in ((bytes.fromhex('1300010000040100010008000000'),[0,.25,.5]),
                              (bytes.fromhex('13000100000421000000'),[0,.25,.5,.75,1]),
                              (bytes.fromhex('010003000000'),[0,0,0,0,0])):
            poses=[]
            for x in (0,64):
                pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1)
                struct.pack_into('<2H',pose,12,1,1);struct.pack_into('<3h',pose,30,x,0,0);poses.append(bytes(pose))
            rig=RigAssetImporter.__new__(RigAssetImporter)
            rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
            rig.resource=0;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray()
            rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
            with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else poses):
                rig.export(Path(folder))
            animation=rig.native['animations'][0]
            times=rig.native['accessors'][animation['samplers'][0]['input']]
            position=rig.native['accessors'][animation['samplers'][1]['output']]
            positions=np.frombuffer(rig.binary,dtype='<f4',count=position['count']*3,offset=rig.native['bufferViews'][position['bufferView']]['byteOffset']).reshape(-1,3)
            np.testing.assert_allclose(positions[:,0],expected)
            clock=np.frombuffer(rig.binary,dtype='<f4',count=times['count'],offset=rig.native['bufferViews'][times['bufferView']]['byteOffset'])
            np.testing.assert_allclose(clock,np.arange(len(expected))/30)
            self.assertFalse(rig.native['extras']['animation_plans']['0']['loop'])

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
