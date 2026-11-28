# SPDX-License-Identifier: AGPL-3.0-only
"""Retail Battling view 80089a98(node, eye, reference) (look-at 800898bc, screen aspect 80096fe0) on the GTE model: the screen x of
player 1 and player 2 for a camera and positions the port printed (ValidateBattlingScene BATTLING_SCENE_CAMERA), to check the
scene's handedness (XenoHandedness.MirrorView) against retail.
usage: sides.py disc eye(x,y,z) reference(x,y,z) p1(x,y,z) p2(x,y,z)"""
import struct, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent)); sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
from unicorn.mips_const import *
from psx_gte import Gte
from oracle.xenogears_disc import XenogearsDisc, unpack
disc = XenogearsDisc(Path(sys.argv[1])); exe = disc.executable()
load, size = struct.unpack_from('<II', exe, 24)
mod = struct.unpack_from('<I', exe, 2048 + 0x8004eab0 - load)[0]
prog = unpack(disc.file(disc.dirs[1] + mod - 2))
cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x400000)
P = lambda a: a & 0x1fffffff
cpu.mem_write(P(load), exe[2048:2048 + size]); cpu.mem_write(P(0x8006faf0), prog)
g = Gte(); g.patch(cpu, 0x80010000, 0x80059800); g.patch(cpu, 0x8006faf0, 0x8006faf0 + len(prog))
cpu.hook_add(UC_HOOK_CODE, lambda c, a, s, u: g.step(c, a))
vec = lambda s: [int(v, 0) for v in s.split(',')]
eye, ref, p1, p2 = (vec(a) for a in sys.argv[2:6])
NODE, MAT, A, B = 0x80100000, 0x80100100, 0x80100200, 0x80100300
# the screen aspect matrix 80096fe0 the program stores at 80089210: diag(2790, 2534, 4096)
cpu.mem_write(P(0x80096fe0), struct.pack('<9h', 2790, 0, 0, 0, 2534, 0, 0, 0, 4096))
cpu.mem_write(P(NODE + 4), struct.pack('<I', MAT))
cpu.mem_write(P(A), struct.pack('<4i', *eye, 0)); cpu.mem_write(P(B), struct.pack('<4i', *ref, 0))  # 80084108: a1 = eye 8009871c, a2 = reference 8009867c
for r, v in ((UC_MIPS_REG_A0, NODE), (UC_MIPS_REG_A1, A), (UC_MIPS_REG_A2, B), (UC_MIPS_REG_SP, 0x801fe000), (UC_MIPS_REG_RA, 0x801ff000)):
    cpu.reg_write(r, v)
cpu.emu_start(0x80089a98, 0x801ff000, count=200000)

m = struct.unpack('<9h', cpu.mem_read(P(MAT + 0xc), 18))
print('matrix', m)
for name, p in (('p1', p1), ('p2', p2)):
    d = [p[i] - eye[i] for i in range(3)]
    c = [(m[3 * r] * d[0] + m[3 * r + 1] * d[1] + m[3 * r + 2] * d[2]) >> 12 for r in range(3)]
    print(name, 'camera', c, 'screen_x', 160 + c[0] * 0xc0 // c[2] if c[2] else None)
