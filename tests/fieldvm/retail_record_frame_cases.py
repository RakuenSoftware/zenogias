# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field frame's record step 800a31e8 (FieldInterpreter.RecordFrame).

Calls the original routine (field overlay, base 8006faf0) in the MIPS sandbox of retail_field_cases.py over generated
states and records every word it reads and writes: the frozen byte 800b02c8, the pad words 800afe9c / 800afc6c, the
party characters 80062590 and the record's +0x1d34 copy, the resume words +0x231a..+0x2322 and the record's variable
copies +0x1932 / +0x1938 (800a30fc) and the rest of the record's bank +0x1930, 8005941c, the result byte 800594d0, the field 8004f34c, the music 8004f324, the
camera pitch 800af9fc and view heading 800af98c, the controlled actor 800b226c and the actors' +0x10 / +0x20..+0x28 /
+0x106, the party actors 8005a444 and the in-Gear bytes +0x22b1 (8009fee4), the game clock 8004f318 / 8004f328, the
play-time bytes 80059418 / 80059420 / 80059484, and the whole variable bank 800c3a68.

usage: retail_record_frame_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base

RETURN, ACTORS, ENTITIES, VARS, SCRIPT_FILE = base.RETURN, base.ACTORS, base.ENTITIES, base.VARS, base.SCRIPT_FILE
ACTOR_COUNT = 4
ROUTINE = 0x800a31e8
CAMPAIGN = 0x80160000
FROZEN, PAD, ACCUMULATED, CHARACTERS, PARTY = 0x800b02c8, 0x800afe9c, 0x800afc6c, 0x80062590, 0x8005a444
COUNTER, RESULT, FIELD, MUSIC, PITCH, HEADING, CONTROLLED = 0x8005941c, 0x800594d0, 0x8004f34c, 0x8004f324, 0x800af9fc, 0x800af98c, 0x800b226c
CLOCK_TICKS, CLOCK_MODE = 0x8004f318, 0x8004f328
SECONDS, MINUTES, HOURS = 0x80059418, 0x80059420, 0x80059484


def play_clock(ticks):
    seconds = min(ticks // 60, 100 * 3600)
    return seconds // 3600, seconds // 60 % 60, seconds % 60


def generate(rng):
    ticks = rng.choice([0, 59, 60, 3599 * 60, 3600 * 60, 360000 * 60 - 1, 360000 * 60, 400000 * 60, rng.randrange(1 << 32)])
    return dict(
        frozen=rng.choice([0, 0, 0, 0, 1]), pad=rng.randrange(0x10000), accumulated=rng.randrange(0x10000),
        characters=[rng.choice([0, 1, 2, 5, 10, 0xff]) for _ in range(3)], record1d34=[rng.randrange(256) for _ in range(3)],
        in_gear=[rng.choice([0, 0, 1]) for _ in range(3)], party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)],
        record_entry=rng.randrange(0x10000), record_camera=rng.randrange(0x10000), resume=[rng.randrange(0x10000) for _ in range(5)],
        counter=rng.randrange(0x10000), result=rng.randrange(256), field=rng.choice([rng.randrange(0x10000), rng.randrange(0x400), rng.randrange(0x400) | 0x4000, rng.randrange(1 << 32)]),
        music=rng.randrange(1 << 32), pitch=rng.randrange(-0x8000, 0x8000), heading=rng.randrange(-0x8000, 0x8000), controlled=rng.randrange(ACTOR_COUNT),
        actors=[dict(direction=rng.randrange(0x10000), layer=rng.randrange(-2, 4), position=[rng.randrange(-(1 << 31), 1 << 31) for _ in range(3)]) for _ in range(ACTOR_COUNT)],
        clock_ticks=rng.choice([0, 0x1d, 0x1e, 0x1f, rng.randrange(0x40)]), clock_mode=rng.choice([0, 4, 0x80, 0x84, 0xff, rng.randrange(256)]),
        play_ticks=ticks, play=list(play_clock(ticks)),
        vars=bytes(rng.randrange(256) for _ in range(0x400)).hex(), record_vars=bytes(rng.randrange(256) for _ in range(0x400)).hex(),
    )


def run(sandbox, case):
    cpu = sandbox.cpu; cpu.mem_write(0, sandbox.snapshot); w, r = sandbox.w, sandbox.r
    vars_ = bytearray.fromhex(case['vars'])
    # The clock's variable 0xa: seconds around the minute's end and both directions' edges.
    struct.pack_into('<H', vars_, 0xa, random.Random(case['seed']).choice([0x0000, 0x003b, 0x003c, 0x003d, 0x00ff, 0xff3c, 0x0100, 0x0500, 0xffff]))
    case['vars'] = vars_.hex()
    w(VARS, vars_); w(0x800adbf8, struct.pack('<I', SCRIPT_FILE)); w(SCRIPT_FILE, bytes(0x100))
    w(FROZEN, bytes([case['frozen']])); w(PAD, struct.pack('<H', case['pad'])); w(ACCUMULATED, struct.pack('<H', case['accumulated']))
    w(CHARACTERS, struct.pack('<3I', *case['characters'])); w(PARTY, struct.pack('<3I', *case['party']))
    w(0x8005a39c, struct.pack('<I', CAMPAIGN)); w(CAMPAIGN + 0x1930, bytes.fromhex(case['record_vars'])); w(CAMPAIGN + 0x1d34, bytes(case['record1d34'])); w(CAMPAIGN + 0x22b1, bytes(case['in_gear']))
    w(CAMPAIGN + 0x1932, struct.pack('<H', case['record_entry'])); w(CAMPAIGN + 0x1938, struct.pack('<H', case['record_camera']))
    w(CAMPAIGN + 0x231a, struct.pack('<5H', *case['resume']))
    w(COUNTER, struct.pack('<H', case['counter'])); w(RESULT, bytes([case['result']])); w(FIELD, struct.pack('<I', case['field'] & 0xffffffff)); w(MUSIC, struct.pack('<I', case['music']))
    w(PITCH, struct.pack('<h', case['pitch'])); w(HEADING, struct.pack('<h', case['heading'])); w(CONTROLLED, struct.pack('<I', case['controlled']))
    w(0x800afb10, struct.pack('<I', ACTORS))
    for actor, words in enumerate(case['actors']):
        script = ENTITIES + actor * 0x200
        w(ACTORS + actor * 0x5c + 0x4c, struct.pack('<I', script))
        w(script + 0x10, struct.pack('<h', words['layer'])); w(script + 0x20, struct.pack('<3i', *words['position'])); w(script + 0x106, struct.pack('<H', words['direction']))
    w(CLOCK_TICKS, struct.pack('<I', case['clock_ticks'])); w(CLOCK_MODE, struct.pack('<I', case['clock_mode']))
    hours, minutes, seconds = case['play']
    w(HOURS, bytes([hours])); w(MINUTES, bytes([minutes])); w(SECONDS, bytes([seconds]))
    cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
    cpu.emu_start(ROUTINE, RETURN, count=200000)
    if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError('800a31e8 did not return')
    case['after'] = dict(
        vars=r(VARS, 0x400).hex(), accumulated=struct.unpack('<H', r(ACCUMULATED, 2))[0], record1d34=list(r(CAMPAIGN + 0x1d34, 3)),
        resume=list(struct.unpack('<5H', r(CAMPAIGN + 0x231a, 10))), record_entry=struct.unpack('<H', r(CAMPAIGN + 0x1932, 2))[0], record_camera=struct.unpack('<H', r(CAMPAIGN + 0x1938, 2))[0],
        record_bank=r(CAMPAIGN + 0x1930, 0x400).hex(), clock_ticks=struct.unpack('<I', r(CLOCK_TICKS, 4))[0], clock_mode=struct.unpack('<I', r(CLOCK_MODE, 4))[0])
    return case


def main():
    image, out = sys.argv[1], sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 600
    sandbox = base.Sandbox(image); rng = random.Random(0x31e8); cases = []
    for index in range(count):
        case = generate(rng); case['seed'] = index
        cases.append(run(sandbox, case))
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} record-step cases ({sum(c["frozen"] for c in cases)} frozen) -> {out}')


if __name__ == '__main__':
    main()
