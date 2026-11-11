"""On-foot party attack effect ops: kernel 8c, ec 61 (retail citations in battle_effects)."""
import struct
import unittest

from asset_pipeline.battle_effects import BattleEffectCompiler
from tests.test_frame_set_ops import FakeSprite


def compile_body(body,bank='character.0',root_scale=None,context=None):
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[bank]=struct.pack('<2H',0,2)+bytes(body)
    compiler.sprites[bank]=FakeSprite(20);compiler.primary_sprites[0]=FakeSprite(30)
    compiler.controller('t',bank,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),context or dict(context=dict(target='3',origin='0')),root_scale=root_scale)
    return compiler


def commands(compiler,flow='t'):
    flow=next(item for item in compiler.catalog if item['id']==flow)
    return [(edge.get('when'),command) for key in sorted(flow['nodes'],key=lambda name:float(name.split('.')[0])) for edge in flow['nodes'][key]['transitions'] for command in edge.get('commands',[])]


class TargetFacingTests(unittest.TestCase):
    def test_8c_turns_the_object_toward_its_target_only(self):
        found=[command for _,command in commands(compile_body([0x8c,0x8e])) if command['type']=='actor.face_actor']
        self.assertEqual(len(found),1)
        self.assertEqual(found[0]['args']['target'],'3')
        self.assertNotEqual(found[0]['args']['actor'],'3')

    def test_8c_follows_a_live_target(self):
        compiler=BattleEffectCompiler(None,{'3':{},'4':{}},clock_path=['presentation','actor_tick'])
        compiler.sources['character.0']=struct.pack('<2H',0,2)+bytes([0x8c,0x8e]);compiler.sprites['character.0']=FakeSprite(4)
        compiler.controller('t','character.0',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0'),target_path=['battle','target']))
        found=[(when['value'],command['args']['target']) for when,command in commands(compiler) if command['type']=='actor.face_actor']
        self.assertEqual(found,[('3','3'),('4','4')])


class TargetSideGoalTests(unittest.TestCase):
    def test_ec_61_is_c2_with_the_home_side_reference(self):
        # ec 61 30: 48 source units at scale 2.0 (8192/4096) = 96 units = 1.5 scene units.
        found=[command for _,command in commands(compile_body([0xec,0x61,0x30,0x8e])) if command['type'] in ('actor.motion','actor.ground','actor.offset')]
        self.assertEqual([command['type'] for command in found],['actor.ground','actor.offset','actor.motion'])
        motion=found[2]
        self.assertEqual(motion['args']['destination_offset'],[-1.5,0,0])
        self.assertTrue(motion['args']['mirror_destination_x'] and motion['args']['ballistic'])
        self.assertEqual(motion['args']['destination_from_actor'],'3')
        self.assertEqual(motion['args_from'],dict(destination_side_reference=['battle_slots','3','home']))
        self.assertEqual(found[1]['args']['offset'],dict(x=0,y=1/64,z=0))

    def test_ec_61_offset_truncates_toward_zero(self):
        # -3 * 0x1555 = -16383: 800b409c adds 0xfff before the shift, so -3, not floor's -4; the authored offset is negated.
        motion=[command for _,command in commands(compile_body([0xec,0x61,0xfd,0x8e],root_scale=0x1555/4096)) if command['type']=='actor.motion'][0]
        self.assertEqual(motion['args']['destination_offset'][0],3/64)


class FloorFlagTests(unittest.TestCase):
    def test_c3_3f_releases_the_floor_that_c3_1f_restores(self):
        found=[command['args'] for _,command in commands(compile_body([0xc3,0x3f,0xc3,0x1f,0x8e])) if command['type']=='actor.physics']
        self.assertEqual([args.get('ground') for args in found],[False,True])


class LayeredSprite:
    """A part-composed bank: frame n is an n x 1 picture whose layer for subgroup g is a g+1 wide picture."""
    def __init__(self,count):
        self.images={};self.frame_count=count;self.frame_aliases=();self.layer_requests=[]

    def frame(self,number):
        from PIL import Image
        if number not in self.images:self.images[number]=(Image.new('RGBA',(max(1,number),1)),dict(size=[max(1,number),1],offset=[0,0]))
        return self.images[number]

    def layer_frame(self,number,subgroups):
        from PIL import Image
        self.layer_requests.append((number,subgroups));return Image.new('RGBA',(subgroups[0]+1,1))


class SubgroupOrderTests(unittest.TestCase):
    def compile(self,body,parent=None):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources['character.0']=struct.pack('<2H',0,2)+bytes(body)
        compiler.sprites['character.0']=LayeredSprite(20)
        compiler.controller('t','character.0',0,parent,dict(color=[128]*3,scale=2,velocity=[0,0,0],subgroup_depth=True),dict(context=dict(target='3',origin='0')))
        return compiler

    def names(self,compiler):
        return [command['args']['name'] for _,command in commands(compiler) if command['type']=='actor.animation']

    def test_c3_35_draws_later_frames_from_their_subgroup_layers_until_c3_36(self):
        compiler=self.compile([0xbe,3,0, 0xc3,0x35, 0xbe,3,0, 0xbe,4,0, 0xc3,0x36, 0xbe,4,0, 0x8e])
        self.assertEqual(self.names(compiler),['frame.3','frame.4099','frame.4100','frame.4'])
        self.assertEqual(sorted(compiler.layered_frames['character.0']),[4099,4100])
        self.assertEqual(compiler.sprites['character.0'].layer_requests[:8],[(3,(group,)) for group in range(7,-1,-1)])

    def test_a_child_starts_without_the_flag(self):
        # 80023cb4..80023ce0: a child keeps only bits 3 and 4 of its creator's +3c.
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick']);compiler.owner_by_actor['1000']='actor.0'
        compiler.sources['character.0']=struct.pack('<2H',0,2)+bytes([0xbe,3,0,0x8e]);compiler.sprites['character.0']=LayeredSprite(20)
        compiler.controller('t','character.0',0,'1000',dict(color=[128]*3,scale=2,velocity=[0,0,0],subgroup_depth=True),dict(context=dict(target='3',origin='0')))
        self.assertEqual(self.names(compiler),['frame.3'])

    def test_install_names_one_layer_per_subgroup_higher_subgroups_on_top_and_nearer(self):
        import json,tempfile
        from pathlib import Path
        compiler=self.compile([0xc3,0x35, 0xbe,3,0, 0xc3,0x36, 0x8e])
        with tempfile.TemporaryDirectory() as folder:
            assets=compiler.install(folder)
            definition=json.loads((Path(folder)/assets['character.battle-effect.character.0']['file']).read_text())
        # Higher subgroups first: the engine draws the first layer last (on top).
        self.assertEqual([layer['depth_bias'] for layer in definition['drawing_layers']],[group/4 for group in range(7,-1,-1)])
        self.assertEqual(len(definition['frames']['4099']['layers']),8)
        self.assertNotIn('layers',definition['frames']['3'])
        self.assertEqual(definition['layered_animations'],[f'frame.4099.{direction}' for direction in range(5)])

    def test_a_root_must_clear_the_flag(self):
        with self.assertRaises(ValueError):self.compile([0xc3,0x35, 0xbe,3,0, 0x8e])

    def test_other_render_modes_reject_the_flag(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources['character.0']=struct.pack('<2H',0x0400,2)+bytes([0xc3,0x35,0x8e])  # render mode 4
        compiler.sprites['character.0']=LayeredSprite(4)
        with self.assertRaises(ValueError):compiler.controller('t','character.0',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0')))


class PrimarySetBoundTests(unittest.TestCase):
    def test_a_child_on_the_primary_set_draws_nothing_past_it_until_a_frame_in_range(self):
        # Root: op 90 (primary set, 30 frames), E0 child header 3 bytes past its operand. Child: BE 64 (bank has it, the primary set not),
        # hold 31, BE 5, end. 8001db50..8001db68: no composition past the set, so the new child shows nothing.
        body=[0x90, 0xe0,0x03,0x00, 0x8e]+[0x00,0x00,0x02,0x00]+[0xbe,64,0, 0x31, 0xbe,5,0, 0x8e]
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources['character.0']=struct.pack('<2H',0,2)+bytes(body)
        compiler.sprites['character.0']=FakeSprite(100);compiler.primary_sprites[0]=FakeSprite(30)
        compiler.controller('t','character.0',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0')))
        # The child's literal run becomes one drawing clip: nothing for BE and the hold, then primary frame 5.
        (clip,),=[list(styles.values()) for styles in compiler.frame_styles.values()]
        self.assertEqual(clip[0]['sequence'],[dict(frame=0,ticks=1),dict(frame=0,ticks=2),dict(frame=517,ticks=1)])


class CameraClimbAdditionTests(unittest.TestCase):
    def test_a6_adds_to_the_linked_camera_vertical_velocity(self):
        from asset_pipeline.battle_choreography import BattleChoreographyCompiler
        # Fei's Deathblow row 2 (character.0 at 12d0): a1 60, a6 60, wait 10, a1 00.
        program=struct.pack('<2H',0x4300,0)+bytes.fromhex('a160 a660 39 a100 3f 988e')
        _,commands=BattleChoreographyCompiler(None,animation=program).controller(0,linked_effects=True)
        climbs=[command['args'] for command in commands if command['type']=='compiler.camera_velocity']
        self.assertEqual(climbs,[dict(component='target',velocity=0xc0,ticks=10)])
        with self.assertRaises(ValueError):BattleChoreographyCompiler(None,animation=program).controller(0)


if __name__=='__main__':unittest.main()
