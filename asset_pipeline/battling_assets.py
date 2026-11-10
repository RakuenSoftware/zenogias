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
