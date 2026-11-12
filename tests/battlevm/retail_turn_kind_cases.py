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
  mounted bytes and the field mount bytes 8006f8e5 (80059179 = 0).
* context type 5, 80078d48(a0, row): 800d39e0 = the row's word +6.
* the follow-up pass 80072324 with 800d39e0 set: per slot 3..10 in the mask, 80085ac4 (real) and the turn routine 80071b94
  (hooked at its entry: a0, +2d3 and context row 0 recorded); the turn routine's entry 80071b94..80071c08 on its own
  (80085350 and 80071a08 stubbed): +2d3 = 0 leaves at once (80072254), else +2d3 - 1 is the actor.

usage: retail_turn_kind_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED, UcError
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_V0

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
RECORDED = {0x80087af0: 'attack', 0x8008add0: 'ether', 0x800826cc: 'gear', 0x80080160: 'command', 0x80080c94: 'automatic', 0x80079778: 'plays'}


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
                self.calls.append(dict(name=RECORDED[address], a0=machine.reg_read(UC_MIPS_REG_A0) & 0xff, a1=machine.reg_read(UC_MIPS_REG_A1) & 0xff))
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
    boarding = []; brng = random.Random(0x26cc)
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
        field = [brng.choice([0, 1]) for _ in range(3)]; m.w(FIELD_MOUNT, bytes(field)); m.w(BODY_BYTE, b'\x00')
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
        boarding.append(dict(slot=slot, ids=ids, party=party, counts=counts, masks=masks, gear_spots=gear_spots, field=field, pilot=pilot, enemies=enemies, last_record=last,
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
        # The pass.
        m.reset(()); mask = frng.choice([frng.randrange(0x800) & 0x7f8, 1 << frng.randrange(3, 11), 0x7f8]); actor = frng.randrange(11)
        m.w(FOLLOW, struct.pack('<H', mask)); m.w(WORK + 0x2d3, bytes([actor]))
        entities = []
        for slot in range(11):
            e = ENT + slot * 0x170; cells = dict(hp=frng.randrange(0x10000), max_hp=frng.randrange(0x10000), s7c=frng.randrange(0x10000), s80=frng.randrange(0x10000), s84=frng.randrange(0x10000), s88=frng.randrange(0x10000), s8c=frng.randrange(0x10000))
            for name, offset in (('hp', 0x4c), ('max_hp', 0x4e), ('s7c', 0x7c), ('s80', 0x80), ('s84', 0x84), ('s88', 0x88), ('s8c', 0x8c)): m.w(e + offset, struct.pack('<H', cells[name]))
            entities.append(cells)
        m.w(CONTEXTS, bytes(frng.randrange(256) for _ in range(0x100)))
        calls = []
        def routine(uc, address, size, data):
            calls.append(dict(a0=uc.reg_read(UC_MIPS_REG_A0) & 0xff, actor=m.r(WORK + 0x2d3, 1)[0], row0=list(m.r(CONTEXTS, 8)),
                              revived=[dict(hp=m.h(ENT + n * 0x170 + 0x4c), s7c=m.h(ENT + n * 0x170 + 0x7c), s80=m.h(ENT + n * 0x170 + 0x80), s84=m.h(ENT + n * 0x170 + 0x84), s88=m.h(ENT + n * 0x170 + 0x88), s8c=m.h(ENT + n * 0x170 + 0x8c)) for n in range(11)]))
            uc.reg_write(UC_MIPS_REG_V0, 0); uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA))
        hook = m.cpu.hook_add(UC_HOOK_CODE, routine, begin=0x80071b94, end=0x80071b94)
        # s2 of 80072324 is its caller's; it is pointed at the context buffer here.
        from unicorn.mips_const import UC_MIPS_REG_S2
        m.cpu.reg_write(UC_MIPS_REG_S2, CONTEXTS)
        ok = m.run(0x80072324, RETURN)
        m.cpu.hook_del(hook)
        if not ok: raise RuntimeError('80072324 did not return')
        # The turn routine's entry on its own.
        m.reset(()); start = frng.randrange(12); m.w(WORK + 0x2d3, bytes([start]))
        stop = []
        def entry(uc, address, size, data): stop.append(address); uc.emu_stop()
        hooks = [m.cpu.hook_add(UC_HOOK_CODE, entry, begin=a, end=a) for a in (0x80072254, 0x80071c08)]
        m.cpu.reg_write(UC_MIPS_REG_A0, 1); m.cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); m.cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        m.cpu.emu_start(0x80071b94, RETURN, count=100000)
        for h in hooks: m.cpu.hook_del(h)
        # at 80071c08 the decremented byte has been stored (80071c04).
        followups.append(dict(context5=context5, mask=mask, actor=actor, entities=entities, calls=calls,
                              entry=dict(start=start, left=stop[0] == 0x80072254, actor=m.r(WORK + 0x2d3, 1)[0])))
    Path(out).write_text(json.dumps(dict(dispatch=dispatch, automatic=automatic, results=results, boarding=boarding, followups=followups)))
    kinds = {}
    for case in automatic: kinds[case['kind']] = kinds.get(case['kind'], 0) + 1
    print(f'turn-kind cases: {len(dispatch)} dispatches ({sum(d["kind"] == "skipped" for d in dispatch)} skipped, {sum(d["kind"] == "automatic" for d in dispatch)} automatic), '
          f'{len(automatic)} automatic turns (kinds {dict(sorted(kinds.items()))}, {sum(not c["finished"] for c in automatic)} unfinished), {len(results)} turn-end results -> {out}')


if __name__ == '__main__':
    main()
