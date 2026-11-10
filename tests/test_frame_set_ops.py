import struct
import unittest

from asset_pipeline.battle_effects import BattleEffectCompiler


class FakeSprite:
    def __init__(self,count):
        self.images={};self.frame_count=count;self.frame_aliases=()

    def frame(self,number):
        if number not in self.images:self.images[number]=('image',number)
        return self.images[number]


def drawn(body,bank='character.0',parent=None):
    """Compile one mode-0 program and return the frame animations it draws, in order."""
    compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
    compiler.sources[bank]=struct.pack('<2H',0,2)+bytes(body)  # pc = header+2+relative
    compiler.sprites[bank]=FakeSprite(20);compiler.primary_sprites[0]=FakeSprite(30)
    compiler.controller('t',bank,0,parent,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0')))
    names=[]
    for flow in compiler.catalog:
        for key in sorted(flow['nodes'],key=lambda name:float(name.split('.')[0])):
            for edge in flow['nodes'][key]['transitions']:
                names+=[command['args']['name'] for command in edge.get('commands',[]) if command['type']=='actor.animation']
    return names,compiler


class FrameSetTests(unittest.TestCase):
    def test_op_90_toggles_the_party_attack_drawing_to_its_primary_set_and_back(self):
        names,compiler=drawn([0xbe,3,0, 0x90, 0xbe,3,0, 0x90, 0xbe,4,0, 0x8e])
        self.assertEqual(names,['frame.3','frame.515','frame.4'])
        self.assertEqual(compiler.sprites['character.0'].images[515],('image',3))

    def test_c3_68_returns_a_root_to_its_alternate_set_and_c3_69_keeps_the_current(self):
        names,_=drawn([0x90, 0xc3,0x69, 0xbe,2,0, 0xc3,0x68, 0xbe,2,0, 0x8e])
        self.assertEqual(names,['frame.514','frame.2'])

    def test_other_banks_reject_op_90(self):
        with self.assertRaises(ValueError):drawn([0x90, 0x8e],bank='enemy.1.0')


if __name__=='__main__':unittest.main()
