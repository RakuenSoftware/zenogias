"""Install-time export of the Battling (Kislev Gear arena) assets.

Everything is read from the user's disc: the Battling program (disc file 35 at
8006faf0) for its rule tables, the data directory dirs[0x30] and the 49 Gear
files of dirs[0x31]. `BattlingAssetExporter(disc).export(destination)` writes

  battling/catalog.json          typed Gear catalogue and program rule tables
  battling/gear-NN/rig.gltf      one node per bone, one animation per motion
           rig.bin, texture-*.png, rig.json (animation plans, as RigAssetImporter)
           rig.environment.json  environment-mapped groups (kernel mesh type 0x10)
           motions.bin           integer channels the simulation computes with
           icon.png, nameplate.png, portrait.png
  battling/arena/terrain.json    cells, heights, classes, sky colours
           terrain.gltf, terrain.bin, tiles.png, backdrop.png
  battling/ui/font.png, font.json, gauge-frame.png, ether-gauge.png, tim-NN.png, index.json
  battling/effects/tim-NN.png, index.json

Axes follow the other exporters: a source unit is 1/64 and source Y (down) is
negated. Rotations are the kernel's RotMatrix 8003f738, M = Rx * Ry * Rz with
4096 units a turn, which RigAssetImporter.rotation already expresses for the
mirrored axes. The glTF is presentation only; rules read motions.bin.
"""
import hashlib
import json
import math
from pathlib import Path
import struct

import numpy as np
from PIL import Image

from .battling_assets import (
    PROGRAM_BASE, GEAR_COUNT, MOTION_SLOTS, TERRAIN_TRIANGLES, battling_gears, battling_program, common_textures, decode_events,
    decode_parameters, expand_motion, gear_container, gear_environment_map, gear_images, gear_model_file, gear_portrait,
    glyph_table, joint_offset, model_block_vertices, nameplate_clut, program_tables, sky_colours, terrain_cell_texels,
    terrain_corner_table, COMBO_TREE, COMPUTER_SEQUENCES, gear_class_bits, pad_axes)
from .battling_terrain import ARENA_CENTRE, FIGHTER_RADIUS, battling_terrain
from .rig_assets import RigAssetImporter
from .xenogears_disc import unpack

SCHEMA = 1
# One retail frame of a motion; the fighters' animation clock runs at 30 Hz (80092898).
FRAME_RATE = 30
# Common TIM archive roles with an established loader.
FONT_TIM, GAUGE_FRAME_TIM, ETHER_GAUGE_TIM, BACKDROP_TIM = 14, 21, 22, 26
TILE_PAGE_TIMS = (17, 18, 19, 20)
# HUD and menu pieces (800868e0, 8007e634, 80071794 and the small pieces at 896..926, 408..424).
UI_TIMS = (16, 23, 24, 27, 28, 29, 30, 31, 32, 33, 34, 35)
# Effect sprites (8007b388, 800878dc).
EFFECT_TIMS = (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 15, 25)
TILE_SIZE = 16
TILE_GUTTER = 8
# Kernel ratan2 8004b32c: its octant table, the arctangent of n / 1024 in 4096ths of a turn.
ARCTANGENT_OCTANT = 0x80057030
ARCTANGENT_ENTRIES = 1025
# Arena colour records read every frame by 80082a70 (from the draw 800840cc at 800844c8).
ARENA_PALETTES = 0x8009178c
ARENA_PALETTE_SIZE = 17
ARENA_PALETTE_COUNT = 3


def arctangent_octant(executable):
    """The 1025 s16 entries of the kernel ratan2 octant table 80057030.

    `executable` is the disc's PS-X EXE: its load address is the word at +24
    and its image starts at +2048. The table has no closed form in the
    program; it is guarded by its ends (0 and 0x200, an eighth of a turn), by
    being non-decreasing and by staying within one unit of the arctangent.
    """
    if len(executable) < 2048:
        raise ValueError('Truncated executable.')
    offset = 2048 + ARCTANGENT_OCTANT - struct.unpack_from('<I', executable, 24)[0]
    if not 2048 <= offset <= len(executable) - ARCTANGENT_ENTRIES * 2:
        raise ValueError('The ratan2 octant table lies outside the executable.')
    table = list(struct.unpack_from(f'<{ARCTANGENT_ENTRIES}h', executable, offset))
    if table[0] != 0 or table[-1] != 0x200 or any(low > high for low, high in zip(table, table[1:])) \
            or any(abs(value - math.atan(index / 1024) * 4096 / math.tau) > 1 for index, value in enumerate(table)):
        raise ValueError('Unexpected ratan2 octant table.')
    return table


def arena_palettes(program):
    """The arena colour records and the rule that selects one.

    80082a70 runs every frame from the draw (800844c8). It indexes table
    8009178c with byte 800928b4 times 17 (80082a98..80082aa8) and writes, from
    the record: bytes 0..2 to the colours of the two top vertices of both sky
    quads (80082b20..80082b78); bytes 8..10 to their two bottom vertices
    (80082b80..80082bb8), to the clear colour of both draw environments
    (80082bc0..80082be8) and to the GTE far colour (8004a10c at 80082b0c);
    bytes 12..14 to the kernel colour word 80059598 (8002c6e0 at 80082afc),
    which the terrain renderer loads as the colour of every terrain triangle
    (800877c4..800877e8; 0x80 is the unscaled texel); bytes 4..6 to the words
    8009291c / 80092910 / 80092908, which the draw shifts into the GTE back
    colour (800842d8..800842f4). Byte 16 is kept as stored.

    The index is 0 from program start (80085664). A bout launched with rule
    byte 0 sets it to the value of $s0 (8008570c) when the opponent Gear is
    the one compared at 80085760 (80085770); the program's own menu cycles it
    by the bout count (80079c7c..80079cf0), which the field launches do not
    reach.
    """
    words = struct.unpack('<4I', bytes(program[0x80082a98 - PROGRAM_BASE:0x80082a98 - PROGRAM_BASE + 16]))
    table = ARENA_PALETTES
    if words != (0x00031100, 0x00431021, 0x3c030000 | (table + 0x8000) >> 16, 0x24630000 | table & 0xffff):
        raise ValueError('Unexpected Battling arena colour lookup.')
    size = ARENA_PALETTE_SIZE * ARENA_PALETTE_COUNT
    offset = table - PROGRAM_BASE
    if offset + size > len(program):
        raise ValueError('Battling table lies outside the program.')
    raw = bytes(program[offset:offset + size])
    palettes = []
    for index in range(ARENA_PALETTE_COUNT):
        record = raw[index * ARENA_PALETTE_SIZE:(index + 1) * ARENA_PALETTE_SIZE]
        if record[3] or record[7] or record[11] or record[15]:
            raise ValueError('Unexpected Battling arena colour record.')
        palettes.append(dict(sky_top=list(record[0:3]), back=list(record[4:7]), sky_bottom=list(record[8:11]), terrain=list(record[12:15]), flag=record[16]))
    compare, branch, store = (struct.unpack_from('<I', program, address - PROGRAM_BASE)[0] for address in (0x80085760, 0x80085764, 0x80085770))
    selected = struct.unpack_from('<I', program, 0x8008570c - PROGRAM_BASE)[0]
    if compare >> 16 != 0x3402 or branch >> 16 != 0x1462 or store != 0xa03028b4 or selected >> 16 != 0x3410 or selected & 0xffff >= ARENA_PALETTE_COUNT:
        raise ValueError('Unexpected Battling arena colour selection.')
    return dict(palettes=palettes, palette_by_opponent=dict(rule=0, gear=compare & 0xffff, palette=selected & 0xffff))


def colours(words):
    """RGBA of 15-bit colour words; only the all-zero word is transparent."""
    words = np.asarray(words, dtype=np.uint16)
    pixels = np.empty(words.shape + (4,), dtype=np.uint8)
    for channel, shift in enumerate((0, 5, 10)):
        pixels[..., channel] = ((words >> shift) & 31) * 255 // 31
    pixels[..., 3] = np.where(words == 0, 0, 255)
    return pixels


def indexed_image(indices, clut):
    indices = np.asarray(indices, dtype=np.int32)
    if indices.size and int(indices.max()) >= len(clut):
        raise ValueError('Battling image pixel lies outside its CLUT.')
    return Image.fromarray(colours(clut)[indices])


def tim_image(tim, clut=None):
    return indexed_image(tim['indices'], tim['clut'] if clut is None else clut)


def quaternions(angles):
    """Quaternions [x, y, z, w] of integer rotations, array form of RigAssetImporter.rotation."""
    half = np.asarray(angles, dtype=np.float64) * (math.tau / 8192) * np.array([-1.0, 1.0, -1.0])
    sx, sy, sz = np.sin(half[..., 0]), np.sin(half[..., 1]), np.sin(half[..., 2])
    cx, cy, cz = np.cos(half[..., 0]), np.cos(half[..., 1]), np.cos(half[..., 2])
    return np.stack([sx * cy * cz + cx * sy * sz, cx * sy * cz - sx * cy * sz, cx * cy * sz + sx * sy * cz, cx * cy * cz - sx * sy * sz], axis=-1)


def translations(values):
    return np.asarray(values, dtype=np.float64) * np.array([1 / 64, -1 / 64, 1 / 64])


def motion_array(bone_count, motion):
    """The expanded motion as an integer array [frame, bone, channel]."""
    return np.frombuffer(expand_motion(bone_count, motion), dtype='<i2').reshape(motion['frames'], bone_count, 6)


def distinct_motions(container):
    """Dense motion numbering in slot order: (motions, slot -> motion index)."""
    first, motions, slots = {}, [], []
    for slot, origin in enumerate(container['motion_slots']):
        if origin not in first:
            first[origin] = len(motions)
            motions.append(container['motions'][slot])
        slots.append(first[origin])
    return motions, slots


def tile_atlas(terrain, pages):
    """Pack the tiles the terrain uses into one atlas with edge gutters.

    Returns (image, {(page, tile u, tile v): (x, y)}), x and y naming the
    tile's first texel in the atlas. Gutters repeat the tile edge so filtered
    sampling never reaches a neighbouring tile.
    """
    used = sorted({(terrain['pages'][cell], *terrain['tiles'][cell]) for z in range(terrain['cells'] - 1) for x in range(terrain['cells'] - 1) for cell in [z * terrain['cells'] + x]})
    step = TILE_SIZE + 2 * TILE_GUTTER
    columns = 1 << max(0, math.ceil(math.sqrt(len(used))) - 1).bit_length()
    rows = 1 << max(0, math.ceil(len(used) / columns) - 1).bit_length()
    atlas = np.zeros((rows * step, columns * step, 4), dtype=np.uint8)
    positions = {}
    for index, (page, u, v) in enumerate(used):
        tile = pages[page][v * TILE_SIZE:(v + 1) * TILE_SIZE, u * TILE_SIZE:(u + 1) * TILE_SIZE]
        x, y = index % columns * step, index // columns * step
        atlas[y:y + step, x:x + step] = np.pad(tile, ((TILE_GUTTER, TILE_GUTTER), (TILE_GUTTER, TILE_GUTTER), (0, 0)), mode='edge')
        positions[(page, u, v)] = (x + TILE_GUTTER, y + TILE_GUTTER)
    return Image.fromarray(atlas), positions


def terrain_mesh(terrain, corner_table, positions, atlas_size):
    """Vertices of the terrain as the renderer 80072d18 draws it.

    Every cell (x, z) with x, z in 0..126 owns four vertices, its corners 0
    (x, z), 1 (x+1, z), 2 (x, z+1), 3 (x+1, z+1), each at its own cell's height,
    and two triangles (0, 3, 1) and (0, 2, 3). A corner's texel is the tile
    origin ORed with the orientation row of table 80091934; texel centres map
    into the atlas. Returns (positions, uv, indices).
    """
    cells, size = terrain['cells'], terrain['cell_size']
    points, uv, indices = [], [], []
    for z in range(cells - 1):
        for x in range(cells - 1):
            cell = z * cells + x
            tile = terrain['tiles'][cell]
            texels = terrain_cell_texels(corner_table, terrain['orientations'][cell], tile)
            left, top = positions[(terrain['pages'][cell], *tile)]
            base = len(points)
            for corner, (dx, dz) in enumerate(((0, 0), (1, 0), (0, 1), (1, 1))):
                height = terrain['heights'][(z + dz) * cells + x + dx]
                points.append([(x + dx) * size / 64, -height / 64, (z + dz) * size / 64])
                u, v = texels[corner]
                uv.append([(left + u - tile[0] * TILE_SIZE + 0.5) / atlas_size[0], (top + v - tile[1] * TILE_SIZE + 0.5) / atlas_size[1]])
            for triangle in TERRAIN_TRIANGLES:
                indices.extend(base + corner for corner in triangle)
    return np.asarray(points, dtype='<f4'), np.asarray(uv, dtype='<f4'), np.asarray(indices, dtype='<u4')


class GltfWriter:
    """Minimal glTF 2.0 document with one external binary buffer."""

    def __init__(self):
        self.document = dict(asset=dict(version='2.0'), scene=0, scenes=[dict(nodes=[0])], nodes=[], meshes=[], materials=[], textures=[], images=[],
                             samplers=[dict(magFilter=9728, minFilter=9987, wrapS=33071, wrapT=33071)], buffers=[], bufferViews=[], accessors=[])
        self.binary = bytearray()

    def view(self, raw, target=None):
        self.binary.extend(bytes(-len(self.binary) % 4))
        view = dict(buffer=0, byteOffset=len(self.binary), byteLength=len(raw))
        if target is not None:
            view['target'] = target
        self.binary.extend(raw)
        self.document['bufferViews'].append(view)
        return len(self.document['bufferViews']) - 1

    def accessor(self, values, kind, *, bounds=False, view=None, offset=0, target=None):
        """Add an accessor over a new view, or over `view` at byte `offset`."""
        values = np.ascontiguousarray(values)
        component = {'<f4': 5126, '<u4': 5125}[values.dtype.str]
        if view is None:
            view = self.view(values.tobytes(), target)
        accessor = dict(bufferView=view, componentType=component, count=len(values), type=kind)
        if offset:
            accessor['byteOffset'] = offset
        if bounds:
            minimum, maximum = values.min(axis=0).tolist(), values.max(axis=0).tolist()
            accessor.update(min=[minimum] if kind == 'SCALAR' else minimum, max=[maximum] if kind == 'SCALAR' else maximum)
        self.document['accessors'].append(accessor)
        return len(self.document['accessors']) - 1

    def texture(self, uri):
        self.document['images'].append(dict(uri=uri))
        self.document['textures'].append(dict(sampler=0, source=len(self.document['images']) - 1))
        return len(self.document['textures']) - 1

    def write(self, destination, name):
        self.document['buffers'] = [dict(uri=name + '.bin', byteLength=len(self.binary))]
        (destination / (name + '.bin')).write_bytes(self.binary)
        (destination / (name + '.gltf')).write_text(json.dumps(self.document, separators=(',', ':')) + '\n')


class BattlingRig(RigAssetImporter):
    """One Gear file as a native rig, through the field model decoder."""

    def __init__(self, data, container, parameters):
        self.data, self.container, self.parameters = data, container, parameters
        self.relocate = False
        self.textures = {}
        self.texture_words = np.zeros((512, 1024), dtype=np.uint16)

    def upload(self):
        """Apply the texture part: u32 count, offsets, then upload records.

        A record is {u32 kind 0x1100 image / 0x1101 CLUT, u16 x, y, dx, dy,
        width, height, words}. The fight relocates a Gear onto its player's
        page (kernel 8002dde4 in mode 1 from 80084cd0, then 8002cc54/8002cc74
        on every block at 8008a184); the authored positions used here are the
        ones the model's own page and CLUT words name, so both give the same
        texels for either player.
        """
        data, start = self.data, self.container['textures']
        count = struct.unpack_from('<I', data, start)[0]
        if not 0 < count < 256 or start + 4 + count * 4 > len(data):
            raise ValueError('Invalid Battling texture part.')
        for offset in struct.unpack_from(f'<{count}I', data, start + 4):
            record = start + offset
            if record + 16 > len(data):
                raise ValueError('Truncated Battling texture upload.')
            kind, x, y, dx, dy, width, height = struct.unpack_from('<I6H', data, record)
            if kind not in (0x1100, 0x1101):
                raise ValueError('Invalid Battling texture upload.')
            if not width or not height or x + dx + width > 1024 or y + dy + height > 512 or record + 16 + width * height * 2 > len(data):
                raise ValueError('Battling texture upload exceeds its bounds.')
            words = np.frombuffer(data, dtype='<u2', count=width * height, offset=record + 16)
            self.texture_words[y + dy:y + dy + height, x + dx:x + dx + width] = words.reshape(height, width)

    def export(self, destination, motions):
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        container = self.container
        bones = container['bones']
        self.upload()
        geometry = self.model(self.data[container['model_pack']:])
        if len(geometry['blocks']) != container['model_blocks']:
            raise ValueError('Battling model pack lost a block.')
        writer = GltfWriter()
        document = writer.document
        texture_ids = {}
        for name, image in self.textures.items():
            image.save(destination / (name + '.png'))
            texture_ids[name] = writer.texture(name + '.png')
        environment = []
        mesh_ids = {}
        for index, block in enumerate(geometry['blocks']):
            primitives = []
            for group in block['groups']:
                if not group['vertices']:
                    continue
                material = dict(pbrMetallicRoughness=dict(metallicFactor=0, roughnessFactor=1), doubleSided=True)
                if group['texture']:
                    material['pbrMetallicRoughness']['baseColorTexture'] = dict(index=texture_ids[group['texture']])
                    material.update(alphaMode='MASK', alphaCutoff=0.5)
                    material['name'] = 'rig_texture_' + group['texture'].replace('-', '_')
                if group['blend'] != 'opaque':
                    # glTF has no additive or subtractive blending; the source mode stays typed.
                    material['extras'] = dict(blend=group['blend'], opacity=group['opacity'])
                document['materials'].append(material)
                if 'environment' in group:
                    mapped = group['environment']
                    environment.append(dict(mesh=len(document['meshes']), primitive=len(primitives), texture=group['texture'] + '.png',
                                            origin=mapped['origin'], size=mapped['size'], texels=mapped['texels'], normals=mapped['normals']))
                attributes = dict(POSITION=writer.accessor(np.asarray(group['vertices'], dtype='<f4'), 'VEC3', bounds=True, target=34962),
                                  NORMAL=writer.accessor(np.asarray(group['normals'], dtype='<f4'), 'VEC3', target=34962),
                                  TEXCOORD_0=writer.accessor(np.asarray(group['uv'], dtype='<f4'), 'VEC2', target=34962),
                                  COLOR_0=writer.accessor(np.asarray(group['colors'], dtype='<f4'), 'VEC4', target=34962))
                primitives.append(dict(attributes=attributes, material=len(document['materials']) - 1, mode=4))
            if primitives:
                mesh_ids[index] = len(document['meshes'])
                document['meshes'].append(dict(primitives=primitives))
        # The root node is the fighter's type-2 node: 80078f48 writes parameter
        # +0x20 to its three scale words and 800731f8 scales the columns of its
        # rotation matrix by them (4096 = 1) at 8008a8d0. The simulation owns
        # the root's position and heading.
        scale = self.parameters['model_scale'] / 4096
        document['nodes'].append(dict(name='Gear', scale=[scale] * 3, children=[]))
        rest_rotation = quaternions([bone['rotation'] for bone in bones])
        rest_translation = translations([bone['translation'] for bone in bones])
        for index, bone in enumerate(bones):
            document['nodes'].append(dict(name=f'Bone{index}', rotation=rest_rotation[index].tolist(), translation=rest_translation[index].tolist(), children=[]))
        for index, bone in enumerate(bones):
            document['nodes'][bone['parent'] + 1]['children'].append(index + 1)
        for index, bone in enumerate(bones):
            if bone['model_block'] in mesh_ids:
                document['nodes'].append(dict(name=f'Part{index}', mesh=mesh_ids[bone['model_block']]))
                document['nodes'][index + 1]['children'].append(len(document['nodes']) - 1)
        for node in document['nodes']:
            if 'children' in node and not node['children']:
                del node['children']
        document['animations'] = []
        times = {}
        plans = {}
        for number, motion in enumerate(motions):
            values = motion_array(len(bones), motion)
            frames = motion['frames']
            if frames not in times:
                times[frames] = writer.accessor(np.arange(frames, dtype='<f4') / FRAME_RATE, 'SCALAR', bounds=True)
            rotation = quaternions(values[:, :, 0:3])
            # Keep neighbouring keys on the same quaternion hemisphere for linear interpolation.
            flip = np.cumprod(np.where(np.sum(rotation[1:] * rotation[:-1], axis=-1) < 0, -1.0, 1.0), axis=0)
            rotation[1:] *= flip[..., None]
            translation = translations(values[:, :, 3:6])
            # Bone-major layout: every bone's keys are one contiguous run of the view.
            rotation_view = writer.view(np.ascontiguousarray(rotation.transpose(1, 0, 2), dtype='<f4').tobytes())
            translation_view = writer.view(np.ascontiguousarray(translation.transpose(1, 0, 2), dtype='<f4').tobytes())
            animation = dict(name=f'motion_{number}', samplers=[], channels=[])
            for bone in range(len(bones)):
                for path, kind, view, width, source in (('rotation', 'VEC4', rotation_view, 16, rotation), ('translation', 'VEC3', translation_view, 12, translation)):
                    output = writer.accessor(source[:, bone].astype('<f4'), kind, view=view, offset=bone * frames * width)
                    animation['samplers'].append(dict(input=times[frames], output=output, interpolation='LINEAR'))
                    animation['channels'].append(dict(sampler=len(animation['samplers']) - 1, target=dict(node=bone + 1, path=path)))
            document['animations'].append(animation)
            plans[str(number)] = dict(clips=[animation['name']], loop=False)
        document['extras'] = dict(animation_plans=plans, gear_playback_rate=FRAME_RATE)
        writer.write(destination, 'rig')
        (destination / 'rig.json').write_text(json.dumps(dict(schema=1, plans=plans), separators=(',', ':')) + '\n')
        if environment:
            sidecar = dict(schema=SCHEMA, map=gear_environment_map(self.parameters['model_scale']), groups=environment)
            (destination / 'rig.environment.json').write_text(json.dumps(sidecar, separators=(',', ':')) + '\n')
        return dict(textures=sorted(name + '.png' for name in self.textures), environment=bool(environment), meshes=len(document['meshes']))


class BattlingAssetExporter:
    def __init__(self, disc):
        self.disc = disc

    def gear(self, record, destination, plate_clut, tile_page_words):
        """Export one Gear directory and return its catalogue entry."""
        gear = record['id']
        data = unpack(gear_model_file(self.disc, gear))
        container = gear_container(data)
        bones = container['bones']
        block = data[container['parameters']:container['parameters_end']]
        parameters = decode_parameters(block)
        events = decode_events(block)
        if any(part >= len(bones) for part in parameters['hidden_parts']):
            raise ValueError('Battling hidden part names a missing bone.')
        if gear == 13:
            # 80074a78: after the hidden-part list, EL-FENRIR also hides the object of bone 13.
            parameters['hidden_parts'].append(13)

        def point(bone, vertex):
            return dict(bone=bone, vertex=vertex, offset=joint_offset(data, container, bone, vertex))

        parameters['bottom_joint'] = point(**parameters['bottom_joint'])
        parameters['top_joints'] = [point(**joint) for joint in parameters['top_joints']]
        for entries in events:
            for entry in entries:
                item = entry['record']
                if item['record'] in ('hit', 'effect'):
                    first, second = point(item.pop('bone_a'), item.pop('vertex_a')), point(item.pop('bone_b'), item.pop('vertex_b'))
                    item.update(point_a=first, point_b=second)
                elif item['record'] in ('hide_part', 'show_part') and item['bone'] >= len(bones):
                    raise ValueError('Battling part event names a missing bone.')
        combos = []
        for attack, lunge, trail, group in container['combos']:
            if attack > 14:
                raise ValueError('Battling combo names an unknown attack.')
            # 80077be8: byte 0 is 0 for an unavailable entry, else animation 0x12 + byte 0;
            # byte 1 non-zero sets fighter flag bit 0 (80077c10); byte 2 non-zero draws the
            # weapon trail (80074164); byte 3 is counted into fighter+0x911/+0x912 (80084e68).
            combos.append(dict(animation=0x12 + attack if attack else None, lunge=bool(lunge), trail=bool(trail), group=group))
        motions, slots = distinct_motions(container)
        directory = destination / f'gear-{gear:02d}'
        rig = BattlingRig(data, container, parameters)
        exported = rig.export(directory, motions)
        stride = len(bones) * 12
        offset, index, raw = 0, [], bytearray()
        for motion in motions:
            index.append(dict(frames=motion['frames'], offset=offset))
            raw += expand_motion(len(bones), motion)
            offset = len(raw)
        (directory / 'motions.bin').write_bytes(raw)
        images = gear_images(data, container['images'])
        indexed_image(images['icon'], images['clut']).save(directory / 'icon.png')
        indexed_image(images['nameplate'], plate_clut).save(directory / 'nameplate.png')
        portrait = gear_portrait(self.disc, gear)
        clut = portrait['clut']
        if portrait['overflow']:
            # Three portraits use pixel 255 on their right edge. The portrait CLUT row is
            # 128 words at (0x200, 0x1ff - gear); words 128..255 of that VRAM row belong to
            # the third tile page (TIM 19 at (640, 256), uploaded by 800878dc), so the
            # colour on screen is that page's word.
            page = tile_page_words[0x1ff - gear - 256]
            clut = clut + [page[index - 128] for index in range(128, 256)]
        indexed_image(portrait['indices'], clut).save(directory / 'portrait.png')
        animations = []
        for slot in range(MOTION_SLOTS):
            word = container['motion_slot_words'][slot]
            # 80074cbc: the low byte is the blend length in frames; 80074d04: the high
            # byte times the animation speed, / 256, is the clock rate (16 = one frame a tick).
            animations.append(dict(slot=slot, motion=slots[slot], blend_frames=word & 0xff, rate=word >> 8, events=events[slot]))
        vertices = primitives = 0
        for model in range(container['model_blocks']):
            header = container['model_pack'] + 0x10 + model * 0x38
            vertices += len(model_block_vertices(data, container['model_pack'], model))
            primitives += struct.unpack_from('<H', data, header + 4)[0]
        # Rule record bytes +0xa..+0x17: damage of combo states 1..14 (80077c40 reads +9 + state).
        entry = dict(record, combo_damage=list(record['combo_damage'].values()), directory=directory.name, rig='rig.gltf', rig_buffer='rig.bin', rig_definition='rig.json', textures=exported['textures'],
                     environment='rig.environment.json' if exported['environment'] else None,
                     environment_map=gear_environment_map(parameters['model_scale']) if exported['environment'] else None,
                     icon='icon.png', nameplate='nameplate.png', portrait='portrait.png',
                     parameters=parameters, combos=combos,
                     skeleton=[dict(parent=bone['parent'], model_block=bone['model_block'], rotation=bone['rotation'], translation=bone['translation']) for bone in bones],
                     model_blocks=container['model_blocks'], model_vertices=vertices, model_primitives=primitives,
                     animations=animations, motion_file='motions.bin', motion_stride=stride, motions=index)
        return entry

    def arena(self, destination, program, tims):
        destination.mkdir(parents=True, exist_ok=True)
        terrain = battling_terrain(self.disc)
        corner_table = terrain_corner_table(program)
        # 800878dc uploads TIMs 17..20 in order and stores each page and CLUT id in
        # table 80091954, which the renderer indexes with the cell's page bits (80072e78).
        pages = [np.asarray(tim_image(tims[index])) for index in TILE_PAGE_TIMS]
        if any(page.shape != (256, 256, 4) for page in pages):
            raise ValueError('Unexpected Battling tile page.')
        atlas, positions = tile_atlas(terrain, pages)
        atlas.save(destination / 'tiles.png')
        points, uv, indices = terrain_mesh(terrain, corner_table, positions, atlas.size)
        triangles = points[indices].reshape(-1, 3, 3)
        normals = np.cross(triangles[:, 1] - triangles[:, 0], triangles[:, 2] - triangles[:, 0]).astype(np.float64)
        accumulated = np.zeros(points.shape, dtype=np.float64)
        for corner in range(3):
            np.add.at(accumulated, indices[corner::3], normals)
        accumulated /= np.linalg.norm(accumulated, axis=1, keepdims=True)
        writer = GltfWriter()
        document = writer.document
        document['materials'].append(dict(name='battling_terrain', pbrMetallicRoughness=dict(metallicFactor=0, roughnessFactor=1, baseColorTexture=dict(index=writer.texture('tiles.png'))), alphaMode='MASK', alphaCutoff=0.5))
        attributes = dict(POSITION=writer.accessor(points, 'VEC3', bounds=True, target=34962), NORMAL=writer.accessor(accumulated.astype('<f4'), 'VEC3', target=34962),
                          TEXCOORD_0=writer.accessor(uv, 'VEC2', target=34962))
        document['meshes'].append(dict(primitives=[dict(attributes=attributes, indices=writer.accessor(indices, 'SCALAR', target=34963), material=0, mode=4)]))
        document['nodes'].append(dict(name='Terrain', mesh=0))
        writer.write(destination, 'terrain')
        # 80082c70..80082c90 sets bit 15 of every CLUT word of the backdrop, so no texel is transparent.
        backdrop = tims[BACKDROP_TIM]
        tim_image(backdrop, [word | 0x8000 for word in backdrop['clut']]).save(destination / 'backdrop.png')
        document = dict(schema=SCHEMA, cells=terrain['cells'], cell_size=terrain['cell_size'], heights=terrain['heights'], classes=terrain['classes'],
                        orientations=terrain['orientations'], pages=terrain['pages'], tiles=[list(tile) for tile in terrain['tiles']],
                        centre=list(ARENA_CENTRE), fighter_radius=FIGHTER_RADIUS,
                        mesh='terrain.gltf', mesh_buffer='terrain.bin', atlas='tiles.png', backdrop='backdrop.png', sky=sky_colours(program),
                        atlas_tiles=[dict(page=page, tile=[u, v], position=list(positions[(page, u, v)])) for page, u, v in sorted(positions)],
                        tile_size=TILE_SIZE, **arena_palettes(program))
        (destination / 'terrain.json').write_text(json.dumps(document, separators=(',', ':')) + '\n')

    @staticmethod
    def texture_index(destination, tims, entries):
        records = []
        for index, name, image in entries:
            image.save(destination / name)
            tim = tims[index]
            records.append(dict(tim=index, file=name, width=tim['width'], height=tim['height'], bits=tim['bits'], position=tim['position'], clut=tim['clut_position']))
        (destination / 'index.json').write_text(json.dumps(dict(schema=SCHEMA, textures=records), separators=(',', ':')) + '\n')

    def interface(self, destination, program, tims):
        (destination / 'ui').mkdir(parents=True, exist_ok=True)
        (destination / 'effects').mkdir(parents=True, exist_ok=True)
        font = tims[FONT_TIM]
        glyphs = glyph_table(program)
        if any(glyph['u'] + glyph['width'] > font['width'] or glyph['v'] + glyph['height'] > font['height'] for glyph in glyphs['glyphs']):
            raise ValueError('Battling glyph lies outside the font texture.')
        (destination / 'ui/font.json').write_text(json.dumps(dict(schema=SCHEMA, texture='font.png', **glyphs), separators=(',', ':')) + '\n')
        # 80086914..8008691c: the gauge frame's CLUT entry 0 becomes transparent and entry 1 opaque black.
        frame = tims[GAUGE_FRAME_TIM]
        # 8007e6bc..8007e6d0: the text init uploads the font CLUT with entry 0 = 0 (transparent), 2 = 0x9063, 3 = 0xffff.
        font_clut = [0, font['clut'][1], 0x9063, 0xffff] + font['clut'][4:]
        entries = [(FONT_TIM, 'font.png', tim_image(font, font_clut)), (GAUGE_FRAME_TIM, 'gauge-frame.png', tim_image(frame, [0, 0x8000] + frame['clut'][2:])),
                   (ETHER_GAUGE_TIM, 'ether-gauge.png', tim_image(tims[ETHER_GAUGE_TIM]))]
        entries += [(index, f'tim-{index:02d}.png', tim_image(tims[index])) for index in UI_TIMS]
        self.texture_index(destination / 'ui', tims, entries)
        self.texture_index(destination / 'effects', tims, [(index, f'tim-{index:02d}.png', tim_image(tims[index])) for index in EFFECT_TIMS])

    def export(self, destination):
        """Write everything under destination/battling; returns manifest entries by key."""
        root = Path(destination) / 'battling'
        root.mkdir(parents=True, exist_ok=True)
        program = battling_program(self.disc)
        records = battling_gears(self.disc)
        if len(records) != GEAR_COUNT:
            raise ValueError('The Battling program names 49 Gears.')
        plate_clut = nameplate_clut(program)
        tims = common_textures(self.disc)
        third = tims[TILE_PAGE_TIMS[2]]
        if third['position'] != [640, 256] or third['bits'] != 8 or (third['width'], third['height']) != (256, 256):
            raise ValueError('Unexpected Battling tile page.')
        # The page's 16-bit words, row by row: two 8-bit pixels a word.
        tile_page_words = [[row[column] | row[column + 1] << 8 for column in range(0, 256, 2)] for row in third['indices']]
        gears = [self.gear(record, root, plate_clut, tile_page_words) for record in records]
        tables = program_tables(program)
        class_bits = gear_class_bits(program)
        for gear in gears:
            gear['class_bits'] = class_bits[gear['id']]
        for gear in gears:
            if any(combo['animation'] is not None and combo['animation'] >= len(tables['animation_types']) for combo in gear['combos']):
                raise ValueError('Battling combo animation has no type.')
        self.arena(root / 'arena', program, tims)
        self.interface(root, program, tims)
        catalog = dict(schema=SCHEMA, frame_rate=FRAME_RATE, source=dict(program_sha256=hashlib.sha256(program).hexdigest()),
                       motion_channels=['rotation_x', 'rotation_y', 'rotation_z', 'translation_x', 'translation_y', 'translation_z'],
                       arena='arena/terrain.json', font='ui/font.json', ui='ui/index.json', effects='effects/index.json', gears=gears,
                       arctangent_octant=arctangent_octant(self.disc.executable()), combo_tree_raw=list(program[COMBO_TREE - PROGRAM_BASE:COMBO_TREE - PROGRAM_BASE + 32]),
                       computer_sequences=list(program[COMPUTER_SEQUENCES - PROGRAM_BASE:COMPUTER_SEQUENCES - PROGRAM_BASE + 42]),
                       pad_axes=dict(zip(('x', 'y'), pad_axes(self.disc.executable()))), **tables)
        (root / 'catalog.json').write_text(json.dumps(catalog, separators=(',', ':')) + '\n')
        assets = {}
        for path in sorted(root.rglob('*')):
            if path.is_file():
                relative = path.relative_to(Path(destination)).as_posix()
                with path.open('rb') as content:
                    assets[relative] = dict(file=relative, sha256=hashlib.file_digest(content, 'sha256').hexdigest())
        return assets
