# SPDX-License-Identifier: AGPL-3.0-only
"""Original end-disc menu, forced card disc and drive check; fixtures do not qualify late-story gameplay.

Uses an earned card supplied by --card, the original save/load routines, and the original prompt/check functions.
Only menu presentation, answer input and physical insertion are stubbed. Outputs cards for the C# contract.
"""
import argparse
import json
import struct
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_V0
import validate_memory_card_save as C


def drive(f, current, parameter, answers=None):
    cpu = C.machine(f, 1, (0, 255, 255), current)
    inserted = [current]
    shown, requested, flags = [], [], []
    feed = list(answers or [])

    def ret(value=0):
        cpu.reg_write(UC_MIPS_REG_V0, value)
        cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))

    def hook(_, address, size, user):
        a0 = cpu.reg_read(C.UC_MIPS_REG_A0)
        if address == 0x80028530:
            # The existing CD stub runs first; the physical drive can now contain the requested disc.
            cpu.reg_write(UC_MIPS_REG_V0, inserted[0])
        elif address == 0x801d2f4c:
            shown.append(a0); ret()
        elif address == 0x801e93a0:
            requested.append(a0); inserted[0] = a0; ret()
        elif address == 0x801cacf8:
            assert feed, 'unexpected extra question'
            shown.append(a0); ret(feed.pop(0))
        elif address == 0x801c531c:
            flags.append(list(cpu.mem_read(C.P(0x801e96a4), 2))); ret()
        elif address in (0x801d1e80, 0x801d22f4, 0x801e92cc, 0x801d32b4, 0x801c7bf4, 0x801d2484):
            ret()

    for address in (0x80028530, 0x801d2f4c, 0x801e93a0, 0x801cacf8, 0x801c531c,
                    0x801d1e80, 0x801d22f4, 0x801e92cc, 0x801d32b4, 0x801c7bf4, 0x801d2484):
        cpu.hook_add(UC_HOOK_CODE, hook, begin=address, end=address)
    C.call(cpu, 0x801c57a4 if answers is not None else 0x801c8694, parameter)
    assert not feed
    return dict(current=current, parameter=parameter, selected=inserted[0], shown=shown, requested=requested,
                saving_flags=flags, flags_after=list(cpu.mem_read(C.P(0x801e96a4), 2)))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('image'); parser.add_argument('--card', required=True); parser.add_argument('--out', required=True)
    args = parser.parse_args(); f = C.files(args.image)
    party = (0, 255, 255)
    card = Path(args.card).read_bytes()
    total, record, play_time, enemy = C.retail_load(f, card, f['kernel'][:C.RECSIZE], party)
    assert total == card[-1], 'the earned source card must pass the original checksum'
    cases = []
    for current, forced in ((1, False), (2, False), (1, True), (2, True)):
        header, name, temporary, data, after = C.retail_save(f, record, play_time, enemy, party, 0,
                                                          struct.unpack_from('<H', record, 0x1930)[0], current, forced)
        expected = 2 if forced else current
        assert struct.unpack_from('<H', after, 0x19d4)[0] == expected - 1
        cases.append(dict(current=current, forced=forced, saved_disc=expected, record=record.hex(),
                          play_time=play_time, party=list(party), card=(header + data).hex()))
    checks = [drive(f, current, word) for current in (1, 2) for word in (0, 1)]
    for case in checks:
        required = case['parameter'] + 1
        assert case['selected'] == required
        assert case['shown'] == ([] if case['current'] == required else [0x83 + case['parameter'] * 3])
        assert case['requested'] == ([] if case['current'] == required else [required])
    prompt_save = drive(f, 1, 0, [0])  # right answer: save, then require Disc 2
    prompt_decline = drive(f, 1, 0, [1, 1])  # left No, then left Yes: decline, still require Disc 2
    assert prompt_save['shown'] == [0x7d, 0x86] and prompt_save['saving_flags'] == [[1, 1]]
    assert prompt_decline['shown'] == [0x7d, 0x80, 0x86] and not prompt_decline['saving_flags']
    assert prompt_save['requested'] == prompt_decline['requested'] == [2]
    assert prompt_save['flags_after'] == prompt_decline['flags_after'] == [0, 0]
    Path(args.out).write_text(json.dumps(dict(cases=cases, checks=checks, prompt_save=prompt_save, prompt_decline=prompt_decline)))
    print('XENO_RETAIL_DISC_BOUNDARY_PASS cards=4 drive_checks=4 prompt_save=1 prompt_decline=1 forced_disc=2')


if __name__ == '__main__':
    main()
