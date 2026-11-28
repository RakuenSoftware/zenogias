# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field PICTURE opcodes (e1, fe77, fedd, da, fe40, fe9b, fe9c, fe9d, fea3, fe80, fe81, fe82, fe1b, fedf) and
the picture part of the frame draw (800920d8 texture strips, 800757f8 palette upload).

Runs the original handlers in the same MIPS sandbox as retail_field_cases.py. The libgpu VRAM calls and the disc and
heap routines are stubbed and recorded in order: MoveImage 8004495c, ClearImage 80044764, StoreImage 800448f8,
LoadImage 80044894 (rectangle and arguments), the TIM upload 80070340 (its seven arguments), the file read 800295d8
(file number); 80031bdc allocates from a scratch heap. A case is the before/after of the picture words: the palette
rectangle 800afc58, its buffers 800c3a48 / 800af87c and upload flag 800adbb4; the strip animations (count 800afea8,
records 800afeac, velocity buffers 800aff2c, counts 800affac); the screen picture 800adb38 / 800adb3c; the particle page
flag 800adb34; the texture file 800b1f74; the background words 800b0080..800b00b3; 800adb8c; and the recorded calls.

usage: retail_field_picture_cases.py disc1.bin out.json [per-opcode]
"""
import json, random, struct, sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base

# 80026f44 (the palette scaler, GTE GPF) runs in the sandbox's modelled GTE.
base.GTE_RANGES = base.GTE_RANGES + ((0x80026f44, 0x80026fe8),)

LOG, HEAP_POINTER, HEAP = 0x80176000, 0x80175ff0, 0x80180000 + 0x4000
PALETTE_RECT, CAPTURE, SCALED, UPLOAD = 0x800afc58, 0x800c3a48, 0x800af87c, 0x800adbb4
STRIPS, RECORDS, VELOCITIES, COUNTS, RERUN = 0x800afea8, 0x800afeac, 0x800aff2c, 0x800affac, 0x800adb8c
MODE, TICKS, SAVED, FILE, BACKGROUND, BACKGROUND_SIZE = 0x800adb38, 0x800adb3c, 0x800adb34, 0x800b1f74, 0x800b0080, 0x34
# fe df: the draw environments' clip rectangles, the display environments' display rectangles and screen ranges (+8), and
# the 640-wide picture flag 800adb54.
DRAW_ENVS, DISP_ENVS, WIDE = (0x800b249c, 0x800ba590), (0x800b2554, 0x800ba648), 0x800adb54
FRAME = 0x1ff   # pseudo opcode of the frame cases
# fe d4: the screen sprite block 800afc68 (33 DR_MODE pairs of 0xc, then from +0x318 33 SPRT pairs of 0x14), the draw buffer
# 800adb08 and the ordering table 800c426c (fe d4 links into its slot +0x80d4); OT_END marks the slot's first word.
# fe b1: the observer blocks 800afc60 / 800afc64 (109 POLY_FT4 of 0x28 per draw buffer), 800af278 set, the counter 800aeb60 and
# blink row 800aeb64; the frame 800a84c0 links them into slot +0x80e4. OBSERVER_FRAME is the pseudo opcode of the frame cases.
OBSERVER_BLOCKS, OBSERVER_SET, OBSERVER_COUNTER, OBSERVER_BLINK, OBSERVER_SLOT, OBSERVER_FRAME = 0x800afc60, 0x800af278, 0x800aeb60, 0x800aeb64, 0x80e4, 0x1fe
SPRITES, DRAW_BUFFER, OT_POINTER, OT, OT_SLOT, OT_END = 0x800afc68, 0x800adb08, 0x800c426c, 0x80168000, 0x80d4, 0x00fffff0


def enc_i(op, rs, rt, imm): return (op << 26) | (rs << 21) | (rt << 16) | (imm & 0xffff)
def enc_r(rs, rt, rd, shamt, funct): return (rs << 21) | (rt << 16) | (rd << 11) | (shamt << 6) | funct
ZERO, V0, A0, A1, A2, A3, T0, T1, T2, T3, SP, RA = 0, 2, 4, 5, 6, 7, 8, 9, 10, 11, 29, 31
def lui(rt, imm): return enc_i(0x0f, 0, rt, imm)
def ori(rt, rs, imm): return enc_i(0x0d, rs, rt, imm)
def addiu(rt, rs, imm): return enc_i(0x09, rs, rt, imm)
def lw(rt, off, rs): return enc_i(0x23, rs, rt, off)
def lh(rt, off, rs): return enc_i(0x21, rs, rt, off)
def sw(rt, off, rs): return enc_i(0x2b, rs, rt, off)
def sll(rd, rt, sa): return enc_r(0, rt, rd, sa, 0)
def addu(rd, rs, rt): return enc_r(rs, rt, rd, 0, 0x21)
def and_(rd, rs, rt): return enc_r(rs, rt, rd, 0, 0x24)
def jr(rs): return enc_r(rs, 0, 0, 0, 8)
def code(*words): return b''.join(struct.pack('<I', w & 0xffffffff) for w in words)


def recorder(kind, rect):
    """A stub that appends (kind, rect x/y/w/h from a0 or a0 itself, then a1, a2, a3, three stack words) to the log."""
    body = [lui(T0, LOG >> 16), lw(T1, LOG & 0xffff, T0), sll(T2, T1, 5), addu(T2, T2, T0), ori(T3, ZERO, kind), sw(T3, (LOG & 0xffff) + 4, T2)]
    if rect: body += [lh(T3, 0, A0), sw(T3, (LOG & 0xffff) + 8, T2), lh(T3, 2, A0), sw(T3, (LOG & 0xffff) + 12, T2), lh(T3, 4, A0), sw(T3, (LOG & 0xffff) + 16, T2), lh(T3, 6, A0), sw(T3, (LOG & 0xffff) + 20, T2),
                      sw(A1, (LOG & 0xffff) + 24, T2), sw(A2, (LOG & 0xffff) + 28, T2), sw(A3, (LOG & 0xffff) + 32, T2)]
    else: body += [sw(A0, (LOG & 0xffff) + 8, T2), sw(A1, (LOG & 0xffff) + 12, T2), sw(A2, (LOG & 0xffff) + 16, T2), sw(A3, (LOG & 0xffff) + 20, T2),
                   lw(T3, 0x10, SP), sw(T3, (LOG & 0xffff) + 24, T2), lw(T3, 0x14, SP), sw(T3, (LOG & 0xffff) + 28, T2), lw(T3, 0x18, SP), sw(T3, (LOG & 0xffff) + 32, T2)]
    body += [addiu(T1, T1, 1), sw(T1, LOG & 0xffff, T0), jr(RA), ori(V0, ZERO, 0)]
    return code(*body)


# 80031bdc(size): bump allocation, 8-byte aligned.
ALLOCATE = code(lui(T0, HEAP_POINTER >> 16), lw(V0, HEAP_POINTER & 0xffff, T0), addu(T1, V0, A0), addiu(T1, T1, 7), addiu(T2, ZERO, -8), and_(T1, T1, T2), jr(RA), sw(T1, HEAP_POINTER & 0xffff, T0))
RETURN0 = code(jr(RA), ori(V0, ZERO, 0))
STUBS = {0x8004495c: recorder(1, True), 0x80044764: recorder(2, True), 0x800448f8: recorder(3, True), 0x80044894: recorder(4, True),
         0x80070340: recorder(5, False), 0x800295d8: recorder(7, False), 0x80031bdc: ALLOCATE,
         0x800445d0: RETURN0, 0x8004b54c: RETURN0, 0x80032498: RETURN0, 0x800320e8: RETURN0, 0x80028470: RETURN0,
         0x800288ec: code(jr(RA), ori(V0, ZERO, 0x800)), 0x80028a60: RETURN0}


def call_text(entry):
    kind, a, b, c, d, e, f, g = entry
    s16 = lambda v: struct.unpack('<h', struct.pack('<H', v & 0xffff))[0]
    if kind == 1: return f'move({s16(a)},{s16(b)},{s16(c)},{s16(d)},{e & 0xffff},{f & 0xffff})'
    if kind == 2: return f'clear({s16(a)},{s16(b)},{s16(c)},{s16(d)},{e & 0xff},{f & 0xff},{g & 0xff})'
    if kind == 3: return f'store({s16(a)},{s16(b)},{s16(c)},{s16(d)})'
    if kind == 4: return f'load({s16(a)},{s16(b)},{s16(c)},{s16(d)})'
    if kind == 5: return f'tim({a},{s16(b)},{s16(c)},{s16(d)},{s16(e)},{s16(f)},{s16(g)})'
    if kind == 7: return f'read({a})'
    raise ValueError(kind)


class PictureSandbox(base.Sandbox):
    def run(self, case):
        p = case['pictures']; original = self.w
        def prepare():
            for address, stub in STUBS.items(): original(address, stub)
            original(LOG, bytes(4 + 32 * 64)); original(HEAP_POINTER, struct.pack('<I', HEAP))
            heap = [HEAP + 0x40000]
            def put(data):
                address = heap[0]; original(address, data); heap[0] += (len(data) + 15) & ~15; return address
            original(PALETTE_RECT, struct.pack('<4h', *p['palette_rect']))
            original(CAPTURE, struct.pack('<I', put(bytes.fromhex(p['capture'])) if p['capture'] is not None else 0))
            original(SCALED, struct.pack('<I', put(bytes.fromhex(p['scaled'])) if p['scaled'] is not None else 0))
            original(UPLOAD, struct.pack('<I', p['upload']))
            original(STRIPS, struct.pack('<h', len(p['strips'])))
            for index, s in enumerate(p['strips']):
                velocities = put(bytes(s['velocities']) + b'\0'); accumulators = put(struct.pack(f'<{s["strips"]}h', *s['accumulators']))
                record = put(struct.pack('<8hII', s['x'], s['y'], s['width'], s['height'], s['rows'], s['strips'], s['tx'], s['ty'], velocities, accumulators))
                original(RECORDS + 4 * index, struct.pack('<I', record)); original(VELOCITIES + 4 * index, struct.pack('<I', velocities)); original(COUNTS + 2 * index, struct.pack('<h', s['strips']))
            original(RERUN, struct.pack('<I', p['rerun']))
            original(MODE, struct.pack('<i', p['mode'])); original(TICKS, struct.pack('<i', p['ticks'])); original(SAVED, struct.pack('<I', p['saved']))
            original(FILE, struct.pack('<I', p['file'])); original(BACKGROUND, bytes.fromhex(p['background']))
            d = p['display']; original(WIDE, struct.pack('<h', d['wide']))
            for index in range(2):
                original(DRAW_ENVS[index], struct.pack('<4h', *d['draw'][4 * index:4 * index + 4]))
                original(DISP_ENVS[index], struct.pack('<8h', *d['display'][4 * index:4 * index + 4], *d['screen'][4 * index:4 * index + 4]))
            if 'sprites' in p:
                sp = p['sprites']; original(DRAW_BUFFER, struct.pack('<I', sp['buffer'])); original(OT_POINTER, struct.pack('<I', OT)); original(OT + OT_SLOT, struct.pack('<I', OT_END))
                if sp['records'] is None: original(SPRITES, struct.pack('<I', 0))
                else:
                    block = bytearray(rng_bytes(0x840, sp['seed']))
                    for n, pair in enumerate(sp['records']):
                        for buffer, (x, y, r, g, b, u, v, clut, w, h) in enumerate(pair):
                            block[0x318 + 0x28 * n + 0x14 * buffer:0x318 + 0x28 * n + 0x14 * buffer + 0x14] = struct.pack('<I3BBhh2BH2h', 0x04000000, r, g, b, 0x64, x, y, u, v, clut, w, h)
                    self._sprites = put(bytes(block)); original(SPRITES, struct.pack('<I', self._sprites))
            if 'model' in p:   # fe 1b: the running actor's object (field entity +0): +4 mesh header, +8 / +0xc primitive buffers
                m = p['model']; records = b''.join(struct.pack('<I', r) + (bytes(8 * (r >> 16)) if r & 0xff not in (0xc4, 0xc8) else b'') for r in m['records'])   # each primitive's 8-byte entry follows its record word (s1 += 8)
                header = put(bytes(6) + struct.pack('<H', len(m['records'])) + bytes(8) + struct.pack('<I', put(records)))
                buffers = [put(bytes.fromhex(b)) for b in m['buffers']]
                obj = put(struct.pack('<4I', 0, header, *buffers))
                original(base.ACTORS + 0, struct.pack('<I', obj)); original(0x800adb08, struct.pack('<I', m['draw']))
                self._buffers = buffers
        start = self.cpu.emu_start
        def emu_start(begin, until, **kwargs):
            prepare()
            if 'observer' in p:
                ob = p['observer']; original(DRAW_BUFFER, struct.pack('<I', ob['buffer'])); original(OT_POINTER, struct.pack('<I', OT)); original(OT + OBSERVER_SLOT, struct.pack('<I', OT_END))
                original(OBSERVER_COUNTER, struct.pack('<i', ob['counter'])); original(OBSERVER_BLINK, struct.pack('<i', ob['blink']))
                if case.get('observer_frame'):   # fe b1 as the instruction, then the case's counter and blink row, then one frame
                    start(begin, until, **kwargs)
                    original(OBSERVER_COUNTER, struct.pack('<i', ob['counter'])); original(OBSERVER_BLINK, struct.pack('<i', ob['blink']))
                    return start(0x800a84c0, until, **kwargs) or self.cpu.reg_write(base.UC_MIPS_REG_PC, until)
            if not case.get('frame'): return start(begin, until, **kwargs)
            start(0x800920d8, until, **kwargs)      # 800757f0: the strip animations
            return start(0x800757f8, 0x8007582c, **kwargs) or self.cpu.reg_write(base.UC_MIPS_REG_PC, until)   # 800757f8: the palette upload
        self.cpu.emu_start = emu_start
        try: after = super().run(case)
        finally: self.cpu.emu_start = start
        count = struct.unpack('<I', self.r(LOG, 4))[0]
        entries = [list(struct.unpack('<8I', self.r(LOG + 4 + 32 * i, 32))) for i in range(count)]
        reads = {}
        for entry in entries:   # a TIM uploaded from a buffer this case read names the file (as the runtime's file bytes do)
            if entry[0] == 7: reads[entry[2]] = entry[1]
            elif entry[0] == 5 and entry[1] in reads: entry[1] = reads[entry[1]]
        calls = [call_text(entry) for entry in entries]
        strips = []
        for index in range(struct.unpack('<h', self.r(STRIPS, 2))[0]):
            record = struct.unpack('<I', self.r(RECORDS + 4 * index, 4))[0]
            x, y, width, height, rows, n, tx, ty, velocities, accumulators = struct.unpack('<8hII', self.r(record, 0x18))
            strips.append(dict(x=x, y=y, width=width, height=height, rows=rows, strips=n, tx=tx, ty=ty, count=struct.unpack('<h', self.r(COUNTS + 2 * index, 2))[0],
                               velocities=list(self.r(velocities, n)), accumulators=list(struct.unpack(f'<{n}h', self.r(accumulators, 2 * n)))))
        if 'model' in p:
            m = p['model']; first = bytes.fromhex(m['buffers'][m['draw']]); drawn = self.r(self._buffers[m['draw']], len(first)); other = self.r(self._buffers[m['draw'] ^ 1], len(first))
            deltas = set(); offset = 0
            for record in m['records']:
                if record & 0xff in (0xc4, 0xc8): continue
                stride, places = (0x28, (0xc, 0x14, 0x1c, 0x24)) if record & 8 else (0x20, (0xc, 0x14, 0x1c))
                for _ in range(record >> 16):
                    for at in places:
                        deltas.add(((drawn[offset + at] - first[offset + at]) & 0xff, (drawn[offset + at + 1] - first[offset + at + 1]) & 0xff))
                        if other[offset + at:offset + at + 2] != drawn[offset + at:offset + at + 2]: deltas.add('copy')
                    offset += stride
            # the uniform byte change retail made to every u / v, both buffers equal: the shift the runtime is asked for
            calls.append(f'uv(0,{next(iter(deltas))[0]},{next(iter(deltas))[1]})' if len(deltas) == 1 and 'copy' not in deltas else f'uv-inconsistent {sorted(map(str, deltas))}')
        if 'sprites' in p:
            block = struct.unpack('<I', self.r(SPRITES, 4))[0]; buffer = p['sprites']['buffer']; records = None; chain = []
            if block:
                records = [[(lambda w: w[3:5] + w[0:3] + w[5:])(list(struct.unpack('<3BxhhBBHhh', self.r(block + 0x318 + 0x28 * n + 0x14 * side + 4, 0x10)))) for side in range(2)] for n in range(33)]   # x, y, r, g, b, u, v, clut, w, h
                link = struct.unpack('<I', self.r(OT + OT_SLOT, 4))[0] & 0xffffff
                while link != OT_END & 0xffffff and len(chain) < 200:   # DR_MODE, then its SPRT
                    mode_at = 0x80000000 | link; sprite_at = 0x80000000 | struct.unpack('<I', self.r(mode_at, 4))[0] & 0xffffff
                    n, rest = divmod(sprite_at - block - 0x318 - 0x14 * buffer, 0x28)
                    chain.append(n if rest == 0 and mode_at == block + 0x18 * n + 0xc * buffer else f'stray {mode_at:x} {sprite_at:x}')
                    link = struct.unpack('<I', self.r(sprite_at, 4))[0] & 0xffffff
            sprites_after = dict(records=records, chain=chain)
        rect = list(struct.unpack('<4h', self.r(PALETTE_RECT, 8)))
        scaled_pointer = struct.unpack('<I', self.r(SCALED, 4))[0]
        freed = bytes.fromhex(case['code'])[:3] == bytes([0xfe, 0xdd, 2])
        same = not freed and p['scaled'] is not None and scaled_pointer == HEAP + 0x40000 + ((len(bytes.fromhex(p['capture'])) + 15) & ~15)
        after['pictures'] = dict(calls=calls, palette_rect=rect, upload=struct.unpack('<I', self.r(UPLOAD, 4))[0], scaled=self.r(scaled_pointer, len(bytes.fromhex(p['scaled']))).hex() if same else None,
                                 strips=strips, mode=struct.unpack('<i', self.r(MODE, 4))[0], ticks=struct.unpack('<i', self.r(TICKS, 4))[0], saved=struct.unpack('<I', self.r(SAVED, 4))[0],
                                 background=self.r(BACKGROUND, BACKGROUND_SIZE).hex(),
                                 display=dict(wide=struct.unpack('<h', self.r(WIDE, 2))[0], draw=[v for e in DRAW_ENVS for v in struct.unpack('<4h', self.r(e, 8))],
                                              display=[v for e in DISP_ENVS for v in struct.unpack('<4h', self.r(e, 8))], screen=[v for e in DISP_ENVS for v in struct.unpack('<4h', self.r(e + 8, 8))]))
        if 'sprites' in p: after['pictures']['sprites'] = sprites_after
        if 'observer' in p:
            buffer = p['observer']['buffer']; blocks = struct.unpack('<2I', self.r(OBSERVER_BLOCKS, 8))
            def tiles(block): return [list(self.r(block + 0x28 * n + 4, 4)) + list(struct.unpack('<hhBBHhhBBHhhBBxxhhBBxx', self.r(block + 0x28 * n + 8, 0x20))) for n in range(109)]
            drawn = tiles(blocks[buffer]); chain = []
            link = struct.unpack('<I', self.r(OT + OBSERVER_SLOT, 4))[0] & 0xffffff
            while link != OT_END & 0xffffff and len(chain) < 300:
                n, rest = divmod((0x80000000 | link) - blocks[buffer], 0x28); chain.append(n if rest == 0 else f'stray {link:x}')
                link = struct.unpack('<I', self.r(0x80000000 | link, 4))[0] & 0xffffff
            after['pictures']['observer'] = dict(set=struct.unpack('<I', self.r(OBSERVER_SET, 4))[0], counter=struct.unpack('<i', self.r(OBSERVER_COUNTER, 4))[0], blink=struct.unpack('<i', self.r(OBSERVER_BLINK, 4))[0],
                                                 tiles=drawn, same=drawn == tiles(blocks[buffer ^ 1]), chain=chain)
        return after


def u16(v): return struct.pack('<H', v & 0xffff)


def rng_bytes(size, seed): return random.Random(seed).randbytes(size)


def sprite_state(rng):
    """fe d4: no block (one case in eight) or one with random records (both buffers), a draw buffer."""
    def record(n): return [rng.randrange(-0x8000, 0x8000), rng.randrange(-0x8000, 0x8000), rng.randrange(256), rng.randrange(256), rng.randrange(256), rng.randrange(256), rng.randrange(256), 0xf7 << 6 | 0x10, rng.choice([8, 16]), rng.choice([8, 16])]
    return dict(buffer=rng.randrange(2), seed=rng.randrange(1 << 30), records=None if rng.random() < 0.125 else [(lambda r: [r, [rng.randrange(-0x8000, 0x8000), rng.randrange(-0x8000, 0x8000)] + r[2:]])(record(n)) for n in range(33)])   # both buffers share all but x / y (as 800aac08 / 800aadc8 write them)


def literal_or_variable(rng, literals):
    return u16(0x8000 | rng.choice(literals)) if rng.random() < 0.75 else u16(base.variable(rng))


def flagged(rng, values, masks):
    """Operands with a flags byte: a set mask bit marks the s16 literal, a clear one a variable."""
    flags, data = 0, b''
    for value, mask in zip(values, masks):
        if rng.random() < 0.8: flags |= mask; data += u16(value)
        else: data += u16(base.variable(rng))
    return data, flags


def random_strip(rng):
    n = rng.choice([1, 2, 4, 8])
    width = rng.choice([16, 32, 64, rng.randrange(1, 128)])
    return dict(x=rng.randrange(0, 1024 - width), y=rng.randrange(0, 400), width=width, height=n * 8, rows=8, strips=n, tx=rng.randrange(0, 900), ty=rng.randrange(0, 500),
                velocities=[rng.randrange(256) for _ in range(n)], accumulators=[rng.randrange(-0x8000, 0x8000) for _ in range(n)])


def pictures_state(rng, op):
    rows = rng.choice([1, 2, 4])
    capture = bytes(rng.randrange(256) for _ in range(rows * 512))
    have = op != 0x1dd or rng.random() < 0.9
    extra = dict(sprites=sprite_state(rng)) if op == 0x1d4 else dict(observer=dict(buffer=rng.randrange(2), counter=rng.choice([0, 15, 16, rng.randrange(-0x100, 0x10000)]), blink=rng.choice([0, 1, 2, 3, rng.randrange(-5, 10)]))) if op in (0x1b1, OBSERVER_FRAME) else {}
    return extra | dict(palette_rect=[0, rng.randrange(0, 480), 256, rows], capture=capture.hex() if have else None, scaled=bytes(rng.randrange(256) for _ in range(rows * 512)).hex() if have else None,
                upload=rng.choice([0, 1]), strips=[random_strip(rng) for _ in range(rng.choice([0, 1, 2, 3, 0x20] if op == 0xda else [1, 2, 3]))], rerun=1 if rng.random() < 0.1 else 0,
                mode=rng.choice([0, 1, 2, 3]), ticks=rng.randrange(0x100), saved=rng.choice([0, 1]), file=0x80190000 + rng.randrange(0x1000) * 4,
                background=bytes(rng.randrange(256) for _ in range(BACKGROUND_SIZE)).hex(),
                display=dict(wide=rng.choice([0, 1]), draw=[rng.randrange(-0x8000, 0x8000) for _ in range(8)], display=[rng.randrange(-0x8000, 0x8000) for _ in range(8)], screen=[rng.randrange(-0x8000, 0x8000) for _ in range(8)]))


def instruction(rng, op, state):
    if op == 0xe1:
        values = [rng.choice([0, 0, rng.randrange(-0x8000, 0x8000), rng.randrange(1024)]) for _ in range(2)] + [rng.choice([0, rng.randrange(1, 320), rng.randrange(-0x8000, 0x8000)]) for _ in range(4)]
        data, flags = flagged(rng, values, (0x80, 0x40, 0x20, 0x10, 0x08, 0x04))
        return bytes([0xe1]) + data + bytes([flags | rng.choice([0, 0, 1, 2, 3])])
    if op == 0x177:
        phase = rng.choice([0, 1, 1, 2, rng.randrange(3, 256)])
        file_data, flags = flagged(rng, [rng.randrange(0, 40), rng.choice([0x2c0, 0x2bf, rng.randrange(1024)]), rng.choice([0x100, 0xff, rng.randrange(512)]), rng.choice([0xff, rng.randrange(24)])], (0x80, 0x40, 0x20, 0x10))
        second = bytes([0xfe, 0x77, 1]) + file_data + bytes([flags | rng.randrange(16)])
        return bytes([0xfe, 0x77, phase]) + (second if phase == 0 else second[3:] if phase == 1 else b'')
    if op == 0x1dd:
        mode = rng.choice([0, 1, 1, 1, 2, 3, rng.randrange(4, 256)])
        rows = state['palette_rect'][3]
        if mode == 1 and state['capture'] is None: mode = 0   # retail scales through a null buffer; the runtime rejects it
        if mode == 0: return bytes([0xfe, 0xdd, 0]) + u16(0x8000 | rng.randrange(0, 512 - 4)) + u16(0x8000 | rng.choice([1, 2, 4]))
        if mode == 1:
            # the row must lie in the capture; variables hold arbitrary weights (negative and large included)
            return bytes([0xfe, 0xdd, 1]) + u16(0x8000 | rng.randrange(rows)) + literal_or_variable(rng, [0, 1, 16, 31, 32, 33, 0x7fff, rng.randrange(64)])
        return bytes([0xfe, 0xdd, mode])
    if op == 0xda:
        n = rng.choice([1, 2, 3, 4, 8, 16])
        return bytes([0xda]) + struct.pack('<8H', rng.randrange(1024), rng.randrange(512), rng.choice([16, 64, rng.randrange(1, 256)]), n * rng.choice([1, 4, 8]) + rng.choice([0, 0, 1]), n,
                                         rng.randrange(1024), rng.randrange(512), rng.randrange(0x10000))
    if op == 0x140:
        bank = rng.randrange(len(state['strips']))
        strip = rng.choice([0, 1, state['strips'][bank]['strips'] - 1, state['strips'][bank]['strips'], rng.randrange(40)])
        # literal bank and strip: a variable one may name a missing bank or a negative strip, which the runtime rejects (retail writes outside its buffers)
        return bytes([0xfe, 0x40]) + u16(0x8000 | bank) + u16(0x8000 | strip) + u16(rng.randrange(0x10000))
    if op in (0x19b, 0x19c, 0x19d): return bytes([0xfe, op & 0xff]) + literal_or_variable(rng, [1, 0x10, 0x20, rng.randrange(0x7fff)])
    if op == 0x1df: return bytes([0xfe, 0xdf]) + literal_or_variable(rng, [0, 0, 1, 2, rng.randrange(3, 0x7fff)])
    if op == 0x1a3: return bytes([0xfe, 0xa3, rng.choice([0, 0, 1, rng.randrange(256)])])
    if op == 0x180: return bytes([0xfe, 0x80]) + b''.join(u16(rng.choice([0, rng.randrange(0x10000), rng.randrange(1024)])) for _ in range(7))
    if op == 0x181:
        data, flags = flagged(rng, [rng.randrange(-0x8000, 0x8000) for _ in range(3)], (0x80, 0x40, 0x20))
        return bytes([0xfe, 0x81]) + data + bytes([flags | rng.randrange(32)])
    if op == 0x182: return bytes([0xfe, 0x82]) + b''.join(literal_or_variable(rng, [0, 0xff, rng.randrange(0x7fff), rng.randrange(256)]) for _ in range(12))
    if op == 0x11b: return bytes([0xfe, 0x1b]) + struct.pack('<2h', rng.choice([1, -1, 4, 0x100, rng.randrange(-0x8000, 0x8000)]), rng.choice([0, 2, -3, rng.randrange(-0x8000, 0x8000)]))
    if op == 0x1d4:
        mode = rng.choice([0, 1, 1, 1, 2, 3, 3])
        if mode in (1, 3) and state['sprites']['records'] is None: mode = rng.choice([0, 2])   # retail writes through the null block; the runtime refuses
        if mode in (0, 2): return bytes([0xfe, 0xd4, mode])
        values = [rng.choice([0, 1, 32, rng.randrange(33)])] + ([rng.randrange(-0x4000, 0x4000) for _ in range(2)] + [rng.choice([0, 1, 2, 5])] if mode == 1 else [rng.choice([0, 0x80, 0xff, rng.randrange(0x7fff)]) for _ in range(3)])
        return bytes([0xfe, 0xd4, mode]) + u16(0x8000 | values[0]) + b''.join(literal_or_variable(rng, [v & 0x7fff]) for v in values[1:])
    if op == 0x1b1: return bytes([0xfe, 0xb1])
    if op == OBSERVER_FRAME: return bytes([0xfe, 0xb1])
    if op == FRAME: return bytes([0x00])
    raise ValueError(op)


OPCODES = [0x11b, 0xe1, 0x177, 0x1dd, 0xda, 0x140, 0x19b, 0x19c, 0x19d, 0x1a3, 0x180, 0x181, 0x182, 0x1df, 0x1d4, 0x1b1, OBSERVER_FRAME, FRAME]


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 100
    only = {int(code, 16) for code in sys.argv[4].split(',')} if len(sys.argv) > 4 else None   # optional subset (hex, fe xx as 1xx)
    box = PictureSandbox(image); rng = random.Random(20261111); cases = []
    for op in OPCODES:
        if only is not None and op not in only: continue
        for _ in range(per):
            state = pictures_state(rng, op)
            case = dict(code=instruction(rng, op, state).hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(base.ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], pad=0, accumulated=0, ended=rng.randrange(2),
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=[base.random_entity(rng) for _ in range(base.ACTOR_COUNT)],
                        camera=base.camera_block(rng), screen=base.screen_block(rng), release=rng.randrange(4), positions=[[rng.randrange(-0x40000000, 0x40000000) for _ in range(3)] for _ in range(base.ACTOR_COUNT)],
                        disc=1 if op == 0x177 and rng.random() < 0.1 else 0, pictures=state)
            if op == FRAME: case['frame'] = True
            if op == OBSERVER_FRAME: case['observer_frame'] = True
            if op == 0x11b:
                records = [rng.choice([0x20, 0x24, 0x28, 0x2c]) | rng.randrange(1, 4) << 16 for _ in range(rng.randrange(1, 4))]
                records.insert(rng.randrange(len(records) + 1), rng.choice([0xc4, 0xc8]) | 5 << 16)
                size = sum((0x28 if r & 8 else 0x20) * (r >> 16) for r in records if r & 0xff not in (0xc4, 0xc8))
                state['model'] = dict(records=records, draw=rng.randrange(2), buffers=[bytes(rng.randrange(256) for _ in range(size)).hex() for _ in range(2)])
            case['after'] = box.run(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail picture cases for {len(OPCODES)} opcodes and the frame draw')


if __name__ == '__main__':
    main()
