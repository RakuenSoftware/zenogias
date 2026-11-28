# SPDX-License-Identifier: AGPL-3.0-only
"""Run the retail Gear merchant program (menu mode 5: kernel directory 16 file 8, base 801c5000) under unicorn and record what
it draws, as tests/validate_shop_draw_retail.py does for the merchant (same machine: boot fonts, New Game, launcher 8001c634).

Mode 5 makes the launcher call the Gear merchant's entry 801ce024; merchant 80059171 = the field's fe 59 operand. The
program shows the pilot's Gear turning beside the menu: it calls the field mecha module (disc file 2604, resident at
801dc000 while the field runs; 801d5d38 -> 801e738c set-up, 801cfab8 / 801cf9bc load the Gear's model from directory 4,
801ce7e0 -> 801e7d14 draws it each frame) and the executable's part renderer (8002c700), which run on the GTE: every COP2
instruction runs on the one GTE model (Machine.load_program: tests/fieldvm/psx_gte_full.py through tests/psx_gte.py, the
boot's InitGeom settings first), as for the main menu.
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
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_V0, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_S5, UC_MIPS_REG_T1

MERCHANT = 1
MECHA = 0x801dc000
# The first screen (cursor on Buy, work+336h = 2); Up once (Tune-up), Down once (Sell).
SCRIPTS = {'gear-main': [8] * 60, 'gear-main-up': [8] * 60 + [3] + [8] * 30, 'gear-main-down': [8] * 60 + [1] + [8] * 30,
           # Confirm on Buy (Parts, Weapons), on Sell (Down first), on Tune-up (Up first: Fuel, Engine, Frame, Armor, cursor on
           # its fourth), Tune-up moved Down once; Buy's options closed again (Cancel).
           'gear-buy': [8] * 60 + [4] + [8] * 60, 'gear-sell': [8] * 60 + [1, 8, 8, 4] + [8] * 60,
           'gear-tune': [8] * 60 + [3, 8, 8, 4] + [8] * 60, 'gear-tune-moved': [8] * 60 + [3, 8, 8, 4] + [8] * 60 + [1] + [8] * 30,
           'gear-buy-back': [8] * 60 + [4] + [8] * 60 + [5] + [8] * 60}
# The sub-screens behind an option (801d5a60): Buy's Parts (801d498c(1, 0): list 3, the Gear accessories) and Weapons (list
# 4, Down once on the options), Tune-up's Armor (Up once from Fuel: 801d498c(0, 1), list 0), Frame (list 1) and Engine
# (list 2), Sell's Parts (801d2804(1)); New Game's 100 gold covers nothing.
BUY = [8] * 60 + [4] + [8] * 60
FRAMES_TO = {}
TUNE = [8] * 60 + [3, 8, 8, 4] + [8] * 60
SCRIPTS.update({'gear-buy-parts': BUY + [4] + [8] * 90, 'gear-buy-weapons': BUY + [1, 8, 8, 4] + [8] * 90,
                'gear-tune-armor': TUNE + [3, 8, 8, 4] + [8] * 90, 'gear-tune-frame': TUNE + [3, 8, 8, 3, 8, 8, 4] + [8] * 90,
                'gear-tune-engine': TUNE + [1, 8, 8, 4] + [8] * 90})
# Over a route save earned by play (gangway-work 45sigurd: 8060 gold, Weltall's fuel 630 of 1200, Gear accessories 1 x9 and
# 2 x3): Parts with two of the first chosen (Right twice) and one of the second (Down, Right); Confirm: "Total ... Is that
# okay?" (801d0c20's total, 801ccc18(8fh, ffh, 1), cursor on No); Left: Yes; Cancel instead: "Cancel all purchases?" (8ch).
# Tune-up's Engine (Z9-1500 over Weltall's G4-1200, an upgrade by id: 801d4888), Confirm: "Change equipment?" (a3h), cursor
# on No; Confirm again: No, back on the list.
CHOSEN = BUY + [4] + [8] * 90 + [0, 8, 8, 0, 8, 8, 1, 8, 8, 0] + [8] * 30
SCRIPTS.update({'gear-buy-chosen': CHOSEN, 'gear-buy-confirm': CHOSEN + [4] + [8] * 60, 'gear-buy-confirm-yes': CHOSEN + [4] + [8] * 60 + [2] + [8] * 20,
                'gear-buy-cancel': CHOSEN + [5] + [8] * 60,
                'gear-tune-confirm': TUNE + [1, 8, 8, 4] + [8] * 90 + [4] + [8] * 60,
                'gear-tune-confirm-no': TUNE + [1, 8, 8, 4] + [8] * 90 + [4] + [8] * 60 + [4] + [8] * 60})
# Sell's Parts over the route save (801d2804(1) -> 801d2784 -> 801d2054 over bank 4); one chosen (Right), Confirm (the sale
# total question), Cancel (Cancel all sales?). Fuel over the route save (Weltall's fuel 630 of 1200): Tune-up, Confirm on
# Fuel (801d5398), then Left and Confirm (Yes).
SELL = [8] * 60 + [1, 8, 8, 4] + [8] * 60 + [4] + [8] * 90
FUEL = TUNE + [4] + [8] * 90
SCRIPTS.update({'gear-sell-parts': SELL, 'gear-sell-chosen': SELL + [0] + [8] * 30, 'gear-sell-confirm': SELL + [0, 8, 8, 4] + [8] * 60,
                'gear-sell-cancel': SELL + [0, 8, 8, 5] + [8] * 60, 'gear-fuel': FUEL, 'gear-fuel-yes': FUEL + [2, 8, 8, 4] + [8] * 90})
# Fuel on New Game (Weltall's fuel and HP full): the timed "no need" message (801d5398: b8h through 801cca40 mode 0), recorded
# twenty frames into its 3ch.
SCRIPTS['gear-fuel-full'] = TUNE + [4] + [8] * 20
# Tune-up's Armor over the route save, Confirm on its first row: 801d4888 finds no upgrade, so the notice afh shows first
# (801ccc18(afh, b2h, 1)), twenty frames in.
SCRIPTS['gear-tune-notice'] = TUNE + [3, 8, 8, 4] + [8] * 90 + [4] + [8] * 20
# The Gear's camera (801cba2c each frame: work+228h distance, +224h height, the root's heading [801e8674]+4 +56h) recorded per
# frame on the sub-screens' entries (801cfc60 turns it: Buy's Parts, Tune-up's Armor and Engine) and on leaving a list
# (801cff18 turns it back: Parts, then Cancel).
SCRIPTS['gear-buy-parts-back'] = SCRIPTS['gear-buy-parts'] + [5] + [8] * 90
# Sell's entry turns it too (801d2804 -> 801cfc60 with Sell's option) and its Cancel with nothing chosen turns it back.
SCRIPTS['gear-sell-back'] = SELL + [5] + [8] * 90
CAMERA = {'gear-buy-parts', 'gear-tune-armor', 'gear-tune-engine', 'gear-buy-parts-back', 'gear-sell-parts', 'gear-sell-back'}
MERCHANTS = {}
# Route saves earned by play, written into the save block by the C# contracts (--save-record, as the main menu oracle's).
SAVES = {name: '/home/virant/dev/wol/xeno-agents/gangway-work/saves/45sigurd.json' for name in ('gear-buy-chosen', 'gear-buy-confirm', 'gear-buy-confirm-yes', 'gear-buy-cancel', 'gear-tune-confirm', 'gear-tune-confirm-no', 'gear-sell-parts', 'gear-sell-back', 'gear-sell-chosen', 'gear-sell-confirm', 'gear-sell-cancel', 'gear-fuel', 'gear-fuel-yes', 'gear-tune-notice')}


class GearMerchant(Machine):
    def __init__(self, disc_path, merchant=MERCHANT):
        super().__init__(disc_path, mode=5)
        with XenogearsDisc(disc_path) as disc:
            self.overlay = disc.file(disc.dirs[16] + 8); raw = disc.file(2604)
        try: module = unpack(raw)
        except Exception: module = raw
        cpu = self.cpu
        self.load_program(self.overlay, ((MECHA, module),)); cpu.mem_write(P(0x80059171), bytes((merchant,)))
        # The main menu program's pad reader and sound routine addresses hold other code here.
        for address in (0x801c7d78, 0x801c8574):
            self.stubs.pop(address, None)
        self.stubs[0x801cb4e4] = self.pad
        self.stubs[0x80039db8] = lambda m: m.reg_write(UC_MIPS_REG_V0, 0)
        self.splits = []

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
        if name in SAVES:
            from validate_menu_draw_retail import save_record, SAVE
            record = save_record(image, SAVES[name]); names = bytes(machine.cpu.mem_read(P(SAVE), 31 * 20))
            machine.cpu.mem_write(P(SAVE), names + record[31 * 20:])
        # 801c78ec(row, first, 0, 0): the list cursor's calls since 801c7870 made its record, each one tick of its glyph (the
        # merchant's 801c7178 / 801c70fc), counted up to the recorded frame's DrawOTag (80044bd0).
        ticks = [0, 0]
        def tick(m, a, s_, _):
            if machine.a(3) & 0xff == 0: ticks[0] += 1
        # The decorations (801cfc60 starts them): the frames of 801cf33c that ran their animators (801cea68 entered) and the
        # values 8001bd40 returned to them (read at each call's return site), counted up to the drawn frame as well.
        deco = dict(frames=0, random=[], drawn=(0, 0))
        def drawn(m, a, s_, _):
            ticks[1] = ticks[0]; deco['drawn'] = (deco['frames'], len(deco['random']))
        def made(m, a, s_, _): ticks[0] = 0
        def started(m, a, s_, _): deco['frames'] = 0; deco['random'] = []
        def animated(m, a, s_, _): deco['frames'] += 1
        def drew(m, a, s_, _): deco['random'].append(m.reg_read(UC_MIPS_REG_V0) & 0xff)
        machine.cpu.hook_add(UC_HOOK_CODE, started, begin=0x801cfc60, end=0x801cfc60)
        machine.cpu.hook_add(UC_HOOK_CODE, animated, begin=0x801cea68, end=0x801cea68)
        for site in (0x801ceb4c, 0x801ceb7c, 0x801cef5c, 0x801cef74, 0x801cef94, 0x801cf1dc, 0x801cf1f8, 0x801cf218):
            machine.cpu.hook_add(UC_HOOK_CODE, drew, begin=site, end=site)
        machine.cpu.hook_add(UC_HOOK_CODE, made, begin=0x801c7870, end=0x801c7870)
        machine.cpu.hook_add(UC_HOOK_CODE, tick, begin=0x801c78ec, end=0x801c78ec)
        machine.cpu.hook_add(UC_HOOK_CODE, drawn, begin=0x80044bd0, end=0x80044bd0)
        # Per drawn frame: the camera's moving bits (work+329h), distance, height and the root's heading; and each turn's
        # inputs as 801cfc60 reads them (the Gear 801d9084, work+336h, work+338h).
        camera = []; turns = []
        def shot(m, a, s_, _):
            if name not in CAMERA: return
            w = struct.unpack('<I', m.mem_read(P(0x800625a0), 4))[0]; root = struct.unpack('<I', m.mem_read(P(struct.unpack('<I', m.mem_read(P(0x801e8674), 4))[0] + 4), 4))[0]
            camera.append([m.mem_read(P(w + 0x329), 1)[0] & 7, struct.unpack('<i', m.mem_read(P(w + 0x228), 4))[0], struct.unpack('<i', m.mem_read(P(w + 0x224), 4))[0], struct.unpack('<h', m.mem_read(P(root + 0x56), 2))[0]])
        def turn(m, a, s_, _):
            w = struct.unpack('<I', m.mem_read(P(0x800625a0), 4))[0]
            turns.append(dict(frame=len(machine.frames), kind='turn' if a == 0x801cfc60 else 'back', gear=m.mem_read(P(0x801d9084), 1)[0], main=m.mem_read(P(w + 0x336), 1)[0], option=m.mem_read(P(w + 0x338), 1)[0]))
        # The shadow quad (801dcf5c) per drawn Gear: its inputs (the controller's +34, +4a, +60, +1c, +26, +28; record 0's
        # drawing matrix +0c and translation y +60; record 1's local matrix +2c; the drawing's camera matrix [sp+68h]) and the
        # four points it wrote into the packet (801dd28c: t1 = the controller's +b8 buffer).
        shadows = []
        def matrix(m, at, translation):
            r = list(struct.unpack('<9h', m.mem_read(P(at), 18))); return r + list(struct.unpack('<3i', m.mem_read(P(at + translation), 12)))
        def shadow_in(m, a, s_, _):
            if name not in CAMERA: return
            c = m.reg_read(UC_MIPS_REG_S5); sk = struct.unpack('<I', m.mem_read(P(c + 4), 4))[0]
            sp = m.reg_read(UC_MIPS_REG_SP); cam = struct.unpack('<I', m.mem_read(P(sp + 0x68), 4))[0]
            h = lambda at: struct.unpack('<h', m.mem_read(P(at), 2))[0]
            shadows.append(dict(frame=len(machine.frames), controller=[m.mem_read(P(c + 0x34), 1)[0], h(c + 0x4a) & 0xffff, h(c + 0x60), h(c + 0x1c), h(c + 0x26), h(c + 0x28)],
                                root=matrix(m, sk + 0xc, 0x14), root_y=struct.unpack('<i', m.mem_read(P(sk + 0x60), 4))[0], record1=matrix(m, sk + 0x7c + 0x2c, 0x14), camera=matrix(m, cam, 0x14), points=None))
        def shadow_out(m, a, s_, _):
            if name not in CAMERA or not shadows: return
            t1 = m.reg_read(UC_MIPS_REG_T1); shadows[-1]['points'] = [struct.unpack('<I', m.mem_read(P(t1 + k), 4))[0] for k in (8, 0x10, 0x18, 0x20)]
        machine.cpu.hook_add(UC_HOOK_CODE, shadow_in, begin=0x801dcf5c, end=0x801dcf5c)
        machine.cpu.hook_add(UC_HOOK_CODE, shadow_out, begin=0x801dd28c, end=0x801dd28c)
        machine.cpu.hook_add(UC_HOOK_CODE, shot, begin=0x80044bd0, end=0x80044bd0)
        machine.cpu.hook_add(UC_HOOK_CODE, turn, begin=0x801cfc60, end=0x801cfc60)
        machine.cpu.hook_add(UC_HOOK_CODE, turn, begin=0x801cff18, end=0x801cff18)
        # 'gear-main': the Gear's lighting in the last frame, at every NCS / NCT (8002f464, 8002f660, 8002fca8): the normal the
        # GTE read (V0..V2), light 0's row of LLM, LCM's column 0, BK, and the colour the GTE writes to the FIFO (psx-spx NCS /
        # NCT: IR = lm(LLM.V >> 12), MAC = BK*1000h + LCM.IR >> 12, colour = MAC / 16 saturated, the CODE byte of RGBC passed:
        # RGBC's colour is not read; the oracle's GTE model, psx_gte_full, passes colours through here), for the C# light
        # (GteLight's steps over the models' light normals). LLM rows 1, 2 and LCM columns 1, 2 must be zero.
        light = []
        if name == 'gear-main':
            from psx_gte import s16, s32
            gte = machine.cop2.model; command = gte.command; seen = [0]
            def lit(word):
                op = word & 0x3f
                if op not in (0x1e, 0x20): return command(word)
                if len(machine.frames) != seen[0]: seen[0] = len(machine.frames); light.clear()
                c = gte.c; d = gte.d; sf = 12 if word >> 19 & 1 else 0; on = word >> 10 & 1
                mat = lambda base: [[s16(c[base + (i * 3 + j) // 2] >> (16 * ((i * 3 + j) % 2))) for j in range(3)] for i in range(3)]
                L = mat(8); C = mat(16); BK = [s32(x) for x in c[13:16]]
                if any(L[1] + L[2] + [C[i][j] for i in range(3) for j in (1, 2)]): raise RuntimeError('the Gear is lit by more than light 0')
                lm = lambda value: max(0 if on else -0x8000, min(0x7fff, value))
                for k in range(1 if op == 0x1e else 3):
                    v = [s16(d[2 * k] & 0xffff), s16(d[2 * k] >> 16), s16(d[2 * k + 1] & 0xffff)]
                    ir = [lm((L[i][0] * v[0] + L[i][1] * v[1] + L[i][2] * v[2]) >> sf) for i in range(3)]
                    mac = [(BK[i] * 0x1000 + C[i][0] * ir[0] + C[i][1] * ir[1] + C[i][2] * ir[2]) >> sf for i in range(3)]
                    light.append(v + L[0] + [C[0][0], C[1][0], C[2][0]] + BK + [max(0, min(255, x >> 4)) for x in mac])
                return command(word)
            gte.command = lit
        machine.run(codes=script)
        split = machine.splits[-1]
        packets = machine.frames[-1]
        frame = [list(struct.unpack('<%dI' % (len(p) // 4), p)) for p in packets[split:]]
        gear = sum(len(lines(list(struct.unpack('<%dI' % (len(p) // 4), p)))) for p in packets[:split])
        settled = machine.frames[-1] == machine.frames[-2]
        text = [line for words in frame for line in lines(words)]
        rects = [dict(x=x, y=y, w=w, h=h, words=bytes(b for r in range(h) for b in machine.vram[((y + r) * 1024 + x) * 2:((y + r) * 1024 + x + w) * 2]).hex()) for x, y, w, h in texel_rects(frame)]
        # 'gear-main' frame by frame (the menu's part of each frame): the opening (801cd310, the arc unfold; the marks; the loop).
        # 'gear-buy-parts-back' up to FRAMES_TO: the Parts list's entry (801cfc60's frames while the decorations open, 801d498c's
        # frame); the list's loop (its gold panel shows from its twelfth frame) is not modelled frame by frame yet.
        every = [[l for p in f[s:] for l in lines(list(struct.unpack('<%dI' % (len(p) // 4), p)))] for f, s in zip(machine.frames[:FRAMES_TO.get(name)], machine.splits)] if name in ('gear-main', 'gear-buy', 'gear-tune', 'gear-buy-parts-back', 'gear-sell-back', 'gear-fuel-yes') else None
        screens.append(dict(name=name, merchant=merchant, script=script, frames=len(machine.frames), settled=settled, gear_lines=gear, frame_lines=every, list_cursor_calls=ticks[1], decoration_frames=deco['drawn'][0], decoration_random=deco['random'][:deco['drawn'][1]], camera=camera if name in CAMERA else None, camera_turns=turns if name in CAMERA else None, shadows=shadows if name in CAMERA else None, light=light or None, lines=text, vram=rects, save=SAVES.get(name)))
        print('GEAR_SHOP_DRAW_RETAIL screen=%s frames=%d settled=%s menu_lines=%d gear_lines=%d vram_rects=%d gte_ops=%d' % (name, len(machine.frames), settled, len(text), gear, len(rects), machine.cop2.count))
    if export:
        Path(export).write_text(json.dumps(dict(disc=image, screens=screens)))
    print('GEAR_SHOP_DRAW_RETAIL_PASS screens=%d' % len(screens))


if __name__ == '__main__':
    main()
