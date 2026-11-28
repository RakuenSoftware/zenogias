# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the Gear draw's light state: the battle mode runs under unicorn as retail_battle_heap.py runs it, and
each frame records what the Gear draw 800a9a50 computes before its packets:

- pulse (800a9a50 entry and 800a9bf8): 800c3b7c before and after, 800c3b80, the pulsing back colour sp+20..22 and the
  arena's +474..+476 ([800658c8]).
- lights (800a44c0 entry and 800a9e48): the point lights 800d3304..800d332b before and after, and for each lit one with an
  owner the owner's controller (800d3368 + 4 owner) and its skeleton records 0..bone+1.
- gear (8009f844 entry, mode 1 from 800a9f24): the slot (+20), 800c3d14, the GTE's BK (control 13..15), the controller's
  +1c / +24, the skeleton's record 0 and the point lights; at 8009fb70 the light matrix's rows 1 and 2 (a2 + 6).
- setup (800a8bf0 entry): the slot, the flags, the five stack arguments (texture x, y, CLUT x, y, +e8), the caller, the
  slots' types 800c3eb0 + 1ch slot + 6 and 800c3666; roster (801e6314 entry): the enemy roster the battle loader walks.

Oracle inputs (both routine and port read them from the record): --mask=rotate writes 800c3d14 at each 800a9a50 entry
(1 << (frame % 11) | 1 on odd frames, 0 on even ones) so both of 800a9e84's paths run; --lights=F from frame F writes the
two point lights' width / point / owner / bone (+6..+12) at each 800a9a50 entry: light 0 owned by the first slot with a
controller, its bone cycling, light 1 alternately detached and owned (the routines compute the positions and rows).

usage: retail_gear_lights.py disc1.bin OUT.json --field=F --formation=N [--party=0,1] [--mounted=1,1] [--frames=N]
       [--mask=rotate] [--lights=F]
"""
import json, struct, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_battle_heap as rbh

P = rbh.P
LIGHTS, CONTROLLERS = 0x800d3304, 0x800d3368


def write_lights(b):
    """The oracle's point lights (+6 width, +8..+c point, +10 owner, +12 bone of 800d3304 + 14h n): light 0 owned by the
    first slot with a controller, its bone cycling; light 1 alternately detached and owned by the last."""
    u16 = lambda at: struct.unpack('<H', bytes(b.cpu.mem_read(P(at), 2)))[0]
    owned = [s for s in range(0x1f) if b.w32(CONTROLLERS + 4 * s)]
    if not owned: return
    o = owned[0]; skel = b.w32(b.w32(CONTROLLERS + 4 * o) + 4)
    bone = b.frames % max(1, u16(skel + 0xa) - 1)
    b.cpu.mem_write(P(LIGHTS + 6), struct.pack('<h3h2xhh', 0x800, 0x40, -0x180, 0x20, o, bone))
    o1 = -1 if b.frames & 1 else owned[-1]
    skel1 = b.w32(b.w32(CONTROLLERS + 4 * owned[-1]) + 4); b1 = (b.frames // 3) % max(1, u16(skel1 + 0xa) - 1)
    b.cpu.mem_write(P(LIGHTS + 0x14 + 6), struct.pack('<h3h2xhh', 0x300, 0x400, -0x300, 0x200, o1, b1))


class Lights(rbh.Battle):
    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        self.mask = None; self.lights_from = None; self.out = []; self.gear = None; self.draws = 0
        hooks = {0x800a9a50: self.on_draw_frame, 0x800a9bf8: self.on_pulse, 0x800a44c0: self.on_place, 0x800a9e48: self.on_placed,
                 0x8009f844: self.on_gear, 0x8009fb70: self.on_rows, 0x800a8bf0: self.on_setup, 0x801e6314: self.on_loader}
        for address, f in hooks.items():
            old = self.watch.get(address)
            self.watch[address] = (lambda f, old: (lambda m: (old(m) if old else None, f(m))))(f, old)
            self.hook(address)

    def rd(self, at, n): return bytes(self.cpu.mem_read(P(at), n))
    def u16(self, at): return struct.unpack('<H', self.rd(at, 2))[0]
    def sp(self): return self.cpu.reg_read(rbh.UC_MIPS_REG_SP)

    def on_draw_frame(self, m):
        if self.mask == 'rotate':
            v = (1 << (self.frames % 11) | 1) if self.frames & 1 else 0
            self.cpu.mem_write(P(0x800c3d14), struct.pack('<H', v))
        if self.lights_from is not None and self.frames >= self.lights_from: write_lights(self)
        self.pulse = dict(op='pulse', frame=self.frames, angle_before=self.u16(0x800c3b7c))

    def on_pulse(self, m):
        p = getattr(self, 'pulse', None)
        if not p: return
        arena = self.w32(0x800658c8)
        p.update(angle=self.u16(0x800c3b7c), pulse=struct.unpack('<h', self.rd(0x800c3b80, 2))[0], back=self.rd(self.sp() + 0x20, 3).hex(), arena=self.rd(arena + 0x474, 3).hex())
        self.out.append(p); self.pulse = None

    def on_place(self, m):
        block = self.rd(LIGHTS, 0x28); owners = []
        for n in range(2):
            width, owner, bone = struct.unpack_from('<h', block, 0x14 * n + 6)[0], struct.unpack_from('<h', block, 0x14 * n + 0x10)[0], struct.unpack_from('<h', block, 0x14 * n + 0x12)[0]
            entry = None
            if width != 0 and owner >= 0:
                ctrl = self.w32(self.a(0) + 4 * owner); entry = dict(controller='%08x' % ctrl)
                if ctrl:
                    skel = self.w32(ctrl + 4); entry.update(skel=self.rd(skel, (bone + 2) * 0x7c).hex())
            owners.append(entry)
        self.place = dict(op='lights', frame=self.frames, before=block.hex(), owners=owners)

    def on_placed(self, m):
        p = getattr(self, 'place', None)
        if not p: return
        p['after'] = self.rd(LIGHTS, 0x28).hex(); self.out.append(p); self.place = None

    def on_gear(self, m):
        if self.a(3) != 1: self.gear = None; return
        ctrl = self.a(0); skel = self.w32(ctrl + 4); g = self.gte.model
        self.gear = dict(op='gear', frame=self.frames, slot=self.rd(ctrl + 0x20, 1)[0], mask=self.u16(0x800c3d14), bk=['%08x' % (v & 0xffffffff) for v in g.c[13:16]],
                         scale=self.u16(ctrl + 0x1c), lift=struct.unpack('<h', self.rd(ctrl + 0x24, 2))[0], plays=self.rd(ctrl + 0x34, 1)[0],
                         root=self.rd(skel, 0x7c).hex(), points=self.rd(LIGHTS, 0x28).hex(), light=self.a(2))
        self.out.append(self.gear)

    def on_rows(self, m):
        if not self.gear: return
        self.gear['rows'] = self.rd(self.w32(self.sp() + 0x70) + 6, 12).hex()

    def on_setup(self, m):
        sp = self.sp()
        self.out.append(dict(op='setup', frame=self.frames, slot=self.a(0), flags=self.a(1), ra='%08x' % (self.cpu.reg_read(rbh.UC_MIPS_REG_RA) - 8),
                             args=[struct.unpack('<i', self.rd(sp + 0x10 + 4 * i, 4))[0] for i in range(5)],
                             types=[self.rd(0x800c3eb0 + 0x1c * s + 6, 1)[0] for s in range(11)], places=self.u16(0x800c3666)))

    def on_loader(self, m):
        roster = self.a(0); count = self.rd(roster, 1)[0]; end = 8 + 12 * count
        for i in range(count):
            model = self.w32(roster + 12 + 12 * i)
            if model >= 8: end = max(end, model + 4)
        self.out.append(dict(op='roster', frame=self.frames, bytes=self.rd(roster, end).hex()))


def main():
    image, out = sys.argv[1], Path(sys.argv[2])
    o = dict(a.split('=', 1) for a in sys.argv[3:] if a.startswith('--'))
    party = [int(v) for v in o.get('--party', '0').split(',')]; mounted = [int(v) for v in o.get('--mounted', '1').split(',')]
    b = Lights(image, int(o['--field']), int(o['--formation']), party, mounted, int(o.get('--frames', '160')))
    b.mask = o.get('--mask')
    if '--lights' in o: b.lights_from = int(o['--lights'])
    b.boot(); b.run(99)
    json.dump(dict(field=b.field, formation=b.formation, party=party, mounted=mounted, frames=b.frames, events=b.out), open(out, 'w'))
    kinds = {}
    for e in b.out: kinds[e['op']] = kinds.get(e['op'], 0) + 1
    print('RETAIL_GEAR_LIGHTS field=%d formation=%d frames=%d %s' % (b.field, b.formation, b.frames, ' '.join('%s=%d' % kv for kv in sorted(kinds.items()))))


if __name__ == '__main__': main()
