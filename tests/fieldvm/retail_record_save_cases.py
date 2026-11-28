# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for a memory-card save made between two field record steps.

Each case takes a running game's save record (validate_memory_card_save.live_record: the kernel image with random campaign
words, its item stacks made consistent so the typed campaign reads them back), puts it at [8005a39c] in the field sandbox
of retail_record_frame_cases.py with a random variable bank 800c3a68, runs the record step 800a31e8 once (unless the case
is frozen), then lets the field write some variables through 800a3074 as scripts do between two steps. The record as that
leaves it is saved by the menu program's File / Save (801cbd90: 801cba4c, 801e4a28, the sum) in the sandbox of
validate_memory_card_save.py, which gives the card file. The record bank +0x1930 was copied before the step's clock, Gear
places and published words 0xc..0x22, and the later writes reach only the bank, so the file holds the record's words, not
the bank's.

usage: retail_record_save_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import retail_field_cases as base
import retail_record_frame_cases as step
import validate_memory_card_save as card

RECORD_SIZE, WRITE = 0x2358, 0x800a3074


def consistent_banks(record):
    """A stack holds 1..99 units and the campaign keeps one count per item id: every stack of an id gets the same count."""
    for ids, counts, slots in base.ITEM_BANKS:
        for slot in range(slots):
            item, count = record[ids + slot], record[counts + slot]
            if item not in (0, 255) and count > 0: record[counts + slot] = 1 + item * 7 % 99


def call(cpu, function, *arguments):
    for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1), arguments): cpu.reg_write(register, value)
    cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, step.RETURN)
    cpu.emu_start(function, step.RETURN, count=200000)
    if cpu.reg_read(UC_MIPS_REG_PC) != step.RETURN: raise RuntimeError(f'{function:08x} did not return')


def field_step(sandbox, case, record):
    """retail_record_frame_cases.run over a whole save record: the step's inputs that the record also holds (the party
    characters at +0x1d34, the in-Gear bytes, variables 2 and 8, the resume words) are the record's own."""
    cpu = sandbox.cpu; cpu.mem_write(0, sandbox.snapshot); w, r = sandbox.w, sandbox.r
    w(step.VARS, bytes.fromhex(case['vars'])); w(0x800adbf8, struct.pack('<I', step.SCRIPT_FILE)); w(step.SCRIPT_FILE, bytes(0x100))
    w(0x8005a39c, struct.pack('<I', step.CAMPAIGN)); w(step.CAMPAIGN, bytes(record))
    w(step.FROZEN, bytes([case['frozen']])); w(step.PAD, struct.pack('<H', case['pad'])); w(step.ACCUMULATED, struct.pack('<H', case['accumulated']))
    w(step.CHARACTERS, struct.pack('<3I', *case['characters'])); w(step.PARTY, struct.pack('<3I', *case['party']))
    w(step.COUNTER, struct.pack('<H', case['counter'])); w(step.RESULT, bytes([case['result']])); w(step.FIELD, struct.pack('<I', case['field'] & 0xffffffff)); w(step.MUSIC, struct.pack('<I', case['music']))
    w(step.PITCH, struct.pack('<h', case['pitch'])); w(step.HEADING, struct.pack('<h', case['heading'])); w(step.CONTROLLED, struct.pack('<I', case['controlled']))
    w(0x800afb10, struct.pack('<I', step.ACTORS))
    for actor, words in enumerate(case['actors']):
        script = step.ENTITIES + actor * 0x200
        w(step.ACTORS + actor * 0x5c + 0x4c, struct.pack('<I', script))
        w(script + 0x10, struct.pack('<h', words['layer'])); w(script + 0x20, struct.pack('<3i', *words['position'])); w(script + 0x106, struct.pack('<H', words['direction']))
    w(step.CLOCK_TICKS, struct.pack('<I', case['clock_ticks'])); w(step.CLOCK_MODE, struct.pack('<I', case['clock_mode']))
    hours, minutes, seconds = case['play']
    w(step.HOURS, bytes([hours])); w(step.MINUTES, bytes([minutes])); w(step.SECONDS, bytes([seconds]))
    call(cpu, step.ROUTINE)
    for variable, value in case['writes']: call(cpu, WRITE, variable, value)
    return bytes(r(step.CAMPAIGN, RECORD_SIZE)), r(step.VARS, 0x400).hex()


def main():
    image, out = sys.argv[1], sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 40
    f = card.files(image); codes = card.Card(f); sandbox = base.Sandbox(image)
    rng = random.Random(0x5a7e); cases = []; differing = 0
    for index in range(count):
        record = bytearray(card.live_record(f, rng, codes, True)); consistent_banks(record)
        case = step.generate(rng); case['seed'] = index
        vars_ = bytearray.fromhex(case['vars'])
        # Variable 0 names the card's location line (kernel directory 16 file 11 has about 30): the bank's too, as the
        # step copies it into the record.
        struct.pack_into('<H', vars_, 0, rng.randrange(30)); case['vars'] = vars_.hex()
        case['characters'] = list(record[0x1d34:0x1d37]); case['in_gear'] = list(record[0x22b1:0x22b4])
        late = [0xa, 0xc, 0xe, 0x1e, 0x20, 0x22] + list(range(0x2a, 0x3c, 2))
        case['writes'] = [(rng.choice(late) if rng.random() < 0.5 else rng.randrange(0x200) * 2, rng.randrange(0x10000)) for _ in range(rng.randrange(6))]
        before = bytes(record)
        after, bank = field_step(sandbox, case, record)
        party = rng.choice(((0, 1, 0xff), (0, 2, 3), (4, 0xff, 0xff), (rng.randrange(11), rng.randrange(11), rng.randrange(11))))
        slot = rng.randrange(15); play_time = rng.randrange(1 << 32); enemy = rng.randbytes(0x20); disc_number = rng.choice((1, 2))
        header, name, _, data, _ = card.retail_save(f, after, play_time, enemy, party, slot, struct.unpack_from('<H', after, 0x1930)[0], disc_number)
        assert name == card.Card.name(slot)
        # The record lags the bank: a save of the bank would differ wherever the two do.
        if after[0x1930:0x1d30] != bytes.fromhex(bank): differing += 1
        case.update(record=before.hex(), record_after=after.hex(), bank_after=bank, card=(header + data).hex(), party_summary=list(party), slot=slot,
                    play_time=play_time, enemy_words=enemy.hex(), disc=disc_number)
        cases.append(case)
    Path(out).write_text(json.dumps(dict(cases=cases)))
    print(f'{len(cases)} record-save cases ({sum(c["frozen"] for c in cases)} frozen, {differing} whose record bank differs from the bank) -> {out}')


if __name__ == '__main__':
    main()
