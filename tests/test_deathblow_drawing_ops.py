import struct
import unittest

from asset_pipeline.battle_choreography import BattleChoreographyCompiler


def camera_program(body):
    # Mode 10 (radial eye) header at 0: flags (2<<8)|4000h, then the program right after the header.
    return struct.pack('<2H',0x4200,0)+bytes(body)


class LinkedCameraControllerTests(unittest.TestCase):
    def instructions(self,data,**options):
        _,commands=BattleChoreographyCompiler(None,animation=data).controller(0,linked_effects=True,**options)
        return [command['args']['pc'] for command in commands if command['type']=='compiler.camera_instruction']

    def test_calls_returns_and_window_are_replayed_in_flow_order(self):
        # 4: cc window; 7: e2 call to 14; 10: 98 8e end; 14: cd 02 00 rotate x; 17: 85 return.
        data=camera_program([0xcc,0x00,0x00, 0xe2,0x07,0x00, 0x98,0x8e,0,0, 0xcd,0x02,0x00, 0x85])
        self.assertEqual(self.instructions(data,damage_type=0),[4,7,14,17,10])

    def test_result_branch_follows_the_drawing_result(self):
        # 4: f8 +12 kind 4 (also 7); 8: cd (not taken); 11: 98 8e; 16: ce (taken); 19: 98 8e.
        data=camera_program([0xf8,0x0c,0x00,0x04, 0xcd,0x01,0x00, 0x98,0x8e, 0,0,0, 0xce,0x01,0x00, 0x98,0x8e])
        self.assertEqual(self.instructions(data,damage_type=4),[16,19])
        self.assertEqual(self.instructions(data,damage_type=7),[16,19])
        self.assertEqual(self.instructions(data,damage_type=5),[8,11])
        inverted=bytearray(data);inverted[7]|=0x80
        self.assertEqual(self.instructions(bytes(inverted),damage_type=4),[8,11])

    def test_combo_branch_needs_its_state(self):
        data=camera_program([0xf8,0x0c,0x00,0x08, 0xcd,0x01,0x00, 0x98,0x8e, 0,0,0, 0xce,0x01,0x00, 0x98,0x8e])
        self.assertEqual(self.instructions(data,damage_type=0,combo=False),[8,11])
        self.assertEqual(self.instructions(data,damage_type=0,combo=True),[16,19])
        with self.assertRaises(ValueError):self.instructions(data,damage_type=0)

    def test_result_branch_without_a_result_is_rejected(self):
        data=camera_program([0xf8,0x08,0x00,0x00, 0x98,0x8e])
        with self.assertRaises(ValueError):self.instructions(data)

    def test_unbalanced_return_is_rejected(self):
        with self.assertRaises(ValueError):self.instructions(camera_program([0x85]),damage_type=0)


if __name__=='__main__':unittest.main()
