"""Whole-frame retail oracle for a field: the field mode (game mode 1, 8001808c entry 1: 80077e88 in the field overlay,
disc file 36 at 8006faf0) runs from its start under unicorn, as 80019acc starts it (the mode's bss 800af5e4..800c426c
cleared), over the save record (kernel directory 16 file 1 at 8006d634: +0x231a the field, +0x2320 variable 2). The
field's own code runs (its loader, its scripts, its camera, its draw); only hardware and the disc are modelled:
  - CD: 80028470 (directory), 800288ec (size), 800295d8 (read), 80028a60 (wait): file n of directory d is disc file
    dirs[d]-2+n (as tests/validate_menu_draw_retail.py); 80028530 (the disc number) returns 1;
  - GPU: ClearOTag 80044ad8, ClearOTagR 80044b70, DrawOTag 80044bd0 (the order table walked and recorded), LoadImage
    80044894, StoreImage 800448f8, ClearImage 80044764 and MoveImage 8004495c (into a 1024x512 VRAM), DrawSync, VSync,
    PutDrawEnv, PutDispEnv, SetDispMask return; the drawing environment PutDrawEnv receives (its clip and offset) is kept;
  - the GTE (COP2) through tests/fieldvm/psx_gte_full.py, on every COP2 instruction of the executable and the overlay;
  - the heap 80031bdc / 800320e8 (a bump heap), the pad (no buttons), sound (the driver's entry points return).
The run stops after --frames frames (calls of DrawOTag). It writes the last frame's packets (DrawOTag order), the
drawing environment, the camera words (800af880 eye, 800af890 target, 800af9f8 the projection distance), the GTE
screen (H, OFX, OFY at each draw), the background block's panorama call (800273c4: its eye, target and the horizon it
projects), the field's actors' drawn positions and the VRAM, and renders the frame (tests/fieldvm/retail_frame_raster.py).

The texture stream the CD callback 8002bbd8 writes while the field loads is written at once before the first frame; the
heap walk 80031ff8 and the interrupt set-up 8004b4ac return. Also printed: the writes of 800af9f8 (with their PC), the
previous order tables, and actor 0's records (+0x58 object flags, entity +0 / +4).

usage: retail_field_frame.py disc1.bin OUTDIR [--frames=N] [--pad=HEX@FRAME,...]
"""
import json, struct, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import *
from psx_gte_full import Gte, s16, s32

P = lambda a: a & 0x1fffffff
OVERLAY, SAVE, HEAP0, HEAP1 = 0x8006faf0, 0x8006d634, 0x80100000, 0x801c0000
BSS = (0x800af5e4, 0x800c426c)
ENTRY = 0x80077e88
RET = 0x801ff000


class Field:
    def __init__(self, image, frames, pads):
        with XenogearsDisc(image) as d:
            exe = d.executable(); self.overlay = unpack(d.file(36)); kernel = d.file(d.dirs[16] + 1)
            self.dirs = d.dirs; self.image = image
        self.frames_wanted = frames; self.pads = pads
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        c.mem_map(0, 0x200000); c.mem_map(0x1f800000, 0x10000)
        load, size = struct.unpack_from('<II', exe, 24)
        c.mem_write(P(load), exe[2048:2048 + size]); c.reg_write(UC_MIPS_REG_GP, struct.unpack_from('<I', exe, 0x14)[0])
        c.mem_write(P(OVERLAY), self.overlay)
        c.mem_write(P(BSS[0]), bytes(BSS[1] - BSS[0]))
        c.mem_write(P(SAVE), kernel[:0x2400])
        for bios in (0xa0, 0xb0, 0xc0): c.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        self.vram = bytearray(1024 * 512 * 2); self.heap = HEAP0; self.base = 0
        self.frames = []; self.drawenv = None; self.screens = []; self.panorama = []; self.count = 0
        self.gte = Gte(); self.stubs = {}; self.vram_calls = []
        S = self.stubs
        def ret(v=0):
            def f(m): m.reg_write(UC_MIPS_REG_V0, v & 0xffffffff)
            return f
        S[0x80031bdc] = self.malloc; S[0x800320e8] = ret(); S[0x80031ff8] = ret()   # the heap walk (a bump heap here)
        def setdir(m): self.base = self.dirs[self.a(0) + self.a(1)] - 2; m.reg_write(UC_MIPS_REG_V0, self.base)
        def fsize(m): m.reg_write(UC_MIPS_REG_V0, (len(self.file(self.base + self.a(0))) + 3) & ~3)
        def read(m): m.mem_write(P(self.a(1)), self.file(self.base + self.a(0))); m.reg_write(UC_MIPS_REG_V0, 0)
        def batch(m):
            # 80029afc(list, ..): reads each (u16 file, u32 destination) of the list (8 bytes each, file 0 ends it) in the
            # current directory; 800286cc (busy) then answers 0.
            at = self.a(0)
            while True:
                number = struct.unpack('<H', m.mem_read(P(at), 2))[0]
                if number == 0: break
                m.mem_write(P(self.w32(at + 4)), self.file(self.base + number)); at += 8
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
        for a in (0x800404d4, 0x800404e4): S[a] = ret(1)   # EnterCriticalSection / ExitCriticalSection (syscalls)
        self.code_words = {}
        for begin, data in ((load, exe[2048:2048 + size]), (OVERLAY, self.overlay)):
            for at in range(0, len(data) - 3, 4):
                w = struct.unpack_from('<I', data, at)[0]
                # Code only: the executable's text up to its data (8004d000) and the overlay up to its opcode table (800ae2a0).
                if not (0x80011000 <= begin + at < 0x8004d000 or 0x8006fb00 <= begin + at < 0x800ae2a0): continue
                if w >> 26 in (0x12, 0x32, 0x3a) and (w >> 26 != 0x12 or (w >> 25 & 1) or (w >> 21 & 31) in (0, 2, 4, 6)):
                    self.code_words[begin + at] = w
        S[0x8004b4ac] = ret()   # interrupt and root-counter set-up through the BIOS tables (b0:56): nothing to model
        # One code hook per modelled address (unicorn calls back only on those instructions).
        for address in list(self.code_words) + list(self.stubs) + [0x800273c4]:
            c.hook_add(UC_HOOK_CODE, self.code, begin=address, end=address)
        c.hook_add(UC_HOOK_MEM_UNMAPPED, self.unmapped)
        from unicorn import UC_HOOK_MEM_WRITE
        self.distance_writes = []
        def distance(uc, access, address, size, value, data):
            self.distance_writes.append((len(self.frames), '%08x' % uc.reg_read(UC_MIPS_REG_PC), value))
        c.hook_add(UC_HOOK_MEM_WRITE, distance, begin=P(0x800af9f8), end=P(0x800af9fb))

    def a(self, i): return self.cpu.reg_read((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)[i])
    def w32(self, a): return struct.unpack('<I', self.cpu.mem_read(P(a), 4))[0]
    def file(self, i):
        with XenogearsDisc(self.image) as d: return d.file(i)
    def malloc(self, m):
        n = (self.a(0) + 15) & ~15
        if self.heap + n > HEAP1: raise RuntimeError('heap')
        p = self.heap; self.heap += n; m.mem_write(P(p), bytes(n)); m.reg_write(UC_MIPS_REG_V0, p)
    def unmapped(self, uc, access, address, size, value, data):
        uc.mem_map(address & ~0xfff, 0x1000); return True

    def code(self, m, address, size, user):
        w = self.code_words.get(address)
        if w is not None:
            self.cop2(m, address, w); return
        f = self.stubs.get(address)
        if f is None:
            if address == 0x800273c4: self.panorama_call(m)
            return
        f(m); m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))

    def cop2(self, m, address, word):
        gte = self.gte; op = word >> 26; rt = UC_MIPS_REG_0 + (word >> 16 & 31); rd = word >> 11 & 31
        if op == 0x12:
            if word >> 25 & 1: gte.command(word)
            else:
                kind = word >> 21 & 31
                if kind == 0: m.reg_write(rt, gte.read_data(rd))
                elif kind == 2: m.reg_write(rt, gte.read_control(rd))
                elif kind == 4: gte.write_data(rd, m.reg_read(rt))
                elif kind == 6: gte.write_control(rd, m.reg_read(rt))
        else:
            at = (m.reg_read(UC_MIPS_REG_0 + (word >> 21 & 31)) + s16(word)) & 0xffffffff
            r = word >> 16 & 31
            if op == 0x32: gte.write_data(r, self.w32(at))
            else: m.mem_write(P(at), struct.pack('<I', gte.read_data(r)))
        m.reg_write(UC_MIPS_REG_PC, address + 4)

    def panorama_call(self, m):
        block, eye, target = self.a(0), self.a(1), self.a(2)
        e = struct.unpack('<3h', m.mem_read(P(eye), 6)); t = struct.unpack('<3h', m.mem_read(P(target), 6))
        words = {f'+{o:x}': s16(struct.unpack('<H', m.mem_read(P(block + o), 2))[0]) for o in (0x328, 0x32c, 0x330, 0x334, 0x336, 0x338, 0x33a, 0x33e, 0x340, 0x344, 0x346, 0x348)}
        self.panorama.append(dict(frame=len(self.frames), eye=e, target=t, block=words, H=self.gte.c[26] & 0xffff, ofx=s32(self.gte.c[24]) / 65536, ofy=s32(self.gte.c[25]) / 65536))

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
        self.frames.append(dict(prims=prims, drawenv=self.drawenv, screen=dict(H=self.gte.c[26] & 0xffff, ofx=s32(self.gte.c[24]) / 65536, ofy=s32(self.gte.c[25]) / 65536),
                                camera=dict(eye=[s32(self.w32(0x800af880 + 4 * i)) for i in range(3)], target=[s32(self.w32(0x800af890 + 4 * i)) for i in range(3)], distance=s32(self.w32(0x800af9f8)))))
        pad = 0
        for word, at in self.pads:
            if at == len(self.frames): pad = word
        m.mem_write(P(0x800afe9c), struct.pack('<H', pad))
        if len(self.frames) >= self.frames_wanted: m.emu_stop()

    def run(self):
        c = self.cpu; c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, RET)
        pc = ENTRY; chunks = 0
        while len(self.frames) < self.frames_wanted:
            before = len(self.frames)
            try: c.emu_start(pc, RET, count=5_000_000)
            except Exception as e: raise SystemExit('stopped: %s at %08x ra %08x after %d frames' % (e, c.reg_read(UC_MIPS_REG_PC), c.reg_read(UC_MIPS_REG_RA), len(self.frames)))
            pc = c.reg_read(UC_MIPS_REG_PC); chunks += 1
            if pc == RET: raise SystemExit('the field mode returned after %d frames' % len(self.frames))
            if len(self.frames) == before:
                sp = c.reg_read(UC_MIPS_REG_SP); stack = struct.unpack('<128I', c.mem_read(P(sp), 512))
                calls = [w for w in stack if 0x80010000 <= w < 0x800c4000 and w & 3 == 0 and (self.w32(w - 8) >> 26) == 3]
                print('STALL? pc %08x ra %08x frames %d chunk %d stack %s' % (pc, c.reg_read(UC_MIPS_REG_RA), len(self.frames), chunks, ' '.join('%08x' % (w - 8) for w in calls[:12])), flush=True)
                if chunks > 3: raise SystemExit('no frame')


def main():
    image, out = sys.argv[1], Path(sys.argv[2]); out.mkdir(parents=True, exist_ok=True)
    frames = 60; pads = []
    for arg in sys.argv[3:]:
        if arg.startswith('--frames='): frames = int(arg[9:])
        if arg.startswith('--pad='): pads = [(int(p.split('@')[0], 16), int(p.split('@')[1])) for p in arg[6:].split(',')]
    f = Field(image, frames, pads); f.run()
    last = f.frames[-1]
    for back in range(1, 5):
        if len(f.frames) > back:
            other = f.frames[-1 - back]
            print('RETAIL_FIELD_LIST -%d prims=%d codes=%s drawenv=%s' % (back, len(other['prims']), ' '.join('%02x' % (p[3] if len(p) > 3 else 0) for p in other['prims'][:40]), other['drawenv']))
    (out / 'vram.bin').write_bytes(bytes(f.vram))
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
