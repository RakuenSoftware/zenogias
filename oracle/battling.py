# SPDX-License-Identifier: AGPL-3.0-only
"""Read the Battling program's Gear catalogue from the user's disc.

Battling is kernel module 4: disc file 35 (kernel table 8004eaa0[4] + 22),
LZ-packed, loaded at 8006faf0 with entry 80088e90. Its data lives under two
directories of the disc's private table. The kernel selects a directory with
80028470(0x30, n), which keeps dirs[0x30 + n] - 1 as the base that 800289d0
adds to a 1-based file id, so id N is file dirs[0x30 + n] + N - 2:

* dirs[0x30], id 3 (8008550c): two sections; the second (stored at 80092874)
  holds one 0x20-byte rule record per Gear.
* dirs[0x31], id Gear + 2 (8008509c): that Gear's model, motions and hit data.

The program's own table at 80091964 (12 bytes per Gear, 49 Gears, bound 0x31 at
8007ef34) names each Gear: its id, a model name and the display name drawn in
the selection list and on the versus banner (80072a74).

Only record fields with an established reader are exported: +0 the power
percentage applied to a move's damage byte (80077c74), +4 the selection-list
unlock threshold (8007ef40), +6..+9 the four computer-opponent bytes read
through fighter+0x15fc, +0xa..+0x17 the damage bytes of combo states 1..14 and
+0x18 the ether shot's damage (0 for a Gear that cannot shoot).
"""
import struct

from .xenogears_disc import unpack

PROGRAM_FILE = 35
PROGRAM_BASE = 0x8006faf0
PROGRAM_ENTRY = 0x80088e90
NAME_TABLE = 0x80091964
GEAR_COUNT = 49
DATA_DIRECTORY = 0x30
RULES_FILE_ID = 3
MODEL_DIRECTORY = 0x31
RECORD_SIZE = 0x20
# Binary A/B combo tree of table 80091178, states 1..14.
COMBO_STATES = ('A', 'B', 'AA', 'AB', 'BA', 'BB', 'AAA', 'AAB', 'ABA', 'ABB', 'BAA', 'BAB', 'BBA', 'BBB')


def battling_file(disc, directory, file_id):
    """Resolve a Battling file id the way 80028470 + 800289d0 do."""
    base = disc.dirs[directory]
    if base < 0 or file_id < 1:
        raise ValueError('Missing Battling directory on this disc.')
    return disc.file(base + file_id - 2)


def gear_model_file(disc, gear):
    """The raw model file 8008509c loads for a Gear id (id Gear + 2 under dirs[0x31])."""
    if not 0 <= gear < GEAR_COUNT:
        raise ValueError(f'Unknown Battling Gear {gear}.')
    return battling_file(disc, MODEL_DIRECTORY, gear + 2)


def _name(program, pointer):
    offset = pointer - PROGRAM_BASE
    if not 0 <= offset < len(program):
        raise ValueError('Battling Gear name lies outside the program.')
    end = program.index(b'\0', offset)
    text = program[offset:end].decode('ascii')
    if not text or not all(32 <= ord(letter) < 127 for letter in text):
        raise ValueError('Invalid Battling Gear name.')
    return text


def battling_program(disc):
    """The unpacked Battling program image, guarded by its entry instruction (80088e90)."""
    program = unpack(disc.file(PROGRAM_FILE))
    if PROGRAM_ENTRY - PROGRAM_BASE + 4 > len(program) or struct.unpack_from('<I', program, PROGRAM_ENTRY - PROGRAM_BASE)[0] != 0x27bdffc0:
        raise ValueError('This disc does not hold the expected Battling program.')
    return program


def battling_gears(disc):
    """Return the 49 Gears of the Battling program with their rule records."""
    program = battling_program(disc)
    rules = unpack(battling_file(disc, DATA_DIRECTORY, RULES_FILE_ID))
    count, first, second, end = struct.unpack_from('<4I', rules, 0)
    if count != 2 or not first <= second <= end <= len(rules) or end - second != GEAR_COUNT * RECORD_SIZE:
        raise ValueError('Unexpected Battling rule file layout.')
    gears = []
    for gear in range(GEAR_COUNT):
        index, model, display = struct.unpack_from('<3I', program, NAME_TABLE - PROGRAM_BASE + gear * 12)
        if index != gear:
            raise ValueError('Battling Gear table is out of order.')
        record = rules[second + gear * RECORD_SIZE:second + (gear + 1) * RECORD_SIZE]
        power, unlock = struct.unpack_from('<h2xh', record, 0)
        gears.append(dict(
            id=gear, model=_name(program, model), name=_name(program, display),
            power_percent=power, unlock_threshold=unlock,
            computer_parameters=list(record[6:10]),
            combo_damage=dict(zip(COMBO_STATES, record[0xa:0x18])),
            shot_damage=record[0x18]))
    return gears


# Motion channels (jump tables 800706e8 / 80070700): node rotation and translation.
MOTION_CHANNELS = {3: 'rotation_x', 4: 'rotation_y', 5: 'rotation_z', 6: 'translation_x', 7: 'translation_y', 8: 'translation_z'}
MOTION_SLOTS = 48


def _s16(value):
    return ((value + 0x8000) & 0xffff) - 0x8000


def decode_motion(data, offset):
    """Decode one Gear motion as the stepper 8008b730 plays it.

    Header: s16 frames, s16 0, s16 constants, s16 tracks; then constants
    {u8 channel|0x80, u8 bone, s16 value} and tracks {u8 channel, u8 bone, u16
    stream offset from the motion start}. A track value starts at 0 and adds
    its current delta every frame (8008b8b8..8008b948): a byte below 0x80 is a
    7-bit signed delta, 0x80..0xbf repeats the current delta for this and the
    next (byte & 0x3f) frames without reading, and 0xc0..0xff starts a 14-bit
    signed delta whose high part is the next signed byte.
    Returns (frames, constants, tracks, end): constants and tracks are keyed by
    (bone, channel name); a track is its tuple of per-frame values.
    """
    if offset < 0 or offset + 8 > len(data):
        raise ValueError('Battling motion lies outside its Gear file.')
    frames, zero, constant_count, track_count = struct.unpack_from('<4h', data, offset)
    if frames < 1 or zero or constant_count < 0 or track_count < 0 or offset + 8 + 4 * (constant_count + track_count) > len(data):
        raise ValueError('Invalid Battling motion header.')
    constants, tracks = {}, {}
    end = offset + 8 + 4 * (constant_count + track_count)
    for index in range(constant_count + track_count):
        channel, bone, word = struct.unpack_from('<BBH', data, offset + 8 + 4 * index)
        constant = index < constant_count
        if bool(channel & 0x80) != constant or channel & 0x7f not in MOTION_CHANNELS:
            raise ValueError('Unknown Battling motion channel.')
        key = (bone, MOTION_CHANNELS[channel & 0x7f])
        if key in constants or key in tracks:
            raise ValueError('Battling motion animates a channel twice.')
        if constant:
            constants[key] = _s16(word)
            continue
        cursor, repeat, delta, value, values = offset + word, 0, 0, 0, []
        for _ in range(frames):
            if repeat:
                repeat -= 1
            else:
                if cursor >= len(data):
                    raise ValueError('Truncated Battling motion track.')
                byte = data[cursor]
                cursor += 1
                if byte < 0x80:
                    delta = byte - 0x80 if byte & 0x40 else byte
                elif byte < 0xc0:
                    repeat = byte & 0x3f
                else:
                    if cursor >= len(data):
                        raise ValueError('Truncated Battling motion track.')
                    high = data[cursor]
                    cursor += 1
                    delta = (byte & 0x3f) | ((high - 0x100 if high & 0x80 else high) << 6)
            value = _s16(value + delta)
            values.append(value)
        tracks[key] = tuple(values)
        end = max(end, cursor)
    return frames, constants, tracks, end


def gear_container(data):
    """Split an unpacked Gear file (8008af6c: ten u32 offsets) into typed parts.

    +0x00 skeleton (8008b38c): u32 count, then 16-byte bones {s16 parent (-1 the
    root), s16 model block (-1 none), s16 rotation[3], s16 translation[3]}.
    +0x04 the kernel/field model pack. +0x08 motions: u32 count (48), u32
    offsets from the file start, unused slots repeating motion 0. +0x0c texture
    uploads. +0x10 the hit/parameter block, +0x14 one u16 per motion slot,
    +0x18 fifteen 4-byte combo records, +0x20 the icon and name-plate images.
    """
    if len(data) < 0x28:
        raise ValueError('Truncated Battling Gear file.')
    header = struct.unpack_from('<10I', data, 0)
    skeleton_at, models_at, motions_at, textures_at, parameters_at, slots_at, combos_at, self_at, images_at, last = header
    if self_at or last or not all(0x28 <= offset < len(data) for offset in header[:7] + (images_at,)):
        raise ValueError('Unexpected Battling Gear file header.')
    bone_count = struct.unpack_from('<I', data, skeleton_at)[0]
    if not 1 <= bone_count <= 255 or skeleton_at + 4 + bone_count * 16 > len(data):
        raise ValueError('Invalid Battling skeleton.')
    block_count = struct.unpack_from('<I', data, models_at)[0]
    bones = []
    for index in range(bone_count):
        parent, block, rx, ry, rz, tx, ty, tz = struct.unpack_from('<8h', data, skeleton_at + 4 + index * 16)
        if not -1 <= parent < bone_count or parent == index or not -1 <= block < block_count:
            raise ValueError('Invalid Battling bone.')
        bones.append(dict(parent=parent, model_block=block, rotation=[rx, ry, rz], translation=[tx, ty, tz]))
    count = struct.unpack_from('<I', data, motions_at)[0]
    if count != MOTION_SLOTS:
        raise ValueError('A Battling Gear has 48 motion slots.')
    offsets = struct.unpack_from(f'<{count}I', data, motions_at + 4)
    motions = {}
    for offset in sorted(set(offsets)):
        frames, constants, tracks, end = decode_motion(data, offset)
        if len(constants) + len(tracks) != 6 * bone_count or any(bone >= bone_count for bone, _ in (*constants, *tracks)):
            raise ValueError('A Battling motion must drive six channels of every bone.')
        motions[offset] = dict(frames=frames, constants=constants, tracks=tracks, end=end)
    # The parameter block ends where the next part of the file begins.
    parameters_end = min([offset for offset in header if offset > parameters_at] + [len(data)])
    return dict(bones=bones, model_pack=models_at, model_blocks=block_count, textures=textures_at, parameters=parameters_at,
                parameters_end=parameters_end, model_pack_end=min([offset for offset in header if offset > models_at] + [len(data)]),
                images=images_at, motion_slots=[offsets.index(offset) for offset in offsets], motions=[motions[offset] for offset in offsets],
                motion_slot_words=list(struct.unpack_from(f'<{MOTION_SLOTS}H', data, slots_at)),
                combos=[tuple(data[combos_at + index * 4:combos_at + index * 4 + 4]) for index in range(15)])


def gear_environment_map(model_scale, screen=(0x140, 0xda)):
    """Fight-time texel mapping of a Gear's environment-mapped meshes.

    The kernel drawer 80030750 (mesh type 0x10) rotates each vertex normal by
    the GTE rotation matrix and writes u = offset + (MAC1 >> shift), v = offset
    + (MAC2 >> shift). The program sets shift 1 and offset 0x40 for both axes
    with 80030988(1, 1, 0x40, 0x40) at 800853b4. The matrix is the bone node's
    composed screen matrix (8008aa2c), so besides the bone, root and look-at
    rotations it carries the root scale (parameter block +0x20 written at
    80078f48, applied by 800731f8, 4096 = 1) and the screen matrix 80096fe0
    that 80089210(width, height) fills and 80049bdc multiplies onto the view at
    80089a2c: x = ((width << 12) / 320) * height / width, y = ((height << 12) /
    240) * height / width, with truncating divisions.
    Returns the texels per unit of the rotated normal (the decoder's
    environment normals, 4096 = 1) along screen x and screen y (down).
    """
    width, height = screen
    if not 0 < model_scale < 0x8000 or width <= 0 or height <= 0:
        raise ValueError('Invalid Battling environment-map parameters.')
    aspect = ((width << 12) // 320 * height // width, (height << 12) // 240 * height // width)
    return dict(shift=[1, 1], offset=[0x40, 0x40], aspect=list(aspect),
                texels_per_normal=[value * model_scale / 4096 / 2 for value in aspect])


MOTION_CHANNEL_ORDER = ('rotation_x', 'rotation_y', 'rotation_z', 'translation_x', 'translation_y', 'translation_z')


def expand_motion(bone_count, motion):
    """Per-frame integer channels of a decoded motion, constants expanded.

    Returns frames * bones * 6 little-endian s16: for every frame, for every
    bone, rotation x, y, z (node+0x44..) and translation x, y, z (node+0x2c..).
    Entry f holds what the stepper 8008b730 has written once its frame counter
    (anim+0x12) is f + 1: a track starts at 0 and adds its delta before the
    first write (8008b938..8008b948), so no pose precedes entry 0.
    """
    frames = motion['frames']
    values = []
    for bone in range(bone_count):
        for channel in MOTION_CHANNEL_ORDER:
            key = (bone, channel)
            if key in motion['constants']:
                values.append([motion['constants'][key]] * frames)
            elif key in motion['tracks'] and len(motion['tracks'][key]) == frames:
                values.append(motion['tracks'][key])
            else:
                raise ValueError('A Battling motion must drive six channels of every bone.')
    return struct.pack(f'<{frames * bone_count * 6}h', *[values[column][frame] for frame in range(frames) for column in range(bone_count * 6)])


# Parameter block header: 0x34 fixed bytes, then one s16 event-list offset per animation.
PARAMETER_HEADER = 0x34


def decode_event_record(block, offset):
    """Decode one animation event record (jump table 8006fc18 on its first byte).

    0 hit or shot (800740e4): {0, kind, bone A, bone B, s16 vertex A, s16 vertex
      B}; the two points come from 80073b7c. Kind 0x20 fires the ether shot
      (80074244), bit 0x40 suppresses the weapon trail (80074174).
    1 sounds (80074800): bytes +2 and +3 each go to 8008eb88; byte +1 has no reader.
    2 effect (80073f34): {2, effect, bone A, bone B, s16 vertex A, s16 vertex B}.
    3 snap (80074898): no operands; calls 80078154.
    4 hide part (800748a8): sets bit 0 of the object of bone byte +1, which the
      node drawer skips (8008aa18). 5 show part (800748e8): clears that bit.
    """
    if not 0 <= offset < len(block):
        raise ValueError('Battling event record lies outside the parameter block.')
    kind = block[offset]
    size = {0: 8, 1: 4, 2: 8, 3: 1, 4: 2, 5: 2}.get(kind)
    if size is None:
        raise ValueError(f'Unknown Battling event record {kind}.')
    if offset + size > len(block):
        raise ValueError('Truncated Battling event record.')
    if kind in (0, 2):
        value, bone_a, bone_b, vertex_a, vertex_b = struct.unpack_from('<3B2h', block, offset + 1)
        points = dict(bone_a=bone_a, bone_b=bone_b, vertex_a=vertex_a, vertex_b=vertex_b)
        return dict(record='hit', kind=value, **points) if kind == 0 else dict(record='effect', effect=value, **points)
    if kind == 1:
        return dict(record='sounds', sounds=[block[offset + 2], block[offset + 3]])
    if kind == 3:
        return dict(record='snap')
    return dict(record='hide_part' if kind == 4 else 'show_part', bone=block[offset + 1])


def decode_events(block, animations=MOTION_SLOTS):
    """Decode the per-animation event lists of a parameter block (walker 80074678).

    The list of animation n starts at block + s16[block + 0x34 + n * 2] (0: no
    list, 800746ec). Entries are {u8 first frame, u8 last frame, s16 record
    offset from the block}; first byte 0xff ends the list. A record runs on
    every advanced frame f with first <= f <= last (8007474c..80074764).
    """
    if len(block) < PARAMETER_HEADER + 2 * animations:
        raise ValueError('Truncated Battling parameter block.')
    lists = []
    for offset in struct.unpack_from(f'<{animations}h', block, PARAMETER_HEADER):
        entries = []
        if offset:
            if offset < PARAMETER_HEADER + 2 * animations:
                raise ValueError('Battling event list lies outside the parameter block.')
            cursor = offset
            while True:
                if cursor >= len(block):
                    raise ValueError('Unterminated Battling event list.')
                if block[cursor] == 0xff:
                    break
                if cursor + 4 > len(block):
                    raise ValueError('Truncated Battling event entry.')
                first, last, record = struct.unpack_from('<BBh', block, cursor)
                if last < first:
                    raise ValueError('Battling event entry ends before it starts.')
                entries.append(dict(first=first, last=last, record=decode_event_record(block, record)))
                cursor += 4
        lists.append(entries)
    return lists


def decode_parameters(block):
    """Typed header of a Gear's parameter block (fighter+0x8fc, 80084de0).

    +0 bottom joint bone with its vertex at +8 (80079434); +1, +2 the two top
    joint bones with vertices at +4, +6, whose midpoint is the body top
    (80079230..800792b8); +3 body radius of the fighter push (80078a64); +0xc
    animation speed (80079080 -> fighter+0x15f4); +0xe length of the hidden-part
    list at offset u32 +0x30 (80084e00, 80074a18); +0xf move speed (80079074 ->
    fighter+0x15f0); +0x10..+0x12 hit-flash light colour (80084e1c ->
    fighter+0x15d4..); +0x13 hurt radius (80075cb0); +0x20 root scale, 4096 = 1
    (80078f48). Words +0x14..+0x1e (80072644) and +0x24..+0x2a (8007a77c) have
    readers whose purpose is not established and are not exported.
    """
    if len(block) < PARAMETER_HEADER:
        raise ValueError('Truncated Battling parameter block.')
    bottom, top_a, top_b, body_radius = block[0:4]
    vertex_a, vertex_b, vertex_bottom = struct.unpack_from('<3h', block, 4)
    animation_speed, hidden_count, move_speed = struct.unpack_from('<HBB', block, 0xc)
    scale = struct.unpack_from('<H', block, 0x20)[0]
    hidden_at = struct.unpack_from('<I', block, 0x30)[0]
    if not 0 < scale < 0x8000:
        raise ValueError('Invalid Battling model scale.')
    if hidden_count and not PARAMETER_HEADER <= hidden_at <= len(block) - hidden_count:
        raise ValueError('Battling hidden-part list lies outside the parameter block.')
    return dict(
        bottom_joint=dict(bone=bottom, vertex=vertex_bottom),
        top_joints=[dict(bone=top_a, vertex=vertex_a), dict(bone=top_b, vertex=vertex_b)],
        body_radius=body_radius, hurt_radius=block[0x13], animation_speed=animation_speed, move_speed=move_speed,
        hit_flash=list(block[0x10:0x13]), model_scale=scale,
        hidden_parts=list(block[hidden_at:hidden_at + hidden_count]))


def model_block_vertices(data, pack, block):
    """Integer vertices of one block of a Gear's model pack (header pack + 0x10 + block * 0x38)."""
    header = pack + 0x10 + block * 0x38
    if block < 0 or header + 0x38 > len(data):
        raise ValueError('Battling model block lies outside its Gear file.')
    count = struct.unpack_from('<H', data, header + 2)[0]
    vertices = pack + struct.unpack_from('<I', data, header + 8)[0]
    if vertices + count * 8 > len(data):
        raise ValueError('Truncated Battling model vertices.')
    return [list(struct.unpack_from('<3h', data, vertices + index * 8)) for index in range(count)]


def joint_offset(data, container, bone, vertex):
    """The point 80073b7c transforms by a bone's world matrix, in that bone's space.

    Vertex 0, or a bone without a model object (node type other than 1), gives
    the bone origin (80073b9c..80073bac); otherwise it is the 1-based vertex of
    the bone's model block, read at vertices + vertex * 8 - 8 with no bound
    (80073c00..80073c0c). Three retail records address memory next to the
    array (SILVERSTAR vertex -1, ETONE1 vertex one past the end). Those words
    are still model pack data: the kernel's relocation 8002c3e8 rewrites only
    the block headers and the shape tables of header +0x1c, so such a read is
    reproduced from the file when no block of the pack has a shape table.
    """
    if not 0 <= bone < len(container['bones']):
        raise ValueError('Invalid Battling joint.')
    block = container['bones'][bone]['model_block']
    if not vertex or block < 0:
        return [0, 0, 0]
    pack, blocks = container['model_pack'], container['model_blocks']
    vertices = model_block_vertices(data, pack, block)
    if 1 <= vertex <= len(vertices):
        return vertices[vertex - 1]
    address = pack + struct.unpack_from('<I', data, pack + 0x10 + block * 0x38 + 8)[0] + (vertex - 1) * 8
    if any(struct.unpack_from('<I', data, pack + 0x10 + index * 0x38 + 0x1c)[0] for index in range(blocks)):
        raise ValueError('Battling joint vertex lies outside its model block.')
    if not pack + 0x10 + blocks * 0x38 <= address <= container['model_pack_end'] - 6:
        raise ValueError('Battling joint vertex lies outside its model pack.')
    return list(struct.unpack_from('<3h', data, address))


COMBO_TREE = 0x80091178
ANIMATION_TYPES = 0x80091130
# Animation ids 0..0x11 are fixed states; 0x12 + n plays attack n = 1..14 (80077bf4).
ANIMATION_TYPE_COUNT = 0x12 + 15
PROJECTILE_TYPES = 0x800910f4
PROJECTILE_TYPE_COUNT = 7
CORNER_UV_TABLE = 0x80091934
GLYPH_TABLE = 0x80091230
GLYPH_COUNT = 43
GLYPH_LOOKUP = 0x8007e8ac
GLYPH_JUMP_TABLE = 0x8006fe1c
NAMEPLATE_CLUT = 0x80091814


def _bytes(program, address, size):
    offset = address - PROGRAM_BASE
    if not 0 <= offset <= len(program) - size:
        raise ValueError('Battling table lies outside the program.')
    return program[offset:offset + size]


def _immediate(program, address, register):
    """Immediate of the `ori register, $zero, value` instruction at address."""
    word = struct.unpack('<I', _bytes(program, address, 4))[0]
    if word >> 16 != 0x3400 | register:
        raise ValueError(f'Unexpected Battling instruction at {address:08x}.')
    return word & 0xffff


def program_tables(program):
    """Rule tables of the Battling program image, read by address.

    * Combo tree 80091178: for each of 15 combo states the next state after
      attack A and after attack B (80077a38..80077a70); 0 is no follow-up.
    * Animation types 80091130: {u8 type, s8 next animation (-1 none)} per
      animation id (80074c18; type at 80074d8c/80074e28, next at 80074eb8).
    * Projectile types 800910f4, 8 bytes each (spawn 800734dc): u16 homing
      weight (80073564), u8 behaviour (80073588), u8 life (8007357c), u8 speed
      (80073570), u8 mode (80073594), u8 spawn effect (800735a4).
    """
    tree = _bytes(program, COMBO_TREE, 32)
    if any(state >= 15 for state in tree[:30]):
        raise ValueError('Invalid Battling combo tree.')
    types = _bytes(program, ANIMATION_TYPES, ANIMATION_TYPE_COUNT * 2)
    animations = []
    for index in range(ANIMATION_TYPE_COUNT):
        kind, following = struct.unpack_from('<Bb', types, index * 2)
        if kind > 3 or not -1 <= following < ANIMATION_TYPE_COUNT:
            raise ValueError('Invalid Battling animation type.')
        animations.append(dict(type=kind, next=None if following < 0 else following))
    projectiles = []
    for index in range(PROJECTILE_TYPE_COUNT):
        homing, behaviour, life, speed, mode, effect, pad = struct.unpack('<H6B', _bytes(program, PROJECTILE_TYPES + index * 8, 8))
        if pad or homing > 0x1000:
            raise ValueError('Invalid Battling projectile type.')
        projectiles.append(dict(homing=homing, behaviour=behaviour, life=life, speed=speed, mode=mode, spawn_effect=effect))
    return dict(combo_tree=[[tree[state * 2], tree[state * 2 + 1]] for state in range(15)],
                animation_types=animations, projectile_types=projectiles)


GEAR_CLASS_TABLE = 0x800701c0
# 8008ffec: three command bytes per move index 0..13 that the computer opponent queues for a combo.
COMPUTER_SEQUENCES = 0x800925a4
# 80084d5c..80084dbc: the fighter setup switches on Gear id - 3 (0x28 cases) through the jump table 800701c0 and
# ORs class bits into fighter +0x90a; 80084d88 falls through into 80084d98. 80084dc0 (Gear 13) builds the extra
# model and sets no bit; 80084dd0 is the common exit.
GEAR_CLASS_TARGETS = {0x80084d88: 3, 0x80084d98: 2, 0x80084dac: 4, 0x80084dc0: 0, 0x80084dd0: 0}
# Kernel 80035884 / 800358a0: the analog axis byte for a d-pad nibble (held word >> 12).
PAD_AXIS_X, PAD_AXIS_Y = 0x8005020c, 0x8005021c


def gear_class_bits(program):
    """Fighter +0x90a for every Gear id: the class bits the setup switch 80084d5c ORs in."""
    targets = struct.unpack('<40I', _bytes(program, GEAR_CLASS_TABLE, 160))
    if any(target not in GEAR_CLASS_TARGETS for target in targets):
        raise ValueError('Unexpected Battling Gear class switch.')
    return [GEAR_CLASS_TARGETS[targets[gear - 3]] if 3 <= gear < 0x2b else 0 for gear in range(GEAR_COUNT)]


def pad_axes(executable):
    """The kernel d-pad axis tables 8005020c and 8005021c (16 bytes each) of the disc's PS-X EXE."""
    load = struct.unpack_from('<I', executable, 24)[0]
    tables = []
    for address in (PAD_AXIS_X, PAD_AXIS_Y):
        offset = 2048 + address - load
        if not 2048 <= offset <= len(executable) - 16:
            raise ValueError('The pad axis table lies outside the executable.')
        tables.append(list(executable[offset:offset + 16]))
    if tables[0][0] != 0x80 or tables[1][0] != 0x80:
        raise ValueError('Unexpected pad axis tables.')
    return tables


def terrain_corner_table(program):
    """Corner-UV table 80091934 of the terrain renderer 80072d18.

    Four 8-byte rows, one per tile orientation; a row holds the texel offset
    (u, v) of the cell corners 0 (x, z), 1 (x+1, z), 2 (x, z+1), 3 (x+1, z+1).
    """
    table = _bytes(program, CORNER_UV_TABLE, 32)
    if any(value not in (0, 15) for value in table):
        raise ValueError('Invalid Battling terrain corner table.')
    return [[(table[row * 8 + corner * 2], table[row * 8 + corner * 2 + 1]) for corner in range(4)] for row in range(4)]


# The renderer draws (0,3,1) with UV corners row[0], row[6], row[2] (80072ea8..80072ed8)
# and (0,2,3) with row[0], row[4], row[6] (80072f54..80072f84).
TERRAIN_TRIANGLES = ((0, 3, 1), (0, 2, 3))


def terrain_cell_texels(corner_table, orientation, tile):
    """Texels of a cell's four corners inside its 256x256 tile page.

    80072e64 keeps (word >> 16) & 0xf0f0, the tile's U and V, and ORs the
    corner offset of the orientation's table row onto it (80072eb8).
    """
    if not 0 <= orientation < 4 or not all(0 <= value < 16 for value in tile):
        raise ValueError('Invalid Battling terrain tile.')
    return [(tile[0] << 4 | u, tile[1] << 4 | v) for u, v in corner_table[orientation]]


def glyph_table(program):
    """The HUD font: glyph rectangles and the character lookup 8007e8ac.

    Table 80091230 holds 43 glyphs {u8 u, u8 v, u8 width, u8 height} in TIM 14.
    '0'..'9' map to glyphs 0..9 and 'A'..'Z' to 10..35; characters 0x20..0x3a
    otherwise go through jump table 8006fe1c, whose targets load the glyph
    index (`ori $a0, $zero, n` in the delay slot of `j 8007e93c`) or skip the
    character (8007e934). Every other character is skipped.
    """
    if struct.unpack('<2I', _bytes(program, GLYPH_LOOKUP, 8)) != (0x2483ffd0, 0x2c62000a) or struct.unpack('<I', _bytes(program, 0x8007e8d8, 4))[0] != 0x2c62001b:
        raise ValueError('Unexpected Battling glyph lookup.')
    table = _bytes(program, GLYPH_TABLE, GLYPH_COUNT * 4)
    glyphs = [dict(index=index, u=table[index * 4], v=table[index * 4 + 1], width=table[index * 4 + 2], height=table[index * 4 + 3]) for index in range(GLYPH_COUNT)]
    characters = [dict(character=chr(0x30 + digit), glyph=digit) for digit in range(10)]
    characters += [dict(character=chr(0x41 + letter), glyph=10 + letter) for letter in range(26)]
    for code, target in enumerate(struct.unpack('<27I', _bytes(program, GLYPH_JUMP_TABLE, 27 * 4)), 0x20):
        if 0x30 <= code <= 0x39 or target == 0x8007e934:
            continue
        jump, load = struct.unpack('<2I', _bytes(program, target, 8))
        if jump != 0x0801fa4f or load >> 16 != 0x3404 or load & 0xffff >= GLYPH_COUNT:
            raise ValueError('Unexpected Battling glyph lookup.')
        characters.append(dict(character=chr(code), glyph=load & 0xffff))
    return dict(glyphs=glyphs, characters=sorted(characters, key=lambda entry: entry['character']))


def sky_colours(program):
    """Sky gradient and ground clear colour set up at 80081ecc and 80081e00.

    The POLY_G4 at 80095580 spans the screen width from y 0 to the horizon
    with one colour on its top edge (r 80081f10, g 80081f1c, b 80081f20; the
    second vertex repeats it at 80081f2c) and another on its bottom edge
    (80081f38). 80081e00 clears the screen below the horizon line (80081e08) to
    one grey (80081e1c).
    """
    top = [_immediate(program, 0x80081f10, 2), _immediate(program, 0x80081f1c, 2), _immediate(program, 0x80081f20, 3)]
    second, bottom = _immediate(program, 0x80081f2c, 2), _immediate(program, 0x80081f38, 2)
    if second != top[0] | top[1] << 8 or max(top) > 255 or bottom & 0xff != top[2] or bottom >> 8 != top[2]:
        raise ValueError('Unexpected Battling sky colours.')
    ground = _immediate(program, 0x80081e1c, 2)
    if ground > 255:
        raise ValueError('Unexpected Battling ground colour.')
    return dict(top=top, bottom=[bottom & 0xff, bottom >> 8, top[2]], horizon=_immediate(program, 0x80081e08, 2), ground=[ground] * 3)


def nameplate_clut(program):
    """The 16 name-plate colours 800868e0 uploads from 80091814 to (0x3a0, 0x110)."""
    return list(struct.unpack('<16H', _bytes(program, NAMEPLATE_CLUT, 32)))


COMMON_TEXTURE_FILE_ID = 5
PORTRAIT_FILE_ID = 6
COMMON_TEXTURE_COUNT = 36


def decode_tim(blob):
    """Decode a standard 4- or 8-bpp TIM with one CLUT row into indices and CLUT words."""
    if len(blob) < 20 or struct.unpack_from('<I', blob, 0)[0] != 0x10:
        raise ValueError('Invalid Battling TIM.')
    flags = struct.unpack_from('<I', blob, 4)[0]
    if flags not in (8, 9):
        raise ValueError('Unsupported Battling TIM format.')
    bits = 4 if flags == 8 else 8
    size, clut_x, clut_y, clut_width, clut_height = struct.unpack_from('<I4H', blob, 8)
    if size != 12 + 2 * clut_width * clut_height or clut_height != 1 or clut_width != 1 << bits or 8 + size + 12 > len(blob):
        raise ValueError('Invalid Battling TIM CLUT.')
    clut = list(struct.unpack_from(f'<{clut_width}H', blob, 20))
    at = 8 + size
    size, x, y, width, height = struct.unpack_from('<I4H', blob, at)
    if size != 12 + 2 * width * height or not width or not height or at + size > len(blob):
        raise ValueError('Invalid Battling TIM image.')
    words = struct.unpack_from(f'<{width * height}H', blob, at + 12)
    per_word = 16 // bits
    indices = [[words[row * width + column // per_word] >> (column % per_word * bits) & ((1 << bits) - 1) for column in range(width * per_word)] for row in range(height)]
    return dict(bits=bits, clut=clut, clut_position=[clut_x, clut_y], position=[x, y], width=width * per_word, height=height, indices=indices)


def common_textures(disc):
    """The 36 TIMs of the common texture archive (dirs[0x30] id 5, unpacked at 80085560)."""
    archive = unpack(battling_file(disc, DATA_DIRECTORY, COMMON_TEXTURE_FILE_ID))
    count = struct.unpack_from('<I', archive, 0)[0]
    if count != COMMON_TEXTURE_COUNT:
        raise ValueError('Unexpected Battling texture archive.')
    offsets = list(struct.unpack_from(f'<{count}I', archive, 4)) + [len(archive)]
    if offsets != sorted(offsets) or offsets[0] < 4 + 4 * count:
        raise ValueError('Unexpected Battling texture archive.')
    return [decode_tim(archive[offsets[index]:offsets[index + 1]]) for index in range(count)]


def gear_images(data, offset):
    """A Gear's HUD images (80084eb4..80084fac).

    +0 256-colour CLUT, +0x200 the 22x22 8-bpp icon (11 words a row; drawn as
    stored for player 2 and with every row reversed for player 1,
    80084f10..80084f60), +0x3e4 the 64x8 4-bpp name plate (16 words a row).
    """
    if offset < 0 or offset + 0x4e4 > len(data):
        raise ValueError('Truncated Battling Gear images.')
    clut = list(struct.unpack_from('<256H', data, offset))
    icon = [list(data[offset + 0x200 + row * 22:offset + 0x200 + row * 22 + 22]) for row in range(22)]
    plate = [[data[offset + 0x3e4 + row * 32 + column // 2] >> (column % 2 * 4) & 15 for column in range(64)] for row in range(8)]
    return dict(clut=clut, icon=icon, nameplate=plate)


def gear_portrait(disc, gear):
    """A Gear's 60x64 selection portrait (dirs[0x30] id 6: 0x1000 bytes a Gear, 8007efb4).

    0x100 bytes of 128 CLUT words, then 64 rows of 30 words of 8-bpp pixels.
    The select screen uploads the CLUT to (0x200, 0x1ff - gear) and the image
    to (0x1a0 + 0x20 * (gear / 7), 0x40 * (gear % 7)). A pixel above 127 reads
    VRAM past the 128 CLUT words; `overflow` lists the pixel values that do.
    """
    if not 0 <= gear < GEAR_COUNT:
        raise ValueError(f'Unknown Battling Gear {gear}.')
    portraits = battling_file(disc, DATA_DIRECTORY, PORTRAIT_FILE_ID)
    if len(portraits) < GEAR_COUNT * 0x1000:
        raise ValueError('Truncated Battling portrait file.')
    record = portraits[gear * 0x1000:(gear + 1) * 0x1000]
    indices = [list(record[0x100 + row * 60:0x100 + row * 60 + 60]) for row in range(64)]
    overflow = sorted({index for row in indices for index in row if index >= 128})
    return dict(clut=list(struct.unpack_from('<128H', record, 0)), indices=indices, overflow=overflow)
