# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the dialogue windows' frame: 800805f4 (free finished / closed records, transition count) then
8008004c (input, queue, text 80034888, the drawer 8007e1c0's geometry and continue marker, the choice cursor 8007dcf8)
over the four records at 800c26b0 (stride 0x498), frame by frame with generated pad words. The C# test
(`FieldVmTests windows`) runs the same frames through FieldDialogueWindows.Frame and compares.

Stubbed: drawing (80034ffc glyph, 80031798 / 80043b48 add primitive, 80044894 upload, 80043a1c texture page 0,
800454dc draw mode), 800320e8 free, 800324b8 tag; 80031bdc allocates from a bump pointer.
Read back per record: +0x3f0..+0x400 words, +0x364..+0x36a choice, +0x3ac prompt, +0x3f2 marker delay, +0x404..+0x410
offset and step, +0x6e highlight, the text fields, the marker point +0x3d0/+0x3d2 (buffer 0) and the drawn rectangle
from the frame primitive (+0x1dc x - 8, +0x1de y - 7, +0x204 x + w - 8, +0x22e y + h - 9); the owners' +0x81 and the
open mask 800b2174.

usage: retail_window_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox, words, ACTORS, ENTITIES
from retail_text_cases import call, FIELDS as TEXT_FIELDS
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

WINDOWS, MSG, PRIMS, OT, HEAP = 0x800c26b0, 0x80178000, 0x80176000, 0x8017a000, 0x80150000
STUBS = (0x80034ffc, 0x80031798, 0x80043b48, 0x80044894, 0x800454dc, 0x800320e8, 0x800324b8)
WINDOW = (('flags', 0x3f4, 'H'), ('closing', 0x3f6, 'h'), ('age', 0x3f8, 'H'), ('independent', 0x3fa, 'h'), ('state', 0x3fc, 'h'), ('owner', 0x3fe, 'h'),
          ('actor', 0x400, 'h'), ('transition', 0x3f0, 'h'), ('delay', 0x3f2, 'h'), ('prompt', 0x3ac, 'h'), ('choice', 0x364, 'h'), ('first', 0x366, 'h'),
          ('count', 0x368, 'h'), ('cursor', 0x36a, 'h'), ('box_x', 0x94, 'h'), ('box_y', 0x96, 'h'), ('box_w', 0x98, 'h'), ('box_h', 0x9a, 'h'),
          ('offset_x', 0x404, 'i'), ('offset_y', 0x408, 'i'), ('step_x', 0x40c, 'i'), ('step_y', 0x410, 'i'), ('message', 0x90, 'I'))


def message(rng, font):
    out = bytearray()
    for _ in range(rng.randrange(1, 30)):
        r = rng.random()
        if r < 0.75: out.append(rng.randrange(font['base'], font['lead']))
        elif r < 0.82: out.append(1)
        elif r < 0.86: out.append(3)
        elif r < 0.89: out.extend([2, 1])
        else:
            sub = rng.choice([0, 1, 2, 13, 14])
            out.extend([0xf, sub, rng.choice([0, 1, 2, 5]) if sub in (1, 14) else rng.choice([0, 1, 4, 12])])
    out.append(0)
    return bytes(out)


def one_case(box, rng, font, fixed=None):
    """One case: random records, or the fixed ones (window / text overrides per record, messages, pad words per frame)."""
    cpu = box.cpu; fixed = fixed or {}
    cpu.mem_write(0, box.snapshot)
    box.w(HEAP, struct.pack('<I', HEAP + 0x10))
    box.w(0x800afb10, struct.pack('<I', ACTORS))
    owners = [rng.randrange(256) for _ in range(4)]
    for actor in range(4):
        box.w(ACTORS + actor * 0x5c + 0x4c, struct.pack('<I', ENTITIES + actor * 0x200)); box.w(ENTITIES + actor * 0x200 + 0x80, bytes([0xff, owners[actor]]))
    ticks = rng.choice([8, 8, 6, 4, 1])
    if 'ticks' in fixed: ticks = fixed['ticks']
    box.w(0x800b21d6, struct.pack('<h', ticks))
    mask = rng.randrange(0x10)
    box.w(0x800b2174, struct.pack('<H', mask))
    windows, texts, messages = [], [], []
    ages = rng.sample(range(4), 4)
    for index in range(4):
        used = rng.random() < 0.75
        lines = rng.choice([1, 2, 3, 4])
        text = message(rng, font)
        if 'messages' in fixed: text = fixed['messages'][index]
        messages.append(text.hex()); box.w(MSG + 0x100 * index, text)
        w = dict(flags=rng.choice([0x81, 1, 0x41, 0xc1]), closing=0 if used else -1, age=ages[index] if used else 0xffff, independent=1 if rng.random() < 0.1 else 0,
                 state=rng.choice([-1, -1, -1, 0]), owner=rng.randrange(4) if used else 0xff, actor=rng.randrange(4), transition=rng.choice([0, 0, 0, 1, ticks, rng.randrange(ticks + 1)]),
                 delay=rng.choice([0, 1, 2]), prompt=-1, choice=rng.choice([-1, -1, 0]), first=rng.randrange(3), count=rng.randrange(1, 4), cursor=rng.randrange(3),
                 box_x=rng.randrange(0, 200), box_y=rng.randrange(0, 150), box_w=rng.choice([0x58, 0x130, 0x120, 0x20]), box_h=rng.choice([0x1e, 0x2c, 0x48, 0x10]),
                 offset_x=rng.randrange(-100, 100) << 16, offset_y=rng.randrange(-100, 100) << 16, step_x=rng.randrange(-30, 30) << 16, step_y=rng.randrange(-30, 30) << 16,
                 message=MSG + 0x100 * index)
        t = dict(column=0, line=0, x=w['box_x'] + 8, y=w['box_y'] + 8, width=rng.choice([0x11, 0x2b, 0x45]), lines=lines, row=0,
                 flags=rng.choice([2, 2, 6, 0xe, 0x206]), top=0, written=0, cursor=MSG + 0x100 * index, ret=MSG + 0x100 * index,
                 speed=rng.choice([1, 2]), frame_speed=1, saved=0, stop=rng.choice([0, 1, 3]), end=rng.choice([0, 0, 1]), mark=0, highlight=0xff,
                 n0=0, n1=0, n2=0, n3=0, selector=0, queued=0, timer=rng.choice([0, 0, 3]), delay=0, reload=0)
        if 'windows' in fixed: w.update(fixed['windows'][index])
        if 'texts' in fixed: t.update(fixed['texts'][index])
        record = bytearray(0x498)
        for name, offset, kind in WINDOW: struct.pack_into('<' + kind, record, offset, w[name])
        for name, offset, kind in TEXT_FIELDS: struct.pack_into('<' + kind, record, offset, t[name])
        struct.pack_into('<II', record, 0x28, PRIMS + index * 0x200, PRIMS + 0x1000 + index * 0x400)
        struct.pack_into('<h', record, 0x14, 0xe)   # line height, as 80032f54 sets it
        box.w(WINDOWS + 0x498 * index, record); box.w(PRIMS + index * 0x200, bytes(0x200))
        windows.append(w); texts.append(t)
    frames = []
    pads = fixed.get('pads') or [None] * rng.randrange(10, 60)
    for pad in pads:
        pressed = rng.choice([0, 0, 0, 0x20, 0x4000, 0x1000, 0x20 | 0x4000]); repeat = pressed | rng.choice([0, 0, 0x4000, 0x1000])
        if pad is not None: pressed, repeat = pad
        box.w(0x800c2694, struct.pack('<H', pressed)); box.w(0x800c3900, struct.pack('<H', repeat))
        call(box, 0x800805f4); call(box, 0x8008004c, OT, 0)
        after = []
        for index in range(4):
            base = WINDOWS + 0x498 * index
            r = {name: struct.unpack('<' + kind, box.r(base + offset, struct.calcsize(kind)))[0] for name, offset, kind in WINDOW}
            r.update({'text_' + name: struct.unpack('<' + kind, box.r(base + offset, struct.calcsize(kind)))[0] for name, offset, kind in TEXT_FIELDS})
            r['marker'] = list(struct.unpack('<2h', box.r(base + 0x3d0, 4)))
            x8, y7 = struct.unpack('<2h', box.r(base + 0x1dc, 4)); right, = struct.unpack('<h', box.r(base + 0x204, 2)); bottom, = struct.unpack('<h', box.r(base + 0x22e, 2))
            r['drawn'] = [x8 + 8, y7 + 7, right - x8, bottom - y7 + 2] if (x8, y7, right, bottom) != (0, 0, 0, 0) else None
            after.append(r)
        frames.append(dict(pressed=pressed, repeat=repeat, windows=after, choices=[box.r(ENTITIES + a * 0x200 + 0x81, 1)[0] for a in range(4)],
                           mask=struct.unpack('<H', box.r(0x800b2174, 2))[0]))
        box.w(WINDOWS + 0x3d0, bytes(4)); [box.w(WINDOWS + 0x498 * i + 0x3d0, bytes(4)) for i in range(4)]
        [box.w(WINDOWS + 0x498 * i + 0x1dc, bytes(0x60)) for i in range(4)]
    return dict(ticks=ticks, mask=mask, owners=owners, windows=windows, texts=texts, messages=messages, frames=frames)


def confirm_cases(font):
    """Window 0 alone (the newest, framed, no choice, transition over) on a long message: glyphs over several lines, a
    page break (02 01), a pause (0f 00), a timed close (0f 0d) and the end; text speed 1 or 2 (8007fd10), confirm (0x20)
    pressed every frame, every other frame, every eighth frame (the validators' taps) or never."""
    glyph = lambda k: font['base'] + 0x21 + k % 40
    body = bytes(glyph(k) for k in range(30)) + b'\x01' + bytes(glyph(k) for k in range(25)) + b'\x02\x01' + bytes(glyph(k) for k in range(20)) \
        + b'\x0f\x00\x0a' + bytes(glyph(k) for k in range(12)) + b'\x0f\x0d\x1e\x00' + bytes(glyph(k) for k in range(8)) + b'\x00'
    cases = []
    for speed in (1, 2):
        for every in (1, 2, 8, 0):
            pads = [(0x20, 0x20) if every and frame % every == 0 else (0, 0) for frame in range(220)]
            free = dict(closing=-1, age=0xffff, owner=0xff, independent=0, state=-1)
            windows = [dict(flags=1, closing=0, age=0, independent=0, state=-1, owner=1, transition=0, delay=2, prompt=-1, choice=-1, box_x=24, box_y=140, box_w=0x110, box_h=0x48),
                       free, free, free]
            text = dict(column=0, line=0, x=32, y=148, width=0x45, lines=4, row=0, flags=6, top=0, written=0, speed=speed, frame_speed=1, saved=0, stop=0, end=0, timer=0)
            cases.append(dict(ticks=8, windows=windows, texts=[text, dict(text), dict(text), dict(text)], messages=[body, b'\x00', b'\x00', b'\x00'], pads=pads))
    return cases


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 300
    box = Sandbox(image); cpu = box.cpu; rng = random.Random(20261113)
    with XenogearsDisc(image) as disc: font_file = unpack(disc.file(disc.dirs[1] + 4))
    head = struct.unpack_from('<7H', font_file)
    font = dict(lead=head[2], narrow=head[4], trail=head[5], base=head[6])
    for address, value in ((0x8005934c, font['lead']), (0x80059354, font['narrow']), (0x80059358, font['trail']), (0x80059364, font['base'])):
        box.w(address, struct.pack('<I', value))
    for stub in STUBS: box.w(stub, words(0x03e00008, 0))
    box.w(0x80043a1c, words(0x03e00008, 0x00001021))
    # 80031bdc: v0 = [HEAP]; [HEAP] += 0x10
    box.w(0x80031bdc, words(0x3c088015, 0x8d020000, 0x24490010, 0x03e00008, 0xad090000))
    box.snapshot = bytes(cpu.mem_read(0, 0x200000))
    cases = [one_case(box, rng, font) for _ in range(count)]
    # Confirm on a page still printing (800345e0 from 8008004c): one window, long messages, confirm every frame, every
    # other frame or never; the text must print at its own rate (only 0x100 triples it, 80034944, and no field routine
    # sets it) and only the stop and a timed close (0f 0d) react to the confirm.
    for case in confirm_cases(font):
        cases.append(one_case(box, random.Random(7), font, case))
    Path(out).write_text(json.dumps(dict(font=font, message_base=MSG, cases=cases)))
    print(f'{len(cases)} retail window cases, {sum(len(c["frames"]) for c in cases)} frames')


if __name__ == '__main__':
    main()
