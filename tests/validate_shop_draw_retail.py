# SPDX-License-Identifier: AGPL-3.0-only
"""Run the retail merchant program (menu mode 4: kernel directory 16 file 7, base 801c5000) under unicorn and record what it
draws, as tests/validate_menu_draw_retail.py does for the main menu (same machine: boot fonts, New Game, launcher 8001c634).

Mode 4 makes the launcher's jump table (8001c4e4, table at 80018000-7c44h) call the merchant's entry 801ccd28; merchant
80059171 = 1 (the field's fe 59 operand). The merchant program has its own pad reader 801cacc8 (it leaves the scripted
code at work+0x325, as 801c7d78 does in the main menu) and its frame routine 801cb014 (ClearOTag, element list 801caed4,
801cabf4, DrawOTag); its sound calls end in the executable's 80039db8, which returns here. Screens: the first screen
(Buy / Sell / Exit) and the Buy list (confirm on Buy).
Usage: validate_shop_draw_retail.py [disc1.bin] --export=FILE   (the C# contracts compare: --menu-draw-cases=FILE)
"""
import json
import struct
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from validate_menu_draw_retail import Machine, P, BASE, lines, texel_rects
from oracle.xenogears_disc import XenogearsDisc
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_V0, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP, UC_MIPS_REG_RA

MERCHANT = 1
SELL = [8] * 40 + [4] + [8] * 60 + [0, 8, 8, 0, 8, 8, 4] + [8] * 60 + [2, 8, 8, 4] + [8] * 60 + [1, 8, 8, 4] + [8] * 60 + [4] + [8] * 60
SCRIPTS = {'shop-main': [8] * 60, 'shop-buy': [8] * 40 + [4] + [8] * 60,
           # Two Aquasols chosen (Right twice), the cursor moved onto the row the gold does not cover.
           'shop-buy-chosen': [8] * 40 + [4] + [8] * 60 + [0, 8, 8, 0, 8, 8, 1, 8, 8, 1, 8, 8, 1] + [8] * 20,
           # Merchant 3 (weapons, accessories, items): the cursor on its first weapon, then moved below the eighth row.
           'shop-buy-weapon': [8] * 40 + [4] + [8] * 60,
           'shop-buy-scrolled': [8] * 40 + [4] + [8] * 60 + [1, 8, 8] * 8 + [8] * 20,
           # One Aquasol chosen, then Confirm (the total question, cursor on No), Left (Yes); Cancel (cancel all purchases?).
           'shop-buy-confirm': [8] * 40 + [4] + [8] * 60 + [0, 8, 8, 4] + [8] * 60,
           'shop-buy-confirm-yes': [8] * 40 + [4] + [8] * 60 + [0, 8, 8, 4] + [8] * 60 + [2] + [8] * 20,
           'shop-buy-cancel': [8] * 40 + [4] + [8] * 60 + [0, 8, 8, 5] + [8] * 60,
           # Sell (Up from Buy), Confirm: the four categories, cursor on Items (801d1ca4 starts work+338h at 3); then Up once.
           'shop-sell-categories': [8] * 40 + [1, 8, 8, 4] + [8] * 60,
           'shop-sell-categories-moved': [8] * 40 + [1, 8, 8, 4] + [8] * 60 + [1] + [8] * 30,
           # Bought two Aquasols (Buy, Right twice, Confirm, Yes), then Sell / Items: the list; one chosen (Right); Confirm (the
           # sale total question) and Cancel (cancel all sales?).
           'shop-sell-items': SELL,
           'shop-sell-chosen': SELL + [0, 8, 8] + [8] * 20,
           'shop-sell-confirm': SELL + [0, 8, 8, 4] + [8] * 60,
           'shop-sell-cancel': SELL + [0, 8, 8, 5] + [8] * 60,
           # Sell, Up three times to Equipment, Confirm: "Choose party member." over the members; then Right once.
           'shop-sell-equipped': [8] * 40 + [1, 8, 8, 4] + [8] * 60 + [1, 8, 8] * 3 + [4] + [8] * 60,
           'shop-sell-equipped-moved': [8] * 40 + [1, 8, 8, 4] + [8] * 60 + [1, 8, 8] * 3 + [4] + [8] * 60 + [0] + [8] * 30,
           # Fei chosen (Confirm): his worn accessories as the Sell list; one chosen.
           'shop-sell-worn': [8] * 40 + [1, 8, 8, 4] + [8] * 60 + [1, 8, 8] * 3 + [4] + [8] * 60 + [4] + [8] * 60,
           'shop-sell-worn-chosen': [8] * 40 + [1, 8, 8, 4] + [8] * 60 + [1, 8, 8] * 3 + [4] + [8] * 60 + [4] + [8] * 60 + [0] + [8] * 20}
# Closings: Buy's list left with Cancel (nothing chosen), back on the first screen; Sell's list left with Cancel (back on the
# categories), then the categories left with Cancel (back on the first screen).
SCRIPTS['shop-buy-close'] = SCRIPTS['shop-buy'] + [5] + [8] * 80
SCRIPTS['shop-sell-close'] = SELL + [5] + [8] * 60 + [5] + [8] * 60
MERCHANTS = {'shop-buy-weapon': 3, 'shop-buy-scrolled': 3}
# Screens recorded frame by frame: the opening, Sell's categories unfold, Buy's entry.
# Recorded from a later frame: 'shop-sell-close' from the categories' loop before Items' Confirm (the Sell list's entry, its
# Cancel back to the categories, their Cancel back to the first screen).
FRAMES_FROM = {'shop-sell-close': 290}
ANIMATED = {'shop-main', 'shop-sell-categories', 'shop-buy', 'shop-buy-close', 'shop-sell-close'}


class Merchant(Machine):
    def __init__(self, disc_path, merchant=MERCHANT):
        super().__init__(disc_path, mode=4)
        with XenogearsDisc(disc_path) as disc:
            self.load_program(disc.file(disc.dirs[16] + 7))
        self.cpu.mem_write(P(0x80059171), bytes((merchant,)))
        # The main menu program's pad reader and sound routine addresses hold other code in this overlay.
        for address in (0x801c7d78, 0x801c8574):
            self.stubs.pop(address, None)
        self.stubs[0x801cacc8] = self.pad
        self.stubs[0x80039db8] = lambda m: m.reg_write(UC_MIPS_REG_V0, 0)


def wearers(image):
    """
    801cdba0(id, kind) and 801ce480(&changes, &falls, id, kind, character) called on the New Game records (character 4 holds
    his guns +6ah..+6eh and ammunition +6fh..+73h there): for kind 0 (character weapons) and 1 (accessories), every id 1..ffh,
    the wearer mask over characters 0..10 (work+30ch set for each, as the routine's shown list) and each character's two
    changes and falls. Returns the cases for the C# contract.
    """
    machine = Merchant(image)
    machine.run(codes=[8] * 40)
    cpu = machine.cpu
    work = struct.unpack('<I', cpu.mem_read(P(0x800625a0), 4))[0]
    cpu.mem_write(P(work + 0x30c), bytes([1] * 11 + [0] * 5))
    def call(address, args, stack=()):
        sp = 0x801fd000
        for i, value in enumerate(args): cpu.reg_write((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)[i], value)
        for i, value in enumerate(stack): cpu.mem_write(P(sp + 0x10 + 4 * i), struct.pack('<I', value))
        cpu.reg_write(UC_MIPS_REG_SP, sp); cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        cpu.emu_start(address, 0x801ff000, count=1000000)
        return cpu.reg_read(UC_MIPS_REG_V0)
    out = 0x801fe800
    cases = []
    for kind in (0, 1):
        for item in range(1, 0x100):
            mask = call(0x801cdba0, (item, kind)) & 0xffff
            changes = []
            for character in range(11):
                call(0x801ce480, (out, out + 8, item, kind), (character,))
                attack, defence = struct.unpack('<ii', cpu.mem_read(P(out), 8)); falls = cpu.mem_read(P(out + 8), 2)
                changes.append([attack, falls[0], defence, falls[1]])
            cases.append(dict(kind=kind, item=item, mask=mask, changes=changes))
    return cases


def main():
    image = next((a for a in sys.argv[1:] if not a.startswith('--')), '/home/virant/dev/wol/xeno/disc1.bin')
    export = next((a[9:] for a in sys.argv if a.startswith('--export=')), None)
    screens = []
    for name, script in SCRIPTS.items():
        machine = Merchant(image, MERCHANTS.get(name, MERCHANT))
        # 801c7178(row, first, 0, 0): the list cursor's calls since the list was entered, each one tick of its glyph animation
        # (state for the C# view), counted up to the recorded frame's DrawOTag (80044bd0).
        ticks = [0, 0]
        def tick(m, a, s_, _):
            if machine.a(3) & 0xff == 0: ticks[0] += 1
        def drawn(m, a, s_, _): ticks[1] = ticks[0]
        # 801c70fc (Buy's 801cf864, Sell's 801d10a4) makes the cursor's record anew on each list's entry: phase 4, count 0.
        def made(m, a, s_, _): ticks[0] = 0
        machine.cpu.hook_add(UC_HOOK_CODE, made, begin=0x801c70fc, end=0x801c70fc)
        machine.cpu.hook_add(UC_HOOK_CODE, tick, begin=0x801c7178, end=0x801c7178)
        machine.cpu.hook_add(UC_HOOK_CODE, drawn, begin=0x80044bd0, end=0x80044bd0)
        machine.run(codes=script)
        frame = [list(struct.unpack('<%dI' % (len(p) // 4), p)) for p in machine.frames[-1]]
        settled = machine.frames[-1] == machine.frames[-2]
        text = [line for words in frame for line in lines(words)]
        rects = [dict(x=x, y=y, w=w, h=h, words=bytes(b for r in range(h) for b in machine.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2]).hex()) for x, y, w, h in texel_rects(frame)]
        # 'shop-main' frame by frame: the opening (801cc024, the arc unfold, then the loop).
        start = FRAMES_FROM.get(name, 0)
        every = [[l for p in f for l in lines(list(struct.unpack('<%dI' % (len(p) // 4), p)))] for f in machine.frames[start:]] if name in ANIMATED else None
        screens.append(dict(name=name, merchant=MERCHANTS.get(name, MERCHANT), script=script, frames=len(machine.frames), frame_from=start, settled=settled, list_cursor_calls=ticks[1], lines=text, vram=rects, frame_lines=every))
        print('SHOP_DRAW_RETAIL screen=%s frames=%d settled=%s packets=%d commands=%d vram_rects=%d' % (name, len(machine.frames), settled, len(frame), len(text), len(rects)))
    cases = wearers(image)
    print('SHOP_WEARERS_RETAIL cases=%d' % len(cases))
    if export:
        Path(export).write_text(json.dumps(dict(disc=image, screens=screens, wearers=cases)))
    print('SHOP_DRAW_RETAIL_PASS screens=%d' % len(screens))


if __name__ == '__main__':
    main()
