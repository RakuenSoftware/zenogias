"""Synthetic nested-effect conversion contracts; no retail scripts or images."""
import struct
from types import SimpleNamespace
import unittest
from asset_pipeline.battle_effects import BattleEffectCompiler


class BattleEffectsTests(unittest.TestCase):
    def test_bounded_child_loop_becomes_three_independent_native_flows(self):
        # Parent repeats a child spawn three times; the child shows frame1.
        data=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b402 e00700 31 e4fcff 8e')+struct.pack('<3H',0x500,4,0)+bytes.fromhex('be0100 8e')
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=data
        frames=[]
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:frames.append(number))
        root=compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(len(compiler.catalog),4)
        self.assertEqual(len(compiler.actors),4)
        self.assertEqual(frames,[1,1,1])
        self.assertEqual(root['request'],['battle_effects','effect','requested'])
        for flow in compiler.catalog:
            self.assertEqual(flow['enter'][-1],dict(op='add',path=['presentation','effects_active'],value=1))
            self.assertEqual(flow['on_end'][-1],dict(op='add',path=['presentation','effects_active'],value=-1))
            self.assertTrue(any(edge.get('end')=='complete' for node in flow['nodes'].values() for edge in node['transitions']))
        compiler.roots=['effect']
        compiler.link_timelines()
        self.assertEqual(len(compiler.catalog),1)
        commands=[command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertEqual(sum(command['type']=='actor.animation' for command in commands),3)
        self.assertFalse(any(command['type'].startswith('compiler.') for command in commands))

    def test_untextured_square_uses_its_authored_size_and_direct_color(self):
        data=struct.pack('<3H',0x4100,4,0)+bytes.fromhex('bf0a f1ff8000 be0000 8e')
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=data
        compiler.controller('square',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(compiler.actors[0]['effect_asset'],'battle-effect.solid')
        commands=[command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertIn(dict(type='sprite.style',args=dict(actor='1000',scale=10)),commands)
        self.assertIn(dict(type='sprite.style',args=dict(actor='1000',color=[1,128/255,0,1])),commands)
        self.assertIn(dict(type='actor.visible',args=dict(actor='1000',visible=True)),commands)
        self.assertEqual(compiler.sprites['solid'].images[0][0].getpixel((0,0)),(255,255,255,255))

    def test_unknown_effect_instruction_cannot_be_silently_skipped(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('ff 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        with self.assertRaisesRegex(ValueError,'opcode ff'):
            compiler.controller('unknown',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
