# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle's readiness and turn order.

Runs the battle overlay (disc 1 file 38, base 8006faf0, with the main executable) in a MIPS sandbox (unicorn) over
generated battle states and many rounds of the main loop's turn timing, and writes the cases as JSON.
`BattleVmTests turnorder` replays every round on the typed rules (XenogearsCombatRules: TickReadiness, SelectReady,
ReloadReadiness) and compares every modelled cell after every round.

One round, as the battle main loop 80071388..800713a4 plays it:
* the frame 800716d8 -> 800be790 runs the HUD tick 8008a9c0 once per vertical blank (the round's `blanks`); in HUD mode
  1 it calls 8008a274, which runs the readiness step 8007171c while 800ccc58 is set. Here 8007171c runs `blanks` times
  with 800d3298 (the step's enable byte) as the round gives it.
* 800723e0: the forced actor 800d2dc0, else the walk of the turn order 800d2dd8 from the cursor 800d2dd7 for a ready
  byte (800d2de4) of 1; work +2d3 = actor + 1 (0: no one). The turn routine 80071b94 is stubbed (its entry
  80071bf0..80071c04 does +2d3 -= 1, run here).
* a turn ends with the reload 800718bc (ready byte 0 unless ffh, 80098af8 with the real rand 8003fa38 and the
  party-control release 80094d24, readiness 800d2e06 and saved readiness 800d2df0). Before it the round may write the
  last evaluated record index 800d2caa and party statuses (+7ch bits 2 and c000h), as the turn's actions would.

Entity cells (800ccce8 + slot*170h): +5a agility, +13c Gear agility, +15a flags (80h: the Gear's agility), +7a commands,
+7c/+80/+84/+86 statuses, +15c stop ticks; the party's copied attack banks [800c34b0] + 1058h + slot*5f0h (on foot,
38 records) and + 2228h + slot*690h (Gear, 42 records), byte 27h of each; 800c3aa4 + slot*2 the loader's command words;
800d2dcc filled bytes, 800d2e1c half-step words; 8005a1fc the rand seed.

usage: retail_turn_order_cases.py disc1.bin out.json [states] [rounds]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

BASE, RETURN = 0x8006faf0, 0x80001000
ENT, ENTITY_POINTER, WORK_POINTER, WORK = 0x800ccce8, 0x800c34b0, 0x800c3eac, 0x80150000
SEED, FILLED, READY, READINESS, SAVED, HALF = 0x8005a1fc, 0x800d2dcc, 0x800d2de4, 0x800d2e06, 0x800d2df0, 0x800d2e1c
ENABLE, CURSOR, ORDER, FORCED, FOLLOW_UP, RECORD, COMMANDS = 0x800d3298, 0x800d2dd7, 0x800d2dd8, 0x800d2dc0, 0x800d39e0, 0x800d2caa, 0x800c3aa4
FOOT, GEAR = ENT + 0x1058, ENT + 0x2228
P = lambda address: address & 0x1fffffff


class Machine:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            exe = disc.executable(); battle = unpack(disc.file(38))
        load, size = struct.unpack_from('<II', exe, 24)
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000)
        cpu.mem_write(P(load), exe[2048:2048 + size]); cpu.mem_write(P(BASE), battle)
        cpu.mem_write(P(RETURN), struct.pack('<2I', 0x03e00008, 0))
        def turn(machine, address, size, data):
            # 80071b94 stubbed: return at once (the round plays the turn's reload itself).
            machine.reg_write(UC_MIPS_REG_V0, 0); machine.reg_write(UC_MIPS_REG_PC, machine.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE, turn, begin=0x80071b94, end=0x80071b94)
        # 80072504 (jal 80071b94) is reached through branch delay slots, where unicorn's `until` does not stop.
        def chosen(machine, address, size, data):
            self.stopped = True; machine.emu_stop()
        cpu.hook_add(UC_HOOK_CODE, chosen, begin=0x80072504, end=0x80072504)
        def unmapped(uc, access, address, size, value, data): uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))

    def reset(self):
        self.cpu.mem_write(0, self.snapshot)
        self.w(ENTITY_POINTER, struct.pack('<I', ENT)); self.w(WORK_POINTER, struct.pack('<I', WORK))
    def w(self, address, data): self.cpu.mem_write(P(address), bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(P(address), size))
    def b(self, address): return self.r(address, 1)[0]
    def h(self, address): return struct.unpack('<H', self.r(address, 2))[0]
    def wb(self, address, value): self.w(address, bytes([value & 0xff]))
    def wh(self, address, value): self.w(address, struct.pack('<H', value & 0xffff))
    def call(self, start, a0=0):
        cpu = self.cpu; cpu.reg_write(UC_MIPS_REG_A0, a0); cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(start, RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{start:08x} did not return')
    def select(self):
        cpu = self.cpu; cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN); self.stopped = False
        cpu.emu_start(0x800723e0, RETURN, count=200000)
        if not self.stopped: raise RuntimeError('800723e0 did not reach 80072504')
        return self.b(WORK + 0x2d3) - 1


def entity(slot, offset): return ENT + slot * 0x170 + offset


def snapshot(m, slots):
    """The modelled cells after a round."""
    cells = dict(seed=struct.unpack('<I', m.r(SEED, 4))[0], cursor=m.b(CURSOR), forced=m.b(FORCED), slots=[])
    for slot in slots:
        cells['slots'].append(dict(slot=slot, readiness=m.h(READINESS + slot * 2), saved=m.h(SAVED + slot * 2), ready=m.b(READY + slot),
                                   half=m.h(HALF + slot * 2), status7c=m.h(entity(slot, 0x7c)), stop=m.b(entity(slot, 0x15c)),
                                   commands=m.h(entity(slot, 0x7a))))
    return cells


def state(rng, index):
    """One generated battle: filled slots, their timing and statuses, the banks' byte 27h."""
    filled = [rng.random() < (0.9 if slot < 3 else 0.55) for slot in range(11)]
    if not any(filled[3:]): filled[3] = True
    if not any(filled[:3]): filled[0] = True
    slots = []
    for slot in range(11):
        mounted = slot < 3 and filled[slot] and rng.random() < 0.25
        s7c = rng.choice([0] * 6 + [0x1000, 0x2000, 0x80, 0x1000 | 0x2000, 2, 0x4000, 0x8000, 0x2002])
        s80 = rng.choice([0] * 8 + [0x1000, 0x2000])
        s84 = rng.choice([0] * 4 + [0x8000, 0x4000, 0x8000 | 0x4000]); s86 = rng.choice([0] * 9 + [0x8000])
        slots.append(dict(slot=slot, filled=filled[slot], mounted=mounted,
                          agility=rng.choice([rng.randrange(1, 20), rng.randrange(256), 0]), gear_agility=rng.randrange(256),
                          status7c=s7c, status80=s80, status84=s84, status86=s86, stop=rng.choice([0, 1, 2, 3, rng.randrange(256)]),
                          commands=rng.randrange(0x10000), commands_default=rng.randrange(0x10000),
                          readiness=rng.choice([rng.randrange(1, 170), rng.randrange(0x10000), 0, 1, 2]), saved=rng.randrange(1, 170),
                          ready=0 if filled[slot] else 0xff, half=rng.choice([0, 0, 1])))
    order = list(range(11)); rng.shuffle(order)
    delays = [rng.choice([0] * 6 + [1, 2, 3, -5, 59, rng.randrange(-128, 128)]) for _ in range(3 * (38 + 42))]
    return dict(index=index, seed=rng.randrange(1 << 32), cursor=rng.randrange(11), order=order, record=rng.randrange(80),
                forced=0, slots=slots, delays=delays)


def load(m, s):
    m.reset()
    m.w(SEED, struct.pack('<I', s['seed'])); m.wb(CURSOR, s['cursor']); m.w(ORDER, bytes(s['order'])); m.wb(FORCED, 0); m.wh(FOLLOW_UP, 0)
    m.wb(RECORD, s['record']); m.wb(ENABLE, 1)
    for c in s['slots']:
        slot = c['slot']; m.wb(FILLED + slot, 1 if c['filled'] else 0)
        if not c['filled']:
            m.wb(READY + slot, 0xff); continue
        m.wb(entity(slot, 0x5a), c['agility']); m.wb(entity(slot, 0x13c), c['gear_agility']); m.wb(entity(slot, 0x15a), 0x80 if c['mounted'] else 0)
        for offset, name in ((0x7a, 'commands'), (0x7c, 'status7c'), (0x80, 'status80'), (0x84, 'status84'), (0x86, 'status86')): m.wh(entity(slot, offset), c[name])
        m.wb(entity(slot, 0x15c), c['stop']); m.wh(READINESS + slot * 2, c['readiness']); m.wh(SAVED + slot * 2, c['saved'])
        m.wb(READY + slot, c['ready']); m.wh(HALF + slot * 2, c['half'])
        if slot < 3:
            m.wh(COMMANDS + slot * 2, c['commands_default'])
            for record in range(38): m.w(FOOT + slot * 0x5f0 + record * 0x28 + 0x27, struct.pack('<b', s['delays'][slot * 38 + record]))
            for record in range(42): m.w(GEAR + slot * 0x690 + record * 0x28 + 0x27, struct.pack('<b', s['delays'][114 + slot * 42 + record]))


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 400; rounds = int(sys.argv[4]) if len(sys.argv) > 4 else 120
    m = Machine(image); rng = random.Random(0x171c); cases = []
    for index in range(count):
        s = state(rng, index); load(m, s); slots = [c['slot'] for c in s['slots'] if c['filled']]
        steps = []
        for round_ in range(rounds):
            step = dict(blanks=rng.choice([1, 1, 1, 2, 3, 5]), enabled=0 if rng.random() < 0.05 else 1,
                        forced=rng.choice(slots) + 1 if rng.random() < 0.03 else 0)
            m.wb(ENABLE, step['enabled'])
            for _ in range(step['blanks']): m.call(0x8007171c)
            if step['forced']: m.wb(FORCED, step['forced'])
            actor = m.select(); step['actor'] = actor
            if actor >= 0:
                # 80071bf0..80071c04: the turn clears the step's enable byte and +2d3 becomes the actor.
                m.wb(ENABLE, 0); m.wb(WORK + 0x2d3, actor)
                # The turn's actions: the last evaluated record, and party control statuses changed now and then.
                step['record'] = rng.choice([rng.randrange(38), rng.randrange(42), 0, rng.randrange(98)])
                step['statuses'] = []
                if rng.random() < 0.15:
                    target = rng.randrange(3)
                    if s['slots'][target]['filled']:
                        value = rng.choice([0, 2, 0x4000, 0x8000, 0x4002, m.h(entity(target, 0x7c)) ^ 2])
                        step['statuses'].append(dict(slot=target, status7c=value)); m.wh(entity(target, 0x7c), value)
                m.wb(RECORD, step['record'])
                party = actor < 3
                index_ = (114 + actor * 42 if s['slots'][actor]['mounted'] else actor * 38) + step['record'] if party else 0
                if party and index_ >= 240:
                    step['reload'] = 'outside'; steps.append(step); break
                m.call(0x800718bc); m.wb(ENABLE, 1)
            step['after'] = snapshot(m, slots); steps.append(step)
        s['rounds'] = steps; cases.append(s)
    Path(out).write_text(json.dumps(dict(cases=cases)))
    print('TURN_ORDER_RETAIL', 'states', len(cases), 'rounds', sum(len(c['rounds']) for c in cases),
          'turns', sum(1 for c in cases for r in c['rounds'] if r['actor'] >= 0))


if __name__ == '__main__':
    main()
