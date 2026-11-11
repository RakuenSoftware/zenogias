import math
import struct
import unittest
from types import SimpleNamespace

from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline import model_fragments


def record(**changes):
    value=dict(animation=0,auxiliary_bundle=False,scale=256,bone=0,offset=[0,0,0],flags=0,placement=0,absolute_yaw=False,yaw=0)
    value.update(changes);return value


def compiler(body):
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[None]=struct.pack('<4H',1,4,0,2)+bytes.fromhex(body)
    compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
    return compiler


class GearEffectRecipientTests(unittest.TestCase):
    def test_recipient_loop_compiles_against_the_live_recipient(self):
        # 800c1a2c: f8 kind 7 walks the action's recipient list; the root starts on the first recipient.
        effects=compiler('a700 f8feff07 8e')
        effects.compile('gear.effect',dict(actor='3',record=record(),context=dict(origin='3',target='0',damage_type=0)),SimpleNamespace(scale=1,model_yaw=math.pi))
        root=effects.catalog[0]
        self.assertIn(dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target']),root['enter'])
        loops=[edge for node in root['nodes'].values() for edge in node['transitions'] if edge.get('when',{}).get('path')==['battle','attack_next_target']]
        self.assertEqual(len(loops),1)
        self.assertIn('gear.effect',effects.dynamic_controllers)

    def test_a_fixed_recipient_drawing_stays_static(self):
        effects=compiler('a700 8e')
        effects.compile('gear.effect',dict(actor='3',record=record(),context=dict(origin='3',target='0',damage_type=0)),SimpleNamespace(scale=1,model_yaw=math.pi))
        self.assertNotIn(dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target']),effects.catalog[0]['enter'])

    def test_an_event_drawing_keeps_rejecting_the_loop(self):
        effects=compiler('a700 f8feff07 8e')
        with self.assertRaisesRegex(ValueError,'actual action mask'):
            effects.compile('gear.effect',dict(actor='3',record=record(),context=dict(origin='3',target='0',cinematic_without_damage_display=True)),SimpleNamespace(scale=1,model_yaw=math.pi))

    def test_record_heading(self):
        # 800ae5d8: absolute -> record +0e; relative -> the Gear's +56 + 400h + record +0e.
        effects=compiler('8e')
        effects.compile('absolute',dict(actor='3',record=record(absolute_yaw=True,yaw=1024),context=dict(origin='3',target='0',damage_type=0)),SimpleNamespace(scale=1,model_yaw=math.pi))
        face=[command for command in effects.catalog[0]['enter_commands'] if command['type']=='actor.face']
        self.assertEqual(len(face),1);self.assertAlmostEqual(face[0]['args']['radians'],math.pi/2)
        effects=compiler('8e')
        effects.compile('relative',dict(actor='3',record=record(yaw=-512),context=dict(origin='3',target='0',damage_type=0)),SimpleNamespace(scale=1,model_yaw=math.pi))
        commands=effects.catalog[0]['enter_commands']
        self.assertEqual(commands[0],dict(type='actor.attach',args=dict(actor=effects.catalog[0]['enter_commands'][0]['args']['actor'],target='3',follow=False,inherit_heading=True,axes=[])))
        self.assertEqual(commands[1]['type'],'actor.turn');self.assertAlmostEqual(commands[1]['args']['radians'],math.pi+(0x400-512)*math.tau/4096)
        self.assertEqual(commands[2]['args']['node'],'Gear')


class RecipientBoneTests(unittest.TestCase):
    def test_a_recipient_bone_past_its_node_table_takes_the_owner_node(self):
        # 800ae41c reads the recipient's node model+2c+bone*7ch without a bound (placement bit 80h); documented
        # assumption: the owner's same node, placed at the recipient, recorded on the compiler.
        effects=compiler('8e');effects.rig_nodes={'0':51,'3':78}
        effects.compile('gear.effect',dict(actor='3',record=record(bone=66,placement=128),context=dict(origin='3',target='0',damage_type=0)),SimpleNamespace(scale=1,model_yaw=math.pi))
        transitions=effects.catalog[0]['nodes']['placement']['transitions']
        self.assertEqual(len(transitions),1)
        placed=transitions[0]['commands'][0]['args']
        self.assertEqual((placed['target'],placed['node'],placed['position_actor']),('3','Bone65','0'))
        self.assertEqual(effects.assumed_recipient_bones,{('gear.effect',66,'0',51)})

    def test_a_recipient_bone_inside_its_table_attaches_to_it(self):
        effects=compiler('8e');effects.rig_nodes={'0':51,'3':78}
        effects.compile('gear.effect',dict(actor='3',record=record(bone=51,placement=128),context=dict(origin='3',target='0',damage_type=0)),SimpleNamespace(scale=1,model_yaw=math.pi))
        mounted=effects.catalog[0]['nodes']['placement']['transitions'][0]['commands'][0]['args']
        self.assertEqual((mounted['target'],mounted['node']),('0','Bone50'))
        self.assertEqual(effects.assumed_recipient_bones,set())


class ModelFragmentTests(unittest.TestCase):
    @staticmethod
    def executable():
        load=0x80010000;image=bytearray(0x80060000-load)
        def put(address,values):struct.pack_into(f'<{len(values)}h',image,address-load,*values)
        put(model_fragments.ROTATION_TABLE,[value for angle in range(4096) for value in (round(math.sin(angle*math.tau/4096)*4096),round(math.cos(angle*math.tau/4096)*4096))])
        put(model_fragments.ARCTANGENT_TABLE,[round(math.atan(index/1024)*4096/math.tau) for index in range(1025)])
        put(model_fragments.ROOT_TABLE,[round(math.sqrt(index+64)*(1<<12)/8) for index in range(192)])
        header=bytearray(2048);struct.pack_into('<I',header,24,load)
        return bytes(header+image)

    def test_arctangent_quadrants(self):
        fixed=model_fragments.FixedMath(self.executable())
        self.assertEqual([fixed.arctangent(y,x) for x,y in ((1,0),(0,1),(-1,0),(0,-1),(0,0))],[0,1024,2048,-1024,0])

    def test_launch_row_mirrors_z(self):
        # RotMatrix(0, ratan2(z, x), ratan2(y, |xz|)) applied to (1, 0, 0): x and y point outward, z inward.
        fixed=model_fragments.FixedMath(self.executable())
        x,y,z=fixed.launch_row([10,0,10])
        self.assertGreater(x,0);self.assertEqual(y,0);self.assertLess(z,0)

    def test_centres_round_toward_zero(self):
        # One flat quad (mode 2ch, unlit) and one Gouraud triangle (mode 30h).
        vertices=[(0,0,0),(5,0,0),(0,-7,0),(5,-7,1)]
        tmd=bytearray(struct.pack('<3I',0x41,0,1)+struct.pack('<6Ii',28,len(vertices),0,0,28+8*len(vertices),2,0))
        for vertex in vertices:tmd+=struct.pack('<3hH',*vertex,0)
        tmd+=struct.pack('<4B',9,7,1,0x2c)+bytes(20)+struct.pack('<4H',0,1,2,3)
        tmd+=struct.pack('<4B',6,5,1,0x30)+bytes(12)+struct.pack('<3H',0,1,2)+bytes(2)
        self.assertEqual(model_fragments.fragment_centres(bytes(tmd)),[[2,-3,0],[1,-2,0]])

    def test_record_and_draw_tables(self):
        record=model_fragments.fragment_record(bytes.fromhex('0a003c64160f'),0)
        self.assertEqual(record,dict(gravity=0x140,speed=0x3c<<13,speed_range=0x64<<13,spin_range=0x160,lifetime=60))
        speeds,spins=model_fragments.random_tables(record)
        self.assertEqual(speeds[0],0x3c<<13);self.assertEqual(speeds[255],(0x3c<<13)+((255*(0x64<<13))>>8))
        self.assertEqual(spins[1],1);self.assertEqual(spins[255],175)


if __name__=='__main__':unittest.main()
