# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle heap: the battle mode (game mode 2, 8001808c entry 2: 8001b6c4 in the executable, which
calls 80070f40 in the battle overlay, disc file 38 at 8006faf0) runs from its start under unicorn over the kernel's own
heap code, and every 80031bdc (allocate) / 800320e8 (free) call is recorded with its caller, size, mode, tags and result.

The heap as the module switch 80019acc leaves it for the battle: the boot (80019638: 80031a68(8006faf0, 801fc000),
80031a30) keeps the dialogue font and the system text in locked blocks taken from the top (80019774..80019838: the
compressed file from the bottom, 80032e88(file, 1) unpacks it into a block from the top, 80033558 / 800335f4 lock it, the
compressed block is freed); the switch frees every unlocked block (80031b10 -> 8003223c) and starts the heap after the
mode's BSS (80019bdc: 80031b10(800d39f0 + 4)), then 80031a30 resets the allocation tags. Locked blocks a field leaves
(its music) are not modelled: they are mode-1 blocks at the top and move only the addresses of the battle's own mode-1
blocks, never the bottom ones.

The game state is New Game's record (8001b970 over kernel directory 16 file 1) with the party given (+1d34 slots, +1d30
recruited bits, +22b1.. in-Gear bytes), the formation buffer 800658dc = the field's encounter block (its archive's
section at header +148, as 80071054 copies it) and 80059508 = the formation. Only hardware and the disc are modelled (as
tests/fieldvm/retail_field_frame.py): CD reads, GPU calls, VSync, the GTE (tests/psx_gte.py on every COP2 word of the
executable's text, the overlay's text and any module read into 801e0000..), the pad (no buttons), the SPU transfer queue.

usage: retail_battle_heap.py disc1.bin OUT.json --field=F --formation=N [--party=0,1] [--mounted=1,1] [--frames=N]
       [--until-gears=N]  (stop 4 frames after the N-th skeleton 8009ec4c, the arena's included)
"""
import json, struct, sys, ctypes
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[3]))
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED, UC_PROT_ALL, UC_HOOK_BLOCK
import os, collections
from unicorn.mips_const import *
from psx_gte import Gte

P = lambda a: a & 0x1fffffff
OVERLAY, SAVE, GP, RET = 0x8006faf0, 0x8006d634, 0x80059170, 0x801ff000
BSS = (0x800c3a6c, 0x800d39f0)
HEAP_BOOT, HEAP_TOP = 0x8006faf0, 0x801fc000
ALLOC, ALLOC_RET, FREE, FREE_RET = 0x80031bdc, 0x80031f68, 0x800320e8, 0x80032184
GEAR_SETUP = 0x800a979c
SKELETON = 0x8009ec4c
SETUP_CALL = 0x800a8bf0


class Battle:
    def __init__(self, image, field, formation, party, mounted, frames):
        self.image = image; self.frames_wanted = frames
        with XenogearsDisc(image) as d:
            exe = d.executable(); self.overlay = unpack(d.file(38)); kernel = d.file(d.dirs[16] + 1); self.dirs = d.dirs; self.entries = d.entries
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        self.ram = ctypes.create_string_buffer(0x200000)
        for mirror in range(4): c.mem_map_ptr(mirror * 0x200000, 0x200000, UC_PROT_ALL, ctypes.addressof(self.ram))
        c.mem_map(0x1f800000, 0x10000)
        load, size = struct.unpack_from('<II', exe, 24)
        c.mem_write(P(load), exe[2048:2048 + size]); c.reg_write(UC_MIPS_REG_GP, GP)
        c.mem_write(P(SAVE), kernel[:0x2400])
        for bios in (0xa0, 0xb0, 0xc0): c.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        self.bios_calls = {}
        for at in range(0, size - 8, 4):
            a, j = struct.unpack_from('<2I', exe, 2048 + at)
            if a in (0x240a00a0, 0x240a00b0, 0x240a00c0) and j == 0x01400008: self.bios_calls[load + at + 4] = 1
        self.gte = Gte(lighting=True)
        self.gte.patch(c, 0x80011000, 0x8004d000)
        self.field, self.formation, self.party, self.mounted = field, formation, party, mounted
        self.events = []; self.pending = None; self.gears = 0; self.after_gears = None; self.frames = 0; self.vblank = 0
        self.base = 0; self.hooked = set(); self.live = set()
        S = self.stubs = {}
        def ret(v=0):
            def f(m): m.reg_write(UC_MIPS_REG_V0, v & 0xffffffff)
            return f
        def setdir(m): self.base = self.dirs[self.a(0) + self.a(1)] - 2; m.reg_write(UC_MIPS_REG_V0, self.base)
        def fsize(m): m.reg_write(UC_MIPS_REG_V0, (len(self.file(self.base + self.a(0))) + 3) & ~3)
        def read(m):
            mode = self.a(3)
            if mode & 0x300: raise RuntimeError('800295d8 mode %x (file %d) is not modelled' % (mode, self.a(0)))
            self.write_file(m, self.a(1), self.file(self.base + self.a(0))); m.reg_write(UC_MIPS_REG_V0, 0)
        def batch(m):
            at = self.a(0)
            while True:
                number = struct.unpack('<H', m.mem_read(P(at), 2))[0]
                if number == 0: break
                self.write_file(m, self.w32(at + 4), self.file(self.base + number)); at += 8
            m.reg_write(UC_MIPS_REG_V0, 0)
        def lzss(m):
            src, dst = self.a(0), self.a(1); n = self.w32(src)
            data = bytes(m.mem_read(P(src + 4), n * 9 // 8 + 64)); prefix = 0x1000
            out = bytearray(m.mem_read(P(dst - prefix), prefix + n + 160)); at = prefix; p = 0
            while at - prefix < n:
                flags = data[p]; p += 1
                for bit in range(8):
                    if flags >> bit & 1:
                        lo, hi = data[p], data[p + 1]; p += 2; back = lo | (hi & 15) << 8
                        for k in range((hi >> 4) + 3): out[at] = out[at - back]; at += 1
                    else: out[at] = data[p]; p += 1; at += 1
            if os.environ.get('HEAP_WATCH'): print('LZSSDATA', bytes(m.mem_read(P(src), 600)).hex())
            if os.environ.get('HEAP_WATCH'): print('LZSS %08x..%08x n=%x from %08x ra %08x' % (dst, dst + at - prefix, n, src, m.reg_read(UC_MIPS_REG_RA)))
            m.mem_write(P(dst), bytes(out[prefix:at])); self.patch_module(dst, at - prefix); m.reg_write(UC_MIPS_REG_V0, dst)
        def vsync(m): self.vblank += 1; m.reg_write(UC_MIPS_REG_V0, self.vblank)
        def draw_ot(m):
            self.frames += 1
            if self.after_gears is not None: self.after_gears -= 1
        def clear_ot(m):
            ot, n = self.a(0), self.a(1)
            for i in range(n): m.mem_write(P(ot + 4 * i), struct.pack('<I', 0x00ffffff if i == 0 else (ot + 4 * (i - 1)) & 0xffffff))
        def clear_ot_r(m):
            ot, n = self.a(0), self.a(1)
            for i in range(n): m.mem_write(P(ot + 4 * i), struct.pack('<I', 0x00ffffff if i == n - 1 else (ot + 4 * (i + 1)) & 0xffffff))
        S[0x80028470] = setdir; S[0x800288ec] = fsize; S[0x800295d8] = read; S[0x80028a60] = ret(); S[0x80028530] = ret(1)
        # Raw FAT size and LBA are distinct from the aligned-size query (800288ec). Directory/read stubs bypass the
        # boot-loaded FAT globals, so every metadata query must use the same owned table.
        S[0x80028738] = lambda m: m.reg_write(UC_MIPS_REG_V0, self.entries[self.base + self.a(0)][1] & 0xffffffff)
        S[0x800289d0] = lambda m: m.reg_write(UC_MIPS_REG_V0, self.entries[self.base + self.a(0)][0] & 0xffffffff)
        S[0x80029afc] = batch; S[0x800286cc] = ret(0); S[0x80032eb4] = lzss; S[0x8003bca0] = ret()
        S[0x80044ad8] = clear_ot; S[0x80044b70] = clear_ot_r; S[0x80044bd0] = draw_ot
        for a in (0x80044894, 0x800448f8, 0x8004495c, 0x80044764, 0x80044c44, 0x800445d0, 0x80044e9c, 0x80044534, 0x8004b4ac): S[a] = ret()
        S[0x8004b54c] = vsync
        # HEAP_NODRAW=1: the Gears' draw loop 8009f844 returns at once (it allocates nothing; it only fills packets), which
        # makes a run many times faster.
        if os.environ.get('HEAP_NODRAW'): S[0x8009f844] = ret()
        for a in (0x800404d4, 0x800404e4): S[a] = ret(1)
        self.watch = {ALLOC: self.on_alloc, ALLOC_RET: self.on_alloc_ret, FREE: self.on_free, FREE_RET: self.on_free_ret, GEAR_SETUP: self.on_gear, SKELETON: self.on_skeleton, SETUP_CALL: lambda m: self.events.append(dict(op='setupcall', slot=self.a(0), flags=self.a(1), frame=self.frames, ra='%08x' % (m.reg_read(UC_MIPS_REG_RA) - 8)))}
        for at in self.bios_calls: self.watch[at] = lambda m: m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))
        for address in sorted(set(self.gte.ops) | {a - 4 for a in self.gte.ops} | set(S) | set(self.watch)): self.hook(address)
        self.trail = collections.deque(maxlen=60)
        self.window_writes = collections.Counter()
        if os.environ.get('HEAP_WINDOW'):
            from unicorn import UC_HOOK_MEM_WRITE
            w0, n = (int(v, 16) for v in os.environ['HEAP_WINDOW'].split(','))
            def window(uc, access, address, size, value, data): self.window_writes['%08x+%x f%d' % (uc.reg_read(UC_MIPS_REG_PC), (address - P(w0)), self.frames)] += 1
            c.hook_add(UC_HOOK_MEM_WRITE, window, begin=P(w0), end=P(w0) + n - 1)
        if os.environ.get('HEAP_WATCH'):
            from unicorn import UC_HOOK_MEM_WRITE
            w0, w1 = (int(v, 16) for v in os.environ['HEAP_WATCH'].split(','))
            c.hook_add(UC_HOOK_MEM_WRITE, lambda uc, access, address, size, value, data: print('WRITE %08x <- %x (%d) pc %08x ra %08x' % (address, value & 0xffffffff, size, uc.reg_read(UC_MIPS_REG_PC), uc.reg_read(UC_MIPS_REG_RA))), begin=P(w0), end=P(w1))
        if os.environ.get('HEAP_TRAIL') == '2': c.hook_add(UC_HOOK_CODE, lambda uc, address, size, data: self.trail.append(address))
        elif os.environ.get('HEAP_TRAIL'): c.hook_add(UC_HOOK_BLOCK, lambda uc, address, size, data: self.trail.append(address))
        c.hook_add(UC_HOOK_MEM_UNMAPPED, lambda uc, access, address, size, value, data: (uc.mem_map(address & ~0xfff, 0x1000), True)[1])

    def hook(self, address):
        if address in self.hooked: return
        self.hooked.add(address); self.cpu.hook_add(UC_HOOK_CODE, self.code, begin=address, end=address)

    def patch_module(self, at, n):
        """Code read or unpacked into the module area 801e0000.. (the battle's loader 801e0a34, its event module): its COP2
        words are run on the model as the executable's are."""
        if at + n <= 0x801e0000 or at >= 0x80200000 or at in self.live: return   # data read into a heap block
        before = set(self.gte.ops); self.gte.patch(self.cpu, max(at, 0x801e0000) & ~3, min(at + n, 0x80200000) & ~3)
        for address in set(self.gte.ops) - before: self.hook(address); self.hook(address - 4)

    def a(self, i): return self.cpu.reg_read((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)[i])
    def w32(self, a): return struct.unpack('<I', self.cpu.mem_read(P(a), 4))[0]
    def file(self, i):
        with XenogearsDisc(self.image) as d: return d.file(i)
    def write_file(self, m, at, data):
        if os.environ.get('HEAP_WATCH'): print('READ %08x..%08x' % (at, at + len(data)))
        m.mem_write(P(at), data); self.patch_module(at, len(data))

    def check(self, where):
        if not os.environ.get('HEAP_CHECK'): return
        p = self.w32(GP + 0x1b0) - 8; guard = 0
        while guard < 10000:
            nxt, flags = self.w32(p), self.w32(p + 4)
            if (flags >> 21 & 15) == 1: return
            if not (0x80000000 < nxt < 0x80200000) or nxt - 8 <= p:
                raise RuntimeError('heap broken at %s: block %08x next %08x flags %08x' % (where, p, nxt, flags))
            p = nxt - 8; guard += 1
    def on_alloc(self, m):
        self.check('alloc')
        # A Gear set-up (800a8bf0) starts with its controller: the heap as it finds it, for the set-up comparison.
        if m.reg_read(UC_MIPS_REG_RA) - 8 == 0x800a8c8c: self.events.append(dict(op='heap', at='setup', blocks=self.walk(), tag=struct.unpack('<H', m.mem_read(P(GP + 0x1ac), 2))[0], dirty=self.w32(GP + 0x1bc)))
        self.pending = dict(op='alloc', size=self.a(0), mode=self.a(1), ra='%08x' % (m.reg_read(UC_MIPS_REG_RA) - 8),
                            tag=struct.unpack('<H', m.mem_read(P(GP + 0x1ac), 2))[0], kind=struct.unpack('<H', m.mem_read(P(GP + 0x1a8), 2))[0], frame=self.frames)
    def on_alloc_ret(self, m):
        if self.pending: self.pending['at'] = '%08x' % m.reg_read(UC_MIPS_REG_V0); self.live.add(m.reg_read(UC_MIPS_REG_V0)); self.events.append(self.pending); self.pending = None
    def on_free(self, m):
        self.check('free')
        self.pending_free = dict(op='free', at='%08x' % self.a(0), ra='%08x' % (m.reg_read(UC_MIPS_REG_RA) - 8), frame=self.frames)
    def on_free_ret(self, m):
        f = getattr(self, 'pending_free', None)
        if not f: return
        f['rc'] = m.reg_read(UC_MIPS_REG_V0) & 0xffffffff; self.events.append(f); self.pending_free = None
        if f['rc'] == 0: self.live.discard(int(f['at'], 16))
    def on_skeleton(self, m):
        self.skeletons = getattr(self, 'skeletons', 0) + 1; self.events.append(dict(op='skeleton', frame=self.frames, ra='%08x' % (m.reg_read(UC_MIPS_REG_RA) - 8)))
    def on_gear(self, m):
        self.gears += 1; self.events.append(dict(op='gear', slot=self.a(0), frame=self.frames))

    def code(self, m, address, size, user):
        if address in self.gte.ops or address + 4 in self.gte.ops: self.gte.step(m, address)
        w = self.watch.get(address)
        if w: w(m)
        f = self.stubs.get(address)
        if f is None: return
        f(m); m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))

    def call(self, address, *arguments):
        c = self.cpu
        for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), arguments): c.reg_write(register, value & 0xffffffff)
        c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, RET); c.emu_start(address, RET, count=50_000_000)
        if c.reg_read(UC_MIPS_REG_PC) != RET: raise RuntimeError('%08x did not return (pc %08x)' % (address, c.reg_read(UC_MIPS_REG_PC)))
        return c.reg_read(UC_MIPS_REG_V0)

    def boot(self):
        """The boot's heap (80019638) and its locked text blocks (80019774..80019838), then New Game's record (8001b970)."""
        c = self.cpu
        # 80019660 -> 80028230 -> 800282ec: source boot establishes a0 (including the double-speed bit) before reads.
        self.call(0x8002a428, 0xa0)
        c.reg_write(UC_MIPS_REG_A0, 0x80065b0c); c.reg_write(UC_MIPS_REG_A1, 0x6300); c.reg_write(UC_MIPS_REG_RA, RET); c.emu_start(0x80038ec0, RET, count=1000)
        self.call(0x80031a68, HEAP_BOOT, HEAP_TOP)
        self.call(0x80028470, 0, 1)
        for number, tag, routine in ((6, 0x31, 0x80033558), (7, 0x31, 0x800335f4)):
            n = self.call(0x80028738, number); packed = self.call(ALLOC, n, 0); self.call(0x800295d8, number, packed, 0, 0)
            self.call(0x800324b8, tag); text = self.call(0x80032e88, packed, 1); self.call(routine, text); self.call(FREE, packed)
        self.call(0x8001b970)
        rec = bytearray(self.cpu.mem_read(P(SAVE), 0x2358))
        slots = (self.party + [0xff, 0xff, 0xff])[:3]
        rec[0x1d34:0x1d37] = bytes(slots)
        recruited = struct.unpack_from('<H', rec, 0x1d30)[0]
        for p in self.party: recruited |= 1 << p
        struct.pack_into('<H', rec, 0x1d30, recruited)
        for s in range(3): rec[0x22b1 + s] = (self.mounted + [0, 0, 0])[s] if slots[s] != 0xff else 0
        self.cpu.mem_write(P(SAVE), bytes(rec))
        # The field's encounter block (archive section, header +148) in the formation buffer 800658dc; the formation.
        encounters = self.field_encounters()
        self.cpu.mem_write(P(0x800658dc), encounters); self.cpu.mem_write(P(0x80059508), bytes([self.formation]))
        # The module switch to the battle (80019acc: 80031b10(BSS end + 0x800), the overlay read, 80031b10(BSS end + 4)).
        self.events = []
        self.call(0x80031b10, BSS[1] + 0x800)
        # The mode's code is read over the boot's heap area (80019b74) and its BSS cleared (80019560); COP2 words patched.
        c.mem_write(P(OVERLAY), self.overlay); c.mem_write(P(BSS[0]), bytes(BSS[1] - BSS[0]))
        before = set(self.gte.ops); self.gte.patch(c, 0x8006fb00, 0x800c2050)
        for address in set(self.gte.ops) - before: self.hook(address); self.hook(address - 4)
        self.call(0x80031b10, BSS[1] + 4); self.call(0x80031a30)
        self.events.append(dict(op='heap', blocks=self.walk()))

    def field_encounters(self):
        """The field archive's encounter section (section 6: packed at header +130h + 4*6, FieldArchive.cs)."""
        with XenogearsDisc(self.image) as d: archive = d.field(self.field)
        return unpack(archive[struct.unpack_from('<I', archive, 0x130 + 4 * 6)[0]:])

    def walk(self):
        """The heap's blocks: (header address, next data address, flags word)."""
        out = []; p = self.w32(GP + 0x1b0) - 8; guard = 0
        while guard < 10000:
            nxt, flags = self.w32(p), self.w32(p + 4); out.append(['%08x' % (p + 8), '%08x' % nxt, '%08x' % flags])
            if (flags >> 21 & 15) == 1: break
            p = nxt - 8; guard += 1
        return out

    def run(self, until_gears):
        c = self.cpu; c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, RET)
        pc = 0x8001b6c4; idle = 0
        while self.frames < self.frames_wanted:
            before = self.frames
            try: c.emu_start(pc, RET, count=5_000_000)
            except Exception as e:
                for ev in self.events: print('EV', {k: v for k, v in ev.items() if k != 'blocks'})
                if os.environ.get('HEAP_DIS'):
                    from capstone import Cs, CS_ARCH_MIPS, CS_MODE_MIPS32, CS_MODE_LITTLE_ENDIAN
                    at, n = (int(v, 16) for v in os.environ['HEAP_DIS'].split(','))
                    for i in Cs(CS_ARCH_MIPS, CS_MODE_MIPS32 | CS_MODE_LITTLE_ENDIAN).disasm(bytes(c.mem_read(P(at), n * 4)), at): print('DIS %08x %s %s' % (i.address, i.mnemonic, i.op_str))
                raise SystemExit('stopped: %s at %08x ra %08x after %d frames, %d events; trail %s; last %s' % (e, c.reg_read(UC_MIPS_REG_PC), c.reg_read(UC_MIPS_REG_RA), self.frames, len(self.events), ' '.join('%08x' % t for t in self.trail), self.events[-3:]))
            pc = c.reg_read(UC_MIPS_REG_PC)
            if os.environ.get('HEAP_PROGRESS'): print('CHUNK pc %08x ra %08x frames %d events %d gears %d' % (pc, c.reg_read(UC_MIPS_REG_RA), self.frames, len(self.events), self.gears), flush=True)
            if pc == RET: break
            if os.environ.get('HEAP_PROGRESS'):
                for e in self.events[getattr(self, 'printed', 0):]: print('EVENT', json.dumps(e), flush=True)
                self.printed = len(self.events)
            if getattr(self, 'skeletons', 0) >= until_gears and self.after_gears is None: self.after_gears = int(os.environ.get('HEAP_AFTER', '4'))
            if self.after_gears is not None and self.after_gears <= 0: break
            idle = idle + 1 if self.frames == before else 0
            if idle > 4: print('STALL pc %08x ra %08x frames %d' % (pc, c.reg_read(UC_MIPS_REG_RA), self.frames), flush=True); break


def main():
    image, out = sys.argv[1], Path(sys.argv[2])
    o = dict(a.split('=', 1) for a in sys.argv[3:] if a.startswith('--'))
    party = [int(v) for v in o.get('--party', '0').split(',')]; mounted = [int(v) for v in o.get('--mounted', '1').split(',')]
    b = Battle(image, int(o['--field']), int(o['--formation']), party, mounted, int(o.get('--frames', '400')))
    b.boot(); b.run(int(o.get('--until-gears', '99')))
    events = b.events; events.append(dict(op='heap', blocks=b.walk()))
    if os.environ.get('HEAP_WINDOW'):
        w0, n = (int(v, 16) for v in os.environ['HEAP_WINDOW'].split(','))
        events.append(dict(op='window', at='%08x' % w0, bytes=bytes(b.cpu.mem_read(P(w0), n)).hex(), writes=dict(b.window_writes)))
        print('WINDOW', bytes(b.cpu.mem_read(P(w0), n)).hex()); print('WINDOW_WRITERS', sorted(set(k.split('+')[0] for k in b.window_writes)))
    json.dump(dict(field=b.field, formation=b.formation, party=party, mounted=mounted, frames=b.frames, gears=b.gears, events=events), open(out, 'w'), indent=0)
    allocs = sum(1 for e in events if e['op'] == 'alloc'); frees = sum(1 for e in events if e['op'] == 'free')
    print('RETAIL_BATTLE_HEAP field=%d formation=%d frames=%d gears=%d allocs=%d frees=%d' % (b.field, b.formation, b.frames, b.gears, allocs, frees))


if __name__ == '__main__': main()
