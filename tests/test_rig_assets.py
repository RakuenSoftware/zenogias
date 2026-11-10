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

    def test_default_animations_the_rig_lacks_are_left_out_but_requests_stay_strict(self):
        # Rigs 51 and 68 carry animations 0..2 only; the default set (0,2,3) must not ask for 3.
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,1,1)
        def export(optional):
            rig=RigAssetImporter.__new__(RigAssetImporter)
            rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
            rig.resource=51;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,2,3);rig.optional_animation_ids=optional;rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30
            rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
            with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',b'\0\0',b'\0\0',b'\0\0'] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
            return rig.native['extras']['animation_plans']
        self.assertEqual(sorted(export(frozenset({2,3}))),['0','2'])
        with self.assertRaisesRegex(ValueError,'Missing field Gear animation 3'):export(frozenset())

    def test_relative_one_tick_tracks_in_a_jump_loop_become_constant_spins(self):
        # Rig 10 animation 1 shape: 0a 0c 08, one relative one-tick track per bone (own group), wait, jump back.
        track=lambda bone,group,target:bytes((0x1d,bone,0x60,0,group,0))+struct.pack('<7h',0,0,0,*target,1)
        body=track(2,0,(0,-300,0))+track(3,1,(0,0,300))
        code=bytes.fromhex('0a00 0c00 0800')+body+bytes.fromhex('2100 3200')+struct.pack('<h',-(len(body)+2))+bytes.fromhex('7777')
        rig=RigAssetImporter.__new__(RigAssetImporter);rig.ANIMATION_RATE=30;rig.PRESENTATION_RATE=30
        tracks=rig.spin_loop(code,4)
        self.assertEqual([track['node'] for track in tracks],['Bone1','Bone2'])
        self.assertTrue(all(track['continue'] and track['steps']==1 and track['end']==[0.0,0.0,0.0] for track in tracks))
        np.testing.assert_allclose(tracks[0]['start'],[0,-300*2*np.pi/4096,0])
        np.testing.assert_allclose(tracks[1]['start'],[0,0,-300*2*np.pi/4096])
        self.assertIsNone(rig.spin_loop(code.replace(bytes.fromhex('2100'),bytes.fromhex('2105')),4))
        self.assertIsNone(rig.spin_loop(bytes.fromhex('0a00')+track(2,0,(0,-300,0))[:-2]+struct.pack('<H',2)+bytes.fromhex('2100 3200')+struct.pack('<h',-22),4))

    def test_repeating_transition_plays_once_then_cycles_from_its_first_step(self):
        # Rig 35 animation 7 (field 505): 13 with repeat 1 over 2 ticks, then a wait that never ends.
        pose=bytearray(36);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,1,1)
        def plans(code):
            rig=RigAssetImporter.__new__(RigAssetImporter)
            rig.data1=[b'',b'',struct.pack('<2h',-1,-1)];rig.data2=[b'animation',b'']
            rig.resource=35;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30
            rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
            with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[])),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
            return rig.native['extras']['animation_plans']['0'],{item['name']:item for item in rig.native['animations']}
        plan,animations=plans(bytes.fromhex('4800 1300 0000 0102 2100 0000'))
        self.assertEqual(plan,dict(clips=['0_0','0_1'],loop=True))
        with self.assertRaisesRegex(ValueError,'transition mode'):plans(bytes.fromhex('1300 0000 0102 0100 0500 0000'))

    @staticmethod
    def export_program(code,*,links=((-1,-1),),pose=None,blocks=0,resource=4):
        """Export one synthetic program (animation 0) over `links`; returns the importer."""
        if pose is None:
            pose=bytearray(24+12*len(links));struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,len(links),len(links))
        rig=RigAssetImporter.__new__(RigAssetImporter)
        rig.data1=[b'',b'',b''.join(struct.pack('<2h',*link) for link in links)];rig.data2=[b'animation',b'']
        rig.resource=resource;rig.scale=1;rig.model_yaw=0;rig.poses_only=False;rig.animation_ids=(0,);rig.textures={};rig.binary=bytearray();rig.PRESENTATION_RATE=30;rig.ANIMATION_RATE=30
        rig.native=dict(nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[],accessors=[],bufferViews=[])
        with tempfile.TemporaryDirectory() as folder,patch.object(rig,'load_textures'),patch.object(rig,'model',return_value=dict(blocks=[dict(groups=[])]*blocks)),patch.object(rig,'parts',side_effect=lambda data:[b'poses',code] if data==b'animation' else [bytes(pose)]):rig.export(Path(folder))
        return rig

    @staticmethod
    def channel(rig,clip,node,path):
        animation=next(item for item in rig.native['animations'] if item['name']==clip)
        index=next(index for index,item in enumerate(rig.native['nodes']) if item.get('name')==node)
        channel=next(channel for channel in animation['channels'] if channel['target']==dict(node=index,path=path))
        accessor=rig.native['accessors'][animation['samplers'][channel['sampler']]['output']]
        view=rig.native['bufferViews'][accessor['bufferView']]
        width=dict(SCALAR=1,VEC3=3,VEC4=4)[accessor['type']]
        return np.frombuffer(rig.binary,dtype='<f4',count=accessor['count']*width,offset=view['byteOffset']).reshape(-1,width)

    def test_bone_scale_writes_and_tracks_grow_then_loop(self):
        # Rig 57 animation 7 shape: OP1E 1, OP62 mode 2 collapses bone 1, then a scale track grows it over
        # 4 ticks (group 3), a wait on that group, and a repeating 2-tick track loops at the program end.
        # 801dc848 scales the bone's own mesh (Scale0, between Bone0 and Part0) and its child's offset only.
        links=((0,-1),(-1,0))
        pose=bytearray(48);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,2,2);struct.pack_into('<3h',pose,42,64,128,-64)
        track=lambda start,target,ticks,repeat:bytes.fromhex('1d01')+bytes((2,0,3,repeat))+struct.pack('<7h',*(start,)*3,*(target,)*3,ticks)
        code=bytes.fromhex('1e01 6202 0100')+struct.pack('<3h',1,1,1)+track(1,4096,4,0)+bytes.fromhex('2103')+track(4000,4096,2,1)+bytes.fromhex('0000')
        rig=self.export_program(code,links=links,pose=pose,blocks=1)
        self.assertEqual(rig.native['extras']['animation_plans']['0'],dict(clips=['0_0','0_1'],loop=True))
        nodes=rig.native['nodes'];scale=next(index for index,node in enumerate(nodes) if node.get('name')=='Scale0')
        self.assertIn(scale,nodes[1]['children']);self.assertEqual([nodes[index]['name'] for index in nodes[scale]['children']],['Part0'])
        np.testing.assert_allclose(self.channel(rig,'0_0','Scale0','scale')[:,0]*4096,[1,1024.75,2048.5,3072.25,4096],atol=.01)
        np.testing.assert_allclose(self.channel(rig,'0_1','Scale0','scale')[:,0]*4096,[4000,4048,4096],atol=.01)
        self.assertFalse(any(channel['target']==dict(node=1,path='scale') for item in rig.native['animations'] for channel in item['channels']))
        np.testing.assert_allclose(self.channel(rig,'0_0','Bone1','translation')[:,1],[-2*value/4096 for value in (1,1024.75,2048.5,3072.25,4096)],atol=1e-6)
        for program,message in ((bytes.fromhex('1e01 6202 0100')+struct.pack('<3h',1,1,1)+bytes.fromhex('1e00 0000'),'hides that scale'),(bytes.fromhex('6202 0100')+struct.pack('<3h',1,1,1)+bytes.fromhex('0000'),'refresh mode 1'),
                                (bytes.fromhex('1e02 0000'),'matrix refresh'),(bytes.fromhex('6200 0900')+struct.pack('<3h',1,1,1)+bytes.fromhex('0000'),'outside the rig'),(bytes.fromhex('6261 0000')+struct.pack('<3h',1,1,1)+bytes.fromhex('0000'),'root write mode'),(bytes.fromhex('1e01')+track(1,4096,4,1)+bytes.fromhex('2103 0000'),'never ends')):
            with self.assertRaisesRegex(ValueError,message):self.export_program(program,links=links,pose=pose,blocks=1)

    def test_refresh_mode_zero_after_every_scale_is_whole_again(self):
        # Rig 48 animation 6 (field 247): scale tracks grow bones to 4096, a wait on the last, then OP1E 0.
        track=lambda group,start,ticks:bytes.fromhex('1d01')+bytes((2,0,group,0))+struct.pack('<7h',*(start,)*3,*(4096,)*3,ticks)
        rig=self.export_program(bytes.fromhex('1e01')+track(10,1,8)+bytes.fromhex('0100 0600')+track(11,1024,8)+bytes.fromhex('210b 1e00 0000'),links=((0,-1),),blocks=1)
        self.assertEqual(rig.native['extras']['animation_plans']['0'],dict(clips=['0_0','0_1'],loop=False))
        np.testing.assert_allclose(self.channel(rig,'0_1','Scale0','scale')[[0,-1],0]*4096,[1024,4096],atol=.01)
        with self.assertRaisesRegex(ValueError,'hides that scale'):self.export_program(bytes.fromhex('1e01')+track(10,1,8)+bytes.fromhex('1e00 0000'),links=((0,-1),),blocks=1)

    def test_absolute_bone_tracks_in_a_jump_loop_bake_into_a_looping_clip(self):
        # Rig 15 animation 6 (field 184): absolute 15-tick rotations, each followed by a wait of 11 updates
        # (case 1 passes when its counter exceeds the operand), on two bones, in a backward jump loop.
        track=lambda bone,group,start,target:bytes((0x1d,bone,0,0,group,0))+struct.pack('<7h',0,start,0,0,target,0,15)
        body=track(1,0,-512,-1536)+bytes.fromhex('0100 0a00')+track(1,0,-1536,-512)+bytes.fromhex('0100 0a00')
        code=bytes.fromhex('0a00')+body+bytes.fromhex('3200')+struct.pack('<h',-len(body))+bytes.fromhex('0000')
        rig=self.export_program(code,links=((-1,-1),))
        plan=rig.native['extras']['animation_plans']['0']
        # The first pass leads in (its own two clips); the second pass is the period.
        self.assertTrue(plan['loop']);self.assertEqual(len(plan['clips']),3)
        rotation=self.channel(rig,plan['clips'][-1],'Bone0','rotation')
        self.assertEqual(len(rotation),23)
        # y = -512 at the period start; 801de728 truncates delta*elapsed/ticks: -512 + (-1024*11)//15 toward zero.
        angle=lambda q:2*np.arctan2(q[1],q[3])*4096/(2*np.pi)
        self.assertAlmostEqual(angle(rotation[0]),-512,places=2)
        self.assertAlmostEqual(angle(rotation[11]),-512-750,places=2)
        with self.assertRaisesRegex(ValueError,'does not return'):self.export_program(bytes.fromhex('0a00 6220 0100')+struct.pack('<3h',0,8,0)+bytes.fromhex('0100 0000 3200')+struct.pack('<h',-14)+bytes.fromhex('0000'),links=((-1,-1),))

    def test_live_pose_tracks_at_the_program_start_become_relative_node_tracks(self):
        # Rig 30 animation 7 (40h: start absolute, target live + offset) and rig 19 animation 6 (61h on a
        # translation: from the live position to live + offset), both before any time passes.
        track=lambda bone,selector,target,ticks:bytes((0x1d,bone,selector,0,0,0))+struct.pack('<7h',0,0,0,*target,ticks)
        rig=self.export_program(bytes.fromhex('0a00 0c00')+track(1,0x40,(0,-360,0),45)+bytes.fromhex('4800 0000'))
        tracks=rig.native['extras']['animation_plans']['0']['node_tracks']
        self.assertEqual(len(tracks),1);track0=tracks[0]
        self.assertEqual((track0['node'],track0['channel'],track0['curve'],track0['steps'],track0['relative_start'],track0['relative_end'],track0['continue']),('Bone0','rotation','linear',45,False,True,False))
        np.testing.assert_allclose(track0['end'],[0,-360*2*np.pi/4096,0])
        rig=self.export_program(bytes.fromhex('0a00 0800')+track(1,0x61,(0,-10000,0),80)+bytes.fromhex('0000'))
        track0=rig.native['extras']['animation_plans']['0']['node_tracks'][0]
        self.assertEqual((track0['channel'],track0['relative_start'],track0['relative_end'],track0['quantum']),('position',True,True,1/64))
        np.testing.assert_allclose(track0['end'],[0,10000/64,0])
        with self.assertRaisesRegex(ValueError,'procedural Gear bone track'):self.export_program(bytes.fromhex('0100 0200')+track(1,0x40,(0,-360,0),45)+bytes.fromhex('0000'))

    def test_live_scale_track_drives_the_mesh_and_the_child_offsets(self):
        # Rig 44 animation 9 (field 491): OP1E 1, show, a 22h scale track from live + 1 to 4096 over 15 updates,
        # and a wait on its group: a Scale node track and a position track for the child that follows it.
        links=((0,-1),(1,0))
        pose=bytearray(48);struct.pack_into('<4H',pose,0,1,1,0,1);struct.pack_into('<2H',pose,12,2,2);struct.pack_into('<3h',pose,42,640,0,0)
        code=bytes.fromhex('1e01 2301 0100 1d01 2200 0b00')+struct.pack('<7h',1,1,1,4096,4096,4096,15)+bytes.fromhex('210b 0000')
        rig=self.export_program(code,links=links,pose=pose,blocks=2)
        plan=rig.native['extras']['animation_plans']['0']
        self.assertEqual(len(self.channel(rig,plan['clips'][0],'Bone0','rotation')),16)
        scale,child=plan['node_tracks']
        self.assertEqual((scale['node'],scale['channel'],scale['relative_start'],scale['relative_end'],scale['steps']),('Scale0','scale',True,False,15))
        np.testing.assert_allclose(scale['start'],[1/4096]*3);np.testing.assert_allclose(scale['end'],[1,1,1])
        self.assertEqual((child['node'],child['channel'],child['relative_start']),('Bone1','position',True))
        np.testing.assert_allclose(child['start'],[10/4096,0,0]);np.testing.assert_allclose(child['end'],[10,0,0])
        with self.assertRaisesRegex(ValueError,'refresh mode 1'):self.export_program(code[2:],links=links,pose=pose,blocks=2)

    def test_accelerated_spin_up_keeps_the_rate_the_jump_loop_reissues(self):
        # Rig 10 animation 4 (field 269): mode-2 60h tracks accelerate by -1 per update for 300 updates, a wait,
        # then the one-tick -300 loop of animations 1..3.
        accelerate=lambda bone,group,change:bytes((0x1d,bone,0x60,2,group,0))+struct.pack('<7h',0,0,0,*change,300)
        step=lambda bone,group,offset:bytes((0x1d,bone,0x60,0,group,0))+struct.pack('<7h',0,0,0,*offset,1)
        body=step(2,0,(0,-300,0))+step(3,1,(0,0,300))
        code=bytes.fromhex('0a00 0c00 0800')+accelerate(2,0,(0,-1,0))+accelerate(3,1,(0,0,1))+bytes.fromhex('2100')+body+bytes.fromhex('2100 3200')+struct.pack('<h',-(len(body)+2))+bytes.fromhex('0000')
        rig=RigAssetImporter.__new__(RigAssetImporter);rig.ANIMATION_RATE=30;rig.PRESENTATION_RATE=30
        base=np.zeros((4,3),dtype=np.int32)
        tracks=rig.spin_up(code,4,base)
        self.assertEqual([(track['node'],track['curve'],track['steps'],track['continue'],track['relative_start'],track['relative_end']) for track in tracks],[('Bone1','accelerate',300,True,True,True),('Bone2','accelerate',300,True,True,True)])
        np.testing.assert_allclose(tracks[0]['end'],[0,-2*np.pi/4096,0])
        self.assertIsNone(rig.spin_up(code.replace(step(3,1,(0,0,300)),step(3,1,(0,0,299))),4,base))
        base[2]=(0,5,0);self.assertIsNone(rig.spin_up(code,4,base))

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
