# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the Gears' GPU packets: the battle mode runs under unicorn as retail_battle_heap.py runs it (the
kernel's heap, CD reads, the GTE on tests/psx_gte.py), and every packet build and Gear draw is recorded with what it reads
and what it leaves:

- 8002cb54 / 8002c8cc's blocks (the packet buffers 8002cb8c, the work buffers 8002c934) are filled with a5h when taken,
  so a byte no routine wrote keeps it.
- 8009ec4c (the skeleton build): the model the object table holds (the model copy: u32 count, objects from +10), dumped
  with its heap block's capacity.
- 8002c8cc from 8009ee7c: the object, its flags, the build mode, the GTE's registers, the kernel's texture state
  (80059308 / 8005930c / 80059310 / 80059314 / 80050108 / 8005010c) and the packet / work bytes before; at 8009ee84 after.
- 8009f844 (the Gear draw, mode 1 from 800a9f24): the controller (11ch), its skeleton records, the view (a1) and light (a2)
  matrices, the arguments, the point lights 800d3304..800d332b, 800c3d6c, the GTE's registers.
- 8002c700 from 800a0064: the object, the buffer half, the GTE's registers, 800500f8 / 800500fc / 80050100 / 80050104, the
  packet half and the work bytes before; at 800a006c after.

With --orbit=F the Gear draws from frame F on run on inputs the oracle chooses, so that every path of the routines runs
(the battle's own camera in this sandbox looks past the Gears and its lights are not yet set): 8009f844's view matrix
(a1) is replaced by one orbiting the drawn Gear's root (yaw 40h per call, pitch 100h, the root 1000h..1800h ahead), its
light matrix's row 0 (a2) by (900h, -a00h, 600h), the root record's +0c rotation by the identity (this sandbox's roots
have a zero rotation there), and the GTE's colour matrix and back colour by fixed values. The
routines themselves are retail's; the comparison is routine against port on the same inputs.

usage: retail_gear_packets.py disc1.bin OUT.json --field=F --formation=N [--party=0,1] [--mounted=1,1] [--frames=N]
       [--draws=N] [--orbit=F] [--record-from=F] [--lights=F]
--lights=F: from frame F the point lights are the oracle's (retail_gear_lights.write_lights), so 8009f844 lights by them.
"""
import json, struct, sys, os
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_battle_heap as rbh
import retail_gear_lights

P = rbh.P


class Packets(rbh.Battle):
    def __init__(self, *a, draws_wanted=10 ** 9, **k):
        super().__init__(*a, **k)
        self.orbit_from = None; self.record_from = 0
        self.out = []; self.models = {}; self.pending_build = None; self.pending_draw = None; self.gear = None; self.draws_wanted = draws_wanted; self.draws = 0
        self.lights_from = None
        hooks = {0x800a9a50: self.on_draw_frame, 0x8002cb8c: self.on_packets_taken, 0x8002c934: self.on_work_taken, 0x8009ec4c: self.on_skeleton_build,
                 0x8009ee7c: self.on_build, 0x8009ee84: self.on_built, 0x8009f844: self.on_gear_draw, 0x800a0064: self.on_draw, 0x800a006c: self.on_drawn}
        for address, f in hooks.items():
            old = self.watch.get(address)
            self.watch[address] = (lambda f, old: (lambda m: (old(m) if old else None, f(m))))(f, old)
            self.hook(address)

    def on_draw_frame(self, m):
        if self.lights_from is not None and self.frames >= self.lights_from: retail_gear_lights.write_lights(self)

    def rd(self, at, n): return bytes(self.cpu.mem_read(P(at), n))
    def reg(self, r): return self.cpu.reg_read(getattr(rbh, 'UC_MIPS_REG_' + r.upper()))
    def gte_state(self):
        g = self.gte_model(); return dict(data=['%08x' % (v & 0xffffffff) for v in g.d], control=['%08x' % (v & 0xffffffff) for v in g.c])
    def gte_model(self): return self.gte.model
    def kernel(self):
        return dict(page=struct.unpack('<H', self.rd(0x80059308, 2))[0], clut=struct.unpack('<H', self.rd(0x8005930c, 2))[0],
                    page_base=self.w32(0x80059310), clut_base=self.w32(0x80059314), page_mode=self.w32(0x80050108), clut_as_is=self.w32(0x8005010c),
                    x_bound=self.w32(0x800500f8), y_bound=self.w32(0x800500fc), shift=self.w32(0x80050100), cull=self.w32(0x80050104))

    def on_packets_taken(self, m):
        obj = m.reg_read(rbh.UC_MIPS_REG_S0); at = m.reg_read(rbh.UC_MIPS_REG_V0)
        if at: m.mem_write(P(at), b'\xa5' * (self.w32(obj + 0x34) * 2))
    def on_work_taken(self, m):
        obj = m.reg_read(rbh.UC_MIPS_REG_S0); at = m.reg_read(rbh.UC_MIPS_REG_V0)
        if at: m.mem_write(P(at), b'\xa5' * self.w32(obj + 0x30))

    def model_of(self, table):
        objects = self.w32(table); count = self.w32(table + 4)
        pointers = [self.w32(objects + 4 * i) for i in range(count)]
        base = pointers[0] - 0x10
        capacity = self.w32(base - 8) - base - 8
        data = self.rd(base, capacity)
        key = '%08x:%d' % (base, hash(data) & 0xffffffff)
        if key not in self.models:
            self.models[key] = len(self.models)
            self.out.append(dict(op='model', id=self.models[key], base='%08x' % base, objects=['%08x' % p for p in pointers], bytes=data.hex()))
        return self.models[key], pointers

    def on_skeleton_build(self, m):
        self.build_table = m.reg_read(rbh.UC_MIPS_REG_A0)
        self.build_model, self.build_objects = self.model_of(self.build_table)

    def object_bytes(self, obj):
        size = self.w32(obj + 0x34); work = self.w32(obj + 0x18); work_size = self.w32(obj + 0x30)
        flags = struct.unpack('<H', self.rd(obj, 2))[0]
        w = self.rd(work, work_size).hex() if (flags & 1) and work_size and 0x80000000 <= work < 0x80200000 else ''
        return size, work, w

    def on_build(self, m):
        obj = self.a(0); packets = self.a(1); mode = self.a(2)
        size, work, w = self.object_bytes(obj)
        self.pending_build = dict(op='build', model=self.build_model, object=self.build_objects.index(obj), mode=mode, frame=self.frames,
                                  flags=struct.unpack('<H', self.rd(obj, 2))[0], gte=self.gte_state(), kernel=self.kernel(), packets='%08x' % packets,
                                  before=self.rd(packets, size).hex(), work_before=w)
        self.pending_build_at = (obj, packets, size)
    def on_built(self, m):
        if not self.pending_build: return
        obj, packets, size = self.pending_build_at
        _, _, w = self.object_bytes(obj)
        self.pending_build.update(after=self.rd(packets, size).hex(), work_after=w, flags_after=struct.unpack('<H', self.rd(obj, 2))[0], kernel_after=self.kernel())
        self.out.append(self.pending_build); self.pending_build = None

    def orbit(self, ctrl, skel):
        """The oracle's view: Ry(yaw) . Rx(pitch) (4.12, kernel sine table by float), the root 1000h..1800h ahead."""
        import math
        self.orbits = getattr(self, 'orbits', 0) + 1
        yaw = self.orbits * 0x40 * math.pi / 2048; pitch = 0x100 * math.pi / 2048
        cy, sy, cx, sx = math.cos(yaw), math.sin(yaw), math.cos(pitch), math.sin(pitch)
        r = [[cy, sy * sx, sy * cx], [0, cx, -sx], [-sy, cy * sx, cy * cx]]
        R = [[int(round(4096 * v)) for v in row] for row in r]
        root = struct.unpack('<3i', self.rd(skel + 0x0c + 0x14, 12))
        rr = [sum(R[i][k] * root[k] for k in range(3)) >> 12 for i in range(3)]
        t = [-rr[0], 0x80 - rr[1], 0x1000 + (self.orbits * 0x97) % 0x800 - rr[2]]
        view = struct.pack('<9h2x3i', *[R[i][j] for i in range(3) for j in range(3)], *t)
        self.cpu.mem_write(P(self.a(1)), view)
        light = bytearray(self.rd(self.a(2), 0x20)); struct.pack_into('<3h', light, 0, 0x900, -0xa00, 0x600); self.cpu.mem_write(P(self.a(2)), bytes(light))
        # The sandbox's roots have a zero rotation at +0c (its Gears are not scaled up: the arena's data the battle reads
        # for it is not there), which projects every record onto one point; the orbit gives the root the identity.
        root = bytearray(self.rd(skel + 0x0c, 0x12)); struct.pack_into('<9h', root, 0, 0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000); self.cpu.mem_write(P(skel + 0x0c), bytes(root))
        g = self.gte.model
        g.c[16:21] = [0x00001000 | 0x200 << 16, 0x00000c00 | 0, 0x0400 << 16 | 0x100, 0x00000800, 0x0300]
        g.c[13:16] = [0x30 << 4, 0x28 << 4, 0x20 << 4]

    def on_gear_draw(self, m):
        ctrl = self.a(0); skel = self.w32(ctrl + 4); count = struct.unpack('<H', self.rd(skel + 0xa, 2))[0]
        sp = m.reg_read(rbh.UC_MIPS_REG_SP)
        if self.orbit_from is not None and self.frames >= self.orbit_from: self.orbit(ctrl, skel)
        self.recording = self.frames >= self.record_from
        self.gear = dict(op='gear', frame=self.frames, controller='%08x' % ctrl, slot=self.rd(ctrl + 0x20, 1)[0], ctrl=self.rd(ctrl, 0x11c).hex(),
                         skeleton='%08x' % skel, skel=self.rd(skel, count * 0x7c).hex(), view=self.rd(self.a(1), 0x20).hex(), light=self.rd(self.a(2), 0x20).hex(),
                         mode=self.a(3), args=[self.w32(sp + 0x10 + 4 * i) for i in range(3)], points=self.rd(0x800d3304, 0x28).hex(),
                         shadows=self.rd(0x800c3d6c, 1)[0], gte=self.gte_state(), kernel=self.kernel(), records=[])
        self.gear_model, self.gear_objects = self.model_of(self.w32(ctrl))
        self.out.append(self.gear)

    def on_draw(self, m):
        if not getattr(self, 'recording', True): self.pending_draw = None; return
        obj = self.a(0); buf = self.a(1)
        size, work, w = self.object_bytes(obj)
        sp = m.reg_read(rbh.UC_MIPS_REG_SP); record = self.w32(sp + 0x90)
        skel = int(self.gear['skeleton'], 16)
        self.pending_draw = dict(op='draw', frame=self.frames, model=self.gear_model, object=self.gear_objects.index(obj), record=(record - skel) // 0x7c,
                                 slot=self.gear['slot'], buffer='%08x' % buf, packets='%08x' % self.w32(record + 0x68), mode=self.a(3), gte=self.gte_state(), kernel=self.kernel(),
                                 before=self.rd(buf, size).hex(), work=w)
        self.pending_draw_at = (buf, size)
    def on_drawn(self, m):
        if not self.pending_draw: return
        buf, size = self.pending_draw_at
        self.pending_draw.update(after=self.rd(buf, size).hex(), drawn=m.reg_read(rbh.UC_MIPS_REG_V0))
        self.out.append(self.pending_draw); self.pending_draw = None
        self.draws += 1
        if self.draws >= self.draws_wanted: self.frames_wanted = 0


def main():
    image, out = sys.argv[1], Path(sys.argv[2])
    o = dict(a.split('=', 1) for a in sys.argv[3:] if a.startswith('--'))
    party = [int(v) for v in o.get('--party', '0').split(',')]; mounted = [int(v) for v in o.get('--mounted', '1').split(',')]
    b = Packets(image, int(o['--field']), int(o['--formation']), party, mounted, int(o.get('--frames', '160')), draws_wanted=int(o.get('--draws', 10 ** 9)))
    if '--orbit' in o: b.orbit_from = int(o['--orbit'])
    b.record_from = int(o.get('--record-from', '0'))
    if '--lights' in o: b.lights_from = int(o['--lights'])
    b.boot(); b.run(99)
    json.dump(dict(field=b.field, formation=b.formation, party=party, mounted=mounted, frames=b.frames, events=b.out), open(out, 'w'))
    kinds = {}
    for e in b.out: kinds[e['op']] = kinds.get(e['op'], 0) + 1
    print('RETAIL_GEAR_PACKETS field=%d formation=%d frames=%d %s' % (b.field, b.formation, b.frames, ' '.join('%s=%d' % kv for kv in sorted(kinds.items()))))


if __name__ == '__main__': main()
