# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle's frame pacing: the battle frame 800be790 (battle overlay, disc file 38 at 8006faf0) runs
under unicorn with every routine it calls recorded and returned, except the kernel update list 8001c964, which runs as
retail code over an empty list (gp 80059170) so that its global-pause branch (80059428 counting down, 8001c98c..8001c990
zeroing the catch-up count 80059494) is retail's. VSync 8004b54c answers -1 with a scripted blank count: the frame's
start (800be7bc) reads `start`, the read after DrawSync (800be98c) reads `start + elapsed`.

Each case runs a sequence of frames, each with its elapsed blanks (and optionally a global pause 80059428 set before the
frame). Per frame it writes: how often the camera 800bbab8 and the update list 8001c964 ran, the HUD tick 8008a9c0's
arguments, the Gear controllers 800a9a50 / draw list 8001c9f8 counts, VSync's wait argument (800bea08), and 80059494
afterwards. BattleVmTests framepacing replays the cases on Xeno.Battle.BattleFrameClock.

usage: retail_frame_pacing.py disc1.bin out.json
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_MEM_UNMAPPED, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_V0, UC_MIPS_REG_GP

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

BATTLE, RETURN, GP = 0x8006faf0, 0x80001000, 0x80059170
FRAME, UPDATE, CAMERA, HUD, GEARS, DRAWLIST, VSYNC = 0x800be790, 0x8001c964, 0x800bbab8, 0x8008a9c0, 0x800a9a50, 0x8001c9f8, 0x8004b54c
CATCHUP, PAUSE = 0x80059494, 0x80059428
STUBS = [0x80019ca0, 0x80044ad8, 0x800bebc4, 0x800250e0, CAMERA, 0x800bb9d4, 0x80024ff4, 0x80024fe4, 0x80037324, GEARS, 0x8001d468,
         DRAWLIST, 0x80076544, HUD, 0x800445d0, 0x80044e9c, 0x80044c44, 0x80025044, 0x80044bd0, 0x800beb04, 0x800b8068, 0x800286cc,
         0x800b136c, VSYNC]


class Machine:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            battle = unpack(disc.file(38)); exe = disc.executable()
        load, size = struct.unpack_from('<II', exe, 24)
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000); cpu.mem_map(0x1f800000, 0x10000)
        cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size]); cpu.mem_write(BATTLE & 0x1fffffff, battle)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        def unmapped(uc, access, address, size, value, data):
            uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)
        self.stubset = set(STUBS)
        cpu.hook_add(UC_HOOK_CODE, self.stub, begin=0x80000000, end=0x80200000)
        cpu.hook_add(UC_HOOK_CODE, self.update, begin=UPDATE, end=UPDATE)

    def w(self, address, data): self.cpu.mem_write(address & 0x1fffffff, bytes(data))
    def r32(self, address): return struct.unpack('<i', bytes(self.cpu.mem_read(address & 0x1fffffff, 4)))[0]

    def update(self, uc, address, size, data): self.log['update'] += 1

    def stub(self, uc, address, size, data):
        if address not in self.stubset: return
        a0 = uc.reg_read(UC_MIPS_REG_A0); value = 0
        if address == CAMERA: self.log['camera'] += 1
        elif address == GEARS: self.log['gears'] += 1
        elif address == DRAWLIST: self.log['drawlist'] += 1
        elif address == HUD: self.log['hud'].append(a0 & 0xff)
        elif address == VSYNC:
            if a0 == 0xffffffff:
                value = self.start if self.reads == 0 else self.start + self.elapsed; self.reads += 1
            elif a0 != 1: self.log['vsync_wait'].append(a0)
        uc.reg_write(UC_MIPS_REG_V0, value & 0xffffffff)
        uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA))

    def run(self, frames):
        cpu = self.cpu; cpu.mem_write(0, self.snapshot)
        self.w(0x80010000, struct.pack('<i', -1))   # 800be818: no debug monitor
        self.w(CATCHUP, struct.pack('<h', 0)); self.w(0x80059198, struct.pack('<i', 0))   # 800b8978: 0 in a battle
        self.w(PAUSE, struct.pack('<i', 0)); self.w(GP + 0x41c, struct.pack('<I', 0))   # an empty update list
        out = []; blank = 1000
        for frame in frames:
            if frame.get('pause'): self.w(PAUSE, struct.pack('<i', frame['pause']))
            self.log = dict(update=0, camera=0, gears=0, drawlist=0, hud=[], vsync_wait=[])
            self.start, self.elapsed, self.reads = blank, frame['elapsed'], 0
            cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN); cpu.reg_write(UC_MIPS_REG_GP, GP)
            cpu.emu_start(FRAME, RETURN, count=200000)
            if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError('800be790 did not return')
            out.append(dict(elapsed=frame['elapsed'], pause=frame.get('pause', 0), catch_up=struct.unpack('<h', bytes(cpu.mem_read(CATCHUP & 0x1fffffff, 2)))[0], **self.log))
            blank += frame['elapsed'] + 1
        return out


def main():
    m = Machine(sys.argv[1]); rng = random.Random(7); cases = []
    fixed = [[dict(elapsed=e) for e in seq] for seq in ([0, 0, 0], [1, 1, 1], [2, 2, 2], [0, 3, 0, 5, 9, 1], [4, 0, 2, 0])]
    fixed.append([dict(elapsed=2), dict(elapsed=2, pause=1), dict(elapsed=2)])
    fixed.append([dict(elapsed=3), dict(elapsed=1, pause=2), dict(elapsed=1), dict(elapsed=0)])
    for _ in range(40): fixed.append([dict(elapsed=rng.choice([0, 0, 1, 1, 2, 3, 4, 6])) for _ in range(rng.randrange(2, 8))])
    for frames in fixed: cases.append(dict(frames=m.run(frames)))
    Path(sys.argv[2]).write_text(json.dumps(cases, indent=0))
    first = cases[3]['frames']
    print('RETAIL_FRAME_PACING cases=%d sample=%s' % (len(cases), ' '.join('e%d:cam%d,upd%d,hud%s,wait%s,next%d' % (f['elapsed'], f['camera'], f['update'], ''.join(map(str, f['hud'])), f['vsync_wait'], f['catch_up']) for f in first)))


if __name__ == '__main__': main()
