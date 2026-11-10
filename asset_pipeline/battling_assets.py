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


def battling_gears(disc):
    """Return the 49 Gears of the Battling program with their rule records."""
    program = unpack(disc.file(PROGRAM_FILE))
    if struct.unpack_from('<I', program, PROGRAM_ENTRY - PROGRAM_BASE)[0] != 0x27bdffc0:
        raise ValueError('This disc does not hold the expected Battling program.')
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
    return dict(bones=bones, model_pack=models_at, model_blocks=block_count, textures=textures_at, parameters=parameters_at,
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
