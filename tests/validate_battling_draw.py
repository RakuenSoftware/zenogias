# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle of what the Battling program (kernel module 4, base 8006faf0) draws in its 2-D layer.

The boot executable and the program run under unicorn on tests/validate_menu_draw_retail.py's machine (CD, GPU, heap,
fonts and GTE as there), from the program's entry 80088e90 with the launch bytes 8005061c.. as a field or the program's
own menu leaves them. The kernel pad read 80036420 is replaced: it leaves a scripted pad word per main-loop frame as
the kernel's held (80059570), pressed (8005948c) and repeat (800594a4) words, port 2 empty. Sound calls of the driver
(80039f9c, 8003a55c, 8003a344, 8003a20c, 80039ff8, 8003852c, 80038428, ..) are recorded and return.
Every DrawOTag is a frame; the 2-D order-table entry (the frame block's +0x70, 80092938) is walked in GPU order
separately from the rest, and its packets written as words. The C# contracts replay the same launch and pad script
(--battling-draw-cases=FILE) and compare the 2-D packets of every frame word for word.
Usage: validate_battling_draw.py disc1.bin --export=FILE [--scenario=NAME,..]
"""
import argparse
import json
import struct
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from unicorn import UC_ARCH_MIPS, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED, UC_MODE_LITTLE_ENDIAN, UC_MODE_MIPS32, Uc
from unicorn.mips_const import UC_MIPS_REG_GP, UC_MIPS_REG_RA, UC_MIPS_REG_SP, UC_MIPS_REG_V0
from oracle.battling import PROGRAM_BASE, PROGRAM_ENTRY, battling_program
from oracle.xenogears_disc import XenogearsDisc, unpack
import validate_menu_draw_retail
from validate_menu_draw_retail import Machine, P

# The heap never frees (800320e8 returns), so the program's allocations (terrain, textures, Gear files) take a heap
# of their own past the 2 MB of RAM (unicorn maps 8 MB).
validate_menu_draw_retail.HEAP0, validate_menu_draw_retail.HEAP1 = 0x80200000, 0x80800000

SOUND = {0x80039f9c: 'play', 0x8003a55c: 'pan', 0x8003a344: 'volume', 0x8003a20c: 'stop_channel', 0x80039ff8: 'stop_all',
         0x8003852c: 'unregister', 0x80038428: 'register', 0x80039850: 'music', 0x80039a80: 'music_volume', 0x80039c4c: 'music_stop',
         0x800399d4: 'music_close', 0x8003a838: 'music_tempo', 0x8003a5d0: 'playing'}


class Battling(Machine):
    """validate_menu_draw_retail's machine (same CD, GPU, heap, fonts and GTE handling), with code hooks only at the
    stubbed routines and the COP2 instructions (and the branches before them), so the program runs at unicorn's speed."""

    def __init__(self, disc_path, launch, script):
        with XenogearsDisc(disc_path) as d:
            exe = d.executable()
            self.dirs, self.disc_path = d.dirs, disc_path
            font, second = unpack(d.file(d.dirs[1] + 4)), unpack(d.file(d.dirs[1] + 5))
            kernel = (d.file(d.dirs[16] + 1) + bytes(0x2400))[:0x2400]
            program = battling_program(d)
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        c.mem_map(0, 0x800000)
        c.mem_map(0x1f800000, 0x1000)
        # The I/O page (interrupt mask, counters, CD, SPU registers) reads as zero; what the drivers write there is lost.
        c.mem_map(0x1f801000, 0x2000)
        load, size = struct.unpack_from('<II', exe, 24)
        c.mem_write(P(load), exe[2048:2048 + size])
        c.reg_write(UC_MIPS_REG_GP, struct.unpack_from('<I', exe, 0x14)[0])
        c.mem_write(P(0x8006d634), kernel)
        c.mem_write(P(0x80059178), b'\0')
        self.heap, self.vram, self.frames, self.codes = validate_menu_draw_retail.HEAP0, bytearray(1024 * 512 * 2), [], []
        self.base = 0
        self.stubs = S = {}
        ret = lambda value=0: (lambda m: m.reg_write(UC_MIPS_REG_V0, value))
        S[0x80031bdc] = self.malloc
        for address in (0x800320e8, 0x80032498, 0x80044534, 0x800445d0, 0x8004b54c, 0x80044c44, 0x80044e9c, 0x80019ca0, 0x8001bd40):
            S[address] = ret()
        # ClearOTagR 80044ad8: the order tables are remembered (base, entries) so the walk can name the entry each packet
        # hangs from.
        self.tables = {}
        S[0x80044ad8] = self.clear_table
        S[0x80044894] = self.load
        S[0x8004495c] = self.move_image
        S[0x80044764] = self.clear_image
        S[0x80028530] = ret(1)

        def setdir(m):
            self.base = self.dirs[self.a(0) + self.a(1)] - 2
            m.reg_write(UC_MIPS_REG_V0, self.base)
        S[0x80028470] = setdir
        S[0x800288ec] = lambda m: m.reg_write(UC_MIPS_REG_V0, (len(self.file(self.base + self.a(0))) + 3) & ~3)
        S[0x800295d8] = lambda m: (m.mem_write(P(self.a(1)), self.file(self.base + self.a(0))), m.reg_write(UC_MIPS_REG_V0, 0))
        S[0x80028a60] = ret()
        c.hook_add(UC_HOOK_MEM_UNMAPPED, self.bad)
        from psx_gte import Gte
        self.cop2 = Gte()
        self.partial = None
        # Only code goes to the GTE model: a data word that looks like a COP2 instruction (the menu's text "BATTLING" has
        # one) must stay. The executable's code ends at 8004ea84, the program's runs 800707a8..80090f38.
        self.cop2.patch(c, 0x80010000, 0x8004ea84)
        self.cpu.mem_write(P(0x8005061c), bytes(launch))
        self.script = list(script)
        self.sounds, self.overlay_frames, self.pads, self.uploads = [], [], [], []
        S[0x80036420] = self.read_pad
        # 80035cdc: the kernel's queue of vertical-blank pad samples, which this machine has no interrupt to fill: each frame
        # queues two, the first with the frame's word and its new bits, the second with the word and none (port 2 empty),
        # as validate_battling_match.py feeds the fight's input loop. The vertical blanks before a frame queue its samples, so
        # the queue is filled with the coming frame's word when a frame is drawn (and for the first frame here).
        first = self.script[0] if self.script else 0
        self.queue = [(first, first), (first, 0)]
        self.feed = True
        S[0x80035cdc] = self.pad_queue
        for address, name in SOUND.items():
            S[address] = self.sound(name)
        # 80035734(port): the pad type of a port as the player's machine has it: a digital pad (id 0x4x: 1) in port 1, none in port 2
        # (the fight's pause test 80079f8c asks for a pause when port 1 has none).
        S[0x80035734] = lambda m: m.reg_write(UC_MIPS_REG_V0, 1 if self.a(0) == 0 else 0)
        # StoreImage 800448f8(rectangle, memory): the VRAM model's words into memory (the pause's capture, 80080b58).
        S[0x800448f8] = self.store_image
        for address in (0x80036e4c, 0x800363f0, 0x8003708c, 0x800379c8, 0x8003700c, 0x80037324, 0x800374e8):
            S.setdefault(address, ret())
        S[0x80029afc] = self.read_list
        # 8002954c(lba, destination, bytes): a raw sector read (the field launch's portrait records, 80080644); 800289d0(n):
        # the LBA of file n of the chosen directory.
        S[0x8002954c] = self.raw_read
        S[0x800289d0] = lambda m: m.reg_write(UC_MIPS_REG_V0, self.lba(self.base + self.a(0)))
        # DrawOTagEnv 80044d48(order table, draw environment): the frame (80089190, the frame block's +0x70 head with the
        # 3-D tables linked into it); PutDrawEnv 80044da0 returns.
        S[0x80044d48] = self.draw
        S[0x80044da0] = ret()
        # GetRCnt 80040690: the root counter stands still (the program's time-budgeted loops then finish their work).
        S[0x80040690] = ret()
        # 80028738: the byte size of file n of the chosen directory (800288ec rounds it to words).
        S[0x80028738] = lambda m: m.reg_write(UC_MIPS_REG_V0, len(self.file(self.base + self.a(0))))
        # EnterCriticalSection / ExitCriticalSection (syscalls 1 and 2).
        S[0x800404d4] = S[0x800404e4] = ret(1)
        # 8004b770 / 8004b7a0: calls through the interrupt driver's table 8005892c (empty on this machine: the bout's set-up
        # reaches them); nothing the 2-D layer reads.
        S[0x8004b770] = S[0x8004b7a0] = ret()
        # BIOS table calls (a0h / b0h / c0h): the pad and card drivers' set-up; nothing the 2-D layer reads.
        for address in (0xa0, 0xb0, 0xc0):
            S[address] = ret()
        # 8008e8b0 (the positional sound update): the GTE rotation and translation it projects with, for diagnosis.
        self.sound_gte = None
        def sound_gte(uc, address, size, user):
            m = self.cop2.model
            self.sound_gte = [m.read_control(i) for i in range(8)]
        c.hook_add(UC_HOOK_CODE, sound_gte, begin=0x8008e8b0, end=0x8008e8b0)
        # 8008e9cc: each slot's projection: the point less the render origin (sp+0x10), SXY (sp+0x18), SZ (sp+0x20).
        self.sound_points = []
        def sound_point(uc, address, size, user):
            sp = uc.reg_read(UC_MIPS_REG_SP)
            x, y, z = struct.unpack('<3h', uc.mem_read(P(sp + 0x10), 6))
            sx, sy = struct.unpack('<2h', uc.mem_read(P(sp + 0x18), 4))
            sz = struct.unpack('<i', uc.mem_read(P(sp + 0x20), 4))[0]
            self.sound_points.append([x, y, z, sx, sy, sz])
        c.hook_add(UC_HOOK_CODE, sound_point, begin=0x8008e9cc, end=0x8008e9cc)
        hooked = set(S) | set(self.cop2.ops) | {address - 4 for address in self.cop2.ops}
        for address in sorted(hooked):
            c.hook_add(UC_HOOK_CODE, self.code, begin=address, end=address)
        self.boot_fonts(font, second)
        c.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        c.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        c.emu_start(0x8001b970, 0x801ff000, count=2000000)
        c.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        c.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        c.emu_start(0x80048bf4, 0x801ff000, count=100)
        # The program is loaded over the kernel's field-time memory after the boot and New Game ran (as the kernel loads
        # module 4 when a field launches it), then its COP2 instructions go to the GTE model.
        before = set(self.cop2.ops)
        c.mem_write(P(PROGRAM_BASE), program)
        self.cop2.patch(c, 0x800707a8, 0x80090f38)
        for address in sorted({a for a in self.cop2.ops if a not in before} | {a - 4 for a in self.cop2.ops if a not in before}):
            if address not in hooked:
                c.hook_add(UC_HOOK_CODE, self.code, begin=address, end=address)

    def load(self, m):
        # LoadImage 80044894: into the VRAM model, and recorded (rectangle and words) for the frame being built.
        x, y, w, h = struct.unpack('<4h', m.mem_read(P(self.a(0)), 8))
        self.uploads.append([x, y, w, h] + list(struct.unpack(f'<{w * h}H', m.mem_read(P(self.a(1)), w * h * 2))))
        self.load_image(m)

    def read_list(self, m):
        # 80029afc(list, ..): reads every file of the list ({u16 file, u32 destination}, ended by file 0) of the
        # directory 80028470 chose, as the CD reads them.
        at = self.a(0)
        while True:
            number, destination = struct.unpack('<HxxI', m.mem_read(P(at), 8))
            if number == 0:
                break
            m.mem_write(P(destination), self.file(self.base + number))
            at += 8
        m.reg_write(UC_MIPS_REG_V0, 0)

    def store_image(self, m):
        x, y, w, h = struct.unpack('<4h', m.mem_read(P(self.a(0)), 8))
        rows = b''.join(bytes(self.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2]) for r in range(h))
        m.mem_write(P(self.a(1)), rows)
        m.reg_write(UC_MIPS_REG_V0, 0)

    def raw_read(self, m):
        with XenogearsDisc(self.disc_path) as d:
            m.mem_write(P(self.a(1)), d.read(self.a(0), self.a(2)))
        m.reg_write(UC_MIPS_REG_V0, 0)

    def lba(self, index):
        with XenogearsDisc(self.disc_path) as d:
            return d.entries[index][0]

    def sound(self, name):
        def record(m):
            self.sounds.append([len(self.frames), name] + [self.a(i) for i in range(4)])
            m.reg_write(UC_MIPS_REG_V0, 0)
        return record

    def pad_queue(self, m):
        if not self.queue:
            m.reg_write(UC_MIPS_REG_V0, 0)
            return
        held, pressed = self.queue.pop(0)
        m.mem_write(P(0x80059570), struct.pack('<HH', held, 0))
        m.mem_write(P(0x8005948c), struct.pack('<HH', pressed, 0))
        m.reg_write(UC_MIPS_REG_V0, 1)

    def read_pad(self, m):
        word = self.script[len(self.frames)] if len(self.frames) < len(self.script) else 0
        previous = self.pads[-1] if self.pads else 0
        self.pads.append(word)

        m.mem_write(P(0x80059570), struct.pack('<HH', word, 0))
        m.mem_write(P(0x8005948c), struct.pack('<HH', word & ~previous, 0))
        m.mem_write(P(0x800594a4), struct.pack('<HH', word & ~previous, 0))
        m.reg_write(UC_MIPS_REG_V0, 0)

    def clear_table(self, m):
        self.tables[self.a(0)] = self.a(1)
        self.clear_ot(m)

    def walk(self, head):
        # Each packet: its address, then its words; self.entries: the order-table entry it hangs from (the index in the
        # largest table passed last, -1 before any table entry).
        prims, guard, p, entry = [], 0, head, -1
        self.entries = []
        while True:
            for base, count in self.tables.items():
                if base <= p < base + 4 * count and count > 1:
                    entry = (p - base) // 4
            tag = struct.unpack('<I', self.cpu.mem_read(P(p), 4))[0]
            if tag >> 24:
                prims.append([p] + list(struct.unpack(f'<{tag >> 24}I', self.cpu.mem_read(P(p + 4), (tag >> 24) * 4))))
                self.entries.append(entry)
            if tag & 0xffffff == 0xffffff:
                return prims
            p = 0x80000000 | tag & 0xffffff
            guard += 1
            if guard > 100000:
                raise RuntimeError('order table loop')

    def draw(self, m):
        # Each packet: its address, then its words (GPU order).
        seed, counter = struct.unpack('<I', m.mem_read(P(0x8005a1fc), 4))[0], struct.unpack('<I', m.mem_read(P(0x800928e8), 4))[0]
        packets = self.walk(self.a(0))
        # The fight's state the presentation reads, for a failure's diagnosis: the camera's eye (8009871c) and reference
        # (8009867c), each fighter's position (+0) and body top (+0x93c), retail units.
        words = lambda address, n: list(struct.unpack(f'<{n}i', m.mem_read(P(address), 4 * n)))
        probe = dict(eye=words(0x8009871c, 3), reference=words(0x8009867c, 3), first=words(0x8009872c, 3), second=words(0x80097010, 3),
                     first_top=words(0x8009872c + 0x93c, 3), second_top=words(0x80097010 + 0x93c, 3), sound_gte=self.sound_gte, sound_points=self.sound_points)
        self.sound_gte = None
        self.sound_points = []
        self.overlay_frames.append(dict(head=self.a(0), seed=seed, counter=counter, packets=packets, entries=self.entries, uploads=self.uploads, probe=probe))
        self.uploads = []
        self.frames.append(None)
        n = len(self.frames)
        if self.partial and n % 10 == 0:
            self.partial(self)
        word = self.script[n] if n < len(self.script) else 0
        previous = self.script[n - 1] if n - 1 < len(self.script) else 0
        self.queue = [(word, word & ~previous), (word, 0)] if self.feed else []
        if len(self.frames) >= len(self.script):
            m.emu_stop()


SCENARIOS = {
    # Field 221's tutorial launch (0, 2, WELTALL, TIN ROBO, 0, 0): the lesson list, then the first lesson by circle.
    'tutorial': ([0, 2, 0, 28, 0, 0], [0] * 30 + [0x20] + [0] * 30),
    # Field 221's first bout (0, 0, WELTALL, STIER, 3, 1): the round start, then attacks (square, circle) and a walk.
    'bout': ([0, 0, 0, 5, 3, 1], [0] * 65 + [0x10, 0] * 5 + [0x1000] * 20 + [0x20, 0] * 5 + [0] * 20),
    # The program's own menu (launch 1): idle, then down twice and back up.
    'menu': ([1, 0, 0, 0, 0, 0], [0] * 20 + [0x4000] + [0] * 6 + [0x4000] + [0] * 6 + [0x1000] + [0] * 10),
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--export', type=Path, required=True)
    parser.add_argument('--scenario', default=','.join(SCENARIOS))
    parser.add_argument('--frames', type=int, default=0, help='only the first N frames of each script')
    parser.add_argument('--no-queue', action='store_true', help='leave the pad-sample queue empty (the fight sees no input)')
    args = parser.parse_args()
    cases = dict(schema=1, scenarios=[])
    for name in args.scenario.split(','):
        launch, script = SCENARIOS[name]
        if args.frames:
            script = script[:args.frames]
        machine = Battling(str(args.disc), launch, script)
        machine.feed = not args.no_queue
        if not machine.feed:
            machine.queue = []
        started = time.time()

        def partial(m, name=name, launch=launch, script=script):
            # Every ten frames the export so far is written (a long run that is stopped keeps its frames).
            print(f'{name}: frame {len(m.frames)} after {time.time() - started:.0f} s', file=sys.stderr, flush=True)
            doc = dict(schema=1, scenarios=cases['scenarios'] + [dict(name=name, launch=launch, script=script, seed=seed, queue=m.feed, pads=[1, 0], frames=m.overlay_frames, sounds=m.sounds)])
            args.export.write_text(json.dumps(doc, separators=(',', ':')) + '\n')
        machine.partial = partial
        # The kernel generator's seed 8005a1fc when the program starts (the boot leaves it; Battling never reseeds it).
        seed = struct.unpack('<I', machine.cpu.mem_read(P(0x8005a1fc), 4))[0]
        machine.partial = partial
        try:
            machine.run(entry=PROGRAM_ENTRY, count=4_000_000_000)
        except AssertionError as error:
            print(f'{name}: {error}')
        cases['scenarios'].append(dict(name=name, launch=launch, script=script, seed=seed, queue=machine.feed, pads=[1, 0], frames=machine.overlay_frames, sounds=machine.sounds))
        print(f'{name}: frames={len(machine.overlay_frames)} packets={sum(len(f["packets"]) for f in machine.overlay_frames)} sounds={len(machine.sounds)}')
    args.export.write_text(json.dumps(cases, separators=(',', ':')) + '\n')


if __name__ == '__main__':
    main()
