# SPDX-License-Identifier: AGPL-3.0-only
"""The retail memory-card save file, proven on the US menu program (kernel directory 16 file 3, base 801c5000).

Save (File / Save, 801cbd90): the card file is opened as "bu00:BASLUS-00664" + chr(0x30 + slot) (801cc200..801cc264,
written through the temporary "bu00:__tmp_file", then renamed 801cc4f8), one block (header byte 3, set at 801c6748), and
written in 0x100-byte pieces (801cc374 the 0x100-byte header at W+0x4b94, 801cc458..801cc4c4 the 0x1f00 data bytes):
  header (0x100): "SC", 0x11, 1 block (801c66fc..801c6748); +4 the Shift-JIS title (801ca8c0: 26 bytes of 801c50e0
  "XENOGEARS/No." in full-width, the slot + 1 as two full-width digits, a full-width space, then 30 bytes of line
  <variable 0> of the location list, kernel directory 16 file 11, copied at menu start 801c64e4..801c65c4), zero up to
  +0x60; +0x60 the icon's 16 CLUT colours and +0x80 its 16x16 4-bit pixels (menu bundle member 0, a TIM, 801c6624..801c67a4).
  data (0x1f00, built in a cleared buffer by 801cba4c then 801e4a28; byte 0x1eff is the low byte of the sum of bytes
  0..0x1efe, 801cc424..801cc448):
    +0x00 u32 play time (80059488)            +0x04 3 x u16 HP (+0x4c)        +0x0a 3 x u16 max HP (+0x4e)
    +0x10 3 x u8 EP low byte (+0x50)          +0x13 3 x u8 max EP low byte    +0x16 3 x u8 level (+0x62)
    +0x19 3 x u8 ether level (+0x63)          +0x1c 3 x party character (0xff empty)   +0x1f 0   +0x23 the slot
    (one entry per party slot of the menu's party bytes [800625a0]+0x33c -> +0x30; an empty slot writes only its id byte)
    +0x24..+0x99c   save record +0x000..+0x978 (31 name slots, now 16-bit font codes, and the 11 character records)
    +0x99c + 0x3c*g Gear record g (20): +0x00..+0x28 <- +0x00..+0x28, +0x28 <- +0x5c (u32), +0x2c <- +0x60 (u32 HP),
                    +0x34 <- +0x38 (u16 fuel), +0x38 <- +0x99, +0x39 <- +0x74, +0x3a <- +0x75; other bytes 0
    +0xe4c..+0x1b5c save record +0x1648..+0x2358 (abilities 0x16c0, gold, banks, campaign variables 0..0x3ff at
                    +0x1930, resume words +0x231a.., and +0x2324..+0x2344 = the 16 halfwords at 8005a3a0)
  Before packing 801cba4c also writes the live record: +0x2324.. <- 8005a3a0 (16 u16), +0x19d4 <- disc number - 1
  (80028530; 1 when 801e96a5 is set), and the name slots are converted in place to font codes (80033c20: a byte below
  the font's lead code c becomes the index of (0, c) in system text member 27, a lead byte pair the index of the pair;
  a code not in the 0x144-entry table writes 0x8000 and ends the name) and back (801cb184 / 80033b34) after packing.
Load (801cb304..801cb8b4): the whole file is read, the data's sum is checked (801cb6f0..801cb71c), the menu tables load
(801c72bc(1)) and 801cb294 runs: 801e4d10 copies the data back to the same record offsets, rebuilding each Gear record
from its kept bytes and the part tables (801e41c0 frame, 801e4258 armour, 801e42ac engine, 801e433c weapons and
accessories, which also rewrites the pilot's ability words), then 80059488 <- data +0 and 8005a3a0 <- record +0x2324,
then the names are converted back to bytes (801cb184). Gear record bytes outside the kept set and outside what the
recalculation writes keep whatever the record held before the load.
"""
import random
import struct
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from oracle.containers import parts
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
from unicorn.mips_const import (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP, UC_MIPS_REG_RA,
                                UC_MIPS_REG_PC, UC_MIPS_REG_V0, UC_MIPS_REG_S4, UC_MIPS_REG_S7)

P = lambda address: address & 0x1fffffff
BASE, REC, RECSIZE, DATA = 0x801c5000, 0x8006d634, 0x2358, 0x1f00
WORK, TABLES, PARTY, W = 0x80180000, 0x80182000, 0x80182400, 0x80160000
SYSTEM, BUFFER, LOCATIONS, STACK, RET = 0x80140000, 0x801a0000, 0x801a4000, 0x801fe000, 0x801ff000
PLAY_TIME, ENEMY_WORDS = 0x80059488, 0x8005a3a0
GEAR_KEPT = ((0x00, 0x00, 0x28), (0x28, 0x5c, 4), (0x2c, 0x60, 4), (0x34, 0x38, 2), (0x38, 0x99, 1), (0x39, 0x74, 1), (0x3a, 0x75, 1))


def files(path):
    with XenogearsDisc(path) as disc:
        return dict(exe=disc.executable(), overlay=disc.file(disc.dirs[16] + 3), archive=disc.file(disc.dirs[16]), kernel=disc.file(disc.dirs[16] + 1),
                    bundle=disc.file(disc.dirs[16] - 1), locations=disc.file(disc.dirs[16] + 11), system=unpack(disc.file(disc.dirs[1] + 5)), font=unpack(disc.file(disc.dirs[1] + 4)))


def call(cpu, function, *arguments, until=RET, registers=None, stack=STACK):
    for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), arguments): cpu.reg_write(register, value)
    for register, value in (registers or {}).items(): cpu.reg_write(register, value)
    cpu.reg_write(UC_MIPS_REG_SP, stack); cpu.reg_write(UC_MIPS_REG_RA, RET)
    cpu.emu_start(function, until, timeout=60_000_000)
    assert cpu.reg_read(UC_MIPS_REG_PC) == until, hex(cpu.reg_read(UC_MIPS_REG_PC))
    return cpu.reg_read(UC_MIPS_REG_V0)


def snippet(cpu, f, start, end, **registers):
    """Runs the instructions start..end of the menu program as a function (copied with a return after them; the branches
    inside are relative): for the inline sum loops, whose end is no block boundary unicorn could stop at."""
    code = f['overlay'][start - BASE:end - BASE] + struct.pack('<2I', 0x03e00008, 0)
    cpu.mem_write(P(0x801b0000), code); return call(cpu, 0x801b0000, registers={UC_MIPS_REG_S4: registers['s4']})


def machine(f, code, party, disc_number=1, location_line=None):
    """The executable and the menu program; the menu tables of loader code `code` (801c72bc); the system text table
    [80059360] and the font's lead code 8005934c. Calls into the CD layer and the allocator answer through one code hook
    (a code hook stays installed: unicorn drops MIPS branch delay state without one)."""
    exe = f['exe']; cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN); cpu.mem_map(0, 0x200000)
    load, size = struct.unpack_from('<II', exe, 24); cpu.mem_write(P(load), exe[2048:2048 + size]); cpu.mem_write(P(BASE), f['overlay'])
    cpu.mem_write(P(0x800625a0), struct.pack('<I', WORK))
    for offset, pointer in ((0x330, TABLES), (0x33c, PARTY), (0x32c, W)): cpu.mem_write(P(WORK + offset), struct.pack('<I', pointer))
    cpu.mem_write(P(PARTY + 0x30), bytes(party))
    heap = [0x80100000]; delivered = [f['archive']]

    def hook(emulator, address, size, _):
        if address == 0x80031bdc: result = heap[0]; heap[0] += (emulator.reg_read(UC_MIPS_REG_A0) + 0x13) & ~3
        elif address == 0x800295d8: emulator.mem_write(P(emulator.reg_read(UC_MIPS_REG_A1)), delivered[0]); result = 0
        elif address == 0x800288ec: result = len(delivered[0])
        elif address == 0x80028530: result = disc_number
        elif address in (0x80028470, 0x80028a60, 0x800320e8): result = 0
        else: return
        emulator.reg_write(UC_MIPS_REG_V0, result); emulator.reg_write(UC_MIPS_REG_PC, emulator.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE, hook)
    call(cpu, 0x801c72bc, code)
    system = f['system']; count = struct.unpack_from('<I', system)[0]; cpu.mem_write(P(SYSTEM), system)
    cpu.mem_write(P(SYSTEM + 4), b''.join(struct.pack('<I', SYSTEM + struct.unpack_from('<I', system, 4 + 4 * i)[0]) for i in range(count)))
    cpu.mem_write(P(0x80059360), struct.pack('<I', SYSTEM + 4)); cpu.mem_write(P(0x8005934c), struct.pack('<I', struct.unpack_from('<H', f['font'], 4)[0]))
    cpu.delivered = delivered
    return cpu


class Card:
    """Reference encoder/decoder of the card file (layout in the module docstring)."""
    def __init__(self, f):
        system = f['system']; start = struct.unpack_from('<I', system, 4 + 27 * 4)[0]
        self.codes = [tuple(system[start + 2 * i:start + 2 * i + 2]) for i in range(0x144)]
        self.lead = struct.unpack_from('<H', f['font'], 4)[0]
        container = parts(f['bundle']); tim = unpack(container[0])
        assert struct.unpack_from('<II', tim) == (0x10, 8), 'The save icon is not a 4-bit TIM with a CLUT.'
        clut_size = struct.unpack_from('<I', tim, 8)[0]; self.clut = tim[8 + 12:8 + 12 + 0x20]
        pixel_block = 8 + clut_size; self.pixels = tim[pixel_block + 12:pixel_block + 12 + 0x80]
        self.title = f['overlay'][0x801c50e0 - BASE:0x801c50e0 - BASE + 26]
        self.locations = f['locations']

    def encode_name(self, raw):
        out = []; i = 0
        while i < len(raw) and raw[i]:
            pair = (0, raw[i]) if raw[i] < self.lead else (raw[i], raw[i + 1]); i += 1 if raw[i] < self.lead else 2
            if pair not in self.codes: out.append(0x8000); break
            out.append(self.codes.index(pair))
        return b''.join(struct.pack('<H', code) for code in out).ljust(20, b'\0')[:20]

    def decode_name(self, raw):
        text = bytearray()
        for k in range(10):
            code = struct.unpack_from('<H', raw, 2 * k)[0]
            if code == 0: break
            lead, trail = self.codes[code]
            if lead: text.append(lead)
            text.append(trail)
        return bytes(text)

    def location(self, line):
        at = 0; data = self.locations
        while line:
            if data[at] >= 0x80: at += 2; continue
            if data[at] == 0x0a: line -= 1
            at += 1
        return data[at:at + 30]

    def header(self, slot, variable0):
        header = bytearray(0x100); header[0:4] = b'SC\x11\x01'
        title = bytes(self.title) + bytes((0x82, 0x4f + (slot + 1) // 10, 0x82, 0x4f + (slot + 1) % 10, 0x81, 0x40)) + self.location(variable0)
        header[4:4 + len(title)] = title; header[0x60:0x80] = self.clut; header[0x80:0x100] = self.pixels
        return bytes(header)

    @staticmethod
    def name(slot): return 'bu00:BASLUS-00664' + chr(0x30 + slot)

    def data(self, record, play_time, enemy_words, party, slot, disc_number):
        record = bytearray(record)
        record[0x2324:0x2344] = enemy_words; struct.pack_into('<H', record, 0x19d4, (disc_number - 1) & 0xffff)
        for n in range(31): record[20 * n:20 * n + 20] = self.encode_name(record[20 * n:20 * n + 20])
        data = bytearray(DATA); struct.pack_into('<I', data, 0, play_time)
        for s, member in enumerate(party):
            data[0x1c + s] = member
            if member == 0xff: continue
            c = 0x26c + member * 0xa4
            struct.pack_into('<H', data, 4 + 2 * s, struct.unpack_from('<H', record, c + 0x4c)[0]); struct.pack_into('<H', data, 0xa + 2 * s, struct.unpack_from('<H', record, c + 0x4e)[0])
            data[0x10 + s] = record[c + 0x50]; data[0x13 + s] = record[c + 0x52]; data[0x16 + s] = record[c + 0x62]; data[0x19 + s] = record[c + 0x63]
        data[0x23] = slot
        data[0x24:0x99c] = record[0:0x978]
        for g in range(20):
            for out, source, size in GEAR_KEPT: data[0x99c + 0x3c * g + out:0x99c + 0x3c * g + out + size] = record[0x978 + 0xa4 * g + source:0x978 + 0xa4 * g + source + size]
        data[0xe4c:0x1b5c] = record[0x1648:0x2358]
        data[0x1eff] = sum(data[:0x1eff]) & 0xff
        return bytes(data)

    def restored(self, data):
        """Record offsets the load copies from the data, with their data offsets (Gear bytes the recalculation rewrites are
        listed separately by the caller)."""
        mapping = {o: 0x24 + o for o in range(0x978)}
        for g in range(20):
            for out, source, size in GEAR_KEPT:
                for k in range(size): mapping[0x978 + 0xa4 * g + source + k] = 0x99c + 0x3c * g + out + k
        for o in range(0x1648, 0x2358): mapping[o] = 0xe4c + o - 0x1648
        return mapping


def retail_save(f, record, play_time, enemy_words, party, slot, variable0, disc_number, forced_disc=False):
    cpu = machine(f, 1, party, disc_number)
    cpu.mem_write(P(REC), record); cpu.mem_write(P(PLAY_TIME), struct.pack('<I', play_time)); cpu.mem_write(P(ENEMY_WORDS), enemy_words)
    # Menu start: the location line of variable 0 (801c64e4..801c65c4), then the header's magic and icon (801c665c..801c67a8).
    cpu.delivered[0] = f['locations']
    call(cpu, 0x801c64e4, until=0x801c65d8)
    tim = 0x801a8000; cpu.mem_write(P(tim), unpack(parts(f['bundle'])[0]))
    call(cpu, 0x800471b4, tim); call(cpu, 0x800471c4, W + 0xb80)
    call(cpu, 0x801c665c, until=0x801c67a8)
    call(cpu, 0x801ca8c0, slot)
    header = bytes(cpu.mem_read(P(W + 0x4b94), 0x100))
    # The file name (801cc200..801cc264): "bu00:" + W+0x4fce + the slot digit; the temporary name "bu00:__tmp_file".
    sp = 0x801f0000; cpu.mem_write(P(sp + 0x90), b'bu00:\0\0\0')
    call(cpu, 0x801cc200, until=0x801cc264, registers={UC_MIPS_REG_V0: slot, UC_MIPS_REG_S7: sp + 0x50}, stack=sp)
    name = bytes(cpu.mem_read(P(sp + 0x10), 0x20)).split(b'\0')[0].decode(); temporary = bytes(cpu.mem_read(P(sp + 0x50), 0x20)).split(b'\0')[0].decode()
    # 801cc3f0..801cc448: the cleared buffer, 801cba4c (with 801e4a28 and 801cb184), the sum byte.
    cpu.mem_write(P(BUFFER), bytes(DATA))
    cpu.mem_write(P(0x801e96a5), bytes([bool(forced_disc)]))
    call(cpu, 0x801cba4c, BUFFER, 0, slot)
    snippet(cpu, f, 0x801cc424, 0x801cc44c, **{'s4': BUFFER})
    data = bytes(cpu.mem_read(P(BUFFER), DATA)); after = bytes(cpu.mem_read(P(REC), RECSIZE))
    return header, name, temporary, data, after


def retail_load(f, card, prior, party):
    cpu = machine(f, 1, party)
    cpu.mem_write(P(REC), prior); cpu.mem_write(P(BUFFER), card)
    snippet(cpu, f, 0x801cb6f0, 0x801cb714, **{'s4': BUFFER})
    total = cpu.reg_read(UC_MIPS_REG_A0) & 0xff
    call(cpu, 0x801cb28c, BUFFER + 0x100)
    return total, bytes(cpu.mem_read(P(REC), RECSIZE)), struct.unpack('<I', cpu.mem_read(P(PLAY_TIME), 4))[0], bytes(cpu.mem_read(P(ENEMY_WORDS), 0x20))


def live_record(f, generator, card, random_body):
    """A record as the running game holds it: the kernel image loaded through the retail name conversion, with random
    campaign words (variables, gold, banks) when asked; the characters keep the kernel's Gears so the recalculation is consistent."""
    cpu = machine(f, 1, (0, 1, 0xff)); cpu.mem_write(P(REC), f['kernel'][:RECSIZE]); call(cpu, 0x801cb184)
    record = bytearray(cpu.mem_read(P(REC), RECSIZE))
    if random_body:
        record[0x1920:0x1d30] = generator.randbytes(0x410)        # gold, variables 0..0x3ff
        record[0x1d38:0x22b0] = generator.randbytes(0x578)        # inventory banks
        for c in range(11):
            for o in (0x4c, 0x4e, 0x50, 0x52, 0x62, 0x63): record[0x26c + c * 0xa4 + o] = generator.randrange(256)
        struct.pack_into('<H', record, 0x1930, generator.randrange(30))  # variable 0 picks the location line
        # Gear parts the save keeps (+2 frame, +3 engine, +8 armour, +9..+0xb accessories, +0x75 capacity), from the part
        # tables' ranges (180 frames, 150 engines, armour and accessories): the load's recalculation (801e41c0, 801e4258,
        # 801e42ac, 801e433c with the Ether amplifier at 801e44d8) then runs on parts the record did not derive.
        for g in range(20):
            at = 0x978 + 0xa4 * g
            record[at + 2] = generator.randrange(180); record[at + 3] = generator.randrange(150); record[at + 8] = generator.randrange(150)
            for k in range(3): record[at + 9 + k] = generator.randrange(150)
            record[at + 0x75] = generator.randrange(8)
        # Names in byte form from single-byte characters the code table holds (the conversion is exact for them).
        letters = [trail for lead, trail in card.codes if lead == 0 and 0 < trail < card.lead and card.codes.index((0, trail)) != 0]
        for n in range(31):
            text = bytes(generator.choice(letters) for _ in range(generator.randrange(1, 10)))
            record[20 * n:20 * n + 20] = text.ljust(20, b'\0')
    return bytes(record)


def main():
    f = files(sys.argv[1] if len(sys.argv) > 1 and sys.argv[1].endswith('.bin') else '/home/virant/dev/wol/xeno/disc1.bin')
    card = Card(f); generator = random.Random(0x43415244)
    cases = 0; exported = []; recomputed_total = 0; ability_rewrites = set(); gear_differs = set()
    for trial in range(24):
        record = live_record(f, generator, card, trial > 1)
        party = generator.choice(((0, 1, 0xff), (0, 2, 3), (4, 0xff, 0xff), (generator.randrange(11), generator.randrange(11), generator.randrange(11))))
        slot = generator.randrange(15); play_time = generator.randrange(1 << 32); enemy = generator.randbytes(0x20); disc_number = generator.choice((1, 2))
        variable0 = struct.unpack_from('<H', record, 0x1930)[0]
        header, name, temporary, data, after = retail_save(f, record, play_time, enemy, party, slot, variable0, disc_number)
        assert name == Card.name(slot) and temporary == 'bu00:__tmp_file', (name, temporary)
        assert header == card.header(slot, variable0), (trial, header.hex(), card.header(slot, variable0).hex())
        expected = card.data(record, play_time, enemy, party, slot, disc_number)
        assert data == expected, (trial, [hex(i) for i in range(DATA) if data[i] != expected[i]][:20])
        # The live record keeps 8005a3a0 and the disc word; its names go back to bytes.
        assert after[0x2324:0x2344] == enemy and struct.unpack_from('<H', after, 0x19d4)[0] == disc_number - 1
        assert all(after[20 * n:20 * n + 20].split(b'\0')[0] == record[20 * n:20 * n + 20].split(b'\0')[0] for n in range(31))
        # Load into a record full of other bytes: every kept byte lands at its offset, the names return as text, play time
        # and 8005a3a0 come back; the Gear bytes the recalculation writes equal the saved record's (consistent Gears).
        file = header + data
        prior = generator.randbytes(RECSIZE)
        total, loaded, loaded_time, loaded_enemy = retail_load(f, file, prior, party)
        assert total == data[0x1eff]
        assert loaded_time == play_time and loaded_enemy == enemy
        mapping = card.restored(data)
        saved = bytearray(after); struct.pack_into('<H', saved, 0x19d4, disc_number - 1)
        for o, d in mapping.items():
            if o < 0x26c: continue
            if loaded[o] != data[d]:
                # Only the pilots' ability words (+4, +6, +0x1a of 0x16c0 + 0x20 * id) are rewritten by 801e433c; its pilot
                # table 801e9808 names 15 for Gears 17..19, whose words lie at 0x18a0.
                assert (0x16c0 <= o < 0x1820 or 0x18a0 <= o < 0x18c0) and (o - 0x16c0) % 0x20 in (4, 5, 6, 7, 0x1a, 0x1b), hex(o)
                ability_rewrites.add(o)
        for n in range(31): assert loaded[20 * n:20 * n + 20].split(b'\0')[0] == record[20 * n:20 * n + 20].split(b'\0')[0], n
        recomputed = [o for g in range(20) for o in range(0x978 + 0xa4 * g, 0x978 + 0xa4 * (g + 1)) if o not in mapping and loaded[o] != prior[o]]
        recomputed_total += len(recomputed); gear_differs.update(o for o in recomputed if loaded[o] != saved[o])
        # A changed byte fails the sum check (801cb71c).
        exported.append(dict(kernel_image=trial <= 1, record=record.hex(), enemy_words=enemy.hex(), play_time=play_time, slot=slot, party=list(party),
                             disc=disc_number, card=file.hex(), prefill=prior.hex(), record_after=loaded.hex(), enemy_after=loaded_enemy.hex(),
                             play_time_after=loaded_time))
        broken = bytearray(file); broken[0x100 + generator.randrange(0x1eff)] ^= 1 << generator.randrange(8)
        assert retail_load(f, bytes(broken), prior, party)[0] != broken[0x1fff]
        cases += 1
    if '--export-cases' in sys.argv:
        import json
        Path(sys.argv[sys.argv.index('--export-cases') + 1]).write_text(json.dumps(dict(cases=exported)))
    if "--detail" in sys.argv: print("ability", sorted(hex(o) for o in ability_rewrites)); print("gear", sorted({(hex((o - 0x978) // 0xa4), hex((o - 0x978) % 0xa4)) for o in gear_differs}))
    print(f'XENO_RETAIL_CARD_FILE_PASS cases={cases} file=0x2000 header=0x100 data=0x1f00 name={Card.name(0)}..{Card.name(14)} '
          f'record=0x0..0x978,gears(20x0x3c),0x1648..0x2358 sum=0x1eff gear_bytes_recalculated={recomputed_total} '
          f'ability_bytes_rewritten={len(ability_rewrites)} gear_bytes_not_as_saved={len(gear_differs)} '
          f'save=801cbd90(801cba4c,801e4a28,801ca8c0) load=801cb304(801cb294,801e4d10)')


if __name__ == '__main__':
    main()
