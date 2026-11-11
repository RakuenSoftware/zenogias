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

    def styles(self,compiler):
        return [command['args']['draw_layers'] for _,command in commands(compiler) if command['type']=='sprite.style' and 'draw_layers' in command['args']]

    def test_c3_35_and_c3_36_switch_the_actors_layer_drawing(self):
        # 800b483c / 800b4848 set / clear +3c bit 08000000h on the object: the actor's draw_layers style.
        compiler=self.compile([0xbe,3,0, 0xc3,0x35, 0xbe,3,0, 0xbe,4,0, 0xc3,0x36, 0xbe,4,0, 0x8e])
        self.assertEqual(self.names(compiler),['frame.3','frame.3','frame.4','frame.4'])
        self.assertEqual(self.styles(compiler),[True,False])
        # A root on a bank that can set the bit starts unknown (an earlier drawing may have left it set), so its first
        # frame carries layers too; frames drawn after C3 36 need none.
        self.assertEqual(sorted(compiler.layered_frames['character.0']),[3,4])
        self.assertEqual(compiler.sprites['character.0'].layer_requests[:8],[(3,(group,)) for group in range(7,-1,-1)])

    def test_a_child_starts_without_the_flag_and_drops_it_at_its_end(self):
        # 80023cb4..80023ce0: a child keeps only bits 3 and 4 of its creator's +3c; 80023804 zeroes a new child's +3c.
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick']);compiler.owner_by_actor['1000']='actor.0'
        compiler.sources['character.0']=struct.pack('<2H',0,2)+bytes([0xbe,3,0,0xc3,0x35,0xbe,4,0,0x8e]);compiler.sprites['character.0']=LayeredSprite(20)
        compiler.controller('t','character.0',0,'1000',dict(color=[128]*3,scale=2,velocity=[0,0,0],subgroup_depth=True),dict(context=dict(target='3',origin='0')))
        self.assertEqual(sorted(compiler.layered_frames['character.0']),[4])
        flow=next(item for item in compiler.catalog if item['id']=='t')
        self.assertIn(False,[command['args'].get('draw_layers') for command in flow['end_commands'] if command['type']=='sprite.style'])

    def test_a_root_keeps_the_flag_after_its_drawing(self):
        # Only C3 36 (800b4848) clears the bit, and the party sprite object outlives the drawing (Billy row 11, damage 4).
        compiler=self.compile([0xc3,0x35, 0xbe,3,0, 0x8e])
        flow=next(item for item in compiler.catalog if item['id']=='t')
        self.assertEqual(self.styles(compiler),[True])
        self.assertNotIn(False,[command['args'].get('draw_layers') for command in flow['end_commands'] if command['type']=='sprite.style'])

    def test_install_names_one_layer_per_subgroup_higher_subgroups_on_top_and_nearer(self):
        import json,tempfile
        from pathlib import Path
        compiler=self.compile([0xc3,0x35, 0xbe,3,0, 0xc3,0x36, 0xbe,4,0, 0x8e])
        with tempfile.TemporaryDirectory() as folder:
            assets=compiler.install(folder)
            definition=json.loads((Path(folder)/assets['character.battle-effect.character.0']['file']).read_text())
        # Higher subgroups first: the engine draws the first layer last (on top).
        self.assertEqual([layer['depth_bias'] for layer in definition['drawing_layers']],[group/4 for group in range(7,-1,-1)])
        self.assertEqual(len(definition['frames']['3']['layers']),8)
        self.assertNotIn('layers',definition['frames']['4'])
        self.assertNotIn('layered_animations',definition)

    def test_other_render_modes_reject_the_flag(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources['character.0']=struct.pack('<2H',0x0400,2)+bytes([0xc3,0x35,0x8e])  # render mode 4
        compiler.sprites['character.0']=LayeredSprite(4)
        with self.assertRaises(ValueError):compiler.controller('t','character.0',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0')))


class CreatorDrawingOrderTests(unittest.TestCase):
    def compile(self,body,parent='1000',header=0):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        if parent is not None:compiler.owner_by_actor[parent]='actor.0'
        compiler.sources['character.0']=struct.pack('<2H',header,2)+bytes(body);compiler.sprites['character.0']=FakeSprite(20)
        compiler.controller('t','character.0',0,parent,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0')))
        return compiler

    def test_c3_3b_takes_the_creators_order_until_c3_3c(self):
        # 800b4828 / 800b4834 set / clear +3c bit 20000000h; 800253c0 then draws at the creator's (+70) entry +2e.
        compiler=self.compile([0xc3,0x3b, 0xbe,3,0, 0xc3,0x3c, 0x8e])
        found=[command['args'].get('depth_from_actor') for _,command in commands(compiler) if command['type']=='sprite.style' and 'depth_from_actor' in command['args']]
        self.assertEqual(found,['1000',''])

    def test_the_binding_ends_with_the_drawing(self):
        # 80023804 zeroes a new child's +3c, so a pooled actor must not keep its last creator's order.
        compiler=self.compile([0xc3,0x3b, 0xbe,3,0, 0x8e])
        flow=next(item for item in compiler.catalog if item['id']=='t')
        self.assertIn(dict(type='sprite.style',args=dict(actor=next(command['args']['actor'] for _,command in commands(compiler) if command['type']=='sprite.style' and 'depth_from_actor' in command['args']),depth_from_actor='')),flow['end_commands'])

    def test_a_root_has_no_creator(self):
        # Roots (80023918 / 8002406c) store 0 at +70.
        with self.assertRaisesRegex(ValueError,'root drawing'):self.compile([0xc3,0x3b, 0x8e],parent=None)

    def test_only_the_part_drawn_callback_reads_it(self):
        with self.assertRaisesRegex(ValueError,'part-drawn'):self.compile([0xc3,0x3b, 0x8e],header=0x0400)


class CreatorLineTests(unittest.TestCase):
    def test_c3_1e_draws_a_line_to_the_creator_once_a_frame_shows_it(self):
        # 800b61b0: +34 set and draw callback 800b6004 (flat line, colour +28, own position to the creator's +70).
        compiler=CreatorDrawingOrderTests().compile([0xc3,0x1e, 0xbe,0,0, 0x8e])
        found=[command for _,command in commands(compiler)]
        line=[command['args'] for command in found if command['type']=='sprite.style' and 'motion_line_to_actor' in command['args']]
        self.assertEqual(line[0]['motion_line_to_actor'],'1000')
        self.assertEqual((line[0]['motion_line_reference_height'],line[0]['motion_line_quantum']),(224,1/64))
        self.assertEqual(line[0]['color'][:3],[128/255]*3)
        self.assertEqual([command['args']['visible'] for command in found if command['type']=='actor.visible'][-2:],[False,True])
        flow=next(item for item in compiler.catalog if item['id']=='t')
        self.assertTrue(any(command['args'].get('motion_line_to_actor')=='' for command in flow['end_commands'] if command['type']=='sprite.style'))

    def test_a_root_has_no_creator_line(self):
        with self.assertRaisesRegex(ValueError,'root drawing'):CreatorDrawingOrderTests().compile([0xc3,0x1e, 0x8e],parent=None)


class PolarPlacementTests(unittest.TestCase):
    def compile(self,body):
        return CreatorDrawingOrderTests().compile(body)

    def test_c3_20_places_from_the_radius_yaw_and_roll_registers(self):
        # Citan's Deathblow row 2 orbit: ec 28 40 (radius 64 at scale 2.0), ec 2a 00, ec 21 00, then ec 2b c0 per frame.
        compiler=self.compile([0xc3,0x20, 0xec,0x28,0x40, 0xec,0x2a,0x00, 0xec,0x21,0x00, 0xec,0x2b,0xc0, 0x31, 0x8e])
        found=[(command,when) for when,command in commands(compiler) if command['type']=='actor.polar']
        self.assertEqual(found[0][0]['args'],dict(actor=found[0][0]['args']['actor'],enabled=True,steps=4096,fixed_point_one=4096,axis_scale=[1/64,-1/64,1/64]))
        flow=next(item for item in compiler.catalog if item['id']=='t')
        effects=[effect for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if 'polar' in effect.get('path',[])]
        # 800b46c0: +0c = trunc(64 * 16 * 8192 / 4096) << 8 = 64 << 13; 800b47c0: +10 += trunc(-64 * 32) << 8.
        self.assertIn(dict(op='set',path=['battle_effects','t','polar','x'],value=64<<13),effects)
        self.assertIn(dict(op='math',path=['battle_effects','t','polar','y'],operator='add',value=-64*32<<8,bits=32,signed=True),effects)
        self.assertIn(dict(type='actor.polar',args=dict(actor=found[0][0]['args']['actor'],enabled=False)),flow['end_commands'])

    def test_a_frame_with_an_unset_register_is_rejected(self):
        with self.assertRaisesRegex(ValueError,'polar'):self.compile([0xc3,0x20, 0xec,0x28,0x40, 0x31, 0x8e])

    def test_heading_rewrites_radius_and_roll(self):
        # 80022974 writes +0c and +14 from the move speed: they must be set again before the frame ends.
        with self.assertRaisesRegex(ValueError,'polar'):self.compile([0xc3,0x20, 0xec,0x28,0x40, 0xec,0x2a,0x00, 0xec,0x21,0x00, 0xec,0x0e,0x00, 0x31, 0x8e])

    def test_c3_64_scales_the_radius_and_is_rejected(self):
        with self.assertRaisesRegex(ValueError,'C3 64'):self.compile([0xc3,0x64, 0xc3,0x20, 0x8e])


class GeometryGreyTests(unittest.TestCase):
    def tints(self,mode,red=0):
        # F9 3A with its table 3 bytes past the operand: r, g, b, ticks 24, mode, weight 32 (Emeralda / char 10 row 5).
        compiler=compile_body([0xf9,0x3a,0x03,0x00,0x8e,red,0,0,24,mode,32])
        return [command['args'] for _,command in commands(compiler) if command['type']=='environment.tint']

    def test_mode_3_moves_the_stage_palette_toward_grey_in_32_levels(self):
        # 800b3cd4 ramps over ticks*2 frames; 80025d4c works on 5-bit palette fields (tests/validate_geometry_grey.py).
        self.assertEqual(self.tints(3),[dict(weight=32,ticks=48,target='grey',levels=32,packed_borrow=True)])

    def test_mode_4_stays_the_darkening_tint(self):
        self.assertEqual(self.tints(4),[dict(weight=32,ticks=48)])

    def test_mode_0_without_offsets_keeps_the_colours_on_the_same_clock(self):
        # 80025dd0 / 800a6910: the target is the colour itself (plus the zero offsets).
        self.assertEqual(self.tints(0),[dict(weight=32,ticks=48,target='own')])

    def test_colour_offsets_and_other_modes_stay_rejected(self):
        for mode,red in ((3,1),(0,1),(1,0),(2,0)):
            with self.assertRaisesRegex(ValueError,'palette transform'):self.tints(mode,red)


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


def run_effects(compiler,flow_id,randoms):
    """Apply a linear flow's effects in node order (no branches), with each random draw replaced by `randoms`."""
    import math as _math
    world={'battle_effects':compiler.world};draws=iter(randoms);styles=[]
    def get(path):
        value=world
        for part in path:value=value[part]
        return value
    def put(path,value):
        get(path[:-1])[path[-1]]=value
    def wrap(value,bits,signed):
        value=int(value)&((1<<bits)-1)
        return value-(1<<bits) if signed and value>=1<<(bits-1) else value
    flow=next(item for item in compiler.catalog if item['id']==flow_id)
    for key in sorted(flow['nodes'],key=lambda name:float(name.split('.')[0])):
        for edge in flow['nodes'][key]['transitions'][:1]:
            for effect in edge.get('effects',[]):
                op=effect['op'];path=effect['path']
                if op=='random':put(path,next(draws))
                elif op=='set':put(path,effect['value'])
                elif op=='copy':
                    value=get(effect['value_path'])*effect.get('scale',1)+effect.get('offset',0)
                    put(path,_math.floor(value) if effect.get('rounding')=='floor' else value)
                elif op=='math':
                    operand=get(effect['value_path']) if 'value_path' in effect else effect['value']
                    value={'add':lambda a,b:a+b,'sub':lambda a,b:a-b,'mul':lambda a,b:a*b,'bit_and':lambda a,b:int(a)&int(b)}[effect['operator']](get(path),operand)
                    put(path,wrap(value,effect.get('bits',32),effect.get('signed',True)))
                else:raise AssertionError(op)
            for command in edge.get('commands',[]):
                if command['type']=='sprite.style' and command.get('args_from',{}).get('scale_x_delta'):styles.append(get(command['args_from']['scale_x_delta']))
    return styles


class LiveAxisScaleTests(unittest.TestCase):
    def test_a_second_run_time_x_scale_write_adds_to_the_first(self):
        # B8 2 reserves locals 14/15; E5 0 / E5 1 draw them (x256/256 keeps the byte); C8 E9 00 twice adds
        # twice the halfword (low local 14, high local 15) to the 4096-based X scale (kernel 80021374).
        body=[0xb8,2, 0xe5,0,0, 0xe5,1,0, 0xc8,0xe9,0, 0xc8,0xe9,0, 0x8e]
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources['character.0']=struct.pack('<2H',0,2)+bytes(body);compiler.sprites['character.0']=FakeSprite(4)
        compiler.controller('t','character.0',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0')))
        # E5's maximum 0 scales by 0/256, so both locals read 0: each write adds 0. Use the stored path instead.
        flow=next(item for item in compiler.catalog if item['id']=='t')
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                edge['effects']=[effect for effect in edge.get('effects',[]) if not (effect['op']=='copy' and effect.get('rounding')=='floor')]
        # Draws: low 0x00, high 0x02 -> halfword 0x200, twice = 0x400 per write; 8192 -> 9216 -> 10240.
        steps=run_effects(compiler,'t',[0x00,0x02])
        self.assertEqual(steps,[1024/4096,1024/4096])
        self.assertEqual(compiler.world['t']['axis_scale']['0'],10240)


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
