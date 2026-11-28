# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field's dialogue window drawing: the field overlay's window table set-up (8007decc, which builds every
record's packets through 8007ee0c), the opener's record part (8007f8dc) for real field text, then frame by frame the windows'
frame 800805f4 + 8008004c, which runs the text renderer 80034888 (glyphs by 80034ffc, strips by LoadImage), the drawer
8007e1c0 and links everything into one order-table entry. Each frame's linked packets (in the GPU's order) and strip loads
are recorded, with the VRAM words every textured packet samples. The C# check (`FieldVmTests window-draw`) runs the same
scenario through FieldDialogueWindows.Open/Frame and FieldWindowPackets and compares packets, loads and texels.

Everything is retail code except what touches hardware or other modules:
  - LoadImage 80044894 writes a modelled 1024x512 VRAM; the allocator 80031bdc is a zeroing bump heap, free 800320e8 returns;
  - New Game's kernel record (8001b970: the name slots 8006d634 the 0f 05 controls read);
  - the boot's font set-up (80033558 / 800335f4 with kernel directory 1 files 4 and 5), the field load's text palette
    (80033698(0x100, 0xf0) as 800775a4), New Game's window colour (800594d4 = 88 76 54 as 8001bb74);
  - the shared field TIMs are loaded at the overlay's placements (800adc44, as 800776fc..80077754 through 80070340, run for
    real) and a portrait's two pictures through 80070340 at the rows of 800aeae4 (as 8009c1fc / 8009c258);
  - 8007f814 (the anchor's screen point, mode 0) returns the point the runtime logged; 800a3018 (a variable read) returns
    the runtime's number registers; the window is allocated by 800807b4 and its bit set in 800b2174 (8009ccf8).

usage: retail_window_draw.py disc1.bin scenarios.json out.json
scenario: {"name", "field", "frames", "confirm": [frame, ...], "dump": [frame, ...], "opens": [{"frame", "x", "y", "message",
"width", "height", "owner", "anchor", "mode", "facing", "flags", "point": [x, y], "portrait", "flags12c", "numbers": [4],
"transition", "record" (optional: +0x3f4 as 8009c5a8 set it)}], "choices": [{"frame", "window", "lines"}], "closes": [{"frame", "window"}],
"pad": [[frame, pressed 800c2694, repeat 800c3900], ...]}
"""
import json, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC

sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox, ACTORS, ENTITIES
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

RETURN, HEAP, OT, BLOCK, FILES = 0x80001000, 0x80150000, 0x8017f000, 0x80120000, 0x80100000
OVERLAY = 0x8006faf0


class Oracle:
    def __init__(self, image):
        self.box = box = Sandbox(image); self.cpu = cpu = box.cpu; self.image = image
        with XenogearsDisc(image) as disc:
            self.font, self.system = unpack(disc.file(disc.dirs[1] + 4)), unpack(disc.file(disc.dirs[1] + 5))
            self.shared = disc.file(disc.dirs[4] + 0xa5); self.dirs = disc.dirs
            kernel = (disc.file(disc.dirs[16] + 1) + bytes(0x2400))[:0x2400]
        self.vram = bytearray(1024 * 512 * 2); self.loads = []; self.heap = HEAP; self.point = (0, 0); self.numbers = [0] * 4
        self.stub(0x80044894, self.load_image); self.stub(0x80031bdc, self.malloc); self.stub(0x800320e8, lambda u: None)
        self.stub(0x8007f814, self.anchor_point); self.stub(0x800a3018, self.variable)
        for data, routine, at in ((self.font, 0x80033558, 0x80160000), (self.system, 0x800335f4, 0x80168000)):
            box.w(at, data); self.call(routine, at)
        # New Game (8001b970): the kernel record into the save block 8006d634, names from font codes to bytes.
        box.w(0x8006d634, kernel); self.call(0x8001b970)
        box.w(0x800594d4, bytes([0x88, 0x76, 0x54]))
        self.call(0x80033698, 0x100, 0xf0)
        # 800776fc..80077754: the eight shared TIMs through 80070340 with the 12-byte rows of 800adc44.
        count = struct.unpack_from('<I', self.shared)[0]
        for index in range(8):
            start = struct.unpack_from('<I', self.shared, 4 + 4 * index)[0]
            row = struct.unpack('<6h', box.r(0x800adc44 + 12 * index, 12))
            self.upload(self.shared[start:], *row)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000)); self.vram0 = bytes(self.vram)

    def stub(self, address, function):
        def hook(uc, at, size, data):
            function(uc); uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA))
        self.cpu.hook_add(UC_HOOK_CODE, hook, begin=address, end=address)

    def call(self, address, *arguments, stack=()):
        cpu = self.cpu; sp = 0x801fe000
        for i, value in enumerate(stack): self.box.w(sp + 0x10 + 4 * i, struct.pack('<i', value))
        for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), arguments): cpu.reg_write(register, value & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_SP, sp); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(address, RETURN, timeout=20_000_000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{address:08x} did not return (pc {cpu.reg_read(UC_MIPS_REG_PC):08x})')
        return cpu.reg_read(UC_MIPS_REG_V0)

    def upload(self, tim, x, y, clut_x, clut_y, clut_w=0, clut_h=0):
        self.box.w(FILES, tim); self.call(0x80070340, FILES, x, y, clut_x, stack=(clut_y, clut_w, clut_h))

    def malloc(self, uc):
        n = (uc.reg_read(UC_MIPS_REG_A0) + 15) & ~15; p = self.heap; self.heap += n
        self.box.w(p, bytes(n)); uc.reg_write(UC_MIPS_REG_V0, p)

    def anchor_point(self, uc):
        self.box.w(uc.reg_read(UC_MIPS_REG_A1), struct.pack('<i', self.point[0])); self.box.w(uc.reg_read(UC_MIPS_REG_A2), struct.pack('<i', self.point[1]))

    def variable(self, uc):
        index = uc.reg_read(UC_MIPS_REG_A0)
        if index not in (0x16, 0x18, 0x1a, 0x1c): raise RuntimeError(f'800a3018({index:#x}) is not a number register')
        uc.reg_write(UC_MIPS_REG_V0, self.numbers[(index - 0x16) // 2] & 0xffffffff)

    def load_image(self, uc):
        x, y, w, h = struct.unpack('<4h', self.box.r(uc.reg_read(UC_MIPS_REG_A0), 8)); data = self.box.r(uc.reg_read(UC_MIPS_REG_A1), w * h * 2)
        for row in range(h):
            if 0 <= y + row < 512: self.vram[((y + row) * 1024 + x) * 2:((y + row) * 1024 + x + w) * 2] = data[row * w * 2:(row + 1) * w * 2]
        self.loads.append([x, y, w, h, data.hex()])

    def word(self, x, y): return struct.unpack_from('<H', self.vram, ((y & 511) * 1024 + (x & 1023)) * 2)[0]

    def samples(self, packets):
        """The VRAM words each textured packet samples: SPRT through the draw mode's page and window, POLY_FT4 through its own."""
        out = []; mode = 0; window = 0
        for words in packets:
            code = words[0] >> 24
            if code == 0xe1: mode = words[0] & 0x7ff; window = words[1] & 0xfffff if len(words) > 1 and words[1] >> 24 == 0xe2 else 0
            texels = None
            if 0x64 <= code <= 0x67:
                u, v, clut = words[2] & 0xff, words[2] >> 8 & 0xff, words[2] >> 16; w, h = words[3] & 0xffff, words[3] >> 16
                texels = self.texels(mode, window, clut, [(u + i, v + j) for j in range(h) for i in range(w)])
            elif 0x2c <= code <= 0x2f:
                clut, page = words[2] >> 16, words[4] >> 16
                us = [words[k] & 0xff for k in (2, 4, 6, 8)]; vs = [words[k] >> 8 & 0xff for k in (2, 4, 6, 8)]
                texels = self.texels(page, 0, clut, [(u, v) for v in range(min(vs), max(vs) + 1) for u in range(min(us), max(us) + 1)])
            out.append(texels)
        return out

    def texels(self, page, window, clut, points):
        mx, my, ox, oy = (window & 0x1f) * 8, (window >> 5 & 0x1f) * 8, (window >> 10 & 0x1f) * 8, (window >> 15 & 0x1f) * 8
        depth = page >> 7 & 3; per = (4, 2, 1)[depth]; bits = 16 // per
        px, py = (page & 0xf) * 64, (page >> 4 & 1) * 256; cx, cy = (clut & 0x3f) * 16, clut >> 6 & 0x1ff
        out = []
        for u, v in points:
            u &= 0xff; v &= 0xff; u = u & ~mx | ox & mx; v = v & ~my | oy & my
            word = self.word(px + u // per, py + v)
            out.append(word if per == 1 else self.word(cx + (word >> (u % per * bits) & (1 << bits) - 1), cy))
        return out

    def run(self, scenario):
        box = self.box; self.cpu.mem_write(0, self.snapshot); self.vram[:] = self.vram0; self.heap = HEAP
        with XenogearsDisc(self.image) as disc:
            archive = disc.file(disc.dirs[4] + scenario['field'] * 2 + 182)
            offset = struct.unpack_from('<I', archive, 0x130 + 7 * 4)[0]; block = unpack(archive[offset:])
            portraits = {}
            for open_ in scenario['opens']:
                if open_['portrait'] != 0xff:
                    files = box.r(0x800ae1e0 + 2 * open_['portrait'], 2)
                    portraits[open_['portrait']] = [disc.file(disc.dirs[4] + 0x44 + f) for f in files]
        box.w(BLOCK, block); box.w(0x800adbf0, struct.pack('<I', BLOCK))
        box.w(0x800afb10, struct.pack('<I', ACTORS))
        for actor in range(32):
            box.w(ACTORS + actor * 0x5c + 0x4c, struct.pack('<I', ENTITIES + actor * 0x200)); box.w(ENTITIES + actor * 0x200 + 0x80, bytes([0xff, 0]))
        box.w(0x800b21d6, struct.pack('<h', 8))
        self.call(0x8007decc)
        frames = []; dump = set(scenario.get('dump', [])); confirm = set(scenario.get('confirm', [])); down = set(scenario.get('down', [])); pad = {f: (p, r) for f, p, r in scenario.get('pad', [])}
        for frame in range(scenario['frames']):
            self.loads = []
            for open_ in scenario['opens']:
                if open_['frame'] != frame: continue
                owner = ENTITIES + open_['owner'] * 0x200
                box.w(owner + 0x80, bytes([open_['portrait']])); box.w(owner + 0x12c, struct.pack('<I', open_['flags12c']))
                if open_['portrait'] != 0xff:
                    slot = open_['flags12c'] >> 2 & 7; row = struct.unpack('<8h', box.r(0x800aeae4 + 16 * slot, 16))
                    first, second = portraits[open_['portrait']]
                    self.upload(first, *row[:4], 0x100, 1); self.upload(second, *row[4:], 0x100, 1)
                box.w(0x800b21d6, struct.pack('<h', open_['transition']))
                self.point = tuple(open_['point']); self.numbers = open_['numbers']
                window = self.call(0x800807b4)
                if window != open_['window']: raise RuntimeError(f'800807b4 gave window {window}, the runtime {open_["window"]}')
                mask = struct.unpack('<H', box.r(0x800b2174, 2))[0]; box.w(0x800b2174, struct.pack('<H', mask | 1 << window))
                # 8009c5a8 sets the record's flags (+0x3f4: 0x81 below / 1 above, | 0x40 frameless) before calling 8007f8dc.
                if 'record' in open_: box.w(0x800c26b0 + 0x498 * window + 0x3f4, struct.pack('<H', open_['record']))
                self.call(0x8007f8dc, open_['x'], open_['y'], open_['message'], window,
                          stack=(open_['width'], open_['height'], open_['owner'], open_['anchor'], open_['mode'], open_['facing'], open_['flags']))
            for choice in scenario.get('choices', []):
                if choice['frame'] != frame: continue
                # a9's choice start (8009bdd8..8009be10, the handler is checked by the field cases): +0x364 = 0, first line =
                # high nibble, count = low nibble - first + 1, cursor 0, the lines' colour (0xef, 0x1e, 0xf0) through 80034800.
                record = 0x800c26b0 + 0x498 * choice['window']; lines = choice['lines']
                box.w(record + 0x364, struct.pack('<4h', 0, lines >> 4, (lines & 0xf) - (lines >> 4) + 1, 0))
                self.call(0x80034800, record, 0xef, 0x1e, 0xf0)
            for close in scenario.get('closes', []):
                # A script's close (9c / f4 / the opener's 8009c5a8 retry: +0x3fc = 0), which 800805f4 frees.
                if close['frame'] == frame: box.w(0x800c26b0 + 0x498 * close['window'] + 0x3fc, struct.pack('<h', 0))
            self.loads = []   # only the windows' frame's own loads (the portrait pictures above are the opener's)
            pressed = 0x20 if frame in confirm else 0
            repeat = pressed | (0x4000 if frame in down else 0)
            if frame in pad: pressed, repeat = pad[frame]
            box.w(0x800c2694, struct.pack('<H', pressed)); box.w(0x800c3900, struct.pack('<H', repeat))
            box.w(OT, struct.pack('<I', 0x00ffffff))
            self.call(0x800805f4); self.call(0x8008004c, OT, frame & 1)
            packets = []; at = struct.unpack('<I', box.r(OT, 4))[0] & 0xffffff; seen = set()
            while at != 0xffffff:
                if at in seen: raise RuntimeError('the order table links a packet twice')
                seen.add(at); tag = struct.unpack('<I', box.r(0x80000000 | at, 4))[0]; size = tag >> 24
                packets.append(list(struct.unpack(f'<{size}I', box.r(0x80000000 | at + 4, 4 * size)))); at = tag & 0xffffff
            record = dict(frame=frame, packets=packets, loads=self.loads)
            if frame in dump: record['texels'] = self.samples(packets)
            frames.append(record)
        return dict(name=scenario['name'], field=scenario['field'], frames=frames)


def main():
    image, scenarios, out = sys.argv[1:4]
    oracle = Oracle(image); results = []
    for scenario in json.loads(Path(scenarios).read_text()):
        results.append(oracle.run(scenario))
        print(f"{scenario['name']}: {len(results[-1]['frames'])} frames, {sum(len(f['packets']) for f in results[-1]['frames'])} packets")
    Path(out).write_text(json.dumps(dict(cases=results)))


if __name__ == '__main__':
    main()
