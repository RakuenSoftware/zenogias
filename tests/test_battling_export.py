"""Independent synthetic Battling export data; no original game assets in fixtures."""
import json
import math
import struct
import tempfile
import unittest
from pathlib import Path

import numpy as np
from PIL import Image

from asset_pipeline import battling_assets
from asset_pipeline.battling_assets import (
    decode_event_record, decode_events, decode_parameters, decode_tim, expand_motion, gear_container, gear_images,
    glyph_table, joint_offset, nameplate_clut, program_tables, sky_colours, terrain_cell_texels, terrain_corner_table)
from asset_pipeline.battling_export import (
    ARCTANGENT_OCTANT, ARENA_PALETTES, BattlingRig, arctangent_octant, arena_palettes, distinct_motions, indexed_image, quaternions, terrain_mesh,
    tile_atlas)

BASE = battling_assets.PROGRAM_BASE


def parameter_block(lists, hidden=(), records=b''):
    """A parameter block: header, 48 list offsets, the records, the hidden list, then the lists.

    `lists` maps an animation to entries (first, last, record offset inside `records`).
    """
    block = bytearray(0x34 + 96) + records
    records_at = 0x34 + 96
    hidden_at = len(block)
    block += bytes(hidden)
    for animation, entries in lists.items():
        struct.pack_into('<h', block, 0x34 + animation * 2, len(block))
        for first, last, record in entries:
            block += struct.pack('<BBh', first, last, records_at + record)
        block += b'\xff'
    block[0:4] = bytes((7, 8, 9, 48))
    struct.pack_into('<3h', block, 4, 3, 4, 5)
    struct.pack_into('<HBB', block, 0xc, 352, len(hidden), 48)
    block[0x10:0x14] = bytes((0x60, 0x70, 0xff, 80))
    struct.pack_into('<H', block, 0x20, 0xc0)
    struct.pack_into('<I', block, 0x30, hidden_at)
    return bytes(block)


def program_image():
    """A zeroed program image holding the tables and instructions the readers look at."""
    program = bytearray(battling_assets.CORNER_UV_TABLE - BASE + 0x100)

    def put(address, data):
        program[address - BASE:address - BASE + len(data)] = data

    put(battling_assets.COMBO_TREE, bytes((1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14)) + bytes(16))
    put(battling_assets.ANIMATION_TYPES, bytes((1, 0xff, 2, 9)) + bytes((0, 0xff)) * 31)
    put(battling_assets.PROJECTILE_TYPES, struct.pack('<H6B', 0x600, 0, 45, 0x40, 1, 0x0b, 0) + struct.pack('<H6B', 0x300, 2, 25, 0xc0, 3, 0, 0) * 6)
    put(battling_assets.CORNER_UV_TABLE, bytes((0, 0, 15, 0, 0, 15, 15, 15, 15, 0, 0, 0, 15, 15, 0, 15, 0, 15, 15, 15, 0, 0, 15, 0, 15, 15, 0, 15, 15, 0, 0, 0)))
    put(battling_assets.GLYPH_TABLE, b''.join(bytes((index, index // 2, 4 + index % 5, 18)) for index in range(43)))
    put(battling_assets.GLYPH_LOOKUP, struct.pack('<2I', 0x2483ffd0, 0x2c62000a))
    put(0x8007e8d8, struct.pack('<I', 0x2c62001b))
    # Characters 0x20..0x3a: skip everything but ' ' -> 41 and '!' -> 36.
    targets = [0x8007e934] * 27
    targets[0], targets[1] = 0x8007e924, 0x8007e8fc
    put(battling_assets.GLYPH_JUMP_TABLE, struct.pack('<27I', *targets))
    put(0x8007e924, struct.pack('<2I', 0x0801fa4f, 0x34040029))
    put(0x8007e8fc, struct.pack('<2I', 0x0801fa4f, 0x34040024))
    for address, register, value in ((0x80081f10, 2, 0x10), (0x80081f1c, 2, 0x60), (0x80081f20, 3, 0x7f), (0x80081f2c, 2, 0x6010), (0x80081f38, 2, 0x7f7f),
                                     (0x80081e08, 2, 0x60), (0x80081e1c, 2, 0x7f)):
        put(address, struct.pack('<I', (0x3400 | register) << 16 | value))
    put(battling_assets.NAMEPLATE_CLUT, struct.pack('<16H', *range(0x8000, 0x8010)))
    return program


def gear_file():
    """A two-bone Gear: one flat triangle on bone 1, two motions, one CLUT upload, events."""
    bones = struct.pack('<I', 2) + struct.pack('<8h', -1, -1, 0, 0, 0, 0, 0, 0) + struct.pack('<8h', 0, 0, 0x400, 0, 0, 64, -128, 0)
    vertices = struct.pack('<12h', 0, 0, 0, 0, 0, 64, 0, 0, 0, 0, 64, 0)
    mesh = struct.pack('<BBH', 0, 0, 1) + struct.pack('<4H', 0, 1, 2, 0)
    commands = struct.pack('<I', 0x20ff8000)
    pack = bytearray(struct.pack('<4I', 1, 0, 0, 0) + bytes(0x38))
    struct.pack_into('<4H', pack, 0x10, 0, 3, 1, 1)
    struct.pack_into('<4I', pack, 0x18, 0x48, 0x48, 0x48 + len(vertices), 0x48 + len(vertices) + len(mesh))
    pack += vertices + mesh + commands

    def motion(frames, track):
        constants = [(channel, bone, 0x400 if (channel, bone) == (3, 1) else 0) for bone in range(2) for channel in range(3, 9) if (channel, bone) != (6, 1)]
        table = b''.join(struct.pack('<BBh', 0x80 | channel, bone, value) for channel, bone, value in constants)
        return struct.pack('<4h', frames, 0, 11, 1) + table + struct.pack('<BBH', 6, 1, 8 + 12 * 4) + track

    first, second = motion(3, bytes((32, 0x81))), motion(1, bytes((1,)))
    textures = struct.pack('<2I', 1, 8) + struct.pack('<I6H', 0x1101, 0, 0x1f0, 0, 0, 1, 1) + struct.pack('<H', 0x7fff)
    records = struct.pack('<4B2h', 0, 1, 1, 0, 2, 0) + bytes(2) + struct.pack('<2B', 4, 1) + struct.pack('<4B', 1, 9, 5, 6)
    parameters = parameter_block({0x13: [(2, 4, 0), (0, 0, 10)], 3: [(1, 1, 12)]}, hidden=(1,), records=records)
    images = struct.pack('<256H', *range(256)) + bytes(range(22)) * 22 + bytes(256) + bytes(2)
    at = {'bones': 0x28}
    for name, part in (('pack', bones), ('motions', pack), ('first', struct.pack('<I48I', 48, *[0] * 48)), ('second', first), ('textures', second),
                       ('parameters', textures), ('slots', parameters), ('combos', bytes(96)), ('images', bytes(60)), ('end', images)):
        at[name] = at[list(at)[-1]] + len(part)
    offsets = [at['first']] * 48
    offsets[5] = at['second']
    combos = bytes((0, 0, 0, 0, 1, 1, 0, 2)) + bytes(52)
    data = struct.pack('<10I', at['bones'], at['pack'], at['motions'], at['textures'], at['parameters'], at['slots'], at['combos'], 0, at['images'], 0)
    data += bones + pack + struct.pack('<I48I', 48, *offsets) + first + second + textures + parameters + struct.pack('<48H', *[0x1004] * 48) + combos + images
    return data


class BattlingExportTests(unittest.TestCase):
    def test_event_lists_decode_into_typed_records(self):
        records = (struct.pack('<4B2h', 0, 0x20, 31, 0, 0, -1) + bytes(2)  # hit / shot, ten bytes on disc
                   + struct.pack('<4B', 1, 0x82, 17, 0)                      # two sounds; byte +1 has no reader
                   + struct.pack('<4B2h', 2, 4, 8, 9, 109, 3)                 # effect
                   + bytes((3,)) + bytes((4, 38)) + bytes((5, 39)))
        block = parameter_block({0: [(0, 0, 23), (0, 0, 25)], 0x13: [(9, 13, 0), (9, 9, 10), (10, 10, 14), (254, 254, 22)]}, records=records)
        events = decode_events(block)
        self.assertEqual(len(events), 48)
        self.assertEqual(events[0], [dict(first=0, last=0, record=dict(record='hide_part', bone=38)), dict(first=0, last=0, record=dict(record='show_part', bone=39))])
        self.assertEqual(events[0x13], [
            dict(first=9, last=13, record=dict(record='hit', kind=0x20, bone_a=31, bone_b=0, vertex_a=0, vertex_b=-1)),
            dict(first=9, last=9, record=dict(record='sounds', sounds=[17, 0])),
            dict(first=10, last=10, record=dict(record='effect', effect=4, bone_a=8, bone_b=9, vertex_a=109, vertex_b=3)),
            dict(first=254, last=254, record=dict(record='snap'))])
        self.assertEqual([entries for index, entries in enumerate(events) if index not in (0, 0x13)], [[]] * 46)

    def test_unknown_or_broken_events_are_rejected(self):
        with self.assertRaisesRegex(ValueError, 'Unknown Battling event record 6'):
            decode_events(parameter_block({1: [(0, 0, 0)]}, records=bytes((6, 0))))
        with self.assertRaisesRegex(ValueError, 'Truncated Battling event record'):
            decode_event_record(bytes((0, 1, 2)), 0)
        with self.assertRaisesRegex(ValueError, 'ends before it starts'):
            decode_events(parameter_block({1: [(5, 4, 0)]}, records=bytes((3,))))
        block = parameter_block({1: [(0, 0, 0)]}, records=bytes((3,)))
        with self.assertRaisesRegex(ValueError, 'Unterminated Battling event list'):
            decode_events(block[:-1])
        broken = bytearray(block)
        struct.pack_into('<h', broken, 0x34 + 2, 0x40)
        with self.assertRaisesRegex(ValueError, 'outside the parameter block'):
            decode_events(bytes(broken))
        with self.assertRaisesRegex(ValueError, 'Truncated Battling parameter block'):
            decode_events(bytes(0x34 + 95))

    def test_parameter_header_keeps_the_fields_with_readers(self):
        parameters = decode_parameters(parameter_block({}, hidden=(32, 39)))
        self.assertEqual(parameters, dict(
            bottom_joint=dict(bone=7, vertex=5), top_joints=[dict(bone=8, vertex=3), dict(bone=9, vertex=4)], body_radius=48, hurt_radius=80,
            animation_speed=352, move_speed=48, hit_flash=[0x60, 0x70, 0xff], model_scale=0xc0, hidden_parts=[32, 39]))
        broken = bytearray(parameter_block({}, hidden=(1,)))
        struct.pack_into('<I', broken, 0x30, len(broken))
        with self.assertRaisesRegex(ValueError, 'hidden-part list'):
            decode_parameters(bytes(broken))
        struct.pack_into('<H', broken, 0x20, 0)
        with self.assertRaisesRegex(ValueError, 'model scale'):
            decode_parameters(bytes(broken))

    def test_motion_expands_constants_and_tracks_frame_by_frame(self):
        constants = {(bone, channel): 10 * bone + index for bone in range(2) for index, channel in enumerate(battling_assets.MOTION_CHANNEL_ORDER)}
        del constants[(1, 'rotation_y')]
        motion = dict(frames=3, constants=constants, tracks={(1, 'rotation_y'): (-5, 7, 0x7fff)})
        values = struct.unpack('<36h', expand_motion(2, motion))
        self.assertEqual(values[0:12], (0, 1, 2, 3, 4, 5, 10, -5, 12, 13, 14, 15))
        self.assertEqual(values[12:24], (0, 1, 2, 3, 4, 5, 10, 7, 12, 13, 14, 15))
        self.assertEqual(values[24 + 7], 0x7fff)
        with self.assertRaisesRegex(ValueError, 'six channels of every bone'):
            expand_motion(3, motion)
        with self.assertRaisesRegex(ValueError, 'six channels of every bone'):
            expand_motion(2, dict(motion, tracks={(1, 'rotation_y'): (1, 2)}))

    def test_program_tables_are_read_by_address(self):
        program = program_image()
        tables = program_tables(program)
        self.assertEqual(tables['combo_tree'][:8], [[1, 2], [3, 4], [5, 6], [7, 8], [9, 10], [11, 12], [13, 14], [0, 0]])
        self.assertEqual(len(tables['combo_tree']), 15)
        self.assertEqual(tables['animation_types'][:3], [dict(type=1, next=None), dict(type=2, next=9), dict(type=0, next=None)])
        self.assertEqual(len(tables['animation_types']), 0x12 + 15)
        self.assertEqual(tables['projectile_types'][0], dict(homing=0x600, behaviour=0, life=45, speed=0x40, mode=1, spawn_effect=11))
        self.assertEqual(len(tables['projectile_types']), 7)
        self.assertEqual(sky_colours(program), dict(top=[0x10, 0x60, 0x7f], bottom=[0x7f, 0x7f, 0x7f], horizon=0x60, ground=[0x7f] * 3))
        self.assertEqual(nameplate_clut(program)[:2], [0x8000, 0x8001])
        program[battling_assets.COMBO_TREE - BASE] = 15
        with self.assertRaisesRegex(ValueError, 'combo tree'):
            program_tables(program)
        program[battling_assets.COMBO_TREE - BASE] = 1
        program[battling_assets.ANIMATION_TYPES - BASE] = 4
        with self.assertRaisesRegex(ValueError, 'animation type'):
            program_tables(program)
        struct.pack_into('<I', program, 0x80081f10 - BASE, 0x24020010)
        with self.assertRaisesRegex(ValueError, 'Unexpected Battling instruction at 80081f10'):
            sky_colours(program)
        with self.assertRaisesRegex(ValueError, 'outside the program'):
            program_tables(bytes(16))

    def test_arctangent_octant_is_read_from_the_executable_by_address(self):
        load = 0x80010000
        table = [round(math.atan(index / 1024) * 4096 / math.tau) for index in range(1025)]
        executable = bytearray(2048 + ARCTANGENT_OCTANT - load + 1025 * 2 + 64)
        struct.pack_into('<I', executable, 24, load)
        struct.pack_into('<1025h', executable, 2048 + ARCTANGENT_OCTANT - load, *table)
        self.assertEqual(arctangent_octant(bytes(executable)), table)
        self.assertEqual((table[0], table[512], table[1024]), (0, 302, 512))
        struct.pack_into('<h', executable, 2048 + ARCTANGENT_OCTANT - load + 2 * 700, table[700] + 2)
        with self.assertRaisesRegex(ValueError, 'Unexpected ratan2 octant table'):
            arctangent_octant(bytes(executable))
        with self.assertRaisesRegex(ValueError, 'outside the executable'):
            arctangent_octant(bytes(executable[:4096]))
        with self.assertRaisesRegex(ValueError, 'Truncated executable'):
            arctangent_octant(bytes(16))

    def test_arena_palettes_follow_the_colour_lookup(self):
        program = program_image()

        def put(address, *words):
            struct.pack_into(f'<{len(words)}I', program, address - BASE, *words)

        with self.assertRaisesRegex(ValueError, 'arena colour lookup'):
            arena_palettes(program)
        put(0x80082a98, 0x00031100, 0x00431021, 0x3c038009, 0x2463178c)
        put(0x8008570c, 0x34100001)
        put(0x80085760, 0x34020005, 0x14620018)
        put(0x80085770, 0xa03028b4)
        records = [bytes((1, 2, 3, 0, 4, 5, 6, 0, 7, 8, 9, 0, 0x80, 0x80, 0x80, 0, 1)), bytes((11, 12, 13, 0, 14, 15, 16, 0, 17, 18, 19, 0, 0x90, 0x91, 0x92, 0, 1)),
                   bytes((21, 22, 23, 0, 24, 25, 26, 0, 27, 28, 29, 0, 0x30, 0x31, 0x38, 0, 0))]
        program[ARENA_PALETTES - BASE:ARENA_PALETTES - BASE + 51] = b''.join(records)
        arena = arena_palettes(program)
        self.assertEqual(arena['palettes'][1], dict(sky_top=[11, 12, 13], back=[14, 15, 16], sky_bottom=[17, 18, 19], terrain=[0x90, 0x91, 0x92], flag=1))
        self.assertEqual(len(arena['palettes']), 3)
        self.assertEqual(arena['palette_by_opponent'], dict(rule=0, gear=5, palette=1))
        program[ARENA_PALETTES - BASE + 3] = 1
        with self.assertRaisesRegex(ValueError, 'arena colour record'):
            arena_palettes(program)
        program[ARENA_PALETTES - BASE + 3] = 0
        put(0x8008570c, 0x34100003)
        with self.assertRaisesRegex(ValueError, 'arena colour selection'):
            arena_palettes(program)

    def test_glyph_table_follows_the_character_lookup(self):
        program = program_image()
        font = glyph_table(program)
        self.assertEqual(len(font['glyphs']), 43)
        self.assertEqual(font['glyphs'][12], dict(index=12, u=12, v=6, width=6, height=18))
        characters = {entry['character']: entry['glyph'] for entry in font['characters']}
        self.assertEqual(len(characters), 38)
        self.assertEqual((characters['0'], characters['9'], characters['A'], characters['Z'], characters[' '], characters['!']), (0, 9, 10, 35, 41, 36))
        self.assertNotIn(':', characters)
        struct.pack_into('<I', program, 0x8007e8fc - BASE + 4, 0x3404002b)
        with self.assertRaisesRegex(ValueError, 'glyph lookup'):
            glyph_table(program)
        struct.pack_into('<I', program, battling_assets.GLYPH_LOOKUP - BASE, 0)
        with self.assertRaisesRegex(ValueError, 'glyph lookup'):
            glyph_table(program)

    def test_terrain_corner_texels_follow_the_orientation_row(self):
        table = terrain_corner_table(program_image())
        self.assertEqual(terrain_cell_texels(table, 0, (5, 9)), [(80, 144), (95, 144), (80, 159), (95, 159)])
        self.assertEqual(terrain_cell_texels(table, 1, (5, 9)), [(95, 144), (80, 144), (95, 159), (80, 159)])
        self.assertEqual(terrain_cell_texels(table, 2, (0, 15)), [(0, 255), (15, 255), (0, 240), (15, 240)])
        self.assertEqual(terrain_cell_texels(table, 3, (0, 0)), [(15, 15), (0, 15), (15, 0), (0, 0)])
        with self.assertRaisesRegex(ValueError, 'terrain tile'):
            terrain_cell_texels(table, 4, (0, 0))
        broken = program_image()
        broken[battling_assets.CORNER_UV_TABLE - BASE + 3] = 7
        with self.assertRaisesRegex(ValueError, 'corner table'):
            terrain_corner_table(broken)

    def test_terrain_mesh_draws_two_triangles_a_cell_from_its_atlas_tile(self):
        # 3x3 corners, so 2x2 cells; cell (1, 0) uses page 1 tile (2, 3) mirrored in U.
        terrain = dict(cells=3, cell_size=0x100, heights=[0, -12, 24, 36, 48, 60, 72, 84, 96], orientations=[0, 1, 0, 0, 0, 0, 0, 0, 0],
                       pages=[0, 1, 0, 0, 0, 0, 0, 0, 0], tiles=[(0, 0), (2, 3), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0)])
        pages = [np.zeros((256, 256, 4), np.uint8), np.zeros((256, 256, 4), np.uint8)]
        pages[0][0:16, 0:16] = (10, 20, 30, 255)
        pages[1][48:64, 32:48] = (200, 100, 50, 255)
        pages[1][48, 32] = (1, 2, 3, 255)
        atlas, positions = tile_atlas(terrain, pages)
        self.assertEqual((atlas.size, positions), ((64, 32), {(0, 0, 0): (8, 8), (1, 2, 3): (40, 8)}))
        pixels = np.asarray(atlas)
        self.assertEqual(tuple(pixels[8, 40]), (1, 2, 3, 255))
        self.assertEqual(tuple(pixels[0, 32]), (1, 2, 3, 255))  # the gutter repeats the tile edge
        self.assertEqual(tuple(pixels[31, 63]), (200, 100, 50, 255))
        points, uv, indices = terrain_mesh(terrain, terrain_corner_table(program_image()), positions, atlas.size)
        self.assertEqual((points.shape, uv.shape, indices.shape), ((16, 3), (16, 2), (24,)))
        self.assertEqual(indices[:12].tolist(), [0, 3, 1, 0, 2, 3, 4, 7, 5, 4, 6, 7])
        # Cell (1, 0): corners (1,0) (2,0) (1,1) (2,1), heights -12, 24, 48, 60, Y negated, 1/64 units.
        self.assertEqual(points[4:8].tolist(), [[4, 0.1875, 0], [8, -0.375, 0], [4, -0.75, 4], [8, -0.9375, 4]])
        self.assertEqual((uv[4:8] * [64, 32] - 0.5).round(4).tolist(), [[55, 8], [40, 8], [55, 23], [40, 23]])
        self.assertEqual((uv[0:4] * [64, 32] - 0.5).round(4).tolist(), [[8, 8], [23, 8], [8, 23], [23, 23]])
        triangles = points[indices].reshape(-1, 3, 3)
        self.assertTrue((np.cross(triangles[:, 1] - triangles[:, 0], triangles[:, 2] - triangles[:, 0])[:, 1] > 0).all())

    def test_tim_and_gear_images_decode_to_indices(self):
        clut = struct.pack('<I4H16H', 12 + 32, 1008, 437, 16, 1, *range(16))
        image = struct.pack('<I4H2H', 12 + 4, 960, 256, 1, 2, 0x4321, 0x8765)
        tim = decode_tim(struct.pack('<2I', 0x10, 8) + clut + image)
        self.assertEqual((tim['bits'], tim['width'], tim['height'], tim['position'], tim['clut_position']), (4, 4, 2, [960, 256], [1008, 437]))
        self.assertEqual(tim['indices'], [[1, 2, 3, 4], [5, 6, 7, 8]])
        self.assertEqual(np.asarray(indexed_image(tim['indices'], [0, 0x8000, 0x001f, 0x7fff] + [0] * 12))[0].tolist(),
                         [[0, 0, 0, 255], [255, 0, 0, 255], [255, 255, 255, 255], [0, 0, 0, 0]])
        with self.assertRaisesRegex(ValueError, 'Unsupported Battling TIM format'):
            decode_tim(struct.pack('<2I', 0x10, 2) + clut + image)
        with self.assertRaisesRegex(ValueError, 'Invalid Battling TIM image'):
            decode_tim(struct.pack('<2I', 0x10, 8) + clut + image[:-2])
        with self.assertRaisesRegex(ValueError, 'outside its CLUT'):
            indexed_image([[2]], [0, 1])
        plate = bytes((0x21, 0x43)) + bytes(254)
        images = gear_images(bytes(3) + struct.pack('<256H', *range(256)) + bytes(range(22)) * 22 + plate, 3)
        self.assertEqual((images['clut'][255], images['icon'][21][:3], images['nameplate'][0][:4]), (255, [0, 1, 2], [1, 2, 3, 4]))
        self.assertEqual((len(images['icon']), len(images['icon'][0]), len(images['nameplate']), len(images['nameplate'][0])), (22, 22, 8, 64))
        with self.assertRaisesRegex(ValueError, 'Truncated Battling Gear images'):
            gear_images(bytes(0x4e3), 0)

    def test_quaternions_are_the_mirrored_kernel_rotation(self):
        def turn(axis, angle):
            s, c = math.sin(angle * math.tau / 4096), math.cos(angle * math.tau / 4096)
            return np.array({'x': [[1, 0, 0], [0, c, -s], [0, s, c]], 'y': [[c, 0, s], [0, 1, 0], [-s, 0, c]], 'z': [[c, -s, 0], [s, c, 0], [0, 0, 1]]}[axis])

        for angles in ((0x400, 0, 0), (0, 0x400, 0), (0, 0, 0x400), (300, -700, 1900)):
            x, y, z, w = quaternions([angles])[0]
            matrix = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                               [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                               [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
            mirror = np.diag([1.0, -1.0, 1.0])
            np.testing.assert_allclose(matrix, mirror @ turn('x', angles[0]) @ turn('y', angles[1]) @ turn('z', angles[2]) @ mirror, atol=1e-12)

    def test_joint_points_resolve_like_the_retail_reader(self):
        data = gear_file()
        container = gear_container(data)
        self.assertEqual(joint_offset(data, container, 1, 0), [0, 0, 0])   # vertex 0: the bone origin
        self.assertEqual(joint_offset(data, container, 0, 2), [0, 0, 0])   # bone without a model
        self.assertEqual(joint_offset(data, container, 1, 2), [0, 64, 0])  # 1-based vertex of the block
        # One past the three vertices: the unbounded read lands on the mesh header and first index.
        self.assertEqual(joint_offset(data, container, 1, 4), [0, 1, 0])
        with self.assertRaisesRegex(ValueError, 'Invalid Battling joint'):
            joint_offset(data, container, 2, 0)
        with self.assertRaisesRegex(ValueError, 'outside its model pack'):
            joint_offset(data, container, 1, -1)

    def test_rig_export_writes_bones_meshes_and_one_animation_per_motion(self):
        data = gear_file()
        container = gear_container(data)
        parameters = decode_parameters(data[container['parameters']:container['parameters_end']])
        motions, slots = distinct_motions(container)
        self.assertEqual((len(motions), slots[:7]), (2, [0, 0, 0, 0, 0, 1, 0]))
        self.assertEqual(motions[0]['tracks'], {(1, 'translation_x'): (32, 64, 96)})
        with tempfile.TemporaryDirectory() as temporary:
            result = BattlingRig(data, container, parameters).export(temporary, motions)
            self.assertEqual(result, dict(textures=[], environment=False, meshes=1))
            document = json.loads((Path(temporary) / 'rig.gltf').read_text())
            binary = (Path(temporary) / 'rig.bin').read_bytes()
            self.assertEqual(json.loads((Path(temporary) / 'rig.json').read_text()), dict(schema=1, plans={'0': dict(clips=['motion_0'], loop=False), '1': dict(clips=['motion_1'], loop=False)}))
        self.assertEqual(document['buffers'], [dict(uri='rig.bin', byteLength=len(binary))])
        nodes = document['nodes']
        self.assertEqual([node['name'] for node in nodes], ['Gear', 'Bone0', 'Bone1', 'Part1'])
        self.assertEqual((nodes[0]['scale'], nodes[0]['children'], nodes[1]['children'], nodes[2]['children'], nodes[3]['mesh']), ([0xc0 / 4096] * 3, [1], [2], [3], 0))
        self.assertEqual(nodes[2]['translation'], [1.0, 2.0, 0.0])
        np.testing.assert_allclose(nodes[2]['rotation'], [-math.sqrt(0.5), 0, 0, math.sqrt(0.5)], atol=1e-12)

        def values(accessor):
            accessor = document['accessors'][accessor]
            view = document['bufferViews'][accessor['bufferView']]
            width = {'SCALAR': 1, 'VEC3': 3, 'VEC4': 4, 'VEC2': 2}[accessor['type']]
            return np.frombuffer(binary, '<f4', accessor['count'] * width, view['byteOffset'] + accessor.get('byteOffset', 0)).reshape(accessor['count'], width)

        primitive = document['meshes'][0]['primitives'][0]
        self.assertEqual(values(primitive['attributes']['POSITION']).tolist(), [[0, 0, 0], [0, -1, 0], [0, 0, 1]])
        np.testing.assert_allclose(values(primitive['attributes']['COLOR_0'])[0], [0, 128 / 255, 1, 1], atol=1e-6)
        first, second = document['animations']
        self.assertEqual((first['name'], second['name'], len(first['channels']), len(second['channels'])), ('motion_0', 'motion_1', 4, 4))
        channel = next(channel for channel in first['channels'] if channel['target'] == dict(node=2, path='translation'))
        sampler = first['samplers'][channel['sampler']]
        np.testing.assert_allclose(values(sampler['input'])[:, 0], [0, 1 / 30, 2 / 30], atol=1e-7)
        self.assertEqual(values(sampler['output']).tolist(), [[0.5, 0, 0], [1, 0, 0], [1.5, 0, 0]])
        channel = next(channel for channel in first['channels'] if channel['target'] == dict(node=2, path='rotation'))
        np.testing.assert_allclose(values(first['samplers'][channel['sampler']]['output']), [[-math.sqrt(0.5), 0, 0, math.sqrt(0.5)]] * 3, atol=1e-6)
        self.assertEqual(len(values(second['samplers'][0]['output'])), 1)


if __name__ == '__main__':
    unittest.main()
