# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the dialogue text renderer (main executable 80034888 with the character step 80033df0, the confirm
800345e0): runs them in the field sandbox (retail_field_cases.Sandbox) over generated window records and messages,
frame by frame, and records the record's text fields after each frame. The C# test (`FieldVmTests text`) runs the
same frames through FieldTextWindow and compares every field.

Record fields (window record 800c26b0 + 0x498*i, here at REC): +0 column, +2 line, +4/+6 origin, +0xa width, +0xc lines,
+0xe row, +0x10 flags, +0x16 top, +0x18 lines written, +0x1c text pointer, +0x20 return pointer, +0x68 rate, +0x69 this
frame's, +0x6a saved rate, +0x6b stop, +0x6c end, +0x6d mark, +0x6e highlight, +0x70..+0x7c numbers, +0x80 selector,
+0x82 queued, +0x84 timer, +0x86/+0x88 character delay, line primitives (+0x28, 0x60 each) +0x58 column.
Outside state: font globals 8005934c/54/58/64 (dialogue font header, directory 1 file 4), the system text table
[80059360] (directory 1 file 5, 800335f4/8003342c), name slots 8006d634, party name map 8006f2e8.
Stubbed (drawing): 80034ffc glyph, 80031798 / 80043b48 add primitive, 80044894 upload, 800320e8 free.

usage: retail_text_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2

sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox, RETURN, words
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

REC, PRIMS, GLYPHS, MSG, NODE, OT, SYS = 0x80174000, 0x80176000, 0x80177000, 0x80178000, 0x80179000, 0x8017a000, 0x80100000
NAMES, PARTY_NAMES = 0x8006d634, 0x8006f2e8
STUBS = (0x80034ffc, 0x80031798, 0x80043b48, 0x80044894, 0x800320e8)
FIELDS = (('column', 0, 'h'), ('line', 2, 'h'), ('x', 4, 'h'), ('y', 6, 'h'), ('width', 0xa, 'h'), ('lines', 0xc, 'h'), ('row', 0xe, 'h'),
          ('flags', 0x10, 'H'), ('top', 0x16, 'h'), ('written', 0x18, 'h'), ('cursor', 0x1c, 'I'), ('ret', 0x20, 'I'),
          ('speed', 0x68, 'B'), ('frame_speed', 0x69, 'B'), ('saved', 0x6a, 'B'), ('stop', 0x6b, 'B'), ('end', 0x6c, 'B'), ('mark', 0x6d, 'B'),
          ('highlight', 0x6e, 'B'), ('n0', 0x70, 'i'), ('n1', 0x74, 'i'), ('n2', 0x78, 'i'), ('n3', 0x7c, 'i'), ('selector', 0x80, 'h'),
          ('queued', 0x82, 'h'), ('timer', 0x84, 'h'), ('delay', 0x86, 'h'), ('reload', 0x88, 'h'))


def message(rng, font, lead):
    out = bytearray()
    def glyph():
        if rng.random() < 0.08: out.extend([lead, rng.randrange(0, 256)])
        else: out.append(rng.randrange(font['base'], lead))
    for _ in range(rng.randrange(1, 60)):
        r = rng.random()
        if r < 0.7: glyph()
        elif r < 0.75: out.append(1)
        elif r < 0.78: out.extend([2] + ([1] if rng.random() < 0.5 else []))
        elif r < 0.80: out.append(3)
        else:
            sub = rng.choice([0, 1, 1, 2, 5, 5, 9, 10, 12, 11, 13, 14, 3, 4, 6, 7, 8, 0x10])
            if sub in (0, 2, 13): out.extend([0xf, sub, rng.choice([0, 1, 3, 20])])
            elif sub == 1: out.extend([0xf, 1, rng.choice([0, 1, 2, 3])])
            elif sub == 14: out.extend([0xf, 14, rng.choice([0, 1, 4])])
            elif sub == 5: out.extend([0xf, 5, rng.choice([0, 1, 2, 7, 0x80, 0x81, 0x82])])
            elif sub in (9, 10, 12): out.extend([0xf, sub, rng.randrange(4)])
            elif sub == 11: out.extend([0xf, 11, rng.randrange(font['base'], lead)])
            elif sub == 3: out.extend([0xf, 3, rng.choice([23, 24]), rng.randrange(3), 0])
            elif sub == 4: out.extend([0xf, 4])
            elif sub in (6, 7, 8): out.extend([0xf, sub, rng.randrange(3)])
            else: out.extend([0xf, sub, 0])
    out.append(0)
    return bytes(out)


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 400
    box = Sandbox(image); cpu = box.cpu; rng = random.Random(20261112)
    with XenogearsDisc(image) as disc:
        font_file = unpack(disc.file(disc.dirs[1] + 4)); system = unpack(disc.file(disc.dirs[1] + 5))
    head = struct.unpack_from('<7H', font_file)
    font = dict(lead=head[2], narrow=head[4], trail=head[5], base=head[6])
    members = struct.unpack_from('<I', system)[0]
    table = bytearray(system); [struct.pack_into('<I', table, 4 + 4 * k, SYS + struct.unpack_from('<I', system, 4 + 4 * k)[0]) for k in range(members)]
    for address, value in ((0x8005934c, font['lead']), (0x80059354, font['narrow']), (0x80059358, font['trail']), (0x80059364, font['base']), (0x80059360, SYS + 4)):
        box.w(address, struct.pack('<I', value))
    box.w(SYS, bytes(table))
    for stub in STUBS: box.w(stub, words(0x03e00008, 0))
    box.snapshot = bytes(cpu.mem_read(0, 0x200000))
    cases = []
    for _ in range(count):
        cpu.mem_write(0, box.snapshot)
        names = [bytes(rng.randrange(font['base'], font['lead']) for _ in range(rng.randrange(0, 8))) + b'\0' for _ in range(31)]
        for slot, name in enumerate(names): box.w(NAMES + 20 * slot, name.ljust(20, b'\0'))
        party = [rng.choice([0, 1, 2, 0xff]) for _ in range(3)]
        box.w(PARTY_NAMES + 0x80, bytes(party))
        text = message(rng, font, font['lead']); box.w(MSG, text)
        lines = rng.choice([1, 2, 3, 4])
        record = bytearray(0x498)
        state = dict(column=rng.choice([0, 0, 5, 0x30]), line=rng.randrange(lines), x=rng.randrange(300), y=rng.randrange(200), width=rng.choice([0x11, 0x2b, 0x45, 0x55]),
                     lines=lines, row=rng.randrange(0x100), flags=rng.choice([4, 4, 4, 6, 0x104, 0x24, 0x44, 0x204, 0]), top=0, written=rng.randrange(4), cursor=MSG, ret=MSG,
                     speed=rng.choice([1, 1, 2, 3]), frame_speed=1, saved=rng.choice([0, 0, 2]), stop=0, end=0, mark=0, highlight=0xff,
                     n0=rng.randrange(-100000, 100000), n1=rng.randrange(1000), n2=rng.randrange(-5, 5), n3=rng.choice([0, 7, 0x100, 0x201, 0x302, 0x400, 0x500]),
                     selector=rng.choice([0, 1, 0x100, 0x201, 0x300, 0x401, 0x500]), queued=0, timer=rng.choice([0, 0, 2]), delay=0, reload=rng.choice([0, 0, 1]))
        if state['flags'] & 4 == 0 and rng.random() < 0.8:
            state['queued'] = 1; box.w(NODE, struct.pack('<2I', 0, MSG)); struct.pack_into('<I', record, 0x8c, NODE)
        for name, offset, kind in FIELDS: struct.pack_into('<' + kind, record, offset, state[name])
        struct.pack_into('<II', record, 0x28, PRIMS, GLYPHS)
        box.w(REC, record); box.w(PRIMS, bytes(0x60 * 4))
        frames, confirms = [], []
        for frame in range(rng.randrange(20, 120)):
            confirm = rng.random() < 0.12
            confirms.append(confirm)
            if confirm: call(box, 0x800345e0, REC)
            call(box, 0x80034888, REC, OT, 0)
            after = {name: struct.unpack_from('<' + kind, box.r(REC + offset, struct.calcsize(kind)))[0] for name, offset, kind in FIELDS}
            after['columns'] = [struct.unpack('<h', box.r(PRIMS + 0x60 * k + 0x58, 2))[0] for k in range(lines)]
            frames.append(after)
        cases.append(dict(message=text.hex(), names=[n.hex() for n in names], party=party, state=state, confirms=confirms, frames=frames))
    Path(out).write_text(json.dumps(dict(font=font, system=system.hex(), system_base=SYS, message_base=MSG, names_base=NAMES, digits=0x8005a0e4, cases=cases)))
    print(f'{len(cases)} retail text cases, {sum(len(c["frames"]) for c in cases)} frames')


def call(box, address, *arguments):
    cpu = box.cpu
    for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2), arguments): cpu.reg_write(register, value)
    cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
    cpu.emu_start(address, RETURN, count=400000)
    if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{address:08x} did not return')


if __name__ == '__main__':
    main()
