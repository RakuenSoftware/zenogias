# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle count 8005941c (XenoWorld.BattleCounter).

Every instruction on disc 1 that addresses 8005941c (lui 0x8006 + offset -0x6be4, found in every file, unpacked and split
where it is a container) is one of: the field record step's read 800a3100 (field overlay, file 36), the battle overlay's
add 800720c8..800720d8 (file 38) and the battle setup's clear 801e4094 (directory 12 file 2, 801e4048). This runs:

* count: 800720a8..800720dc as a function (copied with a return after it): when [800c3eac]+2ea is set the u16 at 8005941c
  goes up by one, wrapping at 0x10000;
* setup: 801e4048 (stage 1 of the battle setup 801e5840): 8005941c = 0;
* guard: the on-foot ring handler 80081504 and the Gear ring handler 80082d4c with their Defend / Charge case (800d3014 =
  4, 6 or 7: 80081538, 80082d84): after the guard 8009aa44 they clear +2ea and close the command phase (+2de = 1);
* command entry: 80080160's first stores (80080160..80080188, copied with a return): +2ea = 1.

usage: retail_battle_counter_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

BATTLE, SETUP, RETURN, SCRATCH = 0x8006faf0, 0x801e4000, 0x80001000, 0x801f8000
COUNTER, WORK_POINTER, WORK, STATE_INDEX, ENTITIES = 0x8005941c, 0x800c3eac, 0x80150000, 0x800d3014, 0x800c34b0
P = lambda address: address & 0x1fffffff
# Calls the guard path makes that are not part of the claim: the Gear ring's fuel-table read and the window / sound requests.
STUBS = (0x8008aa74, 0x800716d8, 0x800320e8)


class Machine:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            exe = disc.executable(); self.battle = unpack(disc.file(38)); setup = disc.file(disc.dirs[12] + 2)
        load, size = struct.unpack_from('<II', exe, 24)
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000)
        cpu.mem_write(P(load), exe[2048:2048 + size]); cpu.mem_write(P(BATTLE), self.battle); cpu.mem_write(P(SETUP), setup)
        cpu.mem_write(P(RETURN), struct.pack('<2I', 0x03e00008, 0))
        def stub(machine, address, size, data):
            machine.reg_write(UC_MIPS_REG_V0, 0); machine.reg_write(UC_MIPS_REG_PC, machine.reg_read(UC_MIPS_REG_RA))
        for address in STUBS: cpu.hook_add(UC_HOOK_CODE, stub, begin=address, end=address)
        def unmapped(uc, access, address, size, value, data): uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))

    def reset(self): self.cpu.mem_write(0, self.snapshot); self.cpu.mem_write(P(WORK_POINTER), struct.pack('<I', WORK)); self.cpu.mem_write(P(ENTITIES), struct.pack('<I', 0x80160000))
    def w(self, address, data): self.cpu.mem_write(P(address), bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(P(address), size))
    def call(self, function, a0=0):
        cpu = self.cpu; cpu.reg_write(UC_MIPS_REG_A0, a0); cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(function, RETURN, count=100000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{function:08x} did not return')
    def snippet(self, start, end):
        """start..end of the battle overlay as a function: the branches inside are relative, so one to `end` lands on the return.
        Each snippet has its own scratch page (unicorn keeps the code it translated at an address)."""
        at = SCRATCH + {0x800720a8: 0, 0x80080160: 0x1000}[start]
        self.w(at, self.battle[start - BATTLE:end - BATTLE] + struct.pack('<2I', 0x03e00008, 0)); self.call(at)


def main():
    image, out = sys.argv[1], sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 200
    m = Machine(image); rng = random.Random(0x941c); counts, setups, guards, entries = [], [], [], []
    for index in range(count):
        before = rng.choice([0, 1, 0x7fff, 0xfffe, 0xffff, rng.randrange(0x10000)]); flag = rng.choice([0, 1, rng.randrange(256)])
        m.reset(); m.w(COUNTER, struct.pack('<H', before)); m.w(WORK + 0x2ea, bytes([flag]))
        m.snippet(0x800720a8, 0x800720dc)
        counts.append(dict(flag=flag, before=before, after=struct.unpack('<H', m.r(COUNTER, 2))[0]))
        m.reset(); m.w(COUNTER, struct.pack('<H', before)); m.call(0x801e4048)
        setups.append(dict(before=before, after=struct.unpack('<H', m.r(COUNTER, 2))[0]))
        handler = rng.choice([0x80081504, 0x80082d4c]); case = rng.choice([4, 6, 7]); slot = rng.randrange(3)
        m.reset(); m.w(COUNTER, struct.pack('<H', before)); m.w(WORK + 0x2ea, b'\x01'); m.w(WORK + 0x2de, b'\x00'); m.w(STATE_INDEX, bytes([case]))
        m.call(handler, slot)
        guards.append(dict(handler=handler, case=case, slot=slot, flag=m.r(WORK + 0x2ea, 1)[0], closed=m.r(WORK + 0x2de, 1)[0], counter=struct.unpack('<H', m.r(COUNTER, 2))[0], before=before))
        m.reset(); m.w(WORK + 0x2ea, bytes([flag])); m.snippet(0x80080160, 0x80080188)
        entries.append(dict(flag=flag, after=m.r(WORK + 0x2ea, 1)[0]))
    Path(out).write_text(json.dumps(dict(counts=counts, setups=setups, guards=guards, entries=entries)))
    print(f'battle-count cases: {len(counts)} count steps ({sum(c["after"] != c["before"] for c in counts)} counted), {len(setups)} setups, '
          f'{len(guards)} guards (all clear +2ea: {all(g["flag"] == 0 and g["closed"] == 1 and g["counter"] == g["before"] for g in guards)}), '
          f'{len(entries)} command entries (all set +2ea: {all(e["after"] == 1 for e in entries)}) -> {out}')


if __name__ == '__main__':
    main()
