# SPDX-License-Identifier: AGPL-3.0-only
"""The retail hit numbers and "total damage" under unicorn: the battle overlay's objects of the executable's object system,
drawn into the world's order table through the battle camera, packet by packet.

The machine is retail_hud_frames.Machine (the boot executable, the battle overlay at 8006faf0, the combat interface's glyph
table at 800d2f5c and its sprite uploads in the VRAM model). A case then seeds what the hit display reads:
  - the battle camera 800d30bc (its rotation from RotMatrix 8003f738 of the case's angles, its translation), the GTE
    screen offset (SetGeomOffset 8004a12c) and distance (SetGeomScreen 8004a14c);
  - each combatant's sprite record (800c3eb0 + 8c8ch + slot * 4): its position words +0 / +4 / +8 (16.16) and +ach (bit 2
    the side the number drifts to);
  - the action driver 800c3610 (800bd3ac draws nothing without one), the current record 800c360c = 1 and its rows at
    800c3eb0 + 138h: per slot the amount (+0), kind (+18h), the running total (+24h) and its kind (+3ch), as 80085454 leaves
    them; the actor 800c3e1c;
  - the kernel random's seed 8005a1fc (800be330 draws it for the total's drifting copies);
  - the object lists (8001c944), the world order table entry [8005956c] and the packet buffer [80059580] / [80059534].
Then 800bd2e4 (each slot's number, 800bd1fc -> 800bd3ac) runs, after it the battle frame's object passes as 800be790 runs
them: the draw list (8001c9f8), then the update list (8001c964), for the case's frames, with more dispatches (another
record's rows) at the frames the case names; after the last frame the draw list runs once more and the order-table entry
is walked in the GPU's order. Everything is retail code except the bump allocator (80031bdc), free (800320e8) and the
image transfers of retail_hud_frames.

  retail_hit_numbers.py DISC OUT.json            (the C# check: BattleUiTests hitnumbers --cases=OUT.json)
"""
import json
import struct
import sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_hud_frames import Machine, lines, P

CAMERA, SPRITES, RECORD, DRIVER, CURRENT, ACTOR, SEED = 0x800d30bc, 0x80190000, 0x800c3eb0 + 0x138, 0x800c3610, 0x800c360c, 0x800c3e1c, 0x8005a1fc
WORLD, PACKETS = 0x801dfd80, 0x801a0000
ANGLES = 0x801ff100


def seed(m, case):
    # The camera: RotMatrix of the case's angles into 800d30bc, then its translation.
    ax, ay, az = case['angles']; m.w(ANGLES, ax, 'h'); m.w(ANGLES + 2, ay, 'h'); m.w(ANGLES + 4, az, 'h')
    m.call(0x8003f738, ANGLES, CAMERA)
    for i, t in enumerate(case['translation']): m.w(CAMERA + 0x14 + 4 * i, t)
    m.call(0x8004a12c, case['offset'][0], case['offset'][1]); m.call(0x8004a14c, case['h'])
    for slot, body in case['bodies'].items():
        record = SPRITES + int(slot) * 0x100
        m.cpu.mem_write(P(record), bytes(0x100))
        for i, v in enumerate(body['position']): m.w(record + 4 * i, v)
        m.w(record + 0xac, 4 if body.get('side') else 0)
        m.w(0x800c3eb0 + 0x8c8c + int(slot) * 4, record)
    m.w(DRIVER, 0x801fe800); m.w(CURRENT, 1); m.w(SEED, case.get('seed', 0x1234))
    m.w(ACTOR, SPRITES + case.get('attacker', 0) * 0x100)
    m.call(0x8001c944)
    m.w(0x8005956c, WORLD); m.w(0x80059580, PACKETS); m.w(0x80059534, PACKETS + 0x30000)


def rows(m, hits):
    """Record 0's rows (800c3eb0 + 138h): unset slots amount 0, kind ffh, total 0, total kind ffh (80085388)."""
    for slot in range(11):
        hit = hits.get(str(slot))
        m.w(RECORD + 2 * slot, hit['amount'] if hit else 0, 'H'); m.w(RECORD + 0x18 + slot, hit['kind'] if hit else 0xff, 'B')
        m.w(RECORD + 0x24 + 2 * slot, hit.get('total', 0) if hit else 0, 'H'); m.w(RECORD + 0x3c + slot, hit.get('total_kind', 0xff) if hit else 0xff, 'B')


def walk(m):
    p = m.r(WORLD) | 0x80000000; out = []
    while p != 0x80ffffff:
        tag = m.r(p); n = tag >> 24
        if n: out.append(bytes(m.cpu.mem_read(P(p + 4), n * 4)))
        p = (tag & 0xffffff) | 0x80000000
    return out


# The update routines an object of the hit display runs (its +8) and the kernel random: logged in order through each update
# pass (8001c964), so the C# check sees which object ran when and where each draw (800be330's, at 800be36c) falls.
UPDATES = {0x800bdc78: 'drift', 0x800bdc14: 'hold', 0x800bdb74: 'fade', 0x800bdb08: 'miss', 0x800be11c: 'copy', 0x8003fa38: 'rand'}


def run(m, case):
    seed(m, case)
    dispatches = {str(k): v for k, v in case.get('later', {}).items()}
    log = []; recording = [False]
    def hook(uc, address, size, _):
        if recording[0]: log[-1].append(UPDATES[address])
    for address in UPDATES: m.cpu.hook_add(UC_HOOK_CODE, hook, begin=address, end=address)
    rows(m, case['hits']); m.call(0x800bd2e4)
    for frame in range(case['frames']):
        m.w(WORLD, 0x00ffffff); m.w(0x80059580, PACKETS)
        m.call(0x8001c9f8)
        log.append([]); recording[0] = True; m.call(0x8001c964); recording[0] = False
        if str(frame) in dispatches: rows(m, dispatches[str(frame)]); m.call(0x800bd2e4)
    case['updates'] = log
    # The last frame into a cleared buffer: 80026ba4 does not write a raw glyph's colour bytes (the GPU ignores them), so the
    # label's would otherwise be whatever an earlier frame's packet left there.
    m.cpu.mem_write(P(PACKETS), bytes(0x10000))
    m.w(WORLD, 0x00ffffff); m.w(0x80059580, PACKETS); m.call(0x8001c9f8)
    out = []
    for data in walk(m):
        words = struct.unpack('<%dI' % (len(data) // 4), data)
        out.append(dict(lines=lines(data), texels=m.texels(words)))
    camera = [m.r(CAMERA + 2 * i, 'h') for i in range(9)] + [m.r(CAMERA + 0x14 + 4 * i, 'i') for i in range(3)]
    return out, camera


VIEW = dict(angles=[0x100, 0x200, 0], translation=[0, 0x180, 0x1400], offset=[0xa0, 0xa4], h=0x200)
FEI = dict(character=0, hp=50, max_hp=50)
BODIES = {'0': dict(position=[-0x300 << 16, 0, 0x200 << 16]), '3': dict(position=[0x280 << 16, -0x40 << 16, -0x100 << 16], side=True),
          '4': dict(position=[0x180 << 16, 0, 0x300 << 16])}


def hit(kind, amount, total=None, total_kind=None):
    return dict(kind=kind, amount=amount, total=amount if total is None else total, total_kind=kind if total_kind is None else total_kind)


CASES = [
    *[dict(name='hit-%d-f%d' % (kind, frames), frames=frames, hits={'3': hit(kind, 123)}) for kind in (0, 4) for frames in (0, 1, 5, 9, 10, 26, 27, 30, 41, 60)],
    *[dict(name='kind-%d' % kind, frames=3, hits={'3': hit(kind, 4567)}) for kind in (1, 2, 3, 5, 6, 10, 11)],
    *[dict(name='fade-%d-f%d' % (kind, frames), frames=frames, hits={'3': hit(kind, 88)}) for kind in (1, 2, 3, 5, 11) for frames in (27, 29, 35)],
    dict(name='digits-1', frames=2, hits={'3': hit(0, 7)}),
    dict(name='digits-5', frames=2, hits={'3': hit(0, 65000)}),
    dict(name='mirrored', frames=6, hits={'0': hit(0, 300, 300, 0)}, attacker=3),
    dict(name='two-targets', frames=4, hits={'3': hit(0, 120, 120, 0), '4': hit(0, 99, 250, 0)}),
    dict(name='self-type7', frames=2, hits={'0': hit(7, 10), '3': hit(0, 55)}),
    dict(name='total-heal', frames=4, hits={'0': hit(2, 40, 40, 2)}, attacker=3),
    dict(name='total-ep', frames=4, hits={'3': hit(1, 12, 300, 3)}),
    dict(name='total-blue', frames=4, hits={'3': hit(11, 12, 300, 11)}),
    # A combo: the second hit raises the total (a drifting copy of the old total) while the first number is still shown.
    dict(name='combo', frames=8, later={'3': {'3': hit(0, 150, 273, 0)}}, hits={'3': hit(0, 123)}),
    dict(name='combo-late', frames=40, later={'3': {'3': hit(0, 150, 273, 0)}, '20': {'3': hit(0, 77, 350, 0)}}, hits={'3': hit(0, 123)}),
    dict(name='combo-seed', frames=12, seed=0x7777, later={'1': {'3': hit(0, 10, 133, 0)}, '2': {'3': hit(0, 10, 143, 0)}}, hits={'3': hit(0, 123)}),
    # A Gear's three-hit attack on one enemy (62.2: Weltall on the Gear in slot 3): each hit raises the running total while the
    # earlier numbers still run; then the enemy's hit on the pilot (another record, a total of its own).
    dict(name='gear-three-hits', frames=60, seed=0x5a5a, later={'5': {'3': hit(0, 41, 79, 0)}, '11': {'3': hit(0, 52, 131, 0)}, '40': {'0': hit(0, 97, 97, 0)}}, hits={'3': hit(0, 38)}),
    # Two numbers alive when the total changes: only the first number to run rebuilds (800bdf1c compares 800d3680 first).
    dict(name='two-numbers-rise', frames=30, seed=0x0101, later={'2': {'3': hit(0, 20, 140, 0), '4': hit(0, 25, 165, 0)}}, hits={'3': hit(0, 60, 60, 0), '4': hit(0, 60, 120, 0)}),
    # A Miss then a hit: the Miss object runs 800bdb08 (it rebuilds too).
    dict(name='miss-then-hit', frames=20, seed=0x2468, later={'3': {'3': hit(0, 70, 70, 0)}}, hits={'3': hit(4, 0, 0, 0)}),
]


def main():
    disc, out = sys.argv[1], sys.argv[2]
    results = []
    for case in CASES:
        case = dict(VIEW, bodies=BODIES, **case)
        m = Machine(disc); m.set_up(dict(party=[FEI]))
        packets, camera = run(m, case)
        results.append(dict(case, packets=packets, camera=camera))
        print('XENO_RETAIL_HIT_CASE %s packets=%d' % (case['name'], len(packets)))
    Path(out).write_text(json.dumps(results, indent=1))
    print('XENO_RETAIL_HIT_NUMBERS cases=%d packets=%d' % (len(results), sum(len(r['packets']) for r in results)))


if __name__ == '__main__':
    main()
