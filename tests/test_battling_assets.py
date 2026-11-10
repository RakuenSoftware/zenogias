"""Independent synthetic Battling tables; no original game assets in fixtures."""
import struct
import unittest

from asset_pipeline import battling_assets
from asset_pipeline.battling_assets import battling_gears, decode_motion, gear_container, gear_environment_map, gear_model_file


def pack(data):
    """Store bytes in the disc's LZ container using literal groups only."""
    out = bytearray(struct.pack('<I', len(data)))
    for offset in range(0, len(data), 8):
        out += b'\0' + data[offset:offset + 8]
    return bytes(out)


class Disc:
    def __init__(self, program, rules):
        self.dirs = [-1] * 61
        self.dirs[0x30], self.dirs[0x31] = 46, 52
        self.files = {35: pack(program), 47: pack(rules), **{52 + gear: bytes([gear]) for gear in range(49)}}

    def file(self, index):
        return self.files[index]


def fixture():
    base = battling_assets.PROGRAM_BASE
    program = bytearray(battling_assets.NAME_TABLE - base + 49 * 12 + 49 * 16)
    struct.pack_into('<I', program, battling_assets.PROGRAM_ENTRY - base, 0x27bdffc0)
    names = battling_assets.NAME_TABLE - base + 49 * 12
    rules = bytearray(struct.pack('<4I', 2, 0x10, 0x20, 0x20 + 49 * 0x20)) + bytes(0x10) + bytearray(49 * 0x20)
    for gear in range(49):
        model, display = names + gear * 16, names + gear * 16 + 8
        program[model:model + 7] = b'ply_%02d\0' % gear
        program[display:display + 7] = b'GEAR%02d\0' % gear
        struct.pack_into('<3I', program, battling_assets.NAME_TABLE - base + gear * 12, gear, base + model, base + display)
        record = 0x20 + gear * 0x20
        struct.pack_into('<hhh', rules, record, 100 + gear, 320, gear * 3)
        rules[record + 6:record + 10] = bytes((0x80, 0x81, 0x82, 0x83))
        rules[record + 0xa:record + 0x18] = bytes(range(gear, gear + 14))
        rules[record + 0x18] = gear & 1 and 20
    return program, rules


class BattlingAssetTests(unittest.TestCase):
    def test_gear_catalogue_joins_program_names_with_rule_records(self):
        gears = battling_gears(Disc(*fixture()))
        self.assertEqual(len(gears), 49)
        self.assertEqual(gears[5], dict(id=5, model='ply_05', name='GEAR05', power_percent=105, unlock_threshold=15,
            computer_parameters=[0x80, 0x81, 0x82, 0x83],
            combo_damage=dict(zip(('A', 'B', 'AA', 'AB', 'BA', 'BB', 'AAA', 'AAB', 'ABA', 'ABB', 'BAA', 'BAB', 'BBA', 'BBB'), range(5, 19))),
            shot_damage=20))
        self.assertEqual(gears[4]['shot_damage'], 0)

    def test_file_ids_resolve_through_the_two_battling_directories(self):
        disc = Disc(*fixture())
        self.assertEqual(gear_model_file(disc, 0), bytes([0]))
        self.assertEqual(gear_model_file(disc, 48), bytes([48]))
        with self.assertRaisesRegex(ValueError, 'Unknown Battling Gear'):
            gear_model_file(disc, 49)
        disc.dirs[0x31] = -1
        with self.assertRaisesRegex(ValueError, 'Missing Battling directory'):
            gear_model_file(disc, 0)

    def test_unexpected_tables_are_rejected(self):
        program, rules = fixture()
        struct.pack_into('<I', program, battling_assets.PROGRAM_ENTRY - battling_assets.PROGRAM_BASE, 0)
        with self.assertRaisesRegex(ValueError, 'expected Battling program'):
            battling_gears(Disc(program, rules))
        program, rules = fixture()
        short = bytearray(rules + bytes(0x20))
        struct.pack_into('<I', short, 12, len(short))
        with self.assertRaisesRegex(ValueError, 'rule file layout'):
            battling_gears(Disc(program, short))
        struct.pack_into('<I', program, battling_assets.NAME_TABLE - battling_assets.PROGRAM_BASE + 12, 7)
        with self.assertRaisesRegex(ValueError, 'out of order'):
            battling_gears(Disc(program, rules))

    def test_motion_tracks_accumulate_short_repeated_and_wide_deltas(self):
        # Five frames, no constants, one rotation-X track of bone 2: +3, repeat it twice more, -130 (14-bit), -1.
        stream = bytes((0x03, 0x82, 0xc0 | (-130 & 0x3f), (-130 >> 6) & 0xff, 0x7f))
        motion = struct.pack('<4h', 6, 0, 1, 1) + struct.pack('<BBh', 0x86, 1, -40) + struct.pack('<BBH', 3, 2, 16) + stream
        frames, constants, tracks, end = decode_motion(bytes(4) + motion, 4)
        self.assertEqual((frames, end), (6, 4 + len(motion)))
        self.assertEqual(constants, {(1, 'translation_x'): -40})
        self.assertEqual(tracks, {(2, 'rotation_x'): (3, 6, 9, 12, -118, -119)})
        with self.assertRaisesRegex(ValueError, 'Unknown Battling motion channel'):
            decode_motion(struct.pack('<4h', 1, 0, 0, 1) + struct.pack('<BBH', 9, 0, 12) + b'\0', 0)
        with self.assertRaisesRegex(ValueError, 'Truncated Battling motion track'):
            decode_motion(struct.pack('<4h', 2, 0, 0, 1) + struct.pack('<BBH', 3, 0, 12) + b'\x01', 0)

    def test_environment_map_scale_follows_the_screen_matrix_and_root_scale(self):
        # 320x218 fight screen: x = 4096 * 218 / 320, y = (218 << 12) / 240 * 218 / 320, halved by the shift of 1.
        mapping = gear_environment_map(0x1000)
        self.assertEqual((mapping['shift'], mapping['offset'], mapping['aspect']), ([1, 1], [64, 64], [2790, 2534]))
        self.assertEqual(mapping['texels_per_normal'], [1395.0, 1267.0])
        self.assertEqual(gear_environment_map(0x800, (640, 218))['texels_per_normal'], [2790 / 4, 1267 / 4])
        with self.assertRaisesRegex(ValueError, 'environment-map parameters'):
            gear_environment_map(0)

    def test_gear_container_types_its_skeleton_and_motion_slots(self):
        bones = struct.pack('<I', 1) + struct.pack('<8h', -1, 0, 0, 0x400, 0, 1, 2, 3)
        models = struct.pack('<I', 1)
        channels = b''.join(struct.pack('<BBh', 0x80 | channel, 0, channel) for channel in range(3, 8))
        motion = struct.pack('<4h', 2, 0, 5, 1) + channels + struct.pack('<BBH', 8, 0, 32) + bytes((5, 0x80))
        header = 0x28
        at = dict(bones=header, models=header + len(bones))
        at['motions'] = at['models'] + len(models)
        at['motion'] = at['motions'] + 4 + 48 * 4
        at['slots'] = at['motion'] + len(motion)
        at['combos'] = at['slots'] + 96
        at['tail'] = at['combos'] + 60
        data = struct.pack('<10I', at['bones'], at['models'], at['motions'], at['tail'], at['tail'], at['slots'], at['combos'], 0, at['tail'], 0)
        data += bones + models + struct.pack('<I48I', 48, *[at['motion']] * 48) + motion + struct.pack('<48H', *range(48)) + bytes(range(60)) + bytes(4)
        gear = gear_container(data)
        self.assertEqual(gear['bones'], [dict(parent=-1, model_block=0, rotation=[0, 0x400, 0], translation=[1, 2, 3])])
        self.assertEqual(gear['motion_slots'], [0] * 48)
        self.assertEqual(gear['motions'][47]['tracks'], {(0, 'translation_z'): (5, 10)})
        self.assertEqual(gear['motions'][0]['constants'][(0, 'rotation_y')], 4)
        self.assertEqual(gear['combos'][1], (4, 5, 6, 7))
        self.assertEqual(gear['motion_slot_words'][5], 5)
        with self.assertRaisesRegex(ValueError, 'six channels of every bone'):
            track = struct.pack('<BBH', 8, 0, 32)
            gear_container(data.replace(struct.pack('<4h', 2, 0, 5, 1) + channels + track, struct.pack('<4h', 2, 0, 4, 1) + channels[:16] + track + bytes(4)))


if __name__ == '__main__':
    unittest.main()
