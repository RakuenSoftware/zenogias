# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle's turn kinds: skipped turns, the automatic party turn and the turn-end results.

Runs the battle overlay (disc 1 file 38, base 8006faf0, with the main executable) in a MIPS sandbox (unicorn):

* party dispatch 80072028..800720f8 (inside the turn routine 80071b94, after the status expiry 80099890): the entity's
  +7c & 2080h or +80 & 1000h skips the turn (-> 800720f8, no count), +80 & 2000h calls the automatic turn 80080c94,
  anything else the command phase 80080160; 800720a8..800720d8 then add one to 8005941c when +2ea is set. Both phases
  are hooked (they return at once, leaving +2ea as the case set it).
* enemy dispatch 80071d8c..80071e0c: the same test decides whether the decided plan is played (80079778, hooked).
* the automatic turn 80080c94(slot) up to its wait loop 800810f0, with the real chooser 8009bac4, the target test
  80083ff4, 8001bd40, rand 8003fa38, the guard 8009aa44 and 8009ab00; the drawing / movement calls are stubs and the
  attack 80087af0, the Ether 8008add0 and the Gear 800826cc are recorded with their arguments.
* the turn-end results 8009ada0(slot, out): HP, EP and fuel amounts and the return.
* the Gear call 800826cc(slot) with the real 80088490, 8009aefc, 8009b104, 800883ac and 80089c48 (the drawing 800baf48 is a
  stub): the rows and formation counts, the pilot's and the enemies' statuses, the Gear HP of loadout 7, 800d2caa, the
  mounted bytes and the field mount bytes 8006f8e5 under the body byte 80059179 (0, 1 or 2).
* context type 5, 80078d48(a0, row): 800d39e0 = the row's word +6.
* the follow-up pass 80072324 with 800d39e0 set and s2 = -1 (s2_chain): its first store (or none without a slot 3..10);
  the turn routine's entry 80071b94..80071c08 on its own (80085350 and 80071a08 stubbed): +2d3 = 0 leaves at once
  (80072254), else +2d3 - 1 is the actor.
* s2_chain: every instruction writing s2 in the frames between the field main loop's s2 = -1 (8007816c) and 80072324
  (none), from the disc's field overlay (file 36), executable and battle overlay.
* module_clear: the module switch 80019acc (field 1, battle 2, world map 3: table 8001808c, 16 bytes each: entry, code end,
  BSS end, clear flag) at 80019b4c..80019b6c over a RAM of 55h bytes: with the flag set, 80019560 zeroes the module's BSS
  from code end + 4 to BSS end before the overlay is read (80019b74); the heap starts at BSS end + 4 (80019bdc 80031b10).
  The battle's BSS (800c3a70..800d39f0) holds 800c3d64, so every battle starts with it 0; the world map's heap
  (from 8009d810) covers the field bank 800c3a68..800c4267.
* field_bank: field init 80070b3c..80070bb4 (field overlay) loads 800c3a68.. from the record's +1930h words: 800c3d64.
* gear_rows: 800881b8(slot, target), the mounted row move, on random rows, counts and Gear spots.
* foot_rows: 80087edc(slot, target), the on-foot row move, on random rows (eight), counts (0..5), member bytes, mounted
  bytes and row spots (config +4 + row*20h).
* approaches: 80078b34(slot, context, target), an approach / relocate of the plan, with 800877e0, 800bc404 and 800785d4
  stubbed: the row move it calls (80087edc / 800881b8 / none) by the context's delay byte (800d2e60), the actor's mounted
  byte and the target's.
* first_inputs: 80087af0 up to 80085388: 800c3e18, the mounted byte and the character byte decide 80087edc / 800881b8.
* command_tables: 800802bc..800804f0, the slot's command table with characters 4 and 7 and the ammunition bytes.
* popups: 800be538(slot, hp, ep, fuel) with no drawing record or a Gear body record (+48 = 0): the numbers 800bd3ac starts
  (800bf6f8, 800be790, 800be0dc stubbed; 800245d8 real) and the record's +af / +64.

usage: retail_turn_kind_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED, UcError
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_S1, UC_MIPS_REG_S2

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

BATTLE, RETURN = 0x8006faf0, 0x80001000
WORK_POINTER, WORK, ENTITY_POINTER, ENT = 0x800c3eac, 0x80150000, 0x800c34b0, 0x800ccce8
SEED, COUNTER, FILLED, PLACE, MOUNT, ROUTE_POINTER, ROUTES = 0x8005a1fc, 0x8005941c, 0x800d2dcc, 0x800c3eb4, 0x800d32a1, 0x800d3364, 0x80160000
TARGET, LEVEL, LAST_RECORD, MESSAGE, CHARACTERS, ABILITIES = 0x800c3e2c, 0x800d2c34, 0x800d2caa, 0x800d2caf, 0x800d2d24, 0x8006ecf4
WORK2_POINTER, WORK2, COSTS = 0x800d2d28, 0x80170000, 0x800cdd53
ROWS, BODY_BYTE, PARTY_IDS, FIELD_MOUNT, WORK3_POINTER, WORK3, RECORD = 0x800d301c, 0x80059179, 0x8006f368, 0x8006f8e5, 0x800c3ea4, 0x80190000, 0x800c3eb4
P = lambda address: address & 0x1fffffff
# Calls of the automatic turn that only draw, move or wait: they return 0.
STUBS = (0x80085350, 0x80071a08, 0x800baf48, 0x800716d8, 0x800bc404, 0x800877e0, 0x80080ae4, 0x800b89fc, 0x80080b64, 0x800bcd98, 0x80071a8c, 0x80071964, 0x80071ae0)
RECORDED = {0x80087af0: 'attack', 0x8008add0: 'ether', 0x800826cc: 'gear', 0x80080160: 'command', 0x80080c94: 'automatic', 0x80079778: 'plays',
            0x80087edc: 'row', 0x800881b8: 'gear_row', 0x800bd3ac: 'number', 0x800bf6f8: 'numbers', 0x800be790: 'frame', 0x800be0dc: 'popup_end', 0x800785d4: 'pack'}


class Machine:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            exe = disc.executable(); battle = unpack(disc.file(38))
        load, size = struct.unpack_from('<II', exe, 24)
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000)
        cpu.mem_write(P(load), exe[2048:2048 + size]); cpu.mem_write(P(BATTLE), battle)
        cpu.mem_write(P(RETURN), struct.pack('<2I', 0x03e00008, 0))
        self.calls = []; self.active = set()
        def hook(machine, address, size, data):
            if address in RECORDED:
                if address not in self.active: return
                self.calls.append(dict(name=RECORDED[address], a0=machine.reg_read(UC_MIPS_REG_A0) & 0xff, a1=machine.reg_read(UC_MIPS_REG_A1) & 0xff,
                                       pointer=machine.reg_read(UC_MIPS_REG_A0), amount=machine.reg_read(UC_MIPS_REG_A1), kind=machine.reg_read(UC_MIPS_REG_A2)))
            elif address == 0x80080d20:
                sp = machine.reg_read(UC_MIPS_REG_SP); self.choice = bytes(machine.mem_read(P(sp + 0x10), 2)); return
            machine.reg_write(UC_MIPS_REG_V0, 0); machine.reg_write(UC_MIPS_REG_PC, machine.reg_read(UC_MIPS_REG_RA))
        for address in STUBS + tuple(RECORDED) + (0x80080d20,): cpu.hook_add(UC_HOOK_CODE, hook, begin=address, end=address)
        def unmapped(uc, access, address, size, value, data): uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))

    def reset(self, active):
        """Fresh memory; `active` are the recorded routines that return at once (the others run)."""
        self.cpu.mem_write(0, self.snapshot); self.calls = []; self.active = set(active); self.choice = None
        self.w(WORK_POINTER, struct.pack('<I', WORK)); self.w(ENTITY_POINTER, struct.pack('<I', ENT))
        self.w(ROUTE_POINTER, struct.pack('<I', ROUTES)); self.w(WORK2_POINTER, struct.pack('<I', WORK2)); self.w(WORK3_POINTER, struct.pack('<I', WORK3))
    def w(self, address, data): self.cpu.mem_write(P(address), bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(P(address), size))
    def h(self, address): return struct.unpack('<H', self.r(address, 2))[0]
    def run(self, start, until, a0=0, count=3_000_000):
        cpu = self.cpu; cpu.reg_write(UC_MIPS_REG_A0, a0); cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(start, until, count=count)
        return cpu.reg_read(UC_MIPS_REG_PC) == until


def status(rng):
    return rng.choice([0, 0, 0x8000, 0x4000, 1, 2, 0x80, 0x1000, 0x2000, 0x2080, rng.randrange(0x10000), rng.randrange(0x10000) & 0x3fff])


CODE_RANGES = {
    # The frames on the stack when 80072324 runs in a battle the field launched: the field main loop after its s2 = -1
    # (8007816c) up to its 8007954c call, 8007954c, 8001996c (returned before), 80019acc (up to its jalr), the battle mode
    # 8001b6c4 (up to 80070f40), the battle main loop 80070f40 up to its loop's end (800713f4 sets s2 afterwards), 800723e0
    # and 80072324 up to its restore.
    'field': [(0x80078170, 0x80078b34), (0x8007954c, 0x800796f0)],
    'exe': [(0x8001996c, 0x800199cc), (0x80019acc, 0x80019c08), (0x8001b6c4, 0x8001b754)],
    'battle': [(0x80070f40, 0x800713f4), (0x800723e0, 0x80072524), (0x80072324, 0x800723c4)],
}


def writes_s2(word):
    """Whether one MIPS I instruction writes $s2 (register 18)."""
    op, rs, rt, rd, funct = word >> 26, (word >> 21) & 31, (word >> 16) & 31, (word >> 11) & 31, word & 63
    if op == 0: return rd == 18 and funct not in (0x08, 0x0c, 0x0d, 0x11, 0x13, 0x18, 0x19, 0x1a, 0x1b)
    if op in (2, 3) or 4 <= op <= 7 or op == 1 or 0x28 <= op <= 0x2e: return False
    if 8 <= op <= 15 or 0x20 <= op <= 0x26: return rt == 18
    if 0x10 <= op <= 0x13: return rs in (0, 2) and rt == 18
    return False


def s2_chain(image):
    """Every instruction in CODE_RANGES that writes s2 (none: the pass's s2 is the field main loop's -1)."""
    with XenogearsDisc(image) as disc:
        exe = disc.executable(); battle = unpack(disc.file(38)); field = unpack(disc.file(36))
    load = struct.unpack_from('<I', exe, 24)[0]
    images = {'exe': (load, exe[2048:]), 'battle': (BATTLE, battle), 'field': (BATTLE, field)}
    found, scanned = [], 0
    for name, ranges in CODE_RANGES.items():
        base, data = images[name]
        for begin, end in ranges:
            for address in range(begin, end, 4):
                word = struct.unpack_from('<I', data, address - base)[0]; scanned += 1
                if writes_s2(word): found.append(f'{name} {address:08x} {word:08x}')
    set_word = struct.unpack_from('<I', field, 0x8007816c - BATTLE)[0]
    return dict(scanned=scanned, writers=found, field_loop_set=f'{set_word:08x}')


def module_clear(image):
    with XenogearsDisc(image) as disc: exe = disc.executable()
    load, size = struct.unpack_from('<II', exe, 24)
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000)
    cases = []
    for module in (1, 2, 3):
        cpu.mem_write(0, b'\x55' * 0x200000); cpu.mem_write(P(load), exe[2048:2048 + size])
        entry = 0x8001808c + module * 16; words = struct.unpack('<4I', bytes(cpu.mem_read(P(entry), 16)))
        cpu.reg_write(UC_MIPS_REG_S1, entry); cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000)
        cpu.emu_start(0x80019b4c, 0x80019b6c, count=2_000_000)
        if words[3] and cpu.reg_read(UC_MIPS_REG_PC) != 0x80019b6c: raise RuntimeError('80019560 did not return')
        half = lambda address: struct.unpack('<H', bytes(cpu.mem_read(P(address), 2)))[0]
        cases.append(dict(module=module, entry=words[0], code_end=words[1], bss_end=words[2], flag=words[3], heap=words[2] + 4,
                          mask_800c3d64=half(0x800c3d64), first=half(words[1]), cleared_first=half(words[1] + 4), last=half(words[2] - 4), past=half(words[2])))
    return cases


def field_bank(image, count):
    """Field init 80070b3c..80070bb4 (run on every start, the restart after a battle too: 80070b04 branches to 80070b3c):
    the bank 800c3a68 from the record's words +1930h; read back 800c3d64 against the record's +1930h + 2fch."""
    with XenogearsDisc(image) as disc:
        exe = disc.executable(); field = unpack(disc.file(36))
    load, size = struct.unpack_from('<II', exe, 24)
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000)
    cpu.mem_write(P(load), exe[2048:2048 + size]); cpu.mem_write(P(BATTLE), field)
    branch = struct.unpack_from('<I', field, 0x80070b04 - BATTLE)[0]
    rng = random.Random(0x3d64); cases = []
    for index in range(count):
        record = bytes(rng.randrange(256) for _ in range(0x400)); campaign = 0x80160000
        cpu.mem_write(P(campaign + 0x1930), record); cpu.mem_write(P(0x8005a39c), struct.pack('<I', campaign))
        cpu.mem_write(P(0x800c3d64), struct.pack('<H', rng.randrange(0x10000)))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.emu_start(0x80070b3c, 0x80070bb8, count=20000)
        cases.append(dict(record=struct.unpack_from('<H', record, 0x2fc)[0], word=struct.unpack('<H', bytes(cpu.mem_read(P(0x800c3d64), 2)))[0]))
    return dict(restart_branch=f'{branch:08x}', cases=cases)


def main():
    image, out = sys.argv[1], sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 400
    m = Machine(image); rng = random.Random(0x0c94)
    dispatch, automatic, results = [], [], []
    for index in range(count):
        # Dispatch: one combatant's entity statuses decide the turn.
        slot = rng.randrange(3) if rng.random() < 0.6 else rng.randrange(3, 11)
        s7c = rng.choice([0, 0, 0, 0x80, 0x2000, 0x2080, 0x1000, 0x5f7f, rng.randrange(0x10000)]); s80 = rng.choice([0, 0x1000, 0x2000, 0x2000, 0x3000, 0xefff, rng.randrange(0x10000)])
        flag = rng.choice([0, 1]); before = rng.randrange(0x10000)
        m.reset({0x80080160, 0x80080c94, 0x80079778}); e = ENT + slot * 0x170
        m.w(e + 0x7c, struct.pack('<H', s7c)); m.w(e + 0x80, struct.pack('<H', s80)); m.w(WORK + 0x2d3, bytes([slot])); m.w(WORK + 0x2ea, bytes([flag]))
        m.w(COUNTER, struct.pack('<H', before))
        if slot < 3: ok = m.run(0x80072028, 0x800720f8)
        else: ok = m.run(0x80071d8c, 0x80071e0c)
        if not ok: raise RuntimeError('dispatch did not finish')
        names = [c['name'] for c in m.calls]
        dispatch.append(dict(slot=slot, status7c=s7c, status80=s80, flag=flag, before=before, after=m.h(COUNTER),
                             kind='automatic' if 'automatic' in names else 'command' if 'command' in names or 'plays' in names else 'skipped'))

        # The turn-end results 8009ada0.
        m.reset(()); rslot = rng.randrange(11); e = ENT + rslot * 0x170
        cells = dict(status7c=status(rng) | rng.choice([0, 0x800]), status80=rng.choice([0, 0x200, rng.randrange(0x10000)]), gear7c=rng.choice([0, 0x80, 0x200, 0x280, rng.randrange(0x10000)]),
                     gear80=rng.choice([0, 0x8000, rng.randrange(0x10000)]), max_hp=rng.randrange(0x10000), max_ep=rng.randrange(0x10000), max_fuel=rng.randrange(0x10000))
        for name, offset in (('status7c', 0x7c), ('status80', 0x80), ('gear7c', 0x120), ('gear80', 0x124), ('max_hp', 0x4e), ('max_ep', 0x52), ('max_fuel', 0xde)):
            m.w(e + offset, struct.pack('<H', cells[name]))
        buffer = 0x80180000; m.w(buffer, bytes(12)); m.cpu.reg_write(UC_MIPS_REG_A1, buffer)
        if not m.run(0x8009ada0, RETURN, rslot): raise RuntimeError('8009ada0 did not return')
        results.append(dict(cells, returned=m.cpu.reg_read(UC_MIPS_REG_V0), hp=struct.unpack('<I', m.r(buffer, 4))[0],
                            ep=struct.unpack('<I', m.r(buffer + 4, 4))[0], fuel=struct.unpack('<I', m.r(buffer + 8, 4))[0]))

    for index in range(count):
        # The automatic turn.
        m.reset({0x80087af0, 0x8008add0, 0x800826cc})
        actor = rng.randrange(3); seed = rng.randrange(1 << 32)
        slots = []
        for slot in range(11):
            filled = 1 if slot < 3 else rng.choice([0, 1, 1])
            mounted = rng.random() < 0.15
            entity = dict(slot=slot, filled=filled, hidden=rng.choice([0] * 8 + [0x80, 1]) if slot != actor else 0, row=rng.randrange(4) if not mounted else (slot if slot < 3 else rng.randrange(4)),
                          mounted=int(mounted), status7c=status(rng), gear7c=status(rng), gear82=rng.choice([0, 0x10, rng.randrange(0x10000)]),
                          flags=(0x80 if mounted else 0) | rng.choice([0, 1, rng.randrange(256) & 0x7f]), commands=(rng.randrange(0x10000) | (0x100 if rng.random() < 0.85 else 0)) & (0xffdf if rng.random() < 0.6 else 0xffff),
                          loadout=rng.randrange(11), ep=rng.choice([0, 5, 30, rng.randrange(1000)]))
            if slot == actor: entity['status7c'] &= 0x3fff
            slots.append(entity)
            if not filled: continue
            e = ENT + slot * 0x170
            m.w(FILLED + slot, bytes([1])); m.w(PLACE + slot * 0x1c, bytes([entity['row']])); m.w(PLACE + slot * 0x1c + 3, bytes([entity['hidden']]))
            m.w(MOUNT + slot * 8, bytes([entity['mounted']]))
            m.w(e + 0x7c, struct.pack('<H', entity['status7c'])); m.w(e + 0x120, struct.pack('<H', entity['gear7c'])); m.w(e + 0x126, struct.pack('<H', entity['gear82']))
            m.w(e + 0x15a, bytes([entity['flags']])); m.w(e + 0x7a, struct.pack('<H', entity['commands'])); m.w(e + 0x56, bytes([entity['loadout']])); m.w(e + 0x50, struct.pack('<H', entity['ep']))
        routes = [[rng.choice([0, 0, 0, 1]) for _ in range(4)] for _ in range(4)]
        for a in range(4):
            for b in range(4): m.w(ROUTES + 0x140 + a * 64 + b * 8, bytes([routes[a][b]]))
        abilities = [rng.choice([0, 0xffff, rng.randrange(0x10000)]) for _ in range(11)]
        for character in range(11): m.w(ABILITIES + character * 0x20 + 2, struct.pack('<H', abilities[character]))
        costs = [rng.choice([0, 4, 20, rng.randrange(256)]) for _ in range(16)]
        for ability in range(16): m.w(COSTS + actor * 0x5f0 + (22 + ability) * 40, bytes([costs[ability]]))
        target, level, last, message, halfword = rng.choice(list(range(11)) + [0xff]), rng.randrange(5), rng.randrange(256), rng.randrange(256), rng.choice([0, 0, 1])
        m.w(TARGET, bytes([target])); m.w(LEVEL, bytes([level])); m.w(LAST_RECORD, bytes([last])); m.w(MESSAGE, bytes([message]))
        m.w(WORK + actor * 64 + 0x2a, struct.pack('<H', halfword)); m.w(CHARACTERS + actor, bytes([rng.randrange(11)])); m.w(SEED, struct.pack('<I', seed))
        m.w(WORK + 0x2ea, bytes([rng.choice([0, 1])])); m.w(WORK + 0x2de, b'\x00')
        finished = m.run(0x80080c94, 0x800810f0, actor, count=2_000_000)
        e = ENT + actor * 0x170
        automatic.append(dict(actor=actor, seed=seed, slots=slots, routes=routes, abilities=abilities, costs=costs, target=target, level=level, last_record=last, message=message, halfword=halfword,
                              finished=finished, kind=m.choice[0] if m.choice else -1, ability=m.choice[1] if m.choice else -1, calls=m.calls,
                              after=dict(target=m.r(TARGET, 1)[0], current=m.r(WORK + actor * 64 + 0x3c, 1)[0], counts=m.r(WORK + 0x2ea, 1)[0], closed=m.r(WORK + 0x2de, 1)[0],
                                         ether=m.r(WORK + 0x2e6, 1)[0], flags=m.r(e + 0x15a, 1)[0], ep=m.h(e + 0x50), status7c=m.h(e + 0x7c), gear7c=m.h(e + 0x120),
                                         last_record=m.r(LAST_RECORD, 1)[0], message=m.r(MESSAGE, 1)[0], seed=struct.unpack('<I', m.r(SEED, 4))[0])))
    boarding = []; brng = random.Random(0x26cc); xrng = random.Random(0x9179)
    for index in range(count):
        # The Gear call 800826cc(slot).
        m.reset(()); slot = brng.randrange(3)
        ids = brng.sample(range(11), 3)
        rows = [brng.randrange(4) for _ in range(3)]
        counts = [brng.choice([0, 0, 1, 1, 2, 3]) for _ in range(32)]; masks = [brng.randrange(16) for _ in range(32)]
        free = [r for r in range(8) if counts[16 + r] == 0]
        if not free: counts[16 + brng.randrange(8)] = 0
        counts[rows[slot]] = max(1, counts[rows[slot]])
        for n in range(32): m.w(ROWS + n * 4, bytes([counts[n], masks[n]]))
        gear_spots = [(brng.randrange(-3000, 3000), brng.randrange(-3000, 3000)) for _ in range(8)]
        for n, (x, z) in enumerate(gear_spots): m.w(ROUTES + 0x100 + n * 8, struct.pack('<hh', x, z))
        party = []
        for s in range(3):
            member = brng.randrange(4)
            m.w(RECORD + s * 0x1c, bytes([rows[s], member])); m.w(MOUNT + s * 8, bytes([0])); m.w(CHARACTERS + s, bytes([ids[s]]))
            m.w(PARTY_IDS + s, bytes([ids[s]]))
            party.append(dict(row=rows[s], member=member))
        field = [brng.choice([0, 1]) for _ in range(3)]; body = xrng.choice([0, 0, 0, 1, 2]); m.w(FIELD_MOUNT, bytes(field)); m.w(BODY_BYTE, bytes([body]))
        e = ENT + slot * 0x170
        pilot = dict(status7c=brng.randrange(0x10000), status80=brng.randrange(0x10000), status84=brng.randrange(0x10000), status88=brng.randrange(0x10000),
                     status8c=brng.randrange(0x10000), flags=brng.randrange(256), loadout=brng.choice([3, 7, 7, 3] + list(range(11))), hp=brng.randrange(0x10000), max_hp=brng.randrange(0x10000),
                     gear_hp=brng.randrange(1 << 20), gear_max_hp=brng.randrange(1 << 20))
        for name, offset in (('status7c', 0x7c), ('status80', 0x80), ('status84', 0x84), ('status88', 0x88), ('status8c', 0x8c), ('hp', 0x4c), ('max_hp', 0x4e)):
            m.w(e + offset, struct.pack('<H', pilot[name]))
        m.w(e + 0x15a, bytes([pilot['flags']])); m.w(e + 0x56, bytes([pilot['loadout']])); m.w(e + 0x104, struct.pack('<II', pilot['gear_hp'], pilot['gear_max_hp']))
        enemies = [brng.randrange(0x10000) for _ in range(8)]
        for n in range(8): m.w(ENT + (3 + n) * 0x170 + 0x80, struct.pack('<H', enemies[n]))
        last = brng.randrange(256); m.w(LAST_RECORD, bytes([last]))
        if not m.run(0x800826cc, RETURN, slot): raise RuntimeError('800826cc did not return')
        boarding.append(dict(slot=slot, body_byte=body, ids=ids, party=party, counts=counts, masks=masks, gear_spots=gear_spots, field=field, pilot=pilot, enemies=enemies, last_record=last,
                             after=dict(row=m.r(RECORD + slot * 0x1c, 1)[0], member=m.r(RECORD + slot * 0x1c + 1, 1)[0], home=list(struct.unpack('<hh', m.r(RECORD + slot * 0x1c + 0xa, 4))),
                                        mounted=m.r(RECORD + slot * 0x1c + 4, 1)[0], body=m.r(MOUNT + slot * 8, 1)[0],
                                        counts=[m.r(ROWS + n * 4, 1)[0] for n in range(32)], masks=[m.r(ROWS + n * 4 + 1, 1)[0] for n in range(32)],
                                        status7c=m.h(e + 0x7c), status80=m.h(e + 0x80), status84=m.h(e + 0x84), status88=m.h(e + 0x88), status8c=m.h(e + 0x8c), flags=m.r(e + 0x15a, 1)[0],
                                        gear_hp=struct.unpack('<I', m.r(e + 0x104, 4))[0], gear_max_hp=struct.unpack('<I', m.r(e + 0x108, 4))[0],
                                        enemies=[m.h(ENT + (3 + n) * 0x170 + 0x80) for n in range(8)], last_record=m.r(LAST_RECORD, 1)[0], field=list(m.r(FIELD_MOUNT, 3)))))
    followups = []; frng = random.Random(0x39e0); FOLLOW = 0x800d39e0; CONTEXTS = 0x800d2e5c
    for index in range(count):
        m.reset(()); row = frng.randrange(32); word = frng.randrange(0x10000)
        m.w(CONTEXTS + row * 8 + 6, struct.pack('<H', word)); m.w(FOLLOW, struct.pack('<H', frng.randrange(0x10000)))
        m.cpu.reg_write(UC_MIPS_REG_A1, row)
        if not m.run(0x80078d48, RETURN, frng.randrange(11)): raise RuntimeError('80078d48 did not return')
        context5 = dict(row=row, word=word, after=m.h(FOLLOW))
        # The pass with the s2 every battle hands it (the field main loop's -1, see s2_chain): the stores it makes.
        m.reset(()); mask = frng.choice([frng.randrange(0x800) & 0x7f8, 1 << frng.randrange(3, 11), 0x7f8, frng.randrange(8)]); actor = frng.randrange(11)
        m.w(FOLLOW, struct.pack('<H', mask)); m.w(WORK + 0x2d3, bytes([actor]))
        stores = []
        def store(uc, access, address, size, value, data):
            if address >= 0xfffff000 or address < 0x1000: stores.append(address)
        from unicorn import UC_HOOK_MEM_WRITE, UC_HOOK_MEM_WRITE_UNMAPPED
        whook = m.cpu.hook_add(UC_HOOK_MEM_WRITE, store)
        uhook = m.cpu.hook_add(UC_HOOK_MEM_WRITE_UNMAPPED, lambda uc, access, address, size, value, data: stores.append(address) and False)
        rhook = m.cpu.hook_add(UC_HOOK_CODE, lambda uc, address, size, data: uc.emu_stop(), begin=0x80071b94, end=0x80071b94)
        m.cpu.reg_write(UC_MIPS_REG_S2, 0xffffffff)
        try: m.run(0x80072324, RETURN); fault = None
        except UcError as error:
            from unicorn.mips_const import UC_MIPS_REG_V1
            fault = dict(error=str(error), pc=m.cpu.reg_read(UC_MIPS_REG_PC), address=m.cpu.reg_read(UC_MIPS_REG_V1))
        m.cpu.hook_del(whook); m.cpu.hook_del(rhook); m.cpu.hook_del(uhook)
        calls = dict(stores=stores[:3], fault=fault, reached_turn=m.cpu.reg_read(UC_MIPS_REG_PC) == 0x80071b94)
        # The turn routine's entry on its own.
        m.reset(()); start = frng.randrange(12); m.w(WORK + 0x2d3, bytes([start]))
        stop = []
        def entry(uc, address, size, data): stop.append(address); uc.emu_stop()
        hooks = [m.cpu.hook_add(UC_HOOK_CODE, entry, begin=a, end=a) for a in (0x80072254, 0x80071c08)]
        m.cpu.reg_write(UC_MIPS_REG_A0, 1); m.cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); m.cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        m.cpu.emu_start(0x80071b94, RETURN, count=100000)
        for h in hooks: m.cpu.hook_del(h)
        # at 80071c08 the decremented byte has been stored (80071c04).
        followups.append(dict(context5=context5, mask=mask, actor=actor, clear=calls,
                              entry=dict(start=start, left=stop[0] == 0x80072254, actor=m.r(WORK + 0x2d3, 1)[0])))

    gear_rows = []; grng = random.Random(0x81b8)
    for index in range(count):
        # 800881b8(slot, target), the mounted row move.
        m.reset(()); slot = grng.randrange(11); target = grng.randrange(11)
        rows = [grng.randrange(8) for _ in range(11)]; members = [grng.randrange(4) for _ in range(11)]
        if grng.random() < 0.2: rows[target] = rows[slot]
        counts = [grng.choice([0, 0, 1, 1, 2]) for _ in range(32)]; masks = [grng.randrange(16) for _ in range(32)]
        spots = [[grng.randrange(-3000, 3000) for _ in range(4)] for _ in range(8)]
        mounted = [1 if n == slot else grng.choice([0, 1]) for n in range(11)]
        for n in range(32): m.w(ROWS + n * 4, bytes([counts[n], masks[n]]))
        for n in range(8): m.w(ROUTES + 0x100 + n * 8, struct.pack('<4h', *spots[n]))
        for n in range(11): m.w(RECORD + n * 0x1c, bytes([rows[n], members[n]])); m.w(MOUNT + n * 8, bytes([mounted[n]]))
        m.cpu.reg_write(UC_MIPS_REG_A1, target)
        if not m.run(0x800881b8, RETURN, slot): raise RuntimeError('800881b8 did not return')
        gear_rows.append(dict(slot=slot, target=target, rows=rows, members=members, counts=counts, masks=masks, spots=spots, mounted=mounted,
                              after=dict(rows=[m.r(RECORD + n * 0x1c, 1)[0] for n in range(11)], members=[m.r(RECORD + n * 0x1c + 1, 1)[0] for n in range(11)],
                                         home=list(struct.unpack('<hh', m.r(RECORD + slot * 0x1c + 0xa, 4))),
                                         counts=[m.r(ROWS + n * 4, 1)[0] for n in range(32)], masks=[m.r(ROWS + n * 4 + 1, 1)[0] for n in range(32)])))
    foot_rows = []; frng = random.Random(0x7edc)
    for index in range(count):
        # 80087edc(slot, target), the on-foot row move (the target's row byte may be a Gear row).
        m.reset(()); slot = frng.randrange(11); target = frng.randrange(11)
        rows = [frng.randrange(8) for _ in range(11)]; members = [frng.randrange(4) for _ in range(11)]
        if frng.random() < 0.15: rows[target] = rows[slot]
        counts = [frng.choice([0, 1, 2, 3, 3, 4, 5]) for _ in range(32)]; masks = [frng.randrange(16) for _ in range(32)]
        spots = [[frng.randrange(-3000, 3000) for _ in range(16)] for _ in range(8)]
        mounted = [frng.choice([0, 0, 0, 1]) for n in range(11)]
        for n in range(32): m.w(ROWS + n * 4, bytes([counts[n], masks[n]]))
        for n in range(8): m.w(ROUTES + 4 + n * 0x20, struct.pack('<16h', *spots[n]))
        for n in range(11): m.w(RECORD + n * 0x1c, bytes([rows[n], members[n]])); m.w(MOUNT + n * 8, bytes([mounted[n]]))
        m.cpu.reg_write(UC_MIPS_REG_A1, target)
        if not m.run(0x80087edc, RETURN, slot): raise RuntimeError('80087edc did not return')
        foot_rows.append(dict(slot=slot, target=target, rows=rows, members=members, counts=counts, masks=masks, spots=spots, mounted=mounted,
                              after=dict(rows=[m.r(RECORD + n * 0x1c, 1)[0] for n in range(11)], members=[m.r(RECORD + n * 0x1c + 1, 1)[0] for n in range(11)],
                                         home=list(struct.unpack('<hh', m.r(RECORD + slot * 0x1c + 0xa, 4))),
                                         counts=[m.r(ROWS + n * 4, 1)[0] for n in range(32)], masks=[m.r(ROWS + n * 4 + 1, 1)[0] for n in range(32)])))
    approaches = []; arng = random.Random(0x8b34)
    for index in range(count):
        # 80078b34(slot, context, target): which row move the plan's approach calls.
        m.reset({0x80087edc, 0x800881b8, 0x800785d4}); slot = arng.randrange(11); target = arng.randrange(11); context = arng.randrange(32)
        delay = arng.choice([0, 1, 1, 2, arng.randrange(256)]); mounted = [arng.choice([0, 1, 2]) for _ in range(11)]
        m.w(0x800d2e5e + context * 8, bytes([0, 0, delay, 0]) + struct.pack('<H', 1 << target))
        for n in range(11): m.w(MOUNT + n * 8, bytes([mounted[n]]))
        m.cpu.reg_write(UC_MIPS_REG_A1, context); m.cpu.reg_write(UC_MIPS_REG_A2, target)
        if not m.run(0x80078b34, RETURN, slot): raise RuntimeError('80078b34 did not return')
        moves = [dict(name=c['name'], a0=c['a0'], a1=c['a1']) for c in m.calls if c['name'] in ('row', 'gear_row')]
        approaches.append(dict(slot=slot, target=target, delay=delay, mounted=mounted, calls=moves))
    first_inputs = []; irng = random.Random(0x7af0)
    for index in range(count):
        # 80087af0's head up to 80085388: the first input's row move.
        m.reset({0x80087edc, 0x800881b8}); slot = irng.randrange(3); committed = irng.choice([0, 0, 1]); mounted = irng.choice([0, 1])
        character = irng.choice([4, 4, 0, 1, 2, 3, 5, 6, 7]); target = irng.randrange(3, 11)
        m.w(0x800c3e18, bytes([committed])); m.w(MOUNT + slot * 8, bytes([mounted])); m.w(CHARACTERS + slot, bytes([character])); m.w(WORK + slot * 64 + 0x3c, bytes([target]))
        m.cpu.reg_write(UC_MIPS_REG_A1, irng.randrange(1, 4))
        reached = []
        def stop(uc, address, size, data): reached.append(address); uc.emu_stop()
        hook = m.cpu.hook_add(UC_HOOK_CODE, stop, begin=0x80085388, end=0x80085388)
        m.run(0x80087af0, RETURN, slot); m.cpu.hook_del(hook)
        if not reached: raise RuntimeError('80087af0 did not reach 80085388')
        first_inputs.append(dict(slot=slot, committed=committed, mounted=mounted, character=character, target=target,
                                 calls=[dict(name=c['name'], a0=c['a0'], a1=c['a1']) for c in m.calls], after=m.r(0x800c3e18, 1)[0]))
    tables = []; crng = random.Random(0x0300); BILLY, GEARS, COUNTERS = 0x8006d8a0 + 4 * 0xa4, 0x8006dfac, 0x8006f8ea
    for index in range(count):
        # 800802bc..800804f0 of the command phase: the slot's command table.
        m.reset(()); slot = crng.randrange(3); character = crng.choice([4, 4, 4, 7, 7, 0, 1, 2, 3, 5, 6]); mounted = crng.choice([0, 1])
        commands = crng.choice([0, crng.randrange(0x10000)]); gear = crng.randrange(20)
        # On foot the byte is save +2286h + id (8006f8ba), mounted +22b6h + id (8006f8ea): ids whose byte is a loaded-ammunition
        # counter (+22b8h..) or the flags' low byte (+22b6h).
        ammo = [crng.choice([48] + list(range(50, 146))) for _ in range(4)]; weapons = [crng.choice([0] + list(range(2, 98))) for _ in range(2)]
        counters = [0] + [crng.choice([0, 0, crng.randrange(1, 256)]) for _ in range(255)]
        m.w(ENT + slot * 0x170 + 0x7a, struct.pack('<H', commands)); m.w(CHARACTERS + slot, bytes([character])); m.w(MOUNT + slot * 8, bytes([mounted]))
        m.w(BILLY + 0x6f, bytes(ammo)); m.w(BILLY + 0xa0, bytes([gear])); m.w(GEARS + gear * 0xa4 + 4, bytes([weapons[0]])); m.w(GEARS + gear * 0xa4 + 7, bytes([weapons[1]]))
        m.w(COUNTERS, bytes(counters)); m.cpu.reg_write(UC_MIPS_REG_S2, slot)
        reached = []
        def stop2(uc, address, size, data): reached.append(address); uc.emu_stop()
        hook = m.cpu.hook_add(UC_HOOK_CODE, stop2, begin=0x800804f0, end=0x800804f0)
        m.run(0x800802bc, RETURN); m.cpu.hook_del(hook)
        if not reached: raise RuntimeError('the command table did not reach 800804f0')
        tables.append(dict(slot=slot, character=character, mounted=mounted, commands=commands, gear=gear, ammo=ammo, weapons=weapons, counters=counters[:98],
                           table=[m.h(WORK + slot * 64 + 0x1c + 2 * n) for n in range(16)]))
    popups = []; prng = random.Random(0xe538); SPRITES, BODY = 0x800ccb3c, 0x801a0000
    for index in range(count):
        # 800be538(slot, hp, ep, fuel) with no drawing record or a Gear body record (+48 = 0).
        m.reset({0x800bd3ac, 0x800bf6f8, 0x800be790, 0x800be0dc}); slot = prng.randrange(11); present = prng.random() < 0.7
        hp, ep, fuel = (prng.choice([0, prng.randrange(1, 0x10000)]) for _ in range(3)); pose = prng.choice([0, 1, 5, 0x15, prng.randrange(256)])
        if pose == 0xa: pose = 0xb
        m.w(BODY, bytes(0x100)); m.w(BODY + 0xaf, bytes([pose])); m.w(BODY + 0x64, struct.pack('<I', 0x80123456))
        m.w(SPRITES + slot * 4, struct.pack('<I', BODY if present else 0))
        m.cpu.reg_write(UC_MIPS_REG_A1, hp); m.cpu.reg_write(UC_MIPS_REG_A2, ep); m.cpu.reg_write(UC_MIPS_REG_A3, fuel)
        if not m.run(0x800be538, RETURN, slot): raise RuntimeError('800be538 did not return')
        popups.append(dict(slot=slot, present=present, hp=hp, ep=ep, fuel=fuel, pose=pose,
                           numbers=[dict(record=c['pointer'] == BODY, amount=c['amount'], kind=c['kind']) for c in m.calls if c['name'] == 'number'],
                           after=dict(pose=m.r(BODY + 0xaf, 1)[0], program=struct.unpack('<I', m.r(BODY + 0x64, 4))[0])))
    chain = s2_chain(image); bank = field_bank(image, count); modules = module_clear(image)
    Path(out).write_text(json.dumps(dict(dispatch=dispatch, automatic=automatic, results=results, boarding=boarding, followups=followups,
                                         gear_rows=gear_rows, foot_rows=foot_rows, approaches=approaches, first_inputs=first_inputs, command_tables=tables, popups=popups, s2_chain=chain, field_bank=bank, module_clear=modules)))
    print('module clear: ' + ', '.join(f"module {c['module']} code end {c['code_end']:x} BSS end {c['bss_end']:x} flag {c['flag']} 800c3d64={c['mask_800c3d64']:x}" for c in modules))
    print(f's2 chain: {chain["scanned"]} instructions, s2 writers {chain["writers"]}, field loop 8007816c = {chain["field_loop_set"]}; '
          f'field bank: 80070b04 = {bank["restart_branch"]}, {sum(c["word"] == c["record"] for c in bank["cases"])}/{len(bank["cases"])} 800c3d64 = record +1930h+2fch')
    kinds = {}
    for case in automatic: kinds[case['kind']] = kinds.get(case['kind'], 0) + 1
    print(f'turn-kind cases: {len(dispatch)} dispatches ({sum(d["kind"] == "skipped" for d in dispatch)} skipped, {sum(d["kind"] == "automatic" for d in dispatch)} automatic), '
          f'{len(automatic)} automatic turns (kinds {dict(sorted(kinds.items()))}, {sum(not c["finished"] for c in automatic)} unfinished), {len(results)} turn-end results -> {out}')


if __name__ == '__main__':
    main()
