# SPDX-License-Identifier: AGPL-3.0-only
"""The retail battle HUD under unicorn: what the battle draws on screen in front of the arena, packet by packet.

The boot executable, the battle overlay (directory 1 file 0x10 at 8006faf0) and the combat interface program (directory 12
file 2 at 801e4000: its calls 801e5904 -> 801e6290 -> 801e5924 place it there) are loaded as on the PlayStation. The
interface is set up the way the interface program's loader does it (801e5674..801e56f8):
  - part 1 of directory 12 file 1 (the sprite uploads) unpacked by 80032e88, through 8002dde4 into the VRAM model
    (LoadImage 80044894);
  - part 0 (the glyph table) unpacked by 80032e88 into the heap, its pointer at 800d2f5c;
  - part 35 (eleven 24x24 portraits) through 80078310(portraits, 61h): each party slot's portrait TIM uploaded over the
    texels of glyph 61h + slot;
then, with the battle state seeded, the interface's last set-up stage 801e5840(3) (800b8098 -> 800b7870 -> 800b7bf8, from
the battle start 80071160): 801e6290 (801e5924: gauge CLUTs from glyph 5ch, bar and gauge primitives; 801e5ee8: each
slot's portrait 61h + slot and its Ap / fuel labels 90h / 91h) and 801e62b8 (801e5d2c, 801e5e78); then the draw-mode
words 80077990 (80071214, with 800c3e4c = 2 as 80071180 leaves it) and the battle windows 8007819c (80071240).

Each case then seeds the battle state the HUD reads (party slots 800d2d24, slot types 800c3eb6 + 1ch * slot, the layout
800d3280, the records 800ccce8 + 170h * slot, the AP stocks 800d32a0 + 8 * slot, the readiness 800d2e06 / 800d2df0, the
per-slot HUD bytes of work2 = *800d2d28) and runs the per-frame HUD 80076548 (by the HUD mode 800c3e4c: 0 800764b4,
1 80076418, 2 800764ec) for a number of frames, flipping the buffer index 800ccb34 after each as the battle loop does.
After the last frame the order table entry the HUD links into ([800ccb04] + 4) is walked in the GPU's order and every packet
is printed as a canonical line (the format of Xeno.Menu.MenuPacket.Lines) with the VRAM words its texture reads (the
texel rectangle of each row and the CLUT row).

Everything runs as retail code (COP2 on the GTE model of tests/psx_gte.py) except: the allocators 8008abb8 / 80031bdc (a bump heap), the image transfers StoreImage
800448f8 (from the VRAM model) / MoveImage 8004495c / ClearImage 80044764 / DrawSync 800445d0 / 80044534 / VSync 8004b54c / the GPU port write 80045d5c (return), and LoadImage 80044894 (into the
VRAM model). The interface program's battle-state machine is not run; its HUD set-up routines are called directly.

  retail_hud_frames.py DISC OUT.json            (the C# check: BattleUiTests hudframes --cases=OUT.json)
"""
import json
import struct
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from psx_gte import Gte
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import *

P = lambda a: a & 0x1fffffff
BASE, PROGRAM = 0x8006faf0, 0x801e4000
WORK, WORK2, STATE = 0x80160000, 0x80158000, 0x80150000
CONTAINER, OT, HEAP, HEAP_END = 0x80100000, 0x801dfc00, 0x80110000, 0x80150000
ENTITY = 0x800ccce8
PARTY, TYPES, LAYOUT, AP, MODE, HIDDEN = 0x800d2d24, 0x800c3eb6, 0x800d3280, 0x800d32a0, 0x800c3e4c, 0x800c492a
BUFFER = 0x800ccb34
FONT, SYSTEM, NAMES = 0x80170000, 0x80172000, 0x8017a000


def parts(data):
    """A resource container: u32 count, u32 offsets; each part to the next non-zero offset."""
    count = struct.unpack_from('<I', data)[0]; offsets = struct.unpack_from('<%dI' % count, data, 4)
    return offsets


class Machine:
    def __init__(self, disc):
        with XenogearsDisc(disc) as d:
            exe = d.executable(); overlay = unpack(d.file(38)); self.container = d.file(d.dirs[12] + 1); program = d.file(d.dirs[12] + 2)
            # The dialogue font (directory 1 file 4), the system texts (directory 1 file 5) and the enemy sets' files (directory
            # 13, file 2 * set: the name table at u16 +30h), for the labels 80034eac renders.
            self.font = unpack(d.file(d.dirs[1] + 4)); self.system = unpack(d.file(d.dirs[1] + 5))
            self.sets = [d.file(d.dirs[13] + 2 * k) for k in range(64)]
            # The technique descriptions 8007fd38 reads from the disc (directory 35 file -1 on foot, 0 mounted).
            self.lines = [d.file(d.dirs[35] - 1), d.file(d.dirs[35]), d.file(d.dirs[35] + 1)]
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); c.mem_map(0, 0x200000); c.mem_map(0x1f800000, 0x10000)
        for bios in (0xa0, 0xb0, 0xc0): c.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        load, size = struct.unpack_from('<II', exe, 24); c.mem_write(P(load), exe[2048:2048 + size]); c.reg_write(UC_MIPS_REG_GP, struct.unpack_from('<I', exe, 0x14)[0])
        c.mem_write(P(BASE), overlay); c.mem_write(P(PROGRAM), program); c.mem_write(P(CONTAINER), self.container)
        self.vram = bytearray(1024 * 512 * 2); self.heap = HEAP; self.stubs = {}
        self.recording = False; self.events = []
        ret = lambda m: m.reg_write(UC_MIPS_REG_V0, 0)
        for address in (0x8004495c, 0x80044764, 0x800445d0, 0x80044534, 0x8004b54c, 0x80045d5c, 0x800320a4): self.stubs[address] = ret
        self.stubs[0x800448f8] = self.store_image
        self.stubs[0x8008abb8] = self.malloc; self.stubs[0x80031bdc] = self.malloc; self.stubs[0x800320e8] = ret
        self.stubs[0x80044894] = self.load_image
        self.stubs[0x8007fd38] = self.load_lines; self.stubs[0x8007fe3c] = self.load_options
        # Who linked each primitive: AddPrim's (80043b48) call site, or for a chain linked by 800728b8 that routine's caller.
        self.linker = {}; self.chain = None
        c.hook_add(UC_HOOK_CODE, self.code, begin=0x80010000, end=0x801fffff)
        c.hook_add(UC_HOOK_MEM_UNMAPPED, self.bad)
        # The GTE: every COP2 instruction of the executable and both overlays on the one model (tests/psx_gte.py), after the
        # boot's InitGeom (80048bf4).
        self.cop2 = Gte(); self.cop2.patch(c, 0x80010000, 0x80059800); self.cop2.patch(c, BASE, BASE + len(overlay)); self.cop2.patch(c, PROGRAM, PROGRAM + len(program))
        self.call(0x80048bf4, count=100)
        self.w(0x800c3ea4, WORK); self.w(0x800d2d28, WORK2); self.w(0x800c3eac, STATE); self.w(0x800ccb04, OT)

    def bad(self, m, access, address, size, value, _):
        raise AssertionError('unmapped %x at pc %08x ra %08x' % (address, m.reg_read(UC_MIPS_REG_PC), m.reg_read(UC_MIPS_REG_RA)))

    def a(self, i): return self.cpu.reg_read((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)[i])

    def malloc(self, m):
        n = (self.a(0) + 15) & ~15; p = self.heap; self.heap += n
        if self.heap > HEAP_END: raise AssertionError('heap')
        m.mem_write(P(p), bytes(n)); m.reg_write(UC_MIPS_REG_V0, p)

    def load_image(self, m):
        x, y, w, h = struct.unpack('<4h', m.mem_read(P(self.a(0)), 8)); data = m.mem_read(P(self.a(1)), w * h * 2)
        for r in range(h):
            if 0 <= y + r < 512: self.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2] = data[r * w * 2:(r + 1) * w * 2]
        m.reg_write(UC_MIPS_REG_V0, 0)

    def store_image(self, m):
        """StoreImage(rect, buffer) 800448f8: the VRAM rectangle's words into memory."""
        x, y, w, h = struct.unpack('<4h', m.mem_read(P(self.a(0)), 8))
        data = b''.join(bytes(self.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2]) for r in range(h))
        m.mem_write(P(self.a(1)), data); m.reg_write(UC_MIPS_REG_V0, 0)

    def code(self, m, address, size, _):
        cop2 = getattr(self, 'cop2', None)
        if cop2 is not None: cop2.step(m, address)
        if address == 0x800728b8: self.chain = m.reg_read(UC_MIPS_REG_RA) - 8
        elif address == 0x80043b48:
            site = m.reg_read(UC_MIPS_REG_RA) - 8
            self.linker[m.reg_read(UC_MIPS_REG_A1) & 0xffffffff] = self.chain if site == 0x80072904 else site
        if self.recording and address in LIST_EVENTS: self.events.append(LIST_EVENTS[address](self))
        f = self.stubs.get(address)
        if f is None: return
        f(m); m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))

    def w(self, a, v, e='I'): self.cpu.mem_write(P(a), struct.pack('<' + e, v & {'I': 0xffffffff, 'H': 0xffff, 'B': 0xff, 'h': 0xffff}[e]) if e != 'h' else struct.pack('<H', v & 0xffff))
    def r(self, a, e='I'): return struct.unpack('<' + e, self.cpu.mem_read(P(a), struct.calcsize(e)))[0]

    def call(self, address, *args, stack=(), count=20000000):
        c = self.cpu
        for reg, v in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), args): c.reg_write(reg, v & 0xffffffff)
        # Below the turn's stack (801fe000 down): a call made while the turn is suspended at a frame yield must not overwrite
        # the turn's frames (8007ff14 returns through its saved ra after its yields).
        sp = 0x801fa000
        for i, v in enumerate(stack): self.w(sp + 0x10 + 4 * i, v)
        c.reg_write(UC_MIPS_REG_SP, sp); c.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        c.emu_start(address, 0x801ff000, count=count)
        assert c.reg_read(UC_MIPS_REG_PC) == 0x801ff000, 'stopped at %08x' % c.reg_read(UC_MIPS_REG_PC)
        return c.reg_read(UC_MIPS_REG_V0)

    def part(self, index): return CONTAINER + parts(self.container)[index]

    def call_bytes(self, part, n):
        """80032e88(part) and the first <n> bytes it unpacked."""
        return self.cpu.mem_read(P(self.call(0x80032e88, part)), n)

    def character_bank(self, character):
        """Battle bank part 4 + character, unpacked."""
        offsets = parts(self.container); end = next((o for o in offsets[5 + character:] if o), len(self.container))
        return unpack(self.container[offsets[4 + character]:end])

    def load_lines(self, m):
        """8007fd38 (once per command phase, work2 + aeh): the technique descriptions read from the disc (800288ec / 800295d8,
        file 1 on foot, 2 mounted by 800d32a1 + 8 * slot) into a buffer at 800d367c."""
        if self.r(WORK2 + 0xae, 'B'): return
        slot = self.a(0) & 0xff; data = self.lines[1 if self.r(0x800d32a1 + 8 * slot, 'B') else 0]
        p = self.heap; self.heap += (len(data) + 15) & ~15
        m.mem_write(P(p), bytes(data)); self.w(0x800d367c, p); self.w(WORK2 + 0xae, 1, 'B')

    def load_options(self, m):
        """8007fe3c (once per command phase, work2 + 96h): the Special Option descriptions (file 3) into a buffer at 800c3de8."""
        if self.r(WORK2 + 0x96, 'B'): return
        data = self.lines[2]; p = self.heap; self.heap += (len(data) + 15) & ~15
        m.mem_write(P(p), bytes(data)); self.w(0x800c3de8, p); self.w(WORK2 + 0x96, 1, 'B')

    def gear_bank(self, gear):
        """Battle bank (directory 12 file 1) part 16 + Gear, unpacked."""
        offsets = parts(self.container); end = next((o for o in offsets[17 + gear:] if o), len(self.container))
        return unpack(self.container[offsets[16 + gear]:end])

    def set_up(self, case):
        """The interface program's loader steps (801e5674..801e56f8), the seeded state, 801e5840(3), 80077990, 8007819c."""
        for slot in range(3): self.w(PARTY + slot, case['party'][slot]['character'] if slot < len(case['party']) and case['party'][slot] else 0x7f, 'B')
        self.call(0x8002dde4, self.call(0x80032e88, self.part(1)), 0, 0, 0, stack=(0, 0, 0))
        self.w(0x800d2f5c, self.call(0x80032e88, self.part(0)))
        # 801e56c4: the text palette at (0, 1f0h) (80033698: the executable's 32 colours 80050190; CLUTs 800595d4 / 80059414).
        self.call(0x80033698, 0, 0x1f0)
        # The font (80033558) and the system texts (800335f4) as the boot leaves them; the enemy set's name table at 800c3ddc
        # (the set file's u16 +30h on).
        self.cpu.mem_write(P(FONT), bytes(self.font)); self.call(0x80033558, FONT)
        self.cpu.mem_write(P(SYSTEM), bytes(self.system)); self.call(0x800335f4, SYSTEM)
        data = self.sets[case.get('enemy_set', 1)]; names = data[struct.unpack_from('<H', data, 0x30)[0]:]
        self.cpu.mem_write(P(NAMES), bytes(names)); self.w(0x800c3ddc, NAMES)
        portraits = self.call(0x80032e88, self.part(35)); self.call(0x80078310, portraits, 0x61)
        # 801e5644..801e56e0: the Item records (part 2, 300h bytes to 800d2200; the descriptor at +4 of each 10h) and the Item
        # descriptions (part 15, unpacked, its pointer at 800d329c).
        self.cpu.mem_write(P(0x800d2200), bytes(self.call_bytes(self.part(2), 0x300)))
        self.w(0x800d329c, self.call(0x80032e88, self.part(15)))
        seed(self, case)
        # The command loadouts (801e5014, the interface program's battle set-up): per party slot the turn's AP 800d32a4
        # (8006ed0b + 20h * character), the ring's glyph mapping [800c3eac] + 40h * slot (template 800c20f0[entity +56h],
        # then 800c2130 / 800c2134, 800c2138 for character 7) and the disabled flags +1ch.. (entity +7ah & 800c3234[k]).
        self.call(0x801e5014)
        for slot, member in enumerate(case['party']):
            if member is not None and 'turn_ap' in member: self.w(0x800d32a4 + slot * 8, member['turn_ap'], 'B')
        self.call(0x801e5840, 3)
        # The window colour and blend New Game sets (8001bb74..8001bb98: 800594d4 = 88h, 76h, 54h; 800595a0 = 2), which the
        # battle windows' fill and frame take at their build (80077454, 80076b00).
        for i, v in enumerate((0x88, 0x76, 0x54)): self.w(0x800594d4 + i, v, 'B')
        self.w(0x800595a0, 2)
        self.w(MODE, 2, 'B'); self.call(0x80077990); self.call(0x8007819c)

    def clear_ot(self, n=16):
        for i in range(n): self.w(OT + 4 * i, 0x00ffffff if i == 0 else (OT + 4 * (i - 1)) & 0xffffff)

    def walk(self, entry):
        """The packets linked at OT entry <entry>, in the order the GPU draws them (to the next entry's tag), each with the
        call site that linked it."""
        p = self.r(OT + 4 * entry) | 0x80000000; out = []; seen = set()
        while not OT <= p < OT + 64:
            # A primitive linked twice in a frame makes the chain a cycle (the GPU would draw it forever).
            if p in seen: raise AssertionError('the order table chain at %08x is a cycle' % p)
            seen.add(p)
            tag = self.r(p); n = tag >> 24
            if n: out.append((bytes(self.cpu.mem_read(P(p + 4), n * 4)), self.linker.get(p, 0)))
            p = (tag & 0xffffff) | 0x80000000
        return out

    def turn(self, slot, frames, inputs=None, pages=None):
        """The player's turn 80080160(slot) as the battle loop runs it: each frame yield (800716d8) draws the HUD (80076548
        from 800be790) and ticks the frame twice (8008a9c0(0), 8008a9c0(1): two vertical blanks a battle frame), then the
        turn goes on from the yield. Stops after <frames> frames (the turn waits for input from the first command page on)."""
        cpu = self.cpu; pending = []
        def yielded(c): pending.append(True); c.emu_stop()
        self.stubs[0x800716d8] = yielded
        cpu.reg_write(UC_MIPS_REG_A0, slot); cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000); cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        pc = 0x80080160; self.pages = []; carried = []
        for frame in range(frames):
            pending.clear(); self.events = carried; carried = []; self.recording = True
            cpu.emu_start(pc, 0x801ff000, count=20000000); pc = cpu.reg_read(UC_MIPS_REG_PC); self.recording = False
            if not pending: raise AssertionError('the turn ended at %08x' % pc)
            context = cpu.context_save()
            # The kernel generator's seed (8005a1fc) the frame's cockpit decoration (80088b80) rolls from.
            seed = self.r(0x8005a1fc)
            self.clear_ot(); self.linker.clear(); self.call(0x80076548)
            for tick in (0, 1): self.call(0x8008a9c0, tick)
            self.w(BUFFER, self.r(BUFFER) ^ 1)
            state = self.r(0x800c3eac)
            # The turn state this frame's ring and dividers were built from (+2ddh page, +2d4h AP left, +2d5h turn AP,
            # work2 + cbh the ring linked).
            self.pages.append(dict(page=self.r(state + 0x2dd, 'B'), ap=self.r(state + 0x2d4, 'B'), turn_ap=self.r(state + 0x2d5, 'B'), ring=self.r(WORK2 + 0xcb, 'B'), dividers=self.r(WORK2 + 0x97, 'B'), counter=self.r(WORK2 + 0xaf, 'B'),
                                   arrows_on=self.r(WORK2 + 0xc6, 'B'), arrows=[self.r(self.r(0x800c3e24) + 0xe6 + d, 'B') for d in range(4)],
                                   panel=self.r(WORK2 + 0xc7, 'B'), decorated=self.r(WORK2 + 0xad, 'B'), seed=seed, buffer=self.r(BUFFER) ^ 1, lists=self.events))
            # The input code the pad decoder (8008a3ec) leaves in 800d3014 for the turn's next step: the case's code for
            # this frame (0..7), otherwise none (8, 80089ccc's default).
            self.w(0x800d3014, (inputs or {}).get(str(frame), 8), 'B')
            # A page the case moves the ring to at this frame (the command handlers' write of [800c3eac]+2ddh); page 64h
            # (the attack page's ring fading out after an attack input, 80081ef4..80081f2c) with its fade step +2e0h = 1
            # and +2e2h = ffh.
            page = (pages or {}).get(str(frame))
            if page is not None:
                self.w(state + 0x2dd, page, 'B')
                if page in (0x64, 0x65): self.w(state + 0x2e2, 0xff, 'B'); self.w(state + 0x2e0, 1, 'B')
                # Attack's confirm (80081194 -> 80087a38) builds the AP counter (80085d34) as it opens page 5, and the arrows
                # (800811d0 -> 80077698, recorded with the next frame's routines, which it precedes).
                if page == 5:
                    self.call(0x80085d34)
                    if getattr(self, 'confirm_arrows', False): self.call(0x80077698); carried = [['arrows']]
            cpu.context_restore(context)
        del self.stubs[0x800716d8]

    def texels(self, words):
        """The VRAM words a textured packet samples: each texel row's words over its rectangle, then the CLUT row."""
        code = words[0] >> 24
        if 0x2c <= code <= 0x2f: uv = [words[i] for i in (2, 4, 6, 8)]; clut, page = words[2] >> 16, words[4] >> 16
        elif 0x3c <= code <= 0x3f: uv = [words[i] for i in (2, 5, 8, 11)]; clut, page = words[2] >> 16, words[5] >> 16
        else: return None
        us = [t & 0xff for t in uv]; vs = [t >> 8 & 0xff for t in uv]
        depth = page >> 7 & 3; px = (page & 15) * 64; py = (page >> 4 & 1) * 256
        u0, u1, v0, v1 = min(us), max(us), min(vs), max(vs)
        per = (4, 2, 1)[depth]
        rows = []
        for v in range(v0, v1 + 1):
            x0, x1 = px + u0 // per, px + u1 // per
            rows.append(self.vram[((py + v) * 1024 + x0) * 2:((py + v) * 1024 + x1 + 1) * 2].hex())
        cx, cy = (clut & 0x3f) * 16, clut >> 6
        n = (16, 256, 0)[depth]
        return dict(rows=rows, clut=self.vram[(cy * 1024 + cx) * 2:(cy * 1024 + cx + n) * 2].hex() if n else '')


def _args(m, n, stack=0):
    return [m.a(i) for i in range(n)] + [m.r(m.cpu.reg_read(UC_MIPS_REG_SP) + 0x10 + 4 * i) for i in range(stack)]


# The list routines a turn frame runs before its HUD draw, recorded in order (the C# check makes the same calls):
#   window 8008f6e4(window, x, y, w, h), close 8008fa60(window), hide 8008bc40(keep the ring), block 80077610 (the list
#   block and its prims, 80077074), labels 80076ea4, bar 8008fc1c(x, y, y2, y1, dots), strips 8008fe18 (its rendering from 8008fe68,
#   before its yield), shown 800901ec (after the yield: +669h and work2 + b7h = 2), select 8009080c(cursor, scroll, other list),
#   dots 8009023c(2 * scroll), rows 8009093c(13 * scroll), cursor 80090b90(x, y) with the pointer it draws (at 80090bf8).
LIST_EVENTS = {
    0x8008f6e4: lambda m: ['window'] + [v & 0xffff if i else v & 0xff for i, v in enumerate(_args(m, 4, 1))],
    0x8008fa60: lambda m: ['close', m.a(0) & 0xff],
    0x8008bc40: lambda m: ['hide', m.a(0) & 0xff],
    0x80077610: lambda m: ['block'],
    0x80076ea4: lambda m: ['labels'],
    0x8008fc1c: lambda m: ['bar'] + [v if i < 4 else v & 0xff for i, v in enumerate(_args(m, 4, 1))],
    0x8008fe68: lambda m: ['strips'],
    0x800901ec: lambda m: ['shown'],
    0x8009080c: lambda m: ['select'] + [v & 0xff for v in _args(m, 3)],
    0x8009023c: lambda m: ['dots', m.a(0)],
    0x8009093c: lambda m: ['rows', m.a(0)],
    0x80090bf8: lambda m: ['cursor', m.a(2) & 0xffff, m.a(3) & 0xffff, m.a(0)],
    # The technique list (8008b478): 8008b108(keep) hides windows 0..3 too; 80091064(slot) from 800910b4 (after its block,
    # labels and bar; before its yield), shown 8009157c (after it), select 80091d38(slot, cursor, scroll), dots 80091604(y),
    # rows 80091ec4(v).
    0x8008b108: lambda m: ['hide4', m.a(0) & 0xff],
    0x800910b4: lambda m: ['techniques', m.cpu.reg_read(UC_MIPS_REG_S6) & 0xff],
    0x8009157c: lambda m: ['tech-shown'],
    0x80091d38: lambda m: ['tech-select'] + [v & 0xff for v in _args(m, 3)],
    0x80091604: lambda m: ['tech-dots', m.a(0)],
    0x80091ec4: lambda m: ['tech-rows', m.a(0)],
    # The Special Options (8008cfb8): 8008cccc(keep) hides windows 0..2; 800930ac(slot, listed, costs) from 80093108 (after its block and labels) builds and shows the list;
    # select 800939cc(slot, cursor).
    0x8008cccc: lambda m: ['hide3', m.a(0) & 0xff],
    0x80093108: lambda m: ['options', m.cpu.reg_read(UC_MIPS_REG_S0) & 0xff],
    0x800939cc: lambda m: ['opt-select', m.a(0) & 0xff, m.a(1) & 0xff],
    # The target arrows: 80077698 builds them (the frame's buffer index), the target choosers write work2 + c6h and the
    # flags [800c3e24] + e6h.. (recorded per frame in the pages). A cancelled target choice brings the list back: 8008bc98
    # (Items: windows 0, 1, kind 2), 8008b168 (techniques: 0..3, kind 1), 8008cd28 (Special Options: 0..2, kind 4).
    0x80077698: lambda m: ['arrows'],
    0x8008bc98: lambda m: ['reshow', 2, 2],
    0x8008b168: lambda m: ['reshow', 4, 1],
    0x8008cd28: lambda m: ['reshow', 3, 4],
    # Character 4's ammunition (80093b08(slot) from the attack page 8008189c, after its 80077610 and 80076ea4, at
    # 80093d14, for the turn's slot; its window yields; then 800940e8 links kind 5), hidden by 8009413c(slot, close) (past its test, 80094160).
    0x80093d14: lambda m: ['ammo'],
    0x800940e8: lambda m: ['ammo-shown'],
    0x80094160: lambda m: ['ammo-hide', m.a(1) & 0xff],
}


def lines(data):
    """Canonical GPU command lines, as Xeno.Menu.MenuPacket.Lines prints them."""
    w = struct.unpack('<%dI' % (len(data) // 4), data); out = []; at = 0
    s = lambda v: struct.unpack('<h', struct.pack('<H', v & 0xffff))[0]
    P_ = lambda i: '(%d,%d)' % (s(w[i]), s(w[i] >> 16))
    T = lambda i: '(%d,%d)' % (w[i] & 0xff, w[i] >> 8 & 0xff)
    while at < len(w):
        word = w[at]; code = word >> 24
        if 0x2c <= code <= 0x2f: out.append('%02x %06x %s%s%s%s %s%s%s%s clut=%04x page=%04x' % (code, word & 0xffffff, P_(at + 1), P_(at + 3), P_(at + 5), P_(at + 7), T(at + 2), T(at + 4), T(at + 6), T(at + 8), w[at + 2] >> 16, w[at + 4] >> 16 & 0xffff)); at += 9
        elif 0x30 <= code <= 0x33: out.append('%02x %06x,%06x,%06x %s%s%s' % (code, word & 0xffffff, w[at + 2] & 0xffffff, w[at + 4] & 0xffffff, P_(at + 1), P_(at + 3), P_(at + 5))); at += 6
        elif 0x28 <= code <= 0x2b: out.append('%02x %06x %s%s%s%s' % (code, word & 0xffffff, P_(at + 1), P_(at + 2), P_(at + 3), P_(at + 4))); at += 5
        elif 0x38 <= code <= 0x3b: out.append('%02x %06x,%06x,%06x,%06x %s%s%s%s' % (code, word & 0xffffff, w[at + 2] & 0xffffff, w[at + 4] & 0xffffff, w[at + 6] & 0xffffff, P_(at + 1), P_(at + 3), P_(at + 5), P_(at + 7))); at += 8
        elif 0x3c <= code <= 0x3f: out.append('%02x %06x,%06x,%06x,%06x %s%s%s%s %s%s%s%s clut=%04x page=%04x' % (code, word & 0xffffff, w[at + 3] & 0xffffff, w[at + 6] & 0xffffff, w[at + 9] & 0xffffff, P_(at + 1), P_(at + 4), P_(at + 7), P_(at + 10), T(at + 2), T(at + 5), T(at + 8), T(at + 11), w[at + 2] >> 16, w[at + 5] >> 16 & 0xffff)); at += 12
        elif 0x40 <= code <= 0x43: out.append('%02x %06x %s%s' % (code, word & 0xffffff, P_(at + 1), P_(at + 2))); at += 3
        elif 0xe1 <= code <= 0xe6: out.append('%02x %06x' % (code, word & 0xffffff)); at += 1
        elif word == 0: at += 1
        else: raise ValueError('GPU command %02x' % code)
    return out


def seed(m, case):
    """The battle state a case names, written where the HUD reads it."""
    filled = 0
    for slot in range(11): m.w(TYPES + slot * 0x1c, 0x7f, 'B')
    for slot, member in enumerate(case['party']):
        if member is None: continue
        filled += 1; entity = ENTITY + slot * 0x170
        m.w(TYPES + slot * 0x1c, 0, 'B'); m.w(PARTY + slot, member['character'], 'B')
        m.w(AP + slot * 8, member.get('ap_stock', 0), 'B'); m.w(AP + slot * 8 + 1, 2 if member.get('mounted') else 0, 'B')
        m.w(WORK + 0x853d + slot * 0x1e4, 2 if member.get('mounted') else 1, 'B')
        m.w(entity + 0xdc, member.get('fuel', 0), 'H'); m.w(entity + 0xde, member.get('max_fuel', 1), 'H')
        if member.get('mounted'): m.w(entity + 0x104, member['hp']); m.w(entity + 0x108, member['max_hp'])
        else: m.w(entity + 0x4c, member['hp'], 'H'); m.w(entity + 0x4e, member['max_hp'], 'H')
        m.w(0x800d2e06 + slot * 2, member.get('readiness', 0), 'H'); m.w(0x800d2df0 + slot * 2, member.get('saved', 100), 'H')
        m.w(WORK2 + 0x7c + slot, 1, 'B')
        for offset, key in ((0x7c, 'status7c'), (0x84, 'status84'), (0x86, 'status86')): m.w(entity + offset, member.get(key, 0), 'H')
        if 'turn_ap' in member: m.w(0x800d32a4 + slot * 8, member['turn_ap'], 'B')
        m.w(0x800d2dcc + slot, 1, 'B'); m.w(entity + 0x56, member.get('loadout', member['character']), 'B'); m.w(entity + 0x7a, member.get('disabled', 0), 'H')
        if member.get('mounted'): seed_gear(m, slot, member)
        # The character record's fields the technique list reads (the battle set-up copies the record to the entity, 801e54f0):
        # EP +50h / +52h, ether +5bh, Gear +a0h; the learned words 8006ecf6 (on foot) / 8006ecfa (Gear) + 20h * character, and
        # the slot's on-foot technique records (801e55a8: part 4 + character, 5f0h bytes at 800cdd40 + 5f0h * slot).
        m.w(entity + 0x50, member.get('ep', 0), 'H'); m.w(entity + 0x52, member.get('max_ep', 0), 'H'); m.w(entity + 0x5b, member.get('ether', 0), 'B')
        m.w(0x8006ecf6 + 0x20 * member['character'], member.get('chi', 0), 'H'); m.w(0x8006ecfa + 0x20 * member['character'], member.get('gear_chi', 0), 'H')
        m.w(0x8006ed0e + 0x20 * member['character'], member.get('options', 0), 'H')
        m.w(0x8006d8a0 + 0xa4 * member['character'] + 0xa0, member.get('gear', {}).get('gear', 0), 'B')
        m.cpu.mem_write(P(0x800cdd40 + slot * 0x5f0), m.character_bank(member['character'])[:0x5f0])
    # Enemies (slots 3..): present (800d2dcc + slot) with the HP the case gives them, targetable by the party (80083ff4).
    for slot in case.get('enemies', []):
        m.w(0x800d2dcc + slot, 1, 'B'); m.w(TYPES + slot * 0x1c, 1, 'B'); m.w(ENTITY + slot * 0x170 + 0x4c, 100, 'H'); m.w(ENTITY + slot * 0x170 + 0x4e, 100, 'H')
    m.w(LAYOUT, filled - 1, 'B'); m.w(MODE, case.get('mode', 1), 'B'); m.w(HIDDEN, case.get('hidden', 0), 'B')
    # Character 4's loaded ammunitions (the character record's +6fh / +72h) and their counts (8006f8ba + id).
    for slot, member in enumerate(case['party']):
        if member and 'ammo' in member:
            first, third, counts = member['ammo']; record = 0x8006d8a0 + 0xa4 * member['character']
            m.w(record + 0x6f, first, 'B'); m.w(record + 0x72, third, 'B')
            for item, count in counts.items(): m.w(0x8006f8ba + int(item), count, 'B')
    # The battle's Item list (801e4cd0: 800d2ce0 the Item of each of the 48 places, 800d2cb0 its count).
    for place, (item, count) in enumerate(case.get('items', [])): m.w(0x800d2ce0 + place, item, 'B'); m.w(0x800d2cb0 + place, count, 'B')


# A mounted member's Gear: the fields the Gear turn set-up (8007ff14 -> 8009a2d4 latch, 80089af8 panel, 800898f0 fuel line)
# reads, named by the case's 'gear' entry, at the entity (800ccce8 + 170h * slot) and its Gear record (entity + a4h).
GEAR_FIELDS = dict(gear=(0xa0, 'B'), level=(0x148, 'B'), hyper=(0x54, 'B'), pilot_level=(0x62, 'B'), engine=(0xa4 + 0x3c, 'B'), scale=(0xa4 + 0x3f, 'B'),
                   trait0=(0xa4 + 0x12, 'B'), trait2=(0xa4 + 0x22, 'B'), agility=(0xa4 + 0x98, 'B'), loss=(0xa4 + 0x99, 'B'),
                   gear7c=(0xa4 + 0x7c, 'H'), gear80=(0xa4 + 0x80, 'H'))


def seed_gear(m, slot, member):
    entity = ENTITY + slot * 0x170; gear = member.get('gear', {})
    for key, (offset, e) in GEAR_FIELDS.items(): m.w(entity + offset, gear.get(key, 0), e)
    # The Gear's attack records as the battle loader copies them (801e54e0..801e55f8): bank part 16 + Gear, 690h bytes a
    # slot at 800cef10 (8009a2d4 latches each record's +24h fuel cost into 800d2c0c).
    m.cpu.mem_write(P(0x800cef10 + slot * 0x690), m.gear_bank(gear.get('gear', 0))[:0x690])


COSTS = {4: 3, 6: 1, 7: 2}


def interface_events(m, case):
    """What the battle does to the interface before the frames a case draws, run as retail code:
      - 'deathblow' {slot, inputs, abilities}: the slot's on-foot attack inputs (800d3014 kinds 4 X, 6 the 1-AP, 7 the 2-AP
        input) as the attack page's handler 80081b58 takes them: the input codes reset at the turn (80085e78), the turn's AP
        (+2d4h), then per input the Deathblow test (80081e14: 80085eb4 and at least 3 AP raise +2e4h), the AP spent and the
        input display 800861d0(kind, slot) (its frame yield 800716d8 returns at once). 'abilities' is the character's
        Deathblow word (8006ecf4 + 20h * character).
      - 'enemy_name' {slot, name}: the enemy turn's name (80071d18..80071d8c with [800c3eac]+2d3h = slot and the name byte
        800c3e3d + slot): label 0 from the set's name table into its strip, window 5 (work2 + b5h).
      - 'attack_names' {rows: [name...], show: [label...]}: the plan's name rows (80078658(row, 0) over the context rows
        800d2e5c + 8 * row, +3 the name; the label counter 800c3e8c from 1 as 80071b94 sets it), then 80079e18(label) for
        each shown label (window 4)."""
    state = m.r(0x800c3eac)
    if 'deathblow' in case:
        spec = case['deathblow']; slot = spec['slot']; character = m.r(PARTY + slot, 'B')
        m.w(0x8006ecf4 + 0x20 * character, spec.get('abilities', 0), 'H')
        m.stubs[0x800716d8] = lambda c: c.reg_write(UC_MIPS_REG_V0, 0)
        m.call(0x80085e78); m.w(state + 0x2e4, 0, 'B'); m.w(state + 0x2dc, 0, 'B')
        ap = m.r(0x800d32a4 + slot * 8, 'B'); m.w(state + 0x2d4, ap, 'B'); m.w(state + 0x2d5, ap, 'B')
        case['db_steps'] = []
        for kind in spec['inputs']:
            if kind == 4 and m.call(0x80085eb4, 4, slot) & 0xff and m.r(state + 0x2d4, 'B') >= 3: m.w(state + 0x2e4, m.r(state + 0x2e4, 'B') + 1, 'B')
            m.w(state + 0x2d4, m.r(state + 0x2d4, 'B') - COSTS[kind], 'B'); m.w(0x800d3014, kind, 'B')
            triggered = m.r(state + 0x2e4, 'B')
            m.call(0x800861d0, kind, slot)
            # What the display read: the codes (+2cch, count +2d6h), +2e4h, the slot's command flags +1ch / +1eh / +20h, and
            # the chain it set (+2dch).
            count = m.r(state + 0x2d6, 'B')
            case['db_steps'].append(dict(codes=[m.r(state + 0x2cc + i, 'B') for i in range(count)], triggered=triggered,
                                         disabled=[m.r(state + 0x40 * slot + 0x1c + 2 * k, 'H') for k in range(3)], chain=m.r(state + 0x2dc, 'B'),
                                         loadout=m.r(ENTITY + 0x170 * slot + 0x56, 'B'), learned=spec.get('abilities', 0)))
        del m.stubs[0x800716d8]
    if 'gear_deathblow' in case:
        # The Gear attack page's strength inputs as 80083e44..80083f7c run them around 80086f98(code, slot): +2e4h raised
        # after an earlier input (+2d6h), the display, +2e4h = (its result == 0), +2e7h counted. The Gear (entity +a0h), the
        # pilot's Gear Deathblow word (8006ecf8 + 20h * character), the level 800d2c34, the slot's target (+3ch) with entity
        # +15ah bit 80h, the fuel of each record (800d2c0c) and the slot's command flags (+1ch..+20h) as the case gives them.
        spec = case['gear_deathblow']; slot = spec['slot']; character = m.r(PARTY + slot, 'B'); target = spec.get('target', 3)
        m.w(ENTITY + 0x170 * slot + 0xa0, spec.get('gear', 0), 'B'); m.w(0x8006ecf8 + 0x20 * character, spec.get('abilities', 0), 'H')
        m.w(0x800d2c34, spec['level'], 'B'); m.w(state + 0x40 * slot + 0x3c, target, 'B')
        m.w(ENTITY + 0x170 * target + 0x15a, 0x80 if spec.get('marked', True) else 0, 'B')
        for row, fuel in enumerate(spec.get('fuel', [10 * (r + 1) for r in range(15)])): m.w(0x800d2c0c + 2 * row, fuel, 'H')
        for k, flag in enumerate(spec.get('disabled', [0, 0, 0])): m.w(state + 0x40 * slot + 0x1c + 2 * k, flag, 'H')
        m.stubs[0x800716d8] = lambda c: c.reg_write(UC_MIPS_REG_V0, 0)
        m.call(0x80085e78); m.w(state + 0x2e4, 0, 'B'); m.w(state + 0x2e7, 0, 'B'); m.w(state + 0x2dc, 0, 'B')
        case['gear_steps'] = []
        for code in spec['inputs']:
            if m.r(state + 0x2d6, 'B'): m.w(state + 0x2e4, m.r(state + 0x2e4, 'B') + 1, 'B')
            result = m.call(0x80086f98, code, slot) & 0xff
            m.w(state + 0x2e4, 1 if result == 0 else 0, 'B'); m.w(state + 0x2e7, m.r(state + 0x2e7, 'B') + 1, 'B')
            case['gear_steps'].append(dict(result=result, chain=m.r(state + 0x2dc, 'B')))
        del m.stubs[0x800716d8]
    if 'enemy_name' in case:
        spec = case['enemy_name']
        m.w(state + 0x2d3, spec['slot'], 'B'); m.w(0x800c3e3d + spec['slot'], spec['name'], 'B')
        m.cpu.reg_write(UC_MIPS_REG_S1, 1); m.cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        m.cpu.emu_start(0x80071d18, 0x80071d8c, count=20000000)
    if 'message' in case:
        # The condition message (80071964 then 80071ae0's show): the message byte 800d2caf, no hit slot defeated (800d2c94 /
        # 800c48e8 clear), the message table [800d39f0] as 801e572c unpacks it (part 37); 80071964's three frame yields
        # (800716d8) return at once; then 80079e18(7).
        m.w(0x800d39f0, m.call(0x80032e88, m.part(37), 0)); m.w(0x800d2caf, case['message'], 'B'); m.w(0x800d2c94, 0, 'H'); m.w(0x800c48e8, 0, 'H')
        m.stubs[0x800716d8] = lambda c: c.reg_write(UC_MIPS_REG_V0, 0)
        m.call(0x80071964); m.call(0x80079e18, 7)
        del m.stubs[0x800716d8]
    if 'attack_names' in case:
        spec = case['attack_names']; m.w(0x800c3e8c, 1, 'B'); m.w(state + 0x2da, 0, 'B')
        for row, name in enumerate(spec['rows']):
            m.w(0x800d2e5c + 8 * row, 12, 'B'); m.w(0x800d2e5f + 8 * row, name, 'B'); m.call(0x80078658, row, 0)
        for label in spec.get('show', []): m.call(0x80079e18, label)


def run(m, case):
    seed(m, case); m.w(BUFFER, 0)
    interface_events(m, case)
    if 'turn' in case:
        # Idle frames first (the HUD as it stands before the turn), then the turn; the frame recorded is the last drawn one:
        # the turn's HUD draws before its tick, so draw once more.
        for _ in range(case.get('idle', 0)):
            m.clear_ot(); m.call(0x80076548); m.w(BUFFER, m.r(BUFFER) ^ 1)
        m.confirm_arrows = case.get('confirm_arrows', False)
        m.turn(case['turn'], case.get('frames', 40), case.get('inputs'), case.get('set_pages')); m.clear_ot(); m.linker.clear(); m.call(0x80076548)
    else:
        for _ in range(case.get('frames', 2)):
            m.clear_ot(); m.linker.clear(); m.call(0x80076548); m.w(BUFFER, m.r(BUFFER) ^ 1)
    out = []
    if 'turn' in case: case['pages'] = m.pages
    for data, linker in m.walk(1):
        words = struct.unpack('<%dI' % (len(data) // 4), data)
        out.append(dict(lines=lines(data), texels=m.texels(words), linker='%08x' % linker))
    return out


FEI_CITAN = [dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)]
ITEMS = [(1, 5), (2, 12), (5, 1), (9, 99), (13, 3), (20, 40), (33, 7)] + [(i, i) for i in range(21, 33)] + [(40, 2), (47, 1)]
OPTION_PILOT = dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=1150, max_fuel=1200, turn_ap=3, gear=dict(gear=0, level=1, pilot_level=5, engine=32, scale=10, trait0=6, agility=14, loss=25))
ITEMS_FULL = [(i, (i * 7) % 99 + 1) for i in range(1, 48)]


CASES = [
    dict(name='fei-alone', party=[dict(character=0, hp=50, max_hp=50, readiness=50, saved=100)]),
    dict(name='fei-citan', party=[dict(character=0, hp=50, max_hp=50, readiness=20, saved=100), dict(character=3, hp=200, max_hp=200, readiness=70, saved=100, ap_stock=3)]),
    dict(name='three-low', party=[dict(character=0, hp=5, max_hp=50), dict(character=1, hp=12, max_hp=50, ap_stock=28), dict(character=2, hp=999, max_hp=999, ap_stock=9)]),
    dict(name='mounted', party=[dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=1200, max_fuel=1200), dict(character=3, hp=200, max_hp=200, mounted=True, fuel=200, max_fuel=1200)]),
    dict(name='status-fuel', party=[dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=140, max_fuel=1200, readiness=30, saved=90, status7c=0x1000),
                                    dict(character=2, hp=70, max_hp=200, readiness=10, saved=100, status84=0x8000, ap_stock=12),
                                    dict(character=3, hp=900, max_hp=2000, mounted=True, fuel=299, max_fuel=1200, readiness=99, saved=100, status86=0x8000)]),
    dict(name='event-mode', mode=2, party=[dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=1200, max_fuel=1200)]),
    dict(name='event-hidden', hidden=1, party=[dict(character=0, hp=50, max_hp=50)]),
    # Slot 0's turn from its start (8008023c: state 3, the bar's move, state 1) into the first command page; the command
    # ring (the glyph chain 80073e88 links at 80073edc) and the AP dividers (80073b64 at 80073bc0) are the command pages',
    # not compared here ('skip').
    dict(name='fei-turn', turn=0, frames=40, party=[dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)]),
    dict(name='fei-turn-after-idle', turn=0, idle=2, frames=40, party=[dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)]),
    # The bar's move into the command area (800765c4, 80076710): the turn's first frames.
    *[dict(name='bar-move-%d' % n, turn=0, frames=n, party=[dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)]) for n in (1, 2, 3, 5, 8, 12)],
    dict(name='bar-move-mounted', turn=1, frames=3, party=[dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=1200, max_hp=1200, mounted=True, fuel=500, max_fuel=1200)]),
    # The command ring's pages: slot 0 moves from Attack (page 1) to Item (code 1 -> page 2), back, and confirms Attack
    # (page 5, the attack page's ring and the AP dividers).
    dict(name='ring-item', turn=0, frames=46, inputs={'40': 1}, party=[dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)]),
    # The attack page's ring and dividers (page 5), then its fade-out after an attack input (page 64h, +2e0h = 1).
    dict(name='ring-fade', turn=0, frames=46, set_pages={'36': 5, '41': 0x64}, enemies=[3], party=[dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)]),
    dict(name='ring-attack', turn=0, frames=46, set_pages={'40': 5}, enemies=[3], party=[dict(character=0, hp=50, max_hp=50, turn_ap=3), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)]),
    # A mounted turn (8007ff14: latch 8009a2d4, panel 80089af8, fuel line 800898f0; then the Gear command pages): the cockpit
    # 80074ab8 with the decoration 80088b80, the Gear ring (page 10h) with the fuel-cost cells.
    dict(name='gear-turn', turn=0, frames=60, party=[dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=1150, max_fuel=1200, turn_ap=3,
                                                         gear=dict(gear=0, level=1, pilot_level=5, engine=32, scale=10, trait0=6, agility=14, loss=25))]),
    # Status icons (Gear +7ch 100h, 200h, 10h; fuel below an eighth), the Booster (+80h 8000h), level 4 (a2h), the blink.
    dict(name='gear-status', turn=1, frames=48, party=[dict(character=2, hp=200, max_hp=200, readiness=40, saved=100),
                                                      dict(character=0, hp=900, max_hp=1900, mounted=True, fuel=120, max_fuel=1200, turn_ap=3,
                                                           gear=dict(gear=0, level=4, pilot_level=60, hyper=3, engine=150, scale=60, trait0=40, agility=120, loss=150, gear7c=0x310, gear80=0x8000))]),
    # Character 7's command cells 8..11 (801e5014: template 18), read by the Gear pages' layouts (10h: layout 10): mounted,
    # with no cockpit (8007ff14 builds none for character 7).
    dict(name='ring-character7', turn=0, frames=44, party=[dict(character=7, hp=900, max_hp=1000, mounted=True, fuel=500, max_fuel=900, turn_ap=3, gear=dict(gear=7, level=1))]),


    # The Item list (80081354 -> 8008bed8): the ring moves to Item (code 1 at frame 40) and confirms it (code 4 at 44): windows 0
    # and 1 (a frame each), the strips (8008fe18), then the list shown with the first place selected; the cursor's pointer
    # steps; codes 0 right, 1 down, 2 left, 3 up move the selection (down past the eighth row scrolls: 800d3288, the dots
    # and the row primitives; past row 8 the rows read plane 1).
    dict(name='item-windows', turn=0, frames=47, items=ITEMS, inputs={'40': 1, '44': 4}, party=FEI_CITAN),
    dict(name='item-list', turn=0, frames=56, items=ITEMS, inputs={'40': 1, '44': 4}, party=FEI_CITAN),
    dict(name='item-move', turn=0, frames=60, items=ITEMS, inputs={'40': 1, '44': 4, '50': 0, '53': 1, '56': 1}, party=FEI_CITAN),
    dict(name='item-scroll', turn=0, frames=72, items=ITEMS_FULL, inputs={'40': 1, '44': 4, **{str(f): 1 for f in range(50, 68)}, '69': 0}, party=FEI_CITAN),
    dict(name='item-scroll-back', turn=0, frames=78, items=ITEMS_FULL, inputs={'40': 1, '44': 4, **{str(f): 1 for f in range(50, 62)}, **{str(f): 3 for f in range(62, 70)}, '71': 2}, party=FEI_CITAN),
    dict(name='item-cancel', turn=0, frames=60, items=ITEMS, inputs={'40': 1, '44': 4, '52': 1, '55': 5}, party=FEI_CITAN),

    # The technique list (page 4 -> 800816f8 -> 8008b478): windows 0..3 (a frame each), 80091064 (the strips, 80090e7c's EP),
    # then the list shown; 80091d38 for the selected technique (unlearned: nothing), the scroll moving 2 pixels a frame
    # (8008a274 twice) with 80091604 / 80091ec4 each frame it moves; Elly's (character 1) power digits; a Gear's list.
    dict(name='tech-list', turn=0, frames=60, set_pages={'40': 4}, inputs={'44': 4, '54': 0, '57': 1}, party=[dict(FEI_CITAN[0], chi=0xd000, ep=37, max_ep=48, ether=20), FEI_CITAN[1]]),
    dict(name='tech-unlearned', turn=0, frames=62, set_pages={'40': 4}, inputs={'44': 4, '58': 1}, party=[dict(FEI_CITAN[0], chi=0xd000, ep=7, max_ep=9, ether=20), FEI_CITAN[1]]),
    dict(name='tech-scroll', turn=0, frames=100, set_pages={'40': 4}, inputs={'44': 4, **{str(f): 1 for f in range(52, 90, 3)}, '95': 0}, party=[dict(FEI_CITAN[0], chi=0xffff, ep=120, max_ep=150, ether=20), FEI_CITAN[1]]),
    dict(name='tech-elly', turn=0, frames=60, set_pages={'40': 4}, inputs={'44': 4, '54': 1, '57': 0}, party=[dict(character=1, hp=50, max_hp=50, turn_ap=3, chi=0xf8f0, ep=30, max_ep=40, ether=35), FEI_CITAN[1]]),
    dict(name='tech-gear', turn=0, frames=80, set_pages={'60': 19}, inputs={'64': 4, '74': 1}, party=[dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=1150, max_fuel=1200, turn_ap=3, gear_chi=0xe000,
                                                         gear=dict(gear=0, level=1, pilot_level=5, engine=32, scale=10, trait0=6, agility=14, loss=25))]),

    # The Special Options (page 24 -> 80083748 -> 8008cfb8): windows 0..2 a frame each, then 800930ac (names, fuel costs; an
    # option listed when its bit of the pilot's word 8006ed0e is set and the slot's command flags allow it) with the first
    # selected; 800939cc as the cursor moves (an unlisted option: nothing shown).
    dict(name='options', turn=0, frames=60, set_pages={'40': 24}, inputs={'44': 4, '52': 1, '55': 1}, party=[dict(OPTION_PILOT, options=0xb000)]),
    dict(name='options-first', turn=0, frames=50, set_pages={'40': 24}, inputs={'44': 4}, party=[dict(OPTION_PILOT, options=0xf000), FEI_CITAN[1]]),
    dict(name='options-disabled', turn=0, frames=56, set_pages={'40': 24}, inputs={'44': 4, '52': 1}, party=[dict(OPTION_PILOT, options=0xf000, disabled=0xffff)]),

    # Character 4 on the attack page (8008189c before the first input: 80093b08 the ammunition window, kind 5); a count with
    # hundreds, an empty second ammunition. The Item list's target choice (8008bd50: 8008bc40(1), work2 + c6h, 80085084 with
    # the arrows toward the other targets) and its cancel (8008bc98: the list back as it was).
    dict(name='ammo', turn=0, frames=50, set_pages={'40': 5}, enemies=[3, 4], party=[dict(character=4, hp=60, max_hp=60, turn_ap=3, ammo=(0x60, 0x61, {'96': 37, '97': 5})), FEI_CITAN[1]]),
    dict(name='ammo-hundreds', turn=0, frames=48, set_pages={'40': 5}, enemies=[3], party=[dict(character=4, hp=60, max_hp=60, turn_ap=3, ammo=(0x62, 0, {'98': 120}))]),
    # Attack confirmed on the ring (80081194: 800811d0 builds the arrows, page 5): the arrows toward the other targets.
    dict(name='attack-arrows', turn=0, frames=52, set_pages={'40': 5}, confirm_arrows=True, enemies=[3, 4, 5], party=FEI_CITAN),
    dict(name='attack-arrows-ammo', turn=0, frames=52, set_pages={'40': 5}, confirm_arrows=True, enemies=[3, 4], party=[dict(character=4, hp=60, max_hp=60, turn_ap=3, ammo=(0x60, 0x61, {'96': 7, '97': 99})), FEI_CITAN[1]]),
    dict(name='item-target', turn=0, frames=62, items=ITEMS, inputs={'40': 1, '44': 4, '50': 4}, party=FEI_CITAN),
    dict(name='item-target-cancel', turn=0, frames=72, items=ITEMS, inputs={'40': 1, '44': 4, '50': 4, '58': 5, '64': 1}, party=FEI_CITAN),
    dict(name='tech-target-cancel', turn=0, frames=72, set_pages={'40': 4}, inputs={'44': 4, '54': 4, '62': 5}, party=[dict(FEI_CITAN[0], chi=0xd000, ep=37, max_ep=48, ether=20), FEI_CITAN[1]]),

    # The on-foot Deathblow input display (800861d0 after each input, linked by 80074eec): inputs only (nothing learned),
    # the rows the inputs lead to (names two and three inputs on), a trigger (X after a pattern), inputs after a trigger.
    dict(name='db-unlearned', enemies=[3], party=[dict(character=0, hp=50, max_hp=50, turn_ap=3)], deathblow=dict(slot=0, inputs=[6, 7], abilities=0)),
    dict(name='db-leads', enemies=[3], party=[dict(character=0, hp=50, max_hp=50, turn_ap=3)], deathblow=dict(slot=0, inputs=[6, 7], abilities=0xffff)),
    dict(name='db-first', enemies=[3], party=[dict(character=0, hp=50, max_hp=50, turn_ap=6)], deathblow=dict(slot=0, inputs=[6], abilities=0xffff)),
    dict(name='db-trigger', enemies=[3], party=[dict(character=0, hp=50, max_hp=50, turn_ap=7)], deathblow=dict(slot=0, inputs=[6, 6, 4], abilities=0xffff)),
    dict(name='db-after-trigger', enemies=[3], party=[dict(character=0, hp=50, max_hp=50, turn_ap=9), dict(character=3, hp=200, max_hp=200, readiness=40, saved=100)],
         deathblow=dict(slot=0, inputs=[6, 6, 4, 7], abilities=0xc000)),
    dict(name='db-citan', enemies=[3], party=[dict(character=0, hp=50, max_hp=50), dict(character=2, hp=120, max_hp=120, turn_ap=6)], deathblow=dict(slot=1, inputs=[7, 6], abilities=0xffe0)),
    # The enemy's name (label 0, window 5), the plan's attack names (labels 1.., window 4), in HUD modes 1 and 2.
    dict(name='enemy-name', enemies=[3], party=[dict(character=0, hp=50, max_hp=50)], enemy_name=dict(slot=3, name=1)),
    dict(name='enemy-name-event', mode=2, enemies=[3], party=[dict(character=0, hp=50, max_hp=50)], enemy_name=dict(slot=3, name=2)),
    dict(name='attack-name', enemies=[3], party=[dict(character=0, hp=50, max_hp=50), dict(character=3, hp=200, max_hp=200)], attack_names=dict(rows=[3, 4, 5], show=[2])),
    # The Gear Deathblow input display (80086f98 after each strength input, the third pool linked by 80074eec): the tier's
    # options after a first input, the chosen Deathblow after a second, a code at or above the level (nothing), commands
    # disabled, unlearned rows, an unmarked target.
    *[dict(name='gear-db-%s' % n, enemies=[3], party=[dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=900, max_fuel=1200)], gear_deathblow=dict(slot=0, **g))
      for n, g in (('first', dict(inputs=[0], level=1, abilities=0xffff)), ('first-l3', dict(inputs=[2], level=3, abilities=0xffff)),
                   ('chosen', dict(inputs=[0, 1], level=2, abilities=0xffff)), ('chosen-2', dict(inputs=[1, 2], level=3, abilities=0x7fff)),
                   ('above', dict(inputs=[1], level=1, abilities=0xffff)), ('disabled', dict(inputs=[0], level=1, abilities=0xffff, disabled=[0, 1, 0])),
                   ('partial', dict(inputs=[1], level=2, abilities=0x0900, fuel=[5, 20, 300, 4000, 12345, 7, 60, 0, 999, 10000, 1, 22, 333, 4444, 9])),
                   ('unlearned', dict(inputs=[0, 0], level=1, abilities=0)), ('unmarked', dict(inputs=[0], level=1, abilities=0xffff, marked=False)),
                   ('gear3', dict(inputs=[0], level=1, abilities=0xffff, gear=3)))],
    # The condition message after a turn (label 7, window 4): 31h (the party lost control), 3dh (the guard at Gear level 4).
    dict(name='message-31', enemies=[3], party=[dict(character=0, hp=50, max_hp=50)], message=0x31),
    dict(name='message-3d', enemies=[3], party=[dict(character=0, hp=1800, max_hp=1900, mounted=True, fuel=1200, max_fuel=1200)], message=0x3d),
    dict(name='message-names', enemies=[3], party=[dict(character=0, hp=50, max_hp=50)], enemy_name=dict(slot=3, name=1), message=0x39),
    dict(name='attack-names-pair', enemies=[3], party=[dict(character=0, hp=50, max_hp=50)], enemy_name=dict(slot=3, name=1), attack_names=dict(rows=[3, 4], show=[1, 2])),
]


def main():
    disc, out = sys.argv[1], sys.argv[2]
    results = []
    for case in CASES:
        m = Machine(disc); m.set_up(case)
        results.append(dict(case, packets=run(m, case)))
        print('XENO_RETAIL_HUD_CASE %s packets=%d' % (case['name'], len(results[-1]['packets'])))
    Path(out).write_text(json.dumps(results, indent=1))
    print('XENO_RETAIL_HUD_FRAMES cases=%d packets=%d' % (len(results), sum(len(r['packets']) for r in results)))


if __name__ == '__main__':
    main()
