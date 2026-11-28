# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle Gear draw: 8009f844 (from the draw loop 800a9e70) on the GTE model (tests/psx_gte.py).

The boot executable and the battle overlay are loaded as on the PlayStation; every COP2 instruction runs on the one GTE
model. A dump of a battle frame (DiscBattleView.GearDump: the frame's view matrix 8004fbb8, and per Gear body the
controller record, the skeleton records (7ch each) and their parents, and the engine's node transforms) seeds each
controller: +0 the model table (pointer array and count, as 8009eba8 builds it), +4 the skeleton (record +00 parent
pointers as 8009ec4c links them), the rest the controller's own bytes; emitters (+10d) and screen slots (+10c) are
cleared. The model draw 8002c700 is stubbed: at each call the GTE's rotation (RT) and translation (TR) registers - the
matrix the record's model block is transformed with - and the block (record +08) are recorded. Each drawn record's matrix
is compared with the engine's: view . node transform (the node's global transform, converted (x, -y, z) and x64).

  retail_gear_draw.py DUMP.json [slot...]
"""
import json, math, struct, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[3]))
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from psx_gte import Gte
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
from unicorn.mips_const import *

P = lambda a: a & 0x1fffffff
BASE = 0x8006faf0
CTRL, SKEL, TABLE, OBJECTS, VIEW, LIGHT, OTP, HEAP = 0x80180000, 0x80181000, 0x80188000, 0x80189000, 0x8018a000, 0x8018a100, 0x8018b000, 0x80190000
RET = 0x801ff000


class Machine:
    def __init__(self, disc='/home/virant/dev/wol/xeno/disc1.bin'):
        with XenogearsDisc(disc) as d: exe = d.executable(); overlay = unpack(d.file(38))
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); c.mem_map(0, 0x200000); c.mem_map(0x1f800000, 0x10000)
        for bios in (0xa0, 0xb0, 0xc0): c.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        load, size = struct.unpack_from('<II', exe, 24); c.mem_write(P(load), exe[2048:2048 + size]); c.reg_write(UC_MIPS_REG_GP, struct.unpack_from('<I', exe, 0x14)[0])
        c.mem_write(P(BASE), overlay)
        self.heap = HEAP; self.draws = []
        self.stubs = {0x80031bdc: self.malloc, 0x8008abb8: self.malloc, 0x8002c700: self.draw}
        c.hook_add(UC_HOOK_CODE, self.code, begin=0x80010000, end=0x801fffff)
        self.cop2 = Gte(); self.cop2.patch(c, 0x80010000, 0x80059800); self.cop2.patch(c, BASE, BASE + len(overlay))
        self.call(0x80048bf4)
        self.snapshot = bytes(c.mem_read(0, 0x200000))

    def a(self, i): return self.cpu.reg_read((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)[i])
    def malloc(self, m):
        n = (self.a(0) + 15) & ~15; p = self.heap; self.heap += n; m.mem_write(P(p), bytes(n)); m.reg_write(UC_MIPS_REG_V0, p)
    def draw(self, m):
        g = self.cop2.model
        rt = [g.read_control(i) for i in range(5)]
        r = [rt[0] & 0xffff, rt[0] >> 16, rt[1] & 0xffff, rt[1] >> 16, rt[2] & 0xffff, rt[2] >> 16, rt[3] & 0xffff, rt[3] >> 16, rt[4] & 0xffff]
        r = [v - 0x10000 if v & 0x8000 else v for v in r]
        t = [g.read_control(i) for i in (5, 6, 7)]; t = [v - (1 << 32) if v & 0x80000000 else v for v in t]
        self.draws.append(dict(object=self.a(0), rotation=r, translation=t))
        m.reg_write(UC_MIPS_REG_V0, 0)
    def code(self, m, address, size, _):
        self.cop2.step(m, address)
        f = self.stubs.get(address)
        if f is None: return
        f(m); m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))
    def w(self, a, data): self.cpu.mem_write(P(a), data)
    def call(self, address, *args, stack=()):
        c = self.cpu
        for reg, v in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), args): c.reg_write(reg, v & 0xffffffff)
        sp = 0x801fa000
        for i, v in enumerate(stack): self.w(sp + 0x10 + 4 * i, struct.pack('<I', v & 0xffffffff))
        c.reg_write(UC_MIPS_REG_SP, sp); c.reg_write(UC_MIPS_REG_RA, RET)
        c.emu_start(address, RET, count=20000000)
        assert c.reg_read(UC_MIPS_REG_PC) == RET, 'stopped at %08x' % c.reg_read(UC_MIPS_REG_PC)

    def run(self, view, gear):
        c = self.cpu; c.mem_write(0, self.snapshot); self.heap = HEAP; self.draws = []
        skel = bytearray(bytes.fromhex(gear['skel'])); count = len(skel) // 0x7c
        for r, p in enumerate(gear['parents']): struct.pack_into('<I', skel, r * 0x7c, SKEL + p * 0x7c if p >= 0 else 0)
        for r in range(count):
            for o in (0x68, 0x6c): struct.pack_into('<I', skel, r * 0x7c + o, OTP + r * 0x10 + (o - 0x68))   # packet buffers (unused: 8002c700 stubbed)
            for o in (0x70, 0x74, 0x78): struct.pack_into('<I', skel, r * 0x7c + o, 0)
        ctrl = bytearray(bytes.fromhex(gear['ctrl'])) + bytes(0x20)
        objects = max(struct.unpack_from('<H', skel, r * 0x7c + 8)[0] for r in range(count) if struct.unpack_from('<H', skel, r * 0x7c + 8)[0] != 0xffff) + 1
        self.w(TABLE, struct.pack('<II', OBJECTS, objects)); self.w(OBJECTS, b''.join(struct.pack('<I', 0x80170000 + i * 0x40) for i in range(objects)))
        struct.pack_into('<I', ctrl, 0, TABLE); struct.pack_into('<I', ctrl, 4, SKEL)
        ctrl[0x34] = 1; ctrl[0x10c] = 0; ctrl[0x10d] = 0
        self.w(CTRL, bytes(ctrl)); self.w(SKEL, bytes(skel))
        v = view; self.w(VIEW, struct.pack('<9h2x3i', *v))
        self.w(LIGHT, struct.pack('<9h2x3i', *([0] * 12)))
        self.w(0x800c3d6c, b'\0')   # no shadows
        self.call(0x8009f844, CTRL, VIEW, LIGHT, 1, stack=(0, 0, 0))
        return self.draws


def mul(a, b): return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]


def engine_matrix(view, node):
    """The engine's drawing matrix of a node: view . (F B F, 64 F o) with F = diag(1, -1, 1)."""
    F = [1, -1, 1]
    B = [[node[0], node[1], node[2]], [node[3], node[4], node[5]], [node[6], node[7], node[8]]]
    W = [[F[i] * B[i][j] * F[j] for j in range(3)] for i in range(3)]; o = [64 * F[i] * node[9 + i] for i in range(3)]
    V = [[view[3 * i + j] / 4096 for j in range(3)] for i in range(3)]; T = view[9:12]
    R = mul(V, W); t = [sum(V[i][k] * o[k] for k in range(3)) + T[i] for i in range(3)]
    return R, t


def main():
    dump = json.load(open(sys.argv[1])); slots = [int(s) for s in sys.argv[2:]]
    m = Machine(); worst = 0; lines = []
    for gear in dump['gears']:
        if slots and gear['slot'] not in slots: continue
        draws = m.run(dump['view'], gear)
        skel = bytes.fromhex(gear['skel']); count = len(skel) // 0x7c
        drawn = [r for r in range(1, count) if skel[r * 0x7c + 7] and struct.unpack_from('<H', skel, r * 0x7c + 8)[0] != 0xffff]
        if len(drawn) != len(draws): lines.append(f'GEAR_DRAW slot={gear["slot"]} records_drawn={len(drawn)} retail_draws={len(draws)}')
        for r, d in zip(drawn, draws):
            R, t = engine_matrix(dump['view'], gear['nodes'][r])
            rr = [[d['rotation'][3 * i + j] / 4096 for j in range(3)] for i in range(3)]
            err = max(abs(rr[i][j] - R[i][j]) for i in range(3) for j in range(3)); terr = max(abs(d['translation'][i] - t[i]) for i in range(3))
            worst = max(worst, err)
            if err > 0.02 or terr > 8:
                lines.append(f'GEAR_DRAW_DIFF slot={gear["slot"]} record={r} block={struct.unpack_from("<H", skel, r * 0x7c + 8)[0]} rot_err={err:.3f} trans_err={terr:.1f} retail={d["rotation"]}/{d["translation"]} engine={[round(x * 4096) for row in R for x in row]}/{[round(x) for x in t]}')
        lines.append(f'GEAR_DRAW slot={gear["slot"]} drawn={len(draws)}')
    print('\n'.join(lines)); print(f'GEAR_DRAW_CHECK frame={dump["call"]} worst_rotation_error={worst:.4f}')


if __name__ == '__main__': main()
