# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the kernel heap (runtime/battle/KernelHeap.cs): random operation lists run on the executable's own
heap code under unicorn: 80031a68(start, end) makes the heap (one free block, the end block), then
  alloc   80031bdc(size, mode) with mode 0 (first fit from the bottom), 1 (from the top) or 2 (best fit), from a caller
          address (the header keeps it), under the allocation tags 0x1ac (80032498) and 0x1a8 (800324b8);
  free    800320e8(block) (a locked block answers -1);
  lock    800320a4(block) / unlock 800320b8(block);
  shrink  80031f70(block, size);
  restart 80031b10(start) (every unlocked block freed, the heap starts again at start);
  freetag 8003218c(tag) (every block of tag 0x1ac).
Recorded after each operation: its result ($v0) and the block list from 1b0($gp) (data address, next, flags word), and
the dirty flag 1bc($gp).
Usage: retail_heap_cases.py OUT.json [count]"""
import json, random, struct, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[3]))
from oracle.xenogears_disc import XenogearsDisc
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import *

P = lambda a: a & 0x1fffffff
GP, RET = 0x80059170, 0x801ff000
OPS = dict(alloc=0x80031bdc, free=0x800320e8, lock=0x800320a4, unlock=0x800320b8, shrink=0x80031f70, restart=0x80031b10, freetag=0x8003218c)


class Machine:
    def __init__(self, image):
        with XenogearsDisc(image) as d: exe = d.executable()
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        c.mem_map(0, 0x200000)
        load, size = struct.unpack_from('<II', exe, 24)
        c.mem_write(P(load), exe[2048:2048 + size]); self.snapshot = bytes(c.mem_read(0, 0x200000))

    def reset(self): self.cpu.mem_write(0, self.snapshot)
    def w32(self, a): return struct.unpack('<I', self.cpu.mem_read(P(a), 4))[0]
    def call(self, address, args, ra):
        c = self.cpu
        for r, v in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), args): c.reg_write(r, v & 0xffffffff)
        # The caller's return address is what the header records: $ra = ra, where a jump to RET waits (the same two words
        # at every caller address, so no translated code goes stale).
        c.mem_write(P(ra), struct.pack('<2I', 0x08000000 | (RET & 0x3ffffff) >> 2, 0))
        c.reg_write(UC_MIPS_REG_GP, GP); c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, ra)
        c.emu_start(address, RET, count=2_000_000)
        if c.reg_read(UC_MIPS_REG_PC) != RET: raise RuntimeError('%08x did not return' % address)
        return c.reg_read(UC_MIPS_REG_V0)

    def walk(self):
        out = []; p = self.w32(GP + 0x1b0) - 8
        for _ in range(4000):
            nxt, flags = self.w32(p), self.w32(p + 4); out.append([p + 8, nxt, flags])
            if (flags >> 21 & 15) == 1: break
            p = nxt - 8
        return out


def case(m, rng):
    m.reset()
    start = 0x80100000 + rng.randrange(0, 0x1000, 4)
    end = start + rng.choice([0x800, 0x2000, 0x8000, 0x20000])
    callers = [0x80070000 + rng.randrange(0x10000) * 4 for _ in range(6)]   # below the heap area
    m.cpu.mem_write(P(GP + 0x1c0), struct.pack('<I', 1))   # 80031bb4's flag: out of memory answers 0 (not 80019acc)
    m.call(0x80031a68, [start, end], callers[0])
    steps = []; live = []
    for _ in range(rng.randrange(4, 40)):
        kind = rng.choice(['alloc'] * 6 + ['free'] * 3 + ['lock', 'unlock', 'shrink', 'tag', 'kind', 'restart', 'freetag'])
        ra = rng.choice(callers); step = dict(kind=kind, ra=ra)
        if kind == 'tag': step['value'] = rng.randrange(2, 16); m.cpu.mem_write(P(GP + 0x1ac), struct.pack('<H', step['value'])); step['result'] = 0
        elif kind == 'kind': step['value'] = rng.randrange(64); m.cpu.mem_write(P(GP + 0x1a8), struct.pack('<H', step['value'])); step['result'] = 0
        elif kind == 'alloc':
            size = rng.choice([rng.randrange(1, 64), rng.randrange(1, 0x400), rng.randrange(1, (end - start) // 4), 4, 8, 0x7c * rng.randrange(1, 60)])
            mode = rng.choice([0, 0, 1, 1, 2]); step.update(size=size, mode=mode)
            v = m.call(OPS['alloc'], [size, mode], ra); step['result'] = v
            if v: live.append(v)
        elif kind in ('free', 'lock', 'unlock', 'shrink'):
            if not live: continue
            block = rng.choice(live); step['block'] = block
            if kind == 'shrink': step['size'] = rng.randrange(0, 0x100) * 4; v = m.call(OPS['shrink'], [block, step['size']], ra)
            else: v = m.call(OPS[kind], [block], ra)
            step['result'] = v
            if kind == 'free' and v == 0: live.remove(block)
        elif kind == 'restart':
            # 80031b10 keeps the heap's end; the new start lies at or below the first block (as the module switch's).
            first = m.walk()[0][0] - 8
            if m.w32(first + 4) & 0x02000000: continue   # a locked first block stays where it is
            step['start'] = first + rng.choice([0, 0, 4])
            step['result'] = m.call(OPS['restart'], [step['start']], ra)
            blocks = {b[0] for b in m.walk()}; live = [b for b in live if b in blocks]
        elif kind == 'freetag':
            step['value'] = rng.randrange(2, 16)
            try: step['result'] = m.call(OPS['freetag'], [step['value']], ra)
            except Exception: print('FREETAG FAIL', step, hex(m.cpu.reg_read(UC_MIPS_REG_PC)), [[hex(v) for v in b] for b in steps[-1]['blocks']] if steps else None, [(s['kind'], s.get('size'), s.get('mode'), hex(s['result'])) for s in steps]); raise
            blocks = {b[0]: b[2] for b in m.walk()}; live = [b for b in live if b in blocks and (blocks[b] >> 21 & 15) != 0]
        step['blocks'] = m.walk(); step['dirty'] = m.w32(GP + 0x1bc); step['result'] &= 0xffffffff
        steps.append(step)
    return dict(start=start, end=end, init_ra=callers[0], steps=steps)


def main():
    out = sys.argv[1]; count = int(sys.argv[2]) if len(sys.argv) > 2 else 400
    m = Machine('/home/virant/dev/wol/xeno/disc1.bin'); rng = random.Random(0x4ea9)
    cases = [case(m, rng) for _ in range(count)]
    json.dump(cases, open(out, 'w'))
    kinds = {}
    for c in cases:
        for s in c['steps']: kinds[s['kind']] = kinds.get(s['kind'], 0) + 1
    print('RETAIL_HEAP_CASES cases=%d steps=%d %s' % (len(cases), sum(kinds.values()), ' '.join('%s:%d' % kv for kv in sorted(kinds.items()))))


if __name__ == '__main__': main()
