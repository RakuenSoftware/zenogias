# SPDX-License-Identifier: AGPL-3.0-only
"""Whole-frame retail oracle for a field: the field mode (game mode 1, 8001808c entry 1: 80077e88 in the field overlay,
disc file 36 at 8006faf0) runs from its start under unicorn, as 80019acc starts it (the mode's bss 800af5e4..800c426c
cleared), over the save record (kernel directory 16 file 1 at 8006d634: +0x231a the field, +0x2320 variable 2). The
field's own code runs (its loader, its scripts, its camera, its draw); only hardware and the disc are modelled:
  - CD: 80028470 (directory), 800288ec (size), 800295d8 (read), 80028a60 (wait): file n of directory d is disc file
    dirs[d]-2+n (as tests/validate_menu_draw_retail.py); 80028530 (the disc number) returns 1;
  - GPU: ClearOTag 80044ad8, ClearOTagR 80044b70, DrawOTag 80044bd0 (the order table walked and recorded), LoadImage
    80044894, StoreImage 800448f8, ClearImage 80044764 and MoveImage 8004495c (into a 1024x512 VRAM), DrawSync, VSync,
    PutDrawEnv, PutDispEnv, SetDispMask return; the drawing environment PutDrawEnv receives (its clip and offset) is kept;
  - the GTE (COP2) through tests/psx_gte.py (the model tests/fieldvm/psx_gte_full.py, with its lighting and depth cue),
    on every COP2 instruction of the
    executable's and the overlay's code, including those in branch delay slots;
  - the executable's heap (initialised with 80031a68; allocations, locks and tagged retirement all run its own code),
    sampled pad input, sound (the SPU transfer queue 8003bca0 returns;
    the sound driver's memory pool is set as the boot sets it, 80038ec0);
  - the field mecha module's COP2 words (directory 4 file 0x6b9 at 801dc000, which Gear fields load);
  - the LZSS decompressor 80032eb4 runs in Python (same bytes, faster);
  - streamed reads (800295d8 mode 0x100): the file's sectors through the ring buffer, one per call of 80028b14.
Before the mode starts, the boot's state the field's text reads is set by retail code: the font and system text (80033558 /
800335f4 over kernel directory 1 files 4 and 5), New Game's record (8001b970) and window colour (800594d4).
The run stops after --frames frames (calls of DrawOTag). It writes the last frame's packets (DrawOTag order), the
drawing environment, the camera words (800af880 eye, 800af890 target, 800af9f8 the projection distance), the GTE
screen (H, OFX, OFY at each draw), the background block's panorama call (800273c4: its eye, target and the horizon it
projects), the field's actors' drawn positions and the VRAM, and renders the frame (tests/fieldvm/retail_frame_raster.py).

The texture stream the CD callback 8002bbd8 writes while the field loads is written at once before the first frame; the
heap walk 80031ff8 and the interrupt set-up 8004b4ac return. Also printed: the writes of 800af9f8 (with their PC), the
previous order tables, and actor 0's records (+0x58 object flags, entity +0 / +4).

usage: retail_field_frame.py disc1.bin OUTDIR [--frames=N] [--pad=HEX@FRAME,...] [--field=F] [--entry=E]
       [--dump=K1,K2,..] (render field frames K1.. (calls of 8007554c) as OUTDIR/retail-fNNNN.png/.json, then stop)
"""
import json, struct, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import *
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from psx_gte_full import s16, s32
from psx_gte import Gte

P = lambda a: a & 0x1fffffff
# The heap: the boot places it after the game mode's code (80019b3c: 80031b10(end + 0x800)); its top is below the stack.
OVERLAY, SAVE, HEAP0, HEAP1 = 0x8006faf0, 0x8006d634, 0x800c4a70, 0x801fc000
BSS = (0x800af5e4, 0x800c426c)
ENTRY = 0x80077e88
MECHA = 0x801dc000
# The executable's start (80019550/80019554) sets gp; the header's gp word is 0. Sprite packet buffers (gp+0x344), the heap
# and other globals are gp-relative.
GP = 0x80059170
RET = 0x801ff000


class Field:
    def __init__(self, image, frames, pads, field=None, entry=None, dumps=(), out=None):
        with XenogearsDisc(image) as d:
            exe = d.executable(); self.overlay = unpack(d.file(36)); kernel = d.file(d.dirs[16] + 1)
            self.dirs = d.dirs; self.entries = d.entries; self.image = image
        self.frames_wanted = frames; self.pads = pads
        self.pad_frame = -1; self.pad_held = 0; self.pad_repeat_delay = 0
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        # 2 MB of RAM, seen four times over the first 8 MB as the hardware mirrors it (a read past 0x200000 wraps).
        import ctypes
        from unicorn import UC_PROT_ALL
        self.ram = ctypes.create_string_buffer(0x200000)
        for mirror in range(4): c.mem_map_ptr(mirror * 0x200000, 0x200000, UC_PROT_ALL, ctypes.addressof(self.ram))
        c.mem_map(0x1f800000, 0x10000)
        load, size = struct.unpack_from('<II', exe, 24)
        c.mem_write(P(load), exe[2048:2048 + size]); c.reg_write(UC_MIPS_REG_GP, GP)
        c.mem_write(P(OVERLAY), self.overlay)
        # The field mecha module (directory 4 file 0x6b9, code for 801dc000): a field with Gears (800b2264) takes the heap's
        # top down to 801dc000 for it (80077884..80077910: the top block 800adb30 less 0x801dc008) and lists it in its load
        # batch (80077a30); its COP2 words are known here and re-patched whenever a read writes them.
        with XenogearsDisc(image) as d: self.mecha = d.file(d.dirs[4] - 2 + 0x6b9)
        c.mem_write(P(BSS[0]), bytes(BSS[1] - BSS[0]))
        c.mem_write(P(SAVE), kernel[:0x2400])
        # --field / --entry: the save record's field (+0x231a) and variable 2 (+0x2320, the entrance) the mode starts in.
        self.field, self.entry = field, entry; self.record_start()
        with XenogearsDisc(image) as d: self.font, self.system_text = unpack(d.file(d.dirs[1] + 4)), unpack(d.file(d.dirs[1] + 5))
        for bios in (0xa0, 0xb0, 0xc0): c.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        # BIOS calls (addiu t2, zero, 0xa0/0xb0/0xc0; jr t2; addiu t1, zero, n): the BIOS is not modelled; each call returns
        # at its jr (as the vectors' jr ra above, without running from the kernel segment).
        self.bios_calls = {}
        for at in range(0, size - 8, 4):
            a, j = struct.unpack_from('<2I', exe, 2048 + at)
            if a in (0x240a00a0, 0x240a00b0, 0x240a00c0) and j == 0x01400008: self.bios_calls[load + at + 4] = (a & 0xff, struct.unpack_from('<I', exe, 2048 + at + 8)[0] & 0xffff)
        self.vram = bytearray(1024 * 512 * 2); self.base = 0
        self.frames = []; self.drawenv = None; self.screens = []; self.panorama = []; self.count = 0
        self.gte = Gte(lighting=True); self.stubs = {}; self.vram_calls = []
        S = self.stubs
        def ret(v=0):
            def f(m): m.reg_write(UC_MIPS_REG_V0, v & 0xffffffff)
            return f
        S[0x80035cdc] = self.pad_sample
        def setdir(m): self.base = self.dirs[self.a(0) + self.a(1)] - 2; m.reg_write(UC_MIPS_REG_V0, self.base)
        def fsize(m): m.reg_write(UC_MIPS_REG_V0, (len(self.file(self.base + self.a(0))) + 3) & ~3)
        # The stream setup 80029eb0 first reads raw FAT size (80028738), then the file's LBA (800289d0). Those helpers
        # normally read the boot-loaded FAT through 8004fdf0 and the directory word 8004fe14. The boundary's setdir/read
        # bypass those globals, so supply the same owned FAT metadata here too. Without it a valid stream returns -3.
        S[0x80028738] = lambda m: m.reg_write(UC_MIPS_REG_V0, self.entries[self.base + self.a(0)][1] & 0xffffffff)
        S[0x800289d0] = lambda m: m.reg_write(UC_MIPS_REG_V0, self.entries[self.base + self.a(0)][0] & 0xffffffff)
        def read(m):
            # 800295d8(file, destination, offset, mode): mode 0x100 streams the file through the ring buffer a1 (8002a260:
            # n slots of 8-byte headers at +4, n sectors of 0x800 at +0x24 + 8n; 80029740 makes it current, 8004fe30) and
            # the reader takes one sector per call of 80028b14; other modes read the whole file to the destination.
            mode = self.a(3)
            if mode & 0x100:
                ring = self.a(1); data = self.file(self.base + self.a(0))
                m.mem_write(P(0x8004fe30), struct.pack('<I', ring))
                self.ring = dict(at=ring, sectors=[data[i:i + 0x800].ljust(0x800, b'\0') for i in range(0, len(data), 0x800)], slot=0)
            elif mode & 0x200: raise RuntimeError('800295d8 mode %x (file %d) is not modelled' % (mode, self.a(0)))
            else: self.write_file(m, self.a(1), self.file(self.base + self.a(0)))
            m.reg_write(UC_MIPS_REG_V0, 0)
        def ring_sector(m):
            # 80028b14: the next sector of the current ring (its header word set to 3, as 80028c0c does), 0 when none.
            r = getattr(self, 'ring', None); ring = self.w32(0x8004fe30)
            if not r or r['at'] != ring or not r['sectors']: m.reg_write(UC_MIPS_REG_V0, 0); return
            n = self.w32(ring); k = r['slot'] % n; header = ring + 4 + 8 * k
            if struct.unpack('<H', m.mem_read(P(header), 2))[0]: m.reg_write(UC_MIPS_REG_V0, 0); return   # slot still held
            at = ring + 0x24 + 8 * n + 0x800 * k
            m.mem_write(P(at), r['sectors'].pop(0)); m.mem_write(P(header), struct.pack('<H', 3)); r['slot'] += 1
            m.reg_write(UC_MIPS_REG_V0, at)
        S[0x80028b14] = ring_sector
        def lzss(m):
            # 80032eb4(source, destination): the game's LZSS (u32 output size, then groups of a flag byte, LSB first: 1 = a
            # back reference of two bytes, offset lo | (hi & 15) << 8 and length (hi >> 4) + 3; 0 = a literal). As the
            # routine does, the end is tested only between groups and references may reach before the destination.
            src, dst = self.a(0), self.a(1); n = self.w32(src)
            data = bytes(m.mem_read(P(src + 4), n * 9 // 8 + 64)); prefix = 0x1000
            out = bytearray(m.mem_read(P(dst - prefix), prefix + n + 160)); at = prefix; p = 0   # memory as it is (offset 0 reads it)
            while at - prefix < n:
                flags = data[p]; p += 1
                for bit in range(8):
                    if flags >> bit & 1:
                        lo, hi = data[p], data[p + 1]; p += 2; back = lo | (hi & 15) << 8
                        for k in range((hi >> 4) + 3): out[at] = out[at - back]; at += 1
                    else: out[at] = data[p]; p += 1; at += 1
            m.mem_write(P(dst), bytes(out[prefix:at])); m.reg_write(UC_MIPS_REG_V0, dst)
        S[0x80032eb4] = lzss
        # 8003bca0: the sound driver's SPU transfer queue (kinds 1..4 from 8003bc10.., the DMA interrupt drains it and clears
        # 8005957c bit 0x10, which 8003bdfc waits on): the transfer is dropped (the SPU is not modelled; nothing drawn reads it).
        S[0x8003bca0] = ret()
        def batch(m):
            # 80029afc(list, ..): reads each (u16 file, u32 destination) of the list (8 bytes each, file 0 ends it) in the
            # current directory; 800286cc (busy) then answers 0.
            at = self.a(0)
            while True:
                number = struct.unpack('<H', m.mem_read(P(at), 2))[0]
                if number == 0: break
                self.write_file(m, self.w32(at + 4), self.file(self.base + number)); at += 8
            m.reg_write(UC_MIPS_REG_V0, 0)
        S[0x80029afc] = batch; S[0x800286cc] = ret(0)
        S[0x80028470] = setdir; S[0x800288ec] = fsize; S[0x800295d8] = read; S[0x80028a60] = ret(); S[0x80028530] = ret(1)
        S[0x80044ad8] = self.clear_ot; S[0x80044b70] = self.clear_ot_r; S[0x80044bd0] = self.draw_ot
        S[0x80044894] = self.load_image; S[0x800448f8] = self.store_image; S[0x8004495c] = self.move_image; S[0x80044764] = self.clear_image
        S[0x80044c44] = self.put_draw_env
        for a in (0x800445d0, 0x80044e9c, 0x80044534): S[a] = ret()
        self.vblank = 0
        def vsync(m):
            # VSync 8004b54c: the vertical-blank count (-1 reads it); every call lets one more blank pass.
            self.vblank += 1; m.reg_write(UC_MIPS_REG_V0, self.vblank)
        S[0x8004b54c] = vsync
        # Field frames: each call of the field frame 8007554c (its scripts 800739c0 -> 8008110c -> 800a2030, its draw) is one,
        # the port's DiscFieldView.Tick; the field mode's start runs 0x20 of them (80079160..800791dc) before the main
        # loop's (800782dc). The frame drawn by field frame k is field frame k. --dump renders the field frames it names.
        self.passes = 0; self.dumps = set(dumps); self.out = out; self.dumped = {}; self.draw_frames = bool(dumps); self.feedback = False
        self.site = 0
        def field_frame(m): self.passes += 1; self.site = m.reg_read(UC_MIPS_REG_RA) - 8
        self.watch = {0x8007554c: field_frame}
        for a in (0x800404d4, 0x800404e4): S[a] = ret(1)   # EnterCriticalSection / ExitCriticalSection (syscalls)
        self.code_words = {}
        for begin, data in ((load, exe[2048:2048 + size]), (OVERLAY, self.overlay), (MECHA, self.mecha)):
            for at in range(0, len(data) - 3, 4):
                w = struct.unpack_from('<I', data, at)[0]
                # Code only: the executable's text up to its data (8004d000) and the overlay up to its opcode table (800ae2a0).
                if not (0x80011000 <= begin + at < 0x8004d000 or 0x8006fb00 <= begin + at < 0x800ae2a0 or begin == MECHA): continue
                if w >> 26 in (0x12, 0x32, 0x3a) and (w >> 26 != 0x12 or (w >> 25 & 1) or (w >> 21 & 31) in (0, 2, 4, 6)):
                    self.code_words[begin + at] = w
        S[0x8004b4ac] = ret()   # interrupt and root-counter set-up through the BIOS tables (b0:56): nothing to model
        # The COP2 words become nops in memory; the model runs each at its own address or, in a delay slot, at its branch.
        self.gte.ops = dict(self.code_words)
        for address in self.code_words:
            if address < MECHA: c.mem_write(P(address), bytes(4))
        # One code hook per modelled address (unicorn calls back only on those instructions).
        def bios(m): m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))
        for at in self.bios_calls: self.watch[at] = bios
        for address in sorted(set(self.code_words) | {a - 4 for a in self.code_words} | set(self.stubs) | set(self.watch) | {0x800273c4}):
            c.hook_add(UC_HOOK_CODE, self.code, begin=address, end=address)
        c.hook_add(UC_HOOK_MEM_UNMAPPED, self.unmapped)
        from unicorn import UC_HOOK_MEM_WRITE
        self.distance_writes = []
        def distance(uc, access, address, size, value, data):
            self.distance_writes.append((len(self.frames), '%08x' % uc.reg_read(UC_MIPS_REG_PC), value))
        c.hook_add(UC_HOOK_MEM_WRITE, distance, begin=P(0x800af9f8), end=P(0x800af9fb))
        # Use one native heap for allocation and retirement. Field changes call 8003218c(tag); a Python allocation map
        # cannot supply the native block chain that routine walks (GP+1b0). Keep its locks, tags and headers native too.
        self.call(0x80031a68, HEAP0, HEAP1)

    def record_start(self):
        # --field / --entry: the save record's field (+0x231a) and variable 2 (+0x2320, the entrance) the mode starts in.
        if self.field is not None: self.cpu.mem_write(P(SAVE + 0x231a), struct.pack('<H', self.field))
        if self.entry is not None: self.cpu.mem_write(P(SAVE + 0x2320), struct.pack('<H', self.entry))

    def call(self, address, *arguments):
        c = self.cpu
        for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), arguments): c.reg_write(register, value & 0xffffffff)
        c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, RET); c.emu_start(address, RET, count=50_000_000)
        if c.reg_read(UC_MIPS_REG_PC) != RET: raise RuntimeError('%08x did not return (pc %08x)' % (address, c.reg_read(UC_MIPS_REG_PC)))
        return c.reg_read(UC_MIPS_REG_V0)

    def boot_state(self):
        """What the boot leaves for the field mode that the field's text reads: the dialogue font and the system text
        (80033558 / 800335f4 with kernel directory 1 files 4 and 5, locked mode-1 allocations at the heap's top),
        New Game's record (8001b970: the kernel record into 8006d634 with the names as font codes, 80033b34) and New Game's
        window colour (800594d4 = 88 76 54, 8001bb74)."""
        c = self.cpu
        # Boot 80019660 -> 80028230 -> 800282ec sets mode a0 through this original helper; stream setup retains it.
        self.call(0x8002a428, 0xa0)
        # 80019638 starts below the later overlay. Compressed temporary files come from the bottom; 80032e88(file,1)
        # unpacks to the top and the initializers lock those blocks. A mode-0 unpack would incorrectly put retained text
        # inside the field's later packet allocations and turn native heap-alias probes into false text mutations.
        self.call(0x80031a68, OVERLAY, HEAP1)
        self.call(0x80028470, 0, 1)
        for number, routine in ((6, 0x80033558), (7, 0x800335f4)):
            size = self.call(0x80028738, number)
            packed = self.call(0x80031bdc, size, 0)
            self.call(0x800295d8, number, packed, 0, 0)
            self.call(0x800324b8, 0x31)
            at = self.call(0x80032e88, packed, 1)
            self.call(routine, at)
            self.call(0x800320e8, packed)
        self.call(0x8001b970); self.record_start()
        c.mem_write(P(0x800594d4), bytes([0x88, 0x76, 0x54]))
        # 80019acc: retire unlocked boot blocks above the future BSS, read the overlay, clear BSS, then lower the free
        # heap to BSS end+4 and reset tags. Retained font/system blocks survive both original 31b10 calls.
        self.call(0x80031b10, BSS[1] + 0x800)
        c.mem_write(P(OVERLAY), self.overlay)
        c.mem_write(P(BSS[0]), bytes(BSS[1] - BSS[0]))
        for address in self.code_words:
            if OVERLAY <= address < OVERLAY + len(self.overlay): c.mem_write(P(address), bytes(4))
        self.call(0x80031b10, BSS[1] + 4)
        self.call(0x80031a30)

    def a(self, i): return self.cpu.reg_read((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)[i])
    def w32(self, a): return struct.unpack('<I', self.cpu.mem_read(P(a), 4))[0]
    def write_file(self, m, at, data):
        """A read's bytes into memory; when they are the mecha module at its place, its COP2 words become nops again."""
        m.mem_write(P(at), data)
        if at <= MECHA < at + len(data) and data[MECHA - at:MECHA - at + len(self.mecha)] == self.mecha:
            for w in range(MECHA, MECHA + len(self.mecha), 4):
                if w in self.code_words: m.mem_write(P(w), bytes(4))
    def file(self, i):
        with XenogearsDisc(self.image) as d: return d.file(i)
    def pad_sample(self, m):
        """One sampled pad record per drawn frame, then an empty queue (80035cdc).

        8007470c clears the field's held word before 80074738 drains this queue. The reader takes held from 80059570,
        pressed from 8005948c and repeat from 800594a4 (80074748..800747d8). Writing 800afe9c at DrawOTag loses input.
        Port 2 stays idle. Repeat follows 800359d4..80035a5c: a new press resets the 32-sample delay, then the held word
        repeats on every fourth modelled vertical blank. This uses the oracle's existing VSync clock, not wall time.
        """
        frame = len(self.frames)
        if frame == self.pad_frame:
            m.reg_write(UC_MIPS_REG_V0, 0); return
        held = 0
        for word, at in self.pads:
            if at == frame: held = word & 0xffff
        pressed = held & ~self.pad_held
        self.pad_frame, self.pad_held = frame, held
        if pressed: self.pad_repeat_delay = 0
        repeated = held
        if self.pad_repeat_delay < 0x20:
            self.pad_repeat_delay += 1; repeated = pressed
        elif self.vblank & 3: repeated = pressed
        for at, value in ((0x80059570, held), (0x80059574, 0), (0x8005948c, pressed),
                          (0x80059490, 0), (0x800594a4, repeated), (0x800594a8, 0)):
            m.mem_write(P(at), struct.pack('<H', value))
        m.reg_write(UC_MIPS_REG_V0, 1)
    def unmapped(self, uc, access, address, size, value, data):
        uc.mem_map(address & ~0xfff, 0x1000); return True

    def code(self, m, address, size, user):
        if address in self.code_words or address + 4 in self.code_words: self.gte.step(m, address)
        if address in self.watch: self.watch[address](m)
        f = self.stubs.get(address)
        if f is None:
            if address == 0x800273c4: self.panorama_call(m)
            return
        f(m); m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))

    def panorama_call(self, m):
        block, eye, target = self.a(0), self.a(1), self.a(2)
        e = struct.unpack('<3h', m.mem_read(P(eye), 6)); t = struct.unpack('<3h', m.mem_read(P(target), 6))
        words = {f'+{o:x}': s16(struct.unpack('<H', m.mem_read(P(block + o), 2))[0]) for o in (0x328, 0x32c, 0x330, 0x334, 0x336, 0x338, 0x33a, 0x33e, 0x340, 0x344, 0x346, 0x348)}
        self.panorama.append(dict(frame=len(self.frames), eye=e, target=t, block=words, H=self.gte.model.c[26] & 0xffff, ofx=s32(self.gte.model.c[24]) / 65536, ofy=s32(self.gte.model.c[25]) / 65536))

    def clear_ot(self, m):
        ot, n = self.a(0), self.a(1)
        for i in range(n): m.mem_write(P(ot + 4 * i), struct.pack('<I', 0x00ffffff if i == 0 else (ot + 4 * (i - 1)) & 0xffffff))
    def clear_ot_r(self, m):
        ot, n = self.a(0), self.a(1)
        for i in range(n): m.mem_write(P(ot + 4 * i), struct.pack('<I', 0x00ffffff if i == n - 1 else (ot + 4 * (i + 1)) & 0xffffff))
    def rect(self): return struct.unpack('<4h', self.cpu.mem_read(P(self.a(0)), 8))
    def load_image(self, m):
        x, y, w, h = self.rect(); self.vram_calls.append(('load', x, y, w, h, len(self.frames), '%08x' % m.reg_read(UC_MIPS_REG_RA))); data = m.mem_read(P(self.a(1)), w * h * 2)
        for r in range(h):
            if 0 <= y + r < 512: self.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2] = data[r * w * 2:(r + 1) * w * 2]
    def store_image(self, m):
        x, y, w, h = self.rect(); out = bytearray()
        for r in range(h): out += self.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2]
        m.mem_write(P(self.a(1)), bytes(out))
    def clear_image(self, m):
        x, y, w, h = self.rect(); self.vram_calls.append(('clear', x, y, w, h, len(self.frames))); r, g, b = self.a(1) & 0xff, self.a(2) & 0xff, self.a(3) & 0xff
        word = struct.pack('<H', (r >> 3) | (g >> 3) << 5 | (b >> 3) << 10)
        for row in range(h):
            if 0 <= y + row < 512: self.vram[((y + row) * 1024 + x) * 2:((y + row) * 1024 + x + w) * 2] = word * w
    def move_image(self, m):
        x, y, w, h = self.rect(); self.vram_calls.append(('move', x, y, w, h, self.a(1), self.a(2), len(self.frames))); dx, dy = self.a(1), self.a(2)
        rows = [bytes(self.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2]) for r in range(h)]
        for r, row in enumerate(rows): self.vram[((dy + r) * 1024 + dx) * 2:((dy + r) * 1024 + dx + w) * 2] = row
    def put_draw_env(self, m):
        # DRAWENV: clip RECT (x, y, w, h), offset (ofs[2]), texture window, tpage, dtd, dfe, isbg, r0 g0 b0.
        raw = bytes(m.mem_read(P(self.a(0)), 0x18)); x, y, w, h, ox, oy = struct.unpack_from('<6h', raw)
        self.drawenv = dict(clip=[x, y, w, h], offset=[ox, oy], isbg=raw[0x13] if len(raw) > 0x13 else 0, background=list(raw[0x14:0x17]))
    def texture_stream(self):
        """The field's companion texture stream (directory 4 entry 183 + 2 * field), which the CD read callback 8002bbd8 /
        8002bfc0 writes into VRAM sector by sector while the field loads (records 0x1200/0x1201: x, y, origin, width,
        rows per transfer; 2048-byte aligned): written here at once before the first frame."""
        field = struct.unpack('<H', self.cpu.mem_read(P(SAVE + 0x231a), 2))[0] & 0x3fff
        data = self.file(self.dirs[4] + 183 + 2 * field); at = 0
        while at + 28 <= len(data):
            kind, x, y, mx, my, width, height = struct.unpack_from('<H2x6H', data, at); chunks = struct.unpack_from('<H', data, at + 18)[0]
            if width == 0 or height == 0: break
            if kind not in (0x1200, 0x1201): raise RuntimeError('texture stream record %x' % kind)
            heights = struct.unpack_from('<%dH' % chunks, data, at + 28); at += (28 + chunks * 2 + 2047) & ~2047
            for rows in heights:
                for r in range(rows):
                    row = (y + my + r) * 1024 + x + mx
                    self.vram[row * 2:(row + width) * 2] = data[at + r * width * 2:at + (r + 1) * width * 2]
                y += rows; at += (width * rows * 2 + 2047) & ~2047
        self.streamed = True

    def draw_ot(self, m):
        if not getattr(self, 'streamed', False): self.texture_stream()
        p = self.a(0); prims = []; guard = 0
        while True:
            tag = self.w32(p); n = tag >> 24
            if n: prims.append(bytes(m.mem_read(P(p + 4), n * 4)))
            nxt = tag & 0xffffff
            if nxt == 0xffffff: break
            p = 0x80000000 | nxt; guard += 1
            if guard > 200000: raise RuntimeError('ot loop')
        self.frames.append(dict(prims=prims, drawenv=self.drawenv, screen=dict(H=self.gte.model.c[26] & 0xffff, ofx=s32(self.gte.model.c[24]) / 65536, ofy=s32(self.gte.model.c[25]) / 65536),
                                camera=dict(eye=[s32(self.w32(0x800af880 + 4 * i)) for i in range(3)], target=[s32(self.w32(0x800af890 + 4 * i)) for i in range(3)], distance=s32(self.w32(0x800af9f8)))))
        frame = self.frames[-1]; frame['pass'] = self.passes; frame['site'] = '%08x' % self.site
        # Every frame is drawn into VRAM as the GPU draws it: a frame that samples the frame buffer (the screen picture,
        # the distortion) sees the frames before it.
        from retail_frame_raster import Gpu
        env = frame['drawenv'] or dict(clip=[0, 0, 320, 224], offset=[0, 0])
        # (Drawing costs seconds a frame in Python: frames are drawn from two before the first dump, and every frame once one
        # samples the frame buffer area x < 320 with a texture page.)
        def page(p):   # a textured polygon's tpage (word 4, or word 5 when shaded), else None
            if len(p) < 24 or (p[3] & 0xe4) != 0x24: return None
            at = 22 if p[3] & 0x10 else 18
            return p[at] | p[at + 1] << 8
        if self.draw_frames and not self.feedback and any((t := page(p)) is not None and (t & 0xf) * 64 < 320 for p in frame['prims']):
            self.feedback = True
        draw = self.draw_frames and (self.feedback or self.passes >= min(self.dumps) - 2)
        drawn = Gpu(self.vram, env['clip'], env['offset'], into_vram=True).run(frame['prims']) if draw else None
        if self.passes in self.dumps and self.passes not in self.dumped:
            name = self.out / ('retail-f%04d' % self.passes)
            drawn.save(str(name) + '.png')
            json.dump(dict(frame=self.passes, drawenv=frame['drawenv'], screen=frame['screen'], camera=frame['camera'], prims=[p.hex() for p in frame['prims']]), open(str(name) + '.json', 'w'))
            self.dumped[self.passes] = len(self.frames)
            print('RETAIL_FIELD_DUMP frame=%d drawn=%d prims=%d screen=%s camera=%s clip=%s' % (self.passes, len(self.frames), len(frame['prims']), frame['screen'], frame['camera'], env), flush=True)
            if self.dumps and self.passes >= max(self.dumps): m.emu_stop(); self.frames_wanted = len(self.frames)
        if len(self.frames) >= self.frames_wanted: m.emu_stop()

    def run(self):
        c = self.cpu; c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, RET)
        # The boot's sound start (80019668 -> 80037b88 -> 80037bd4) gives the sound driver its memory pool: 80038ec0(80065b0c,
        # 0x6300) sets the pool head 80059410 and end 800595e4; the field's sound allocations (80038f18) come from it.
        c.reg_write(UC_MIPS_REG_A0, 0x80065b0c); c.reg_write(UC_MIPS_REG_A1, 0x6300); c.emu_start(0x80038ec0, RET, count=1000)
        self.boot_state()
        c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, RET)
        pc = ENTRY; chunks = 0
        while len(self.frames) < self.frames_wanted:
            before = len(self.frames)
            try: c.emu_start(pc, RET, count=5_000_000)
            except Exception as e:
                sp = c.reg_read(UC_MIPS_REG_SP); stack = struct.unpack('<256I', c.mem_read(P(sp), 1024))
                calls = [w - 8 for w in stack if 0x80010000 <= w < 0x800c4000 and w & 3 == 0 and (self.w32(w - 8) >> 26) == 3]
                raise SystemExit('stopped: %s at %08x ra %08x after %d frames; stack %s' % (e, c.reg_read(UC_MIPS_REG_PC), c.reg_read(UC_MIPS_REG_RA), len(self.frames), ' '.join('%08x' % w for w in calls[:16])))
            pc = c.reg_read(UC_MIPS_REG_PC); chunks += 1
            if pc == RET: raise SystemExit('the field mode returned after %d frames' % len(self.frames))
            if len(self.frames) == before:
                sp = c.reg_read(UC_MIPS_REG_SP); stack = struct.unpack('<128I', c.mem_read(P(sp), 512))
                calls = [w for w in stack if 0x80010000 <= w < 0x800c4000 and w & 3 == 0 and (self.w32(w - 8) >> 26) == 3]
                print('STALL? pc %08x ra %08x frames %d chunk %d stack %s' % (pc, c.reg_read(UC_MIPS_REG_RA), len(self.frames), chunks, ' '.join('%08x' % (w - 8) for w in calls[:12])), flush=True)
                if chunks > 3: raise SystemExit('no frame')


def main():
    image, out = sys.argv[1], Path(sys.argv[2]); out.mkdir(parents=True, exist_ok=True)
    frames = 60; pads = []; field = entry = None; dumps = []
    for arg in sys.argv[3:]:
        if arg.startswith('--field='): field = int(arg[8:])
        if arg.startswith('--entry='): entry = int(arg[8:])
        if arg.startswith('--dump='): dumps = [int(v) for v in arg[7:].split(',')]; frames = 4 * max(dumps) + 400
        if arg.startswith('--frames='): frames = int(arg[9:])
        if arg.startswith('--pad='): pads = [(int(p.split('@')[0], 16), int(p.split('@')[1])) for p in arg[6:].split(',')]
    f = Field(image, frames, pads, field, entry, dumps, out); f.run()
    last = f.frames[-1]
    for back in range(1, 5):
        if len(f.frames) > back:
            other = f.frames[-1 - back]
            print('RETAIL_FIELD_LIST -%d prims=%d codes=%s drawenv=%s' % (back, len(other['prims']), ' '.join('%02x' % (p[3] if len(p) > 3 else 0) for p in other['prims'][:40]), other['drawenv']))
    (out / 'vram.bin').write_bytes(bytes(f.vram))
    with open(out / 'frames.log', 'w') as log:
        for i, fr in enumerate(f.frames): log.write('%d field_frame=%s site=%s eye=%s target=%s prims=%d\n' % (i + 1, fr.get('pass'), fr.get('site'), fr['camera']['eye'], fr['camera']['target'], len(fr['prims'])))
    json.dump(dict(frames=len(f.frames), last=dict(drawenv=last['drawenv'], screen=last['screen'], camera=last['camera'], prims=[p.hex() for p in last['prims']]), panorama=f.panorama[-3:]), open(out / 'frame.json', 'w'), indent=1)
    print('RETAIL_FIELD_FRAME frames=%d prims=%d screen=%s camera=%s drawenv=%s' % (len(f.frames), len(last['prims']), last['screen'], last['camera'], last['drawenv']))
    if f.panorama: print('RETAIL_FIELD_PANORAMA', f.panorama[-1])
    print('RETAIL_FIELD_DISTANCE_WRITES', f.distance_writes[:8])
    actors = f.w32(0x800afb10); entities = f.w32(0x800b0078)
    print('RETAIL_FIELD_ACTOR0 record=%08x entity=%08x' % (actors, entities))
    if actors: print(' actor', bytes(f.cpu.mem_read(P(actors), 0x5c)).hex()); print(' sprite', bytes(f.cpu.mem_read(P(f.w32(actors + 4)), 0xc0)).hex())
    if entities: print(' entity', bytes(f.cpu.mem_read(P(entities), 0x140)).hex())
    from retail_frame_raster import Gpu
    env = last['drawenv'] or dict(clip=[0, 0, 320, 224], offset=[0, 0])
    Gpu(f.vram, env['clip'], env['offset']).run(last['prims']).save(out / 'frame.png')
    print('RETAIL_FIELD_RENDER', out / 'frame.png')


if __name__ == '__main__': main()
