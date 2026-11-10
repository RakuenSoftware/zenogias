"""Independent synthetic Battling tables; no original game assets in fixtures."""
import struct
import unittest

from asset_pipeline import battling_assets
from asset_pipeline.battling_assets import battling_gears, gear_model_file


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


if __name__ == '__main__':
    unittest.main()
