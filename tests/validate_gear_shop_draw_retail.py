"""Run the retail Gear merchant program (menu mode 5: kernel directory 16 file 8, base 801c5000) under unicorn and record what
it draws, as tests/validate_shop_draw_retail.py does for the merchant (same machine: boot fonts, New Game, launcher 8001c634).

Mode 5 makes the launcher call the Gear merchant's entry 801ce024; merchant 80059171 = the field's fe 59 operand. The
program shows the pilot's Gear turning beside the menu: it calls the field mecha module (disc file 2604, resident at
801dc000 while the field runs; 801d5d38 -> 801e738c set-up, 801cfab8 / 801cf9bc load the Gear's model from directory 4,
801ce7e0 -> 801e7d14 draws it each frame) and the executable's part renderer (8002c700), which run on the GTE: every COP2
instruction runs on the one GTE model (tests/fieldvm/psx_gte_full.py, through tests/psx_gte.py), the boot's InitGeom settings (80048bc4 from 800195f0:
ZSF3, ZSF4, H, DQA, DQB, offsets) set first. The module's GTE wrappers are not stubbed here (SetRotMatrix, RotTransPers4..
run as retail code).
The program has its own pad reader 801cb4e4 (it leaves the scripted code at work+0x325) and its frame routine 801cc1c4:
ClearOTagR of the 16-entry menu table [work+1d4]+70h and the 400h-entry table [[work+1d4]+b0h], the element list 801cb3d0,
AddPrims of the menu table into entry 0 of the large one (80043b84), DrawOTag from its last entry. The walk passes entry 0
last: the packets before it are the Gear's (by depth), the packets after it the menu's elements. Each screen records the
menu's packets as lines (compared by the C# contract) and the Gear's line count.
Usage: validate_gear_shop_draw_retail.py [disc1.bin] --export=FILE   (the C# contracts compare: --menu-draw-cases=FILE)
"""
import json
import struct
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from validate_menu_draw_retail import Machine, P, BASE, lines, texel_rects
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack
from psx_gte import Gte
from unicorn.mips_const import UC_MIPS_REG_V0, UC_MIPS_REG_SP, UC_MIPS_REG_RA

MERCHANT = 1
MECHA = 0x801dc000
# The first screen (cursor on Buy, work+336h = 2); Up once (Tune-up), Down once (Sell).
SCRIPTS = {'gear-main': [8] * 60, 'gear-main-up': [8] * 60 + [3] + [8] * 30, 'gear-main-down': [8] * 60 + [1] + [8] * 30,
           # Confirm on Buy (Parts, Weapons), on Sell (Down first), on Tune-up (Up first: Fuel, Engine, Frame, Armor, cursor on
           # its fourth), Tune-up moved Down once; Buy's options closed again (Cancel).
           'gear-buy': [8] * 60 + [4] + [8] * 60, 'gear-sell': [8] * 60 + [1, 8, 8, 4] + [8] * 60,
           'gear-tune': [8] * 60 + [3, 8, 8, 4] + [8] * 60, 'gear-tune-moved': [8] * 60 + [3, 8, 8, 4] + [8] * 60 + [1] + [8] * 30,
           'gear-buy-back': [8] * 60 + [4] + [8] * 60 + [5] + [8] * 60}
MERCHANTS = {}


class GearMerchant(Machine):
    def __init__(self, disc_path, merchant=MERCHANT):
        super().__init__(disc_path, mode=5)
        with XenogearsDisc(disc_path) as disc:
            self.overlay = disc.file(disc.dirs[16] + 8); raw = disc.file(2604)
        try: module = unpack(raw)
        except Exception: module = raw
        cpu = self.cpu
        cpu.mem_write(P(BASE), self.overlay); cpu.mem_write(P(0x80059171), bytes((merchant,))); cpu.mem_write(P(MECHA), module)
        # The main menu program's pad reader and sound routine addresses hold other code here; the GTE wrappers run as code.
        for address in (0x801c7d78, 0x801c8574, 0x8004a12c, 0x8004a14c, 0x80049efc, 0x80049f8c, 0x8004960c, 0x800496ac, 0x8004a73c, 0x8004a67c):
            self.stubs.pop(address, None)
        self.stubs[0x801cb4e4] = self.pad
        self.stubs[0x80039db8] = lambda m: m.reg_write(UC_MIPS_REG_V0, 0)
        self.cop2 = Gte()
        for start, end in ((0x80010000, 0x80059800), (BASE, BASE + len(self.overlay)), (MECHA, MECHA + len(module))): self.cop2.patch(cpu, start, end)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000); cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000); cpu.emu_start(0x80048bf4, 0x801ff000, count=100)
        self.splits = []

    def code(self, m, address, size, _):
        cop2 = getattr(self, 'cop2', None)
        if cop2 is not None: cop2.step(m, address)
        Machine.code(self, m, address, size, _)

    def draw_ot(self, m):
        # The large table's entry 0 (DrawOTag starts at its last entry, 0xffc on): where the menu's table is linked in.
        entry0 = (self.a(0) - 0xffc) & 0xffffff
        p = self.a(0); prims = []; split = None; guard = 0
        while True:
            if p & 0xffffff == entry0 and split is None: split = len(prims)
            tag = struct.unpack('<I', m.mem_read(P(p), 4))[0]; n = tag >> 24
            if n: prims.append(bytes(m.mem_read(P(p + 4), n * 4)))
            nxt = tag & 0xffffff
            if nxt == 0xffffff: break
            p = 0x80000000 | nxt; guard += 1
            if guard > 200000: raise RuntimeError('ot loop')
        self.frames.append(prims); self.splits.append(split if split is not None else 0)


def main():
    image = next((a for a in sys.argv[1:] if not a.startswith('--')), '/home/virant/dev/wol/xeno/disc1.bin')
    export = next((a[9:] for a in sys.argv if a.startswith('--export=')), None)
    only = next((a[7:].split(',') for a in sys.argv if a.startswith('--only=')), None)
    screens = []
    for name, script in SCRIPTS.items():
        if only and name not in only: continue
        merchant = MERCHANTS.get(name, MERCHANT)
        machine = GearMerchant(image, merchant)
        machine.run(codes=script)
        split = machine.splits[-1]
        packets = machine.frames[-1]
        frame = [list(struct.unpack('<%dI' % (len(p) // 4), p)) for p in packets[split:]]
        gear = sum(len(lines(list(struct.unpack('<%dI' % (len(p) // 4), p)))) for p in packets[:split])
        settled = machine.frames[-1] == machine.frames[-2]
        text = [line for words in frame for line in lines(words)]
        rects = [dict(x=x, y=y, w=w, h=h, words=bytes(b for r in range(h) for b in machine.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2]).hex()) for x, y, w, h in texel_rects(frame)]
        screens.append(dict(name=name, merchant=merchant, script=script, frames=len(machine.frames), settled=settled, gear_lines=gear, lines=text, vram=rects))
        print('GEAR_SHOP_DRAW_RETAIL screen=%s frames=%d settled=%s menu_lines=%d gear_lines=%d vram_rects=%d gte_ops=%d' % (name, len(machine.frames), settled, len(text), gear, len(rects), machine.cop2.count))
    if export:
        Path(export).write_text(json.dumps(dict(disc=image, screens=screens)))
    print('GEAR_SHOP_DRAW_RETAIL_PASS screens=%d' % len(screens))


if __name__ == '__main__':
    main()
