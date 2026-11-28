# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle's frame cost: the whole battle mode runs under unicorn (tests/gearvm/retail/retail_battle_heap.py:
game mode 2, 8001b6c4 -> 80070f40 in the battle overlay, disc file 38 at 8006faf0, its bss 800c3a6c..800d39f0 cleared,
the event / interface modules read at run time with their COP2 words run on tests/psx_gte.py) on a cycle clock, so that
the frame pacing (800be790: VSync(-1) at the frame start 800be7bc, DrawSync(0) 800be978, VSync(-1) 800be98c, the catch-up
count 80059494, VSync(0) 800bea08, DrawOTag 800bea40) is decided by the time the frame's work takes.

The clock (CPU cycles at 33.8688 MHz; a vertical blank every 33868800 / 59.826 = 566,124 cycles, NTSC non-interlaced,
psx-spx "GPU Video Timings": 263 lines of 3413 video cycles at 53.693175 MHz):
  CPU   one cycle per instruction, plus (the R3000A's timings as Mednafen models them, psx-spx "CPU Specifications" /
        "Memory Map"; the reference sources are in the lane's work directory ref/beetle):
        - instruction cache: 4 KB direct mapped, 256 lines of 4 words; a miss refills from the missed word to the line's
          end: 3 cycles + 1 per word (cpu.c ReadInstruction);
        - main RAM load: 3 + 2 cycles, of which up to 5 are absorbed by following instructions that do not read the
          loaded register, plus 2 when the previous instruction was not a load (cpu.c ReadMemory, ReadAbsorb); scratchpad
          loads are free; stores go to the write queue (free);
        - MULT / MULTU 7 / 10 / 14 cycles by the operand's size (10 counted), DIV / DIVU 37; MFHI / MFLO wait for them;
        - GTE commands (psx-spx "GTE Command Summary": RTPS 15, RTPT 23, NCLIP 8, AVSZ3 5, AVSZ4 6, MVMVA 8, NCDS 19,
          NCDT 44, NCCS 17, NCCT 39, NCS 14, NCT 30, CDP 13, CC 11, SQR 5, DPCS 8, DPCT 17, DCPL 8, INTPL 8, OP 6, GPF 5,
          GPL 5) run beside the CPU; the next COP2 access (a command, MFC2 / CFC2 / MTC2 / CTC2, LWC2 / SWC2) waits.
        - the vertical-blank interrupt: the game's callback 8003634c (8004b7d0 at 80019620: the pad 800358bc, the sound
          ticks) runs as retail code at every blank, at the first block boundary after it, plus IRQ_CYCLES for the BIOS's
          exception entry and return.
  GPU   GP0 work queued behind the GPU (Mednafen gpu.c / gpu_polygon.c / gpu_sprite.c / gpu_line.c, in half cycles):
        triangle 64 + 18 (a quad's second 28 + 18), + 150 * 3 Gouraud textured / 96 * 3 Gouraud / 60 * 3 textured;
        per drawn row 2 per pixel (Gouraud or textured), 1.5 (semi-transparent or mask-tested flat), else 1; rows above
        the clip 2; texture cache misses 4 each; CLUT loads 16 / 256; sprites 16 + per row width (+ half for
        semi-transparency); lines 16 + 2 * length; fill 46 + rows * (width / 8 + 9); copy 2 per pixel; every command 2.
        The order table goes by DMA (linked list, the CPU runs on): 15 cycles a node with words (10 an empty one) and 1
        a word; a command reaches the GPU when the DMA has carried it and the GPU has taken the one before.
        DrawSync(0) waits for the GPU; LoadImage / MoveImage / ClearImage / DrawOTag queue behind it.
  VSync(-1) answers the blanks passed; VSync(0) waits for the next blank.

The pad: the raw buffer 800625fc the callback reads (00 41 then the inverted button bytes); circle (the game's 0x20) is
pressed for 3 blanks when an event message window (event opcode 18h, 801e71d4) has been open --press blanks.

Per drawn frame (DrawOTag) it writes: blank at VSync(0), blanks since the previous frame, CPU cycles by phase (the frame
routine's calls: camera 800bbab8, Gear controllers 800a9a50, frame build 8001d468, draw list 8001c9f8, update list
8001c964, HUD 80076544 / 8008a9c0; the battle loop and event slice outside 800be790; the interrupt), instruction counts by
class, GPU cycles and the primitives by kind with their pixels, the catch-up count; and the event marks (message windows
open / close, choreography clips 801e9958, scene shakes 800b3658, faders 800b39c0) at their blank.

usage: retail_battle_cost.py disc1.bin OUT.json --field=F --formation=N [--party=0] [--mounted=1] [--frames=N]
       [--press=BLANKS] [--irq=CYCLES] [--checkpoint=FRAMES]

OUT.json is atomically checkpointed every 25 frames by default. Its status is running, complete (requested frame budget
reached), stopped (the emulator returned or stalled early), or failed (error text included); stopped/failed runs exit
nonzero. Complete describes the requested sample, not completion of the battle. The CPU/GPU clock remains an estimate
until checked against measured console timing; it must not be treated as a cycle-accurate retail timing oracle.
"""
import json, os, struct, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'gearvm' / 'retail'))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import retail_battle_heap as rbh
from unicorn import UC_HOOK_BLOCK, UC_HOOK_CODE
from unicorn.mips_const import *

P = rbh.P
CPU_HZ = 33868800
BLANK = CPU_HZ / 59.826            # cycles between vertical blanks
SOUND_TICK = 0x44e8 * 8            # root counter 2 (system clock / 8) target 44e8h: the sound driver's 240 Hz tick
IRQ_RET = 0x801ff100
GPRS = [UC_MIPS_REG_ZERO + i for i in range(32)]
GTE_CYCLES = {0x01: 15, 0x06: 8, 0x0c: 6, 0x10: 8, 0x11: 8, 0x12: 8, 0x13: 19, 0x14: 13, 0x16: 44, 0x1b: 17, 0x1c: 11,
              0x1e: 14, 0x20: 30, 0x28: 5, 0x29: 8, 0x2a: 17, 0x2d: 5, 0x2e: 6, 0x30: 23, 0x3d: 5, 0x3e: 5, 0x3f: 39}
# The frame routine's calls (800be790): the call site -> phase; the frame routine itself is 'frame'.
PHASES = {0x800bbab8: 'camera', 0x800a9a50: 'gears', 0x8001d468: 'build', 0x8001c9f8: 'drawlist', 0x8001c964: 'update',
          0x80076544: 'hud', 0x8008a9c0: 'hud'}
FRAME_SPAN = (0x800be790, 0x800beb04)


def save_trace(battle, path, *, status, error=None):
    """Keep long oracle runs inspectable without treating a partial run as a completed measurement.

    The clock is a hardware cost estimate, not measured console time. Write beside the destination and replace it
    atomically so that an interrupted checkpoint never destroys the previous complete JSON document.
    """
    path = Path(path)
    payload = dict(field=battle.field, formation=battle.formation, party=battle.party, mounted=battle.mounted,
                   blank=BLANK, irq=battle.irq_cycles, frames=battle.log, marks=battle.marks,
                   status=status, requested_frames=battle.frames_wanted, clock='estimated_cpu_gpu_cycles')
    if error is not None: payload['error'] = str(error)
    temporary = path.with_name(path.name + '.tmp')
    with temporary.open('w') as stream:
        json.dump(payload, stream)
    temporary.replace(path)


def reads_of(w):
    """GPRs an instruction reads."""
    op = w >> 26; rs = (w >> 21) & 31; rt = (w >> 16) & 31
    if op == 0:
        f = w & 0x3f
        if f in (0, 2, 3): return {rt}
        if f in (0x10, 0x12): return set()
        if f in (8, 9, 0x11, 0x13): return {rs}
        return {rs, rt}
    if op in (4, 5) or op in (0x28, 0x29, 0x2a, 0x2b, 0x2e, 0x22, 0x26): return {rs, rt}
    if op == 0x12: return {rt} if (w >> 21 & 31) in (4, 6) and not w & (1 << 25) else set()
    if op in (2, 3, 0x0f): return set()
    return {rs}


def writes_of(w):
    """The GPR an instruction writes (0 for none)."""
    op = w >> 26
    if op == 0:
        f = w & 0x3f
        if f in (8, 0x11, 0x13, 0x18, 0x19, 0x1a, 0x1b, 0x0c, 0x0d): return 0
        return (w >> 11) & 31
    if op == 3: return 31
    if op in (1, 2, 4, 5, 6, 7) or op in (0x28, 0x29, 0x2a, 0x2b, 0x2e, 0x32, 0x3a): return 0
    if op == 0x12: return (w >> 16) & 31 if not w & (1 << 25) and (w >> 21 & 31) in (0, 2) else 0
    return (w >> 16) & 31


LOADS = (0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x32)


def block_info(words, address):
    """Static cost of a basic block: instructions, each load's penalty when it reads main RAM and how to tell where it
    reads (its base register as the block starts, or a value the block itself gives it), the COP2 / mul-div events."""
    n = len(words); loads = []; events = []; cls = dict(gte=0, load=0, store=0, branch=0, muldiv=0, other=0)
    given = {}   # register -> 'scratch' (lui 1f80), 'ram' (lui 8000..801f) or 'unknown', as the block writes it
    for k, w in enumerate(words):
        op = w >> 26
        if op in LOADS:
            cls['load'] += 1
            target = (w >> 16) & 31 if op != 0x32 else None
            free = 0
            for f in words[k + 1:k + 6]:
                if target is not None and target and target in reads_of(f): break
                if target is None and (f >> 26) == 0x12: break
                free += 1
            prev = words[k - 1] >> 26 if k else 0
            fudge = 0 if prev in LOADS else 2
            base = (w >> 21) & 31
            where = 'ram' if base in (28, 29) else given.get(base, base)
            loads.append((fudge + 5 - min(5, free), where))
            if op == 0x32: events.append((k, 'gte_wait', 0))
        elif op in (0x28, 0x29, 0x2a, 0x2b, 0x2e, 0x3a):
            cls['store'] += 1
            if op == 0x3a: events.append((k, 'gte_wait', 0))
        elif op == 0x12:
            cls['gte'] += 1
            if w & (1 << 25): events.append((k, 'gte_cmd', GTE_CYCLES.get(w & 0x3f, 8)))
            else: events.append((k, 'gte_wait', 0))
        elif op == 0 and (w & 0x3f) in (0x18, 0x19): cls['muldiv'] += 1; events.append((k, 'muldiv', 10))
        elif op == 0 and (w & 0x3f) in (0x1a, 0x1b): cls['muldiv'] += 1; events.append((k, 'muldiv', 37))
        elif op == 0 and (w & 0x3f) in (0x10, 0x12): events.append((k, 'hilo', 0)); cls['other'] += 1
        elif op in (1, 2, 3, 4, 5, 6, 7) or op == 0 and (w & 0x3f) in (8, 9): cls['branch'] += 1
        else: cls['other'] += 1
        r = writes_of(w)
        if r:
            if op == 0x0f: given[r] = 'scratch' if (w & 0xffff) == 0x1f80 else 'ram' if 0x8000 <= (w & 0xffff) < 0x8020 else 'unknown'
            elif op in (0x08, 0x09, 0x0d):   # an offset added to a base keeps its region
                rs = (w >> 21) & 31
                if rs != r: given[r] = given.get(rs, rs) if rs not in (28, 29) else 'ram'
            elif op == 0 and (w & 0x3f) in (0x21, 0x25) and ((w >> 16) & 31) == 0:   # move
                rs = (w >> 21) & 31; given[r] = given.get(rs, rs) if rs not in (28, 29) else 'ram'
            else: given[r] = 'unknown'
    lines = sorted({(address + 4 * k) & ~15 for k in range(n)})
    fixed = sum(c for c, where in loads if where in ('ram', 'unknown'))
    by_reg = {}
    for c, where in loads:
        if isinstance(where, int): by_reg.setdefault(where, []).append(c)
    return dict(n=n, fixed=fixed, by_reg=[(UC_MIPS_REG_ZERO + r, sum(cs), len(cs)) for r, cs in by_reg.items()],
                ram_fixed=sum(1 for c, where in loads if where in ('ram', 'unknown')),
                events=events, cls=cls, lines=lines, first_word=(address >> 2) & 3)


class Cost(rbh.Battle):
    def __init__(self, *a, press=400, irq=1500, entry=5, **k):
        super().__init__(*a, **k)
        self.entry_mode = entry; self.irq_kind = 'irq'
        c = self.cpu
        self.T = 0.0; self.gte_done = 0.0; self.muldiv_done = 0.0; self.gpu_done = 0.0
        self.icache_tag = [-1] * 256; self.icache_valid = [0] * 256
        self.blocks = {}
        self.phase = 'logic'; self.stack = []; self.costing = False
        self.next_blank = BLANK; self.next_tick = SOUND_TICK; self.in_irq = False; self.saved = None; self.irq_cycles = irq; self.irq_end = 0.0
        self.press_after = press; self.press_left = 0; self.buttons = 0
        self.frame = self.new_frame(); self.log = []; self.marks = []; self.window = None
        self.drawenv = dict(clip=(0, 0, 319, 223), offset=(0, 0), isbg=0)
        S = self.stubs
        S[0x8004b54c] = self.vsync; S[0x800445d0] = self.drawsync; S[0x80044bd0] = self.draw_ot
        S[0x80044894] = self.load_image; S[0x8004495c] = self.move_image; S[0x80044764] = self.clear_image
        S[0x80044c44] = self.put_draw_env
        # 80028928(n): the disc table entry n of the current directory (8004fdf0 table, 8004fe14 base): a negative size is a
        # count (the arena loader 800379d8 reads directory 15's with n = 5); the table the boot reads is not in this RAM.
        with rbh.XenogearsDisc(self.image) as d: self.entries = d.entries
        def table_count(m):
            size = self.entries[self.base + self.a(0)][1]
            v = 0 if size >= 0 else ((-size) & 0xffff); v = v - 0x10000 if v & 0x8000 else v
            m.reg_write(UC_MIPS_REG_V0, v & 0xffffffff)
        S[0x80028928] = table_count
        clear_ot, clear_ot_r = S[0x80044ad8], S[0x80044b70]
        def otc(f):
            def g(m): f(m); self.T += self.a(1)   # DMA6: a word a cycle, the CPU held
            return g
        S[0x80044ad8] = otc(clear_ot); S[0x80044b70] = otc(clear_ot_r)
        # Phases: entering a frame-routine callee from 800be790 / leaving it.
        for at in PHASES: self.watch[at] = self.enter_phase(PHASES[at])
        self.watch[FRAME_SPAN[0]] = self.enter_frame
        self.watch[0x800beafc] = self.leave_frame
        self.watch[0x801e71d4] = self.on_message
        self.watch[0x801e9958] = lambda m: self.mark('clip', self.a(0), self.a(1))
        self.watch[0x800b3658] = self.on_shake
        self.watch[0x800b39c0] = lambda m: self.mark('fader', self.a(0), self.a(1))
        self.watch[IRQ_RET] = self.irq_return
        for at in list(self.watch) + list(S): self.hook(at)
        c.mem_write(P(IRQ_RET), bytes(8))
        if 'B' not in os.environ.get('COST_OFF', ''): c.hook_add(UC_HOOK_BLOCK, self.block)

    def write_file(self, m, at, data):
        """A read into memory; code read over code (the event module at 801e5000 over the loader's) must not run from
        unicorn's translations of the old bytes: they are dropped for the range (kseg0 and its physical alias)."""
        super().write_file(m, at, data)
        self.drop_translations(at, len(data))
    def drop_translations(self, at, n):
        begin = at & ~0xfff; end = (at + n + 0xfff) & ~0xfff
        lo, hi = (begin & 0x1fffffff) | 0x80000000, (end & 0x1fffffff) | 0x80000000
        if hasattr(self, 'blocks'):
            for key in [k for k in self.blocks if lo <= k[0] < hi]: del self.blocks[key]
        for base in (0x80000000, 0):
            try: self.cpu.ctl_remove_cache((begin & 0x1fffffff) | base, (end & 0x1fffffff) | base)
            except Exception as e: print('ctl_remove_cache', e)
    def patch_module(self, at, n):
        super().patch_module(at, n); self.drop_translations(at, n)

    # --- the clock -----------------------------------------------------------------------------------------------
    @staticmethod
    def new_frame():
        return dict(cpu={}, cls=dict(gte=0, load=0, store=0, branch=0, muldiv=0, other=0, instr=0, ram_reads=0, icache_miss=0),
                    gpu=0.0, prims={}, pixels=0, dma=0.0, irqs=0, waits=dict(drawsync=0.0, vsync=0.0))

    def flush(self): pass

    def block(self, uc, address, size, data):
        if not self.costing: return
        self.flush()
        if address in self.stubs or address == IRQ_RET or address == rbh.RET: return
        if (not self.in_irq and (self.T >= self.next_blank or self.T >= self.next_tick) and address < 0x801f0000
                and address not in self.watch and address not in self.gte.ops and address + 4 not in self.gte.ops):
            self.raise_irq(uc, address); return
        info = self.blocks.get((address, size))
        if info is None:
            words = list(struct.unpack('<%dI' % (size // 4), uc.mem_read(P(address), size)))
            words = [self.gte.ops.get(address + 4 * k, w) for k, w in enumerate(words)]
            info = self.blocks[(address, size)] = block_info(words, address)
        t0 = self.T; t = t0
        # Instruction cache.
        misses = 0
        for k, line in enumerate(info['lines']):
            i = (line >> 4) & 0xff; first = info['first_word'] if k == 0 else 0
            need = ((1 << (4 - first)) - 1) << first
            if self.icache_tag[i] != line: self.icache_tag[i] = line; self.icache_valid[i] = 0
            missing = need & ~self.icache_valid[i]
            if missing:
                low = (missing & -missing).bit_length() - 1
                t += 3 + (4 - low); misses += 1; self.icache_valid[i] |= ((1 << (4 - low)) - 1) << low
        # Loads that read main RAM: those through sp / gp, a lui 8000..801f or a register the block computed; for the rest
        # the base register's value as the block starts (scratchpad 1f800000.. is free).
        t += info['fixed']; ram = info['ram_fixed']
        for reg, cost, count in info['by_reg']:
            v = uc.reg_read(reg)
            if not (0x1f800000 <= v < 0x1f800400): t += cost; ram += count
        self.frame['cls']['ram_reads'] += ram
        # Instructions with the COP2 / mul-div waits.
        base = t
        for k, kind, cycles in info['events']:
            now = base + k
            if kind == 'gte_cmd':
                if now < self.gte_done: base += self.gte_done - now; now = self.gte_done
                self.gte_done = now + cycles
            elif kind == 'gte_wait':
                if now < self.gte_done: base += self.gte_done - now
            elif kind == 'muldiv': self.muldiv_done = now + cycles
            elif kind == 'hilo':
                if now < self.muldiv_done: base += self.muldiv_done - now
        self.T = base + info['n']
        ph = self.irq_kind if self.in_irq else self.phase
        self.frame['cpu'][ph] = self.frame['cpu'].get(ph, 0) + self.T - t0
        cls = self.frame['cls']
        for key, v in info['cls'].items(): cls[key] += v
        cls['instr'] += info['n']; cls['icache_miss'] += misses

    def raise_irq(self, uc, address):
        """An interrupt at this block boundary, run as a call from here: the vertical blank's callback 8003634c (8004b7d0 at
        80019620) or root counter 2's event handler 8003c020 (the sound driver's 240 Hz tick: 80037c70..80037cd8 OpenEvent
        f2000002 with 8003c020, SetRCnt 44e8h)."""
        self.saved = [uc.reg_read(r) for r in GPRS] + [uc.reg_read(UC_MIPS_REG_HI), uc.reg_read(UC_MIPS_REG_LO), address]
        if self.T >= self.next_tick and (self.next_tick <= self.next_blank or self.T < self.next_blank):
            due = self.next_tick; self.next_tick += SOUND_TICK; handler = 0x8003c020; self.irq_kind = 'sound'
        else:
            due = self.next_blank; self.next_blank += BLANK; handler = 0x8003634c; self.irq_kind = 'irq'
        # The handler runs at its due time (or after the one before it): one that falls in a wait (VSync, DrawSync) costs
        # the program nothing unless it outlasts the wait.
        self.resume_T = self.T; self.T = max(due, self.irq_end)
        self.in_irq = True; self.T += self.irq_cycles; self.frame['irqs'] += 1
        self.frame['cpu'][self.irq_kind] = self.frame['cpu'].get(self.irq_kind, 0) + self.irq_cycles
        # The pad as the callback finds it (00 41, the inverted button bytes; byte 3 bit 5 = circle).
        if handler == 0x8003634c and self.press_left > 0: self.press_left -= 1
        b = 0x20 if self.press_left > 0 else 0
        uc.mem_write(P(0x800625fc), bytes([0, 0x41, 0xff, 0xff & ~b]))
        uc.reg_write(UC_MIPS_REG_SP, (self.saved[29] - 0x200) & ~7); uc.reg_write(UC_MIPS_REG_RA, IRQ_RET)
        uc.reg_write(UC_MIPS_REG_PC, handler)

    def irq_return(self, m):
        for r, v in zip(GPRS[1:], self.saved[1:32]): m.reg_write(r, v)
        m.reg_write(UC_MIPS_REG_HI, self.saved[32]); m.reg_write(UC_MIPS_REG_LO, self.saved[33])
        self.in_irq = False; m.reg_write(UC_MIPS_REG_PC, self.saved[34])
        self.irq_end = self.T; self.T = max(self.T, self.resume_T)

    def blanks(self): return int(self.T / BLANK)

    # --- phases and marks ----------------------------------------------------------------------------------------
    def enter_frame(self, m):
        if not self.in_irq: self.phase = 'frame'
    def leave_frame(self, m):
        if not self.in_irq: self.phase = 'logic'
    def enter_phase(self, name):
        def f(m):
            if self.in_irq: return
            ra = m.reg_read(UC_MIPS_REG_RA)
            if FRAME_SPAN[0] <= ra - 8 < FRAME_SPAN[1]:
                self.phase = name; self.ret_watch(ra)
        return f
    def ret_watch(self, ra):
        if ra not in self.watch:
            def back(m):
                if FRAME_SPAN[0] <= m.reg_read(UC_MIPS_REG_PC) < FRAME_SPAN[1] and not self.in_irq: self.phase = 'frame'
            self.watch[ra] = back; self.hook(ra)
    def mark(self, kind, *args):
        self.marks.append(dict(kind=kind, args=[a & 0xffffffff if isinstance(a, int) and a >= 0 else a for a in args],
                               blank=self.blanks(), T=round(self.T), frame=self.frames))
    def on_shake(self, m):
        # 800b3674 / 800b3680 / 800b368c read three halfwords, not words. Reading words consumes adjacent stack data
        # and makes the event marks impossible to align with the port's SceneShake(x, y, z, ticks) trace.
        self.mark('shake', *struct.unpack('<3h', m.mem_read(P(self.a(0)), 6)), self.a(1))
    def on_message(self, m):
        # Event opcode 18h (801e71d4): each execution while its message window is up; the first opens it.
        if self.window is None:
            self.window = dict(open=self.blanks(), frame=self.frames, seen=self.blanks())
            self.mark('window_open', self.a(0), self.a(1), self.a(2), self.a(3))
        self.window['seen'] = self.blanks()
        ra = m.reg_read(UC_MIPS_REG_RA)
        if ra not in self.watch:
            def back(m):
                # The handler's result: 4 once the window has closed (the instruction completes), else 0.
                if self.window is not None and m.reg_read(UC_MIPS_REG_V0) == 4 and self.window.get('ra') == m.reg_read(UC_MIPS_REG_PC):
                    self.mark('window_close'); self.window = None
            self.watch[ra] = back; self.hook(ra)
        self.window['ra'] = ra
        if self.blanks() - self.window['open'] >= self.press_after and self.press_left == 0 and (self.blanks() - self.window.get('pressed', -999)) > 60:
            self.press_left = 4; self.window['pressed'] = self.blanks()

    # --- hardware ------------------------------------------------------------------------------------------------
    def vsync(self, m):
        self.flush()
        mode = self.a(0)
        if mode == 0xffffffff: m.reg_write(UC_MIPS_REG_V0, self.blanks()); return
        if mode == 1: m.reg_write(UC_MIPS_REG_V0, int((self.T % BLANK) / BLANK * 263)); return
        if self.costing:
            n = max(1, mode) if mode < 0x80000000 else 1
            target = (self.blanks() + n) * BLANK
            self.frame['waits']['vsync'] += target - self.T; self.T = target
        else: self.T += BLANK
        m.reg_write(UC_MIPS_REG_V0, self.blanks())

    def drawsync(self, m):
        self.flush()
        if self.costing and self.gpu_done > self.T: self.frame['waits']['drawsync'] += self.gpu_done - self.T; self.T = self.gpu_done
        m.reg_write(UC_MIPS_REG_V0, 0)

    def queue(self, cycles):
        start = max(self.T, self.gpu_done); self.gpu_done = start + cycles; self.frame['gpu'] += cycles

    def rect(self): return struct.unpack('<4h', self.cpu.mem_read(P(self.a(0)), 8))
    def load_image(self, m):
        x, y, w, h = self.rect(); self.queue(46 + (w * h + 1) // 2 + 16); self.count_prim('load', w * h)
    def move_image(self, m):
        x, y, w, h = self.rect(); self.queue((w * h * 2 + 46) / 2); self.count_prim('move', w * h)
    def clear_image(self, m):
        x, y, w, h = self.rect(); self.queue((46 + h * ((((w + 15) & ~15) >> 3) + 9)) / 2); self.count_prim('clear', w * h)
    def put_draw_env(self, m):
        raw = bytes(m.mem_read(P(self.a(0)), 0x18)); x, y, w, h, ox, oy = struct.unpack_from('<6h', raw)
        self.drawenv = dict(clip=(x, y, x + w - 1, y + h - 1), offset=(ox, oy), isbg=raw[0x13])
        units = 2 * 4   # the environment commands E1..E6
        if raw[0x13]: units += 46 + h * ((((w + 15) & ~15) >> 3) + 9); self.count_prim('bgfill', w * h)
        self.queue(units / 2)

    def count_prim(self, kind, pixels):
        p = self.frame['prims'].setdefault(kind, [0, 0]); p[0] += 1; p[1] += pixels; self.frame['pixels'] += pixels

    def draw_ot(self, m):
        self.flush()
        packets = []; p = self.a(0); guard = 0; empty = 0
        while True:
            tag = self.w32(p); n = tag >> 24
            if n: packets.append(struct.unpack('<%dI' % n, bytes(m.mem_read(P(p + 4), n * 4))))
            else: empty += 1
            nxt = tag & 0xffffff
            if nxt == 0xffffff: break
            p = 0x80000000 | nxt; guard += 1
            if guard > 400000: raise RuntimeError('ot loop')
        if os.environ.get('COST_OTCHECK') and self.frames % 10 == 0:
            base = self.a(0); ot = base + 0x70; words = struct.unpack('<4096I', bytes(m.mem_read(P(ot), 0x4000)))
            changed = [i for i, w in enumerate(words) if (w & 0xffffff) != ((ot + 4 * (i - 1)) & 0xffffff) and i > 0]
            chain = []; q = base
            for k in range(12):
                tag = self.w32(q); chain.append('%08x:%08x' % (q, tag)); q = 0x80000000 | (tag & 0xffffff)
                if tag & 0xffffff == 0xffffff: break
            print('OTCHECK frame %d base %08x changed %d %s chain %s' % (self.frames, base, len(changed), changed[:8], ' '.join(chain)), flush=True)
        gpu = Gpu(self.drawenv)
        dma = 0.0; t = 0.0
        # The linked-list DMA from the order table: 10 cycles an empty node; a packet's node 15 + its words.
        dma += 10 * empty
        for words in packets:
            dma += 15 + len(words)
            for cost in gpu.packet(words):
                t = max(t, dma) + cost / 2
        t = max(t, dma)
        for k, v in gpu.prims.items():
            q = self.frame['prims'].setdefault(k, [0, 0]); q[0] += v[0]; q[1] += v[1]; self.frame['pixels'] += v[1]
        self.frame['dma'] += dma
        start = max(self.T, self.gpu_done); self.gpu_done = start + t; self.frame['gpu'] += t
        self.frames += 1
        if self.after_gears is not None: self.after_gears -= 1
        f = self.frame; f['frame'] = self.frames; f['blank'] = self.blanks(); f['T'] = round(self.T)
        f['catchup'] = struct.unpack('<i', m.mem_read(P(0x80059494), 4))[0]
        f['packets'] = len(packets); f['ot_nodes'] = len(packets) + empty
        f['eye'] = list(struct.unpack('<3h', m.mem_read(P(0x800d3354), 6))); f['target'] = list(struct.unpack('<3h', m.mem_read(P(0x800d335c), 6)))
        f['cpu'] = {k: round(v) for k, v in f['cpu'].items()}; f['gpu'] = round(f['gpu']); f['dma'] = round(f['dma'])
        f['waits'] = {k: round(v) for k, v in f['waits'].items()}
        self.log.append(f); self.frame = self.new_frame()
        if getattr(self, 'trace_path', None) is not None and self.frames % self.checkpoint_frames == 0:
            save_trace(self, self.trace_path, status='running')
        if os.environ.get('COST_PROGRESS') and self.frames % 25 == 0:
            print('FRAME %d blank %d cpu %d gpu %d dsync %d prims %d' % (f['frame'], f['blank'], sum(f['cpu'].values()), f['gpu'], f['waits']['drawsync'], f['packets']), flush=True)

    def boot(self):
        super().boot()
        # The boot's sound start (80019668 -> 80037b88(0)): the driver's channels, its pool and its tick (the root counter's
        # event; OpenEvent / SetRCnt / StartRCnt go to the BIOS, which is not modelled).
        self.call(0x80037b88, 0)
        # The field's battle launch: the scripted entry mode (8005954c = 800b2356, which a field starts at 5, 80070670).
        self.cpu.mem_write(P(0x8005954c), bytes([self.entry_mode]))
        self.costing = True; self.T = 0.0; self.next_blank = BLANK; self.next_tick = SOUND_TICK; self.irq_end = 0.0
        self.frame = self.new_frame()


class Gpu:
    """GP0 command costs (half cycles, Mednafen's draw timing) of one frame's packets, with the clip / offset / texture
    page state the commands set."""
    def __init__(self, env):
        self.clip = env['clip']; self.offset = env['offset']; self.tmode = 0; self.mask_eval = False; self.clut = None
        self.prims = {}

    def count(self, kind, pixels):
        p = self.prims.setdefault(kind, [0, 0]); p[0] += 1; p[1] += pixels

    def packet(self, words):
        i = 0; n = len(words)
        while i < n:
            w = words[i]; c = w >> 24
            if 0x20 <= c < 0x40:
                nv = 4 if c & 8 else 3; tex = bool(c & 4); gour = bool(c & 0x10)
                size = 1 + nv * (1 + tex) + (nv - 1 if gour else 0)
                yield self.polygon(words[i:i + size], c); i += size
            elif 0x40 <= c < 0x60:
                gour = bool(c & 0x10)
                if c & 8:
                    j = i + 1; pts = []
                    while j < n and (words[j] & 0xf000f000) != 0x50005000 or j == i + 1:
                        if gour and j > i + 1: j += 1
                        if j < n: pts.append(words[j])
                        j += 1
                    yield sum(self.line(a, b) for a, b in zip(pts, pts[1:])) + 2; i = j + 1
                else:
                    size = 4 if gour else 3; pts = [words[i + 1], words[i + size - 1]]
                    yield self.line(*pts) + 2; i += size
            elif 0x60 <= c < 0x80:
                tex = bool(c & 4); kind = (c >> 3) & 3
                size = 2 + tex + (1 if kind == 0 else 0)
                yield self.sprite(words[i:i + size], c); i += size
            elif c == 0x02:
                x, y = words[i + 1] & 0x3f0, (words[i + 1] >> 16) & 0x3ff; w_, h = ((words[i + 2] & 0x3ff) + 15) & ~15, (words[i + 2] >> 16) & 0x1ff
                self.count('fill', w_ * h); yield 46 + h * ((w_ >> 3) + 9); i += 3
            elif 0x80 <= c < 0xa0:
                w_, h = words[i + 3] & 0x3ff or 0x400, (words[i + 3] >> 16) & 0x1ff or 0x200
                self.count('copy', w_ * h); yield 2 * w_ * h + 2; i += 4
            elif 0xa0 <= c < 0xc0:
                w_, h = words[i + 2] & 0x3ff or 0x400, (words[i + 2] >> 16) & 0x1ff or 0x200
                self.count('load', w_ * h); i += 3 + (w_ * h + 1) // 2; yield 0
            elif c == 0xe1: self.tmode = (w >> 7) & 3; i += 1
            elif c == 0xe3: self.clip = (w & 0x3ff, (w >> 10) & 0x3ff) + self.clip[2:]; i += 1
            elif c == 0xe4: self.clip = self.clip[:2] + (w & 0x3ff, (w >> 10) & 0x3ff); i += 1
            elif c == 0xe5:
                x = w & 0x7ff; y = (w >> 11) & 0x7ff
                self.offset = (x - 0x800 if x & 0x400 else x, y - 0x800 if y & 0x400 else y); i += 1
            elif c == 0xe6: self.mask_eval = bool(w & 2); i += 1
            else: i += 1

    @staticmethod
    def xy(w):
        x = w & 0x7ff; y = (w >> 16) & 0x7ff
        return (x - 0x800 if x & 0x400 else x, y - 0x800 if y & 0x400 else y)

    def texture(self, clut, tpage, uvs, pixels):
        """Texture-cache misses (4 half cycles each) and the CLUT load: the cache holds 4-texel words of the page's
        rows; a polygon touches its texture's blocks once (the UV box in cache blocks, at most its pixels)."""
        mode = (tpage >> 7) & 3 if tpage is not None else self.tmode
        per = (16, 8, 4, 4)[mode]
        us = [u for u, v in uvs]; vs = [v for u, v in uvs]
        blocks = ((max(us) - min(us)) // per + 1) * (max(vs) - min(vs) + 1)
        units = 4 * min(blocks, max(pixels, 1))
        if mode < 2 and clut is not None and (clut, mode) != self.clut: units += 16 if mode == 0 else 256; self.clut = (clut, mode)
        return units

    def raster(self, pts):
        """Rows (inside the clip) and their clipped widths of the triangle pts (screen coordinates), and the rows above
        the clip."""
        (x0, y0), (x1, y1), (x2, y2) = sorted(pts, key=lambda p: p[1])
        cx0, cy0, cx1, cy1 = self.clip
        if y2 - y0 >= 512 or max(x0, x1, x2) - min(x0, x1, x2) >= 1024: return [], 0
        spans = []; above = 0
        for y in range(y0, y2):
            yc = y + 0.5
            xa = x0 + (x2 - x0) * (yc - y0) / (y2 - y0)
            xb = (x0 + (x1 - x0) * (yc - y0) / (y1 - y0)) if yc < y1 else (x1 + (x2 - x1) * (yc - y1) / (y2 - y1) if y2 != y1 else x1)
            l, r = (xa, xb) if xa < xb else (xb, xa)
            if y < cy0: above += 1; continue
            if y > cy1: break
            l = max(int(l + 0.5), cx0); r = min(int(r + 0.5) - 1, cx1)
            if r >= l: spans.append(r - l + 1)
        return spans, above

    def polygon(self, ws, c):
        nv = 4 if c & 8 else 3; tex = bool(c & 4); gour = bool(c & 0x10); semi = bool(c & 2) and not False
        pts = []; uvs = []; clut = tpage = None; k = 1
        for v in range(nv):
            if gour and v > 0: k += 1
            x, y = self.xy(ws[k]); pts.append((x + self.offset[0], y + self.offset[1])); k += 1
            if tex:
                uv = ws[k]; uvs.append((uv & 0xff, (uv >> 8) & 0xff))
                if v == 0: clut = uv >> 16
                if v == 1: tpage = uv >> 16
                k += 1
        if tex and tpage is not None: self.tmode = (tpage >> 7) & 3
        units = 2; pixels = 0
        tris = [pts[:3]] + ([pts[1:4]] if nv == 4 else [])
        for t, tri in enumerate(tris):
            units += (28 + 18) if t == 1 else (64 + 18)
            units += 450 if gour and tex else 288 if gour else 180 if tex else 0
            spans, above = self.raster(tri)
            px = sum(spans); pixels += px
            per = 2 if (gour or tex) else (1.5 if (semi or self.mask_eval) else 1)
            units += per * px + 2 * above
        if tex and pixels: units += self.texture(clut, tpage, uvs, pixels)
        self.count('poly%s%s%d%s' % ('g' if gour else 'f', 't' if tex else '', nv, 's' if c & 2 else ''), pixels)
        return units

    def sprite(self, ws, c):
        tex = bool(c & 4); kind = (c >> 3) & 3; semi = bool(c & 2)
        x, y = self.xy(ws[1]); x += self.offset[0]; y += self.offset[1]
        if kind == 0: w, h = ws[2 + tex] & 0x3ff, (ws[2 + tex] >> 16) & 0x1ff
        else: w = h = (1, 8, 16)[kind - 1]
        cx0, cy0, cx1, cy1 = self.clip
        xs, ys = max(x, cx0), max(y, cy0); xe, ye = min(x + w, cx1 + 1), min(y + h, cy1 + 1)
        units = 16 + 2; pixels = 0
        if xe > xs and ye > ys:
            row = (xe - xs) + ((((xe + 1) & ~1) - (xs & ~1)) >> 1 if (semi or self.mask_eval) else 0)
            units += row * (ye - ys); pixels = (xe - xs) * (ye - ys)
            if tex:
                uv = ws[2]; u, v = uv & 0xff, (uv >> 8) & 0xff
                units += self.texture(uv >> 16, None, [(u, v), (u + xe - xs - 1, v + ye - ys - 1)], pixels)
        self.count('sprite%s%s' % ('t' if tex else 'f', 's' if semi else ''), pixels)
        return units

    def line(self, a, b):
        (x0, y0), (x1, y1) = self.xy(a), self.xy(b)
        k = max(abs(x1 - x0), abs(y1 - y0)); self.count('line', k + 1)
        return 16 + 2 * k


def main():
    image, out = sys.argv[1], Path(sys.argv[2])
    o = dict(a.split('=', 1) for a in sys.argv[3:] if a.startswith('--'))
    party = [int(v) for v in o.get('--party', '0').split(',')]; mounted = [int(v) for v in o.get('--mounted', '1').split(',')]
    b = Cost(image, int(o['--field']), int(o['--formation']), party, mounted, int(o.get('--frames', '400')),
             press=int(o.get('--press', '400')), irq=int(o.get('--irq', '1500')))
    b.trace_path = out
    b.checkpoint_frames = int(o.get('--checkpoint', '25'))
    if b.checkpoint_frames < 1: raise ValueError('--checkpoint must be positive')
    try:
        b.boot()
        b.run(99)
    except BaseException as error:
        save_trace(b, out, status='failed', error=error)
        raise
    complete = b.frames >= b.frames_wanted
    save_trace(b, out, status='complete' if complete else 'stopped')
    print('RETAIL_BATTLE_COST field=%d formation=%d frames=%d blanks=%d marks=%d' % (b.field, b.formation, b.frames, b.blanks(), len(b.marks)))
    if not complete: raise SystemExit('Battle cost oracle stopped before the requested frame count; see status=stopped in %s' % out)


if __name__ == '__main__': main()
