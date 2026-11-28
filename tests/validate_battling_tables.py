# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle of the Battling tables the disc decoder (runtime/battling/BattlingProgram.cs) reads.

The Battling program (kernel module 4) runs in Unicorn beside the kernel executable (the machine of
validate_battling_match.py, which also runs the terrain load 80082138 on the disc's terrain file). Each table is
observed through the retail routine that reads it:

* Fighter setup 80084c88(record, Gear file, player) for every Gear and both players, the Gear file placed in RAM
  and relocated by the program's 8008af6c, and +0x909 = Gear as 8008509c leaves it. Node building (8008b38c,
  80089c54, 80089c88), texture page setup (8008a140), Gear 13's extra model (8008a168, 80084bec) and sound
  (8008e6f8) are stubbed. Read back: the class bits +0x90a (jump table 800701c0), the rule record +0x1600, the
  hidden-part list +0x904 / +0x908, the hit-flash colour +0x15d4.., the combo class counts +0x911 / +0x912, and
  every LoadImage (80044894) of the HUD images: CLUT, icon (rows reversed for player 1) and name plate.
* The terrain load (80082138..8008215c): the loaded 16384 cell words.
* The arena colour routine 80082a70 for each index of 800928b4: the sky quad colours it writes (80095584..,
  80095594..), the colour word passed to 8002c6e0 and the far colour passed to 8004a10c.
* The launch setup 80085654..800857cc for launch 0, every rule 0..2 and every opponent Gear: 800928b4.
* The glyph lookup 8007e8ac for every character code 0..255: the glyph record pointer (0 none).
* The text init 8007e634 and the HUD init 800868e0 on the relocated common texture archive (dirs[0x30] id 5):
  their first LoadImage, the font and gauge-frame CLUTs as the program changes them.
* Gear names: the result table's name line 80072a54..80072a74 for every Gear (+0x909 of the record): the string it
  hands the text printer 8007ebe0.
* The horizon: the sky set-up 80081ecc (its four Gouraud-quad vertices at 80095588..) and 80081e00, the fight's
  clear fill of both buffers (8009a1c8.. / 8009a2c0..: top line and height for the screen height u16 8009286c).
* The terrain corners: the terrain draw 8008779c -> 80072d18 (corner and page tables copied from 80091934 to the
  scratchpad, every row span open, heights cleared and a top-down GTE view so every triangle faces the camera) on its own machine with
  every COP2 instruction on the GTE model (tests/psx_gte.py): per cell and triangle, the texture coordinates of the
  three corners written into the primitive (+0xc, +0x14, +0x1c).

The cases are written to --export-cases; XenoDomainContracts --battling-table-cases=<json> --discs=<disc copy>
compares them with the C# decoder. Original data stays local.
"""
import argparse
import json
import struct
import sys
from pathlib import Path

from unicorn import UC_ARCH_MIPS, UC_HOOK_CODE, UC_MODE_LITTLE_ENDIAN, UC_MODE_MIPS32, Uc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_S1, UC_MIPS_REG_S3, UC_MIPS_REG_SP, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import validate_battling_math as base
import validate_battling_match as match
from oracle.battling import DATA_DIRECTORY, GEAR_COUNT, RULES_FILE_ID, battling_file, gear_model_file
from oracle.xenogears_disc import XenogearsDisc, unpack
from psx_gte import Gte as PatchedGte

SETUP, LOAD_IMAGE, PALETTE, GLYPH, TEXT_INIT, HUD_INIT = 0x80084c88, 0x80044894, 0x80082a70, 0x8007e8ac, 0x8007e634, 0x800868e0
SETUP_STUBS = (0x8008a140, 0x8008b38c, 0x80089c54, 0x80089c88, 0x8008a168, 0x80084bec, 0x8008e6f8, 0x80032c18)
LAUNCH_STUBS = (0x80080a58, 0x80080644, 0x800719f0)
RECORD, FILE, ARCHIVE, SCRATCH_NODE = 0x8009872c, 0x800a0000, 0x80100000, 0x801f0000
TERRAIN_FILE_ID, TEXTURES_FILE_ID = 4, 5


class Tables:
    def __init__(self, executable, program, rules, terrain):
        self.machine = machine = match.Machine(executable, program, rules, terrain)
        self.cpu, self.poke, self.peek = machine.cpu, machine.poke, machine.peek
        self.rules = rules
        self.uploads, self.calls = [], {}
        self.stop_on_upload = False
        cpu = self.cpu
        cpu.hook_add(UC_HOOK_CODE, self._load_image, begin=LOAD_IMAGE, end=LOAD_IMAGE)
        for address in SETUP_STUBS + LAUNCH_STUBS + (0x8002c6e0, 0x8004a10c, 0x80048ab0):
            cpu.hook_add(UC_HOOK_CODE, self._stub, begin=address, end=address)

    def _return(self, value=0):
        self.cpu.reg_write(UC_MIPS_REG_V0, value & 0xffffffff)
        self.cpu.reg_write(UC_MIPS_REG_PC, self.cpu.reg_read(UC_MIPS_REG_RA))

    def _stub(self, cpu, address, size, user):
        self.calls[address] = [cpu.reg_read(UC_MIPS_REG_A0 + index) for index in range(3)]
        self._return(SCRATCH_NODE if address == 0x80089c54 else 0)

    def _load_image(self, cpu, address, size, user):
        rect, data = cpu.reg_read(UC_MIPS_REG_A0), cpu.reg_read(UC_MIPS_REG_A1)
        x, y, width, height = self.peek(rect, '4h')
        self.uploads.append(dict(x=x, y=y, width=width, height=height, words=self.peek(data, f'{width * height}H')))
        if self.stop_on_upload:
            cpu.emu_stop()
        else:
            self._return(0)

    def call(self, entry, *arguments, until=base.RETURN, count=5_000_000):
        self.machine.retail.call(entry, *arguments, count=count, until=until)

    def setup(self, gear, data, player):
        self.cpu.mem_write(FILE & base.PHYSICAL, bytes(0x40000))
        self.poke(FILE, f'{len(data)}s', data)
        self.call(match.RELOCATE, FILE)
        assert self.machine.retail.finished
        self.cpu.mem_write(RECORD & base.PHYSICAL, bytes(match.RECORD_SIZE))
        self.poke(RECORD + 0x909, 'B', gear)
        self.uploads = []
        self.call(SETUP, RECORD, FILE, player)
        assert self.machine.retail.finished, f'80084c88 did not return for Gear {gear}'
        rules_at = self.peek(0x80092874, 'I')[0]
        rule = self.peek(RECORD + 0x1600, 'I')[0]
        assert (rule - rules_at) % 0x20 == 0
        count = self.peek(RECORD + 0x908, 'B')[0]
        hidden = self.peek(self.peek(RECORD + 0x904, 'I')[0], f'{count}B') if count else []
        return dict(gear=gear, player=player, class_bits=self.peek(RECORD + 0x90a, 'B')[0], rule_record=(rule - rules_at) // 0x20,
                    hidden=hidden, flash=self.peek(RECORD + 0x15d4, '3B'), counted=self.peek(RECORD + 0x911, '2B'), uploads=self.uploads)

    def palette(self, index):
        self.poke(0x800928b4, 'B', index)
        self.calls = {}
        # Up to 80082c18, before the GTE colour load 80082c20 (RGBC from the primitive word); every colour write precedes it.
        self.call(PALETTE, until=0x80082c18)
        assert 0x80082c14 <= self.cpu.reg_read(UC_MIPS_REG_PC) <= 0x80082c18, f'80082a70 stopped at {self.cpu.reg_read(UC_MIPS_REG_PC):#x}' 
        return dict(index=index, top=self.peek(0x80095584, '3B'), bottom=self.peek(0x80095594, '3B'),
                    terrain=self.calls[0x8002c6e0], far=self.calls[0x8004a10c])

    def launch(self, rule, opponent):
        self.poke(0x8005061c, '6B', 0, rule, 0, opponent, 1, 0)
        self.poke(0x800928b4, 'B', 0xee)
        cpu = self.cpu
        cpu.reg_write(UC_MIPS_REG_V0, 0x80050000)
        cpu.reg_write(UC_MIPS_REG_S3, 1)
        cpu.reg_write(UC_MIPS_REG_SP, base.STACK)
        cpu.emu_start(0x80085654, 0x800857cc, count=100000)
        assert cpu.reg_read(UC_MIPS_REG_PC) in (0x800857c8, 0x800857cc), f'launch stopped at {cpu.reg_read(UC_MIPS_REG_PC):#x}'
        return dict(rule=rule, gear=opponent, index=self.peek(0x800928b4, 'B')[0])

    def glyph(self, code):
        pointer = self.machine.retail.call(GLYPH, code) & 0xffffffff
        assert self.machine.retail.finished
        return dict(code=code, glyph=-1 if pointer == 0 else (pointer - 0x80091230) // 4, entry=list(self.peek(pointer, '4B')) if pointer else [])

    def name(self, gear):
        # 80072a54..80072a74: the record's Gear byte selects the table entry whose display name goes to 8007ebe0.
        self.poke(RECORD + 0x909, 'B', gear)
        cpu = self.cpu
        cpu.reg_write(UC_MIPS_REG_S1, RECORD)
        cpu.reg_write(UC_MIPS_REG_SP, base.STACK)
        cpu.emu_start(0x80072a54, 0x8007ebe0, count=1000)
        assert cpu.reg_read(UC_MIPS_REG_PC) == 0x8007ebe0
        text, at = b'', cpu.reg_read(UC_MIPS_REG_A0)
        while (byte := self.peek(at + len(text), 'B')[0]) != 0:
            text += bytes([byte])
        return dict(gear=gear, name=text.decode('ascii'))

    def horizon(self, height=0xda):
        self.poke(0x8009286c, 'H', height)
        self.calls = {}
        cpu = self.cpu
        for stub in (0x800875ec, 0x80043a1c, 0x80043e20):
            cpu.hook_add(UC_HOOK_CODE, self._stub, begin=stub, end=stub)
        cpu.reg_write(UC_MIPS_REG_SP, base.STACK)
        cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(0x80081ecc, 0x80081fcc, count=10000)
        quad = [self.peek(0x80095588 + 8 * corner, '2h') for corner in range(4)]
        self.call(0x80081e00)
        assert self.machine.retail.finished
        fills = [self.peek(address, '4h') for address in (0x8009a1c8, 0x8009a2c0)]
        return dict(height=height, quad=quad, fills=fills)

    def clut(self, entry, archive, tim):
        # The archive relocated as the program uses it (80085560): its offsets made pointers.
        count = struct.unpack_from('<I', archive, 0)[0]
        self.poke(ARCHIVE, f'{len(archive)}s', archive)
        self.poke(ARCHIVE + 4, f'{count}I', *[ARCHIVE + offset for offset in struct.unpack_from(f'<{count}I', archive, 4)])
        self.uploads, self.stop_on_upload = [], True
        cpu = self.cpu
        cpu.reg_write(UC_MIPS_REG_A0, ARCHIVE)
        cpu.reg_write(UC_MIPS_REG_SP, base.STACK)
        cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        try:
            cpu.emu_start(entry, base.RETURN, count=2_000_000)
        finally:
            self.stop_on_upload = False
        assert self.uploads, f'{entry:#x} uploaded nothing'
        return dict(tim=tim, **self.uploads[0])


class TerrainDraw:
    """8008779c(ordering table, x, z) -> 80072d18 on a machine of its own, every COP2 instruction on the GTE model."""
    TABLE, PACKETS, CELLS = 0x80100000, 0x80200000, 0x80150000

    def __init__(self, executable, program, cells):
        load, size = struct.unpack_from('<II', executable, 24)
        self.cpu = cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x400000)
        cpu.mem_map(0x1f800000, 0x1000)
        cpu.mem_write(load & base.PHYSICAL, executable[2048:2048 + size])
        cpu.mem_write(base.OVERLAY & base.PHYSICAL, program)
        self.gte = PatchedGte()
        self.gte.patch(cpu, 0x80072d18, 0x80073060)
        self.gte.patch(cpu, 0x8008779c, 0x80087830)
        cpu.hook_add(UC_HOOK_CODE, lambda cpu, address, size, user: self.gte.step(cpu, address), begin=0x80072d18, end=0x80087830)
        poke = lambda address, fmt, *values: cpu.mem_write(address & base.PHYSICAL if address < 0x1f800000 or address >= 0x1f801000 else address, struct.pack('<' + fmt, *values))
        # Heights (the low halves) cleared: the corners' texture coordinates come from the high halves only, and a flat
        # terrain faces the top-down view with every triangle (no perspective flips a small one).
        poke(self.CELLS, f'{len(cells)}I', *[cell & 0xffff0000 for cell in cells])
        poke(base.TERRAIN_POINTER, 'I', self.CELLS)
        poke(0x800928a0, 'B', 0)
        poke(0x80092854, 'I', self.PACKETS)
        # Every row's span open: start 0 (0x1f800080 + row), end 127 (0x1f800000 + row).
        poke(0x1f800000, '128B', *[0x7f] * 128)
        poke(0x1f800080, '128B', *[0] * 128)
        # A top-down view: screen x = world x, screen y = -world z, depth = height + 0x8000.
        model = self.gte.model
        # Rows (0x1000, 0, 0), (0, 0, -0x1000), (0, 0x1000, 0); translation (0, 0, 0x8000); H 0x100.
        for register, value in ((0, 0x1000), (1, 0), (2, 0xf000 << 16), (3, 0x1000 << 16), (4, 0), (5, 0), (6, 0), (7, 0x8000), (24, 0), (25, 0), (26, 0x100)):
            model.write_control(register, value)
        self.poke = poke

    def run(self):
        cpu = self.cpu
        cpu.reg_write(UC_MIPS_REG_A0, self.TABLE)
        cpu.reg_write(UC_MIPS_REG_A1, 0x4000)
        cpu.reg_write(UC_MIPS_REG_A2, 0x4000)
        cpu.reg_write(UC_MIPS_REG_SP, base.STACK)
        cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(0x8008779c, base.RETURN, count=20_000_000)
        assert cpu.reg_read(UC_MIPS_REG_PC) == base.RETURN
        count = 2 * 127 * 127
        data = bytes(cpu.mem_read(self.PACKETS & base.PHYSICAL, count * 0x20))
        triangles = []
        for index in range(count):
            packet = data[index * 0x20:(index + 1) * 0x20]
            code = packet[7]
            assert code & 0xfc == 0x24, f'packet {index} code {code:#x}'
            triangles.append([packet[0xc], packet[0xd], packet[0x14], packet[0x15], packet[0x1c], packet[0x1d], struct.unpack_from('<H', packet, 0x16)[0], struct.unpack_from('<H', packet, 0xe)[0]])
        return triangles


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--export-cases', type=Path, required=True)
    args = parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        executable, program = disc.executable(), unpack(disc.file(disc.dirs[1] + struct.unpack_from('<I', disc.executable(), 2048 + 0x8004eab0 - struct.unpack_from('<I', disc.executable(), 24)[0])[0] - 2))
        rules = unpack(battling_file(disc, DATA_DIRECTORY, RULES_FILE_ID))
        terrain = unpack(battling_file(disc, DATA_DIRECTORY, TERRAIN_FILE_ID))
        archive = unpack(battling_file(disc, DATA_DIRECTORY, TEXTURES_FILE_ID))
        gears = [unpack(gear_model_file(disc, gear)) for gear in range(GEAR_COUNT)]
    tables = Tables(executable, program, rules, terrain)
    cases = dict(schema=1)
    cases['terrain'] = tables.peek(base.TERRAIN, '16384I')
    cases['gears'] = [tables.setup(gear, gears[gear], player) for gear in range(GEAR_COUNT) for player in (0, 1)]
    cases['palettes'] = [tables.palette(index) for index in range(3)]
    cases['launches'] = [tables.launch(rule, gear) for rule in range(3) for gear in range(GEAR_COUNT)]
    cases['glyphs'] = [tables.glyph(code) for code in range(256)]
    cases['cluts'] = [tables.clut(TEXT_INIT, archive, 14), tables.clut(HUD_INIT, archive, 21)]
    cases['names'] = [tables.name(gear) for gear in range(GEAR_COUNT)]
    cases['horizon'] = tables.horizon()
    cases['corners'] = TerrainDraw(executable, program, cases['terrain']).run()
    args.export_cases.write_text(json.dumps(cases, separators=(',', ':')) + '\n')
    selected = sorted({(case['rule'], case['gear'], case['index']) for case in cases['launches'] if case['index']})
    print(f'BATTLING_TABLE_CASES gears={len(cases["gears"])} uploads={sum(len(case["uploads"]) for case in cases["gears"])} '
          f'class_bits={sorted({case["class_bits"] for case in cases["gears"]})} palettes={len(cases["palettes"])} launches={len(cases["launches"])} '
          f'selected={selected} glyphs={sum(case["glyph"] >= 0 for case in cases["glyphs"])} cluts={len(cases["cluts"])} '
          f'names={len(cases["names"])} horizon={cases["horizon"]["quad"][2][1]}/{cases["horizon"]["fills"][0][1]} corner_triangles={len(cases["corners"])}')


if __name__ == '__main__':
    main()
