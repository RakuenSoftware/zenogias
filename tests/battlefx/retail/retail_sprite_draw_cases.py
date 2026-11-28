# SPDX-License-Identifier: AGPL-3.0-only
"""Retail check of the battle's sprite draws against the port's. Input: the draws the port made in a disc battle
(tests/validate_disc_battle.tscn --trace-sprites=FILE --trace-ticks=..: per draw the routine, the task record, its drawing
object, built parts and subgroup table before the draw, its parent's +2e, the frame view, the geometry offset, 800c3664,
and the packets the port linked with their entries). Each draw runs in the sandbox on retail's code: the combatant's draw
800bab0c or the effect sprite's 80025258 (-> 8001e298: 8001e148 with 80022038, 8001e3d8, 8001e9bc; or the camera-space
8001e3d8), with the battle flag 800591ad set, [80050100] = 2, the view in 8004fbb8 and 800d30bc, H = 200h, the offset, and
InitGeom's depth cue (DQA -1062h, DQB 1400000h). Every GTE instruction of the kernel's geometry routines runs on the
projecting coprocessor model (projection.py). Recorded: retail's POLY_FT4 packets in allocation (link) order with the entry
each was linked into (walked from the 1000h-entry table), and +2e after the draw; compared with the port's packets field
by field.
With --creation=LOG it also runs 800ba984 (the combatant sprite's creation, called by the loader's 801e67a4 with a2 = 1 and the
stack words 801e67a4 hands it) with 8001d1d8 (the kernel object: a zeroed 19ch block), 800242f4 (8002435c: +20 = the drawing
object, +3c mode 1, 80022000(1000h)) and 800245d8 (recorded) stubbed, and compares the record it leaves (+2c, the object's scale
words, +3c bits 0..3 and 28, +82, +78, +b0, the animation started) with the port's XENO_BATTLE_SPRITE_MADE lines.
Usage: retail_sprite_draw_cases.py TRACE.json [OUT.json] [--creation=LOG]"""
import json, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from projection import ProjectingSandbox
from unicorn.mips_const import UC_MIPS_REG_A0

KOBJ, TASK, PARENT, OBJECT, PARTS, TABLE, PACKETS, OT = 0x80170000, 0x80180000, 0x80181000, 0x801a0000, 0x801a1000, 0x801a2000, 0x80100000, 0x80160000
ENTRIES = 0x1000


class SpriteSandbox(ProjectingSandbox):
    # Every COP2 instruction of the kernel's geometry library (8004xxxx) runs on the model.
    GTE_RANGES = ((0x80048000, 0x8004c000),)


def matrix_bytes(m):
    return struct.pack('<9h2x3i', *m[:9], *m[9:])


def run(box, d, battle=True):
    box.reset()
    record = bytearray(bytes.fromhex(d['record']))
    struct.pack_into('<I', record, 0x20, OBJECT); struct.pack_into('<I', record, 0x70, PARENT)
    obj = bytearray(bytes.fromhex(d['object']))
    struct.pack_into('<I', obj, 0x30, PARTS); struct.pack_into('<I', obj, 0x34, TABLE if d['table'] else 0)
    box.write(TASK, bytes(record)); box.write(OBJECT, bytes(obj)); box.write(PARTS, bytes.fromhex(d['parts']) or b'\0')
    if d['table']: box.write(TABLE, bytes.fromhex(d['table']))
    box.write(PARENT, bytes(0xb4)); box.w16(PARENT + 0x2e, d['parent_entry'])
    box.w32(KOBJ + 4, TASK)
    box.w32(0x80059580, PACKETS); box.w32(0x80059534, PACKETS + 0x40000); box.w32(0x8005956c, OT); box.w32(0x80050100, 2)
    box.write(OT, struct.pack('<I', 0x00ffffff) * ENTRIES)
    box.w8(0x800591ad, 1 if battle else 0); box.w8(0x800591ae, 0); box.w8(0x800c3664, 1 if d['frozen'] else 0)
    view = matrix_bytes(d['view']); box.write(0x8004fbb8, view); box.write(0x800d30bc, view)
    g = box.gte; g.ofx, g.ofy, g.h, g.dqa, g.dqb = d['offset'][0] << 16, d['offset'][1] << 16, 0x200, -0x1062, 0x1400000
    routine = int(d['routine'], 16)
    state = box.run(routine, regs={UC_MIPS_REG_A0: KOBJ}, limit=2000000)
    used = box.r32(0x80059580) - PACKETS
    entry_of = {}
    for entry in range(ENTRIES):
        at = box.r32(OT + 4 * entry) & 0xffffff
        while at != 0xffffff:
            entry_of[0x80000000 | at] = entry
            at = box.r32(0x80000000 | at) & 0xffffff
    packets = []
    for at in range(PACKETS, PACKETS + used, 0x28):
        p = box.read(at, 0x28)
        xy = struct.unpack_from('<2h', p, 8) + struct.unpack_from('<2h', p, 0x10) + struct.unpack_from('<2h', p, 0x18) + struct.unpack_from('<2h', p, 0x20)
        uv = (p[0xc], p[0xd], p[0x14], p[0x15], p[0x1c], p[0x1d], p[0x24], p[0x25])
        packets.append(dict(entry=entry_of.get(at), xy=list(xy), uv=list(uv), colour='%08x' % struct.unpack_from('<I', p, 4)[0],
                            page=struct.unpack_from('<H', p, 0x16)[0], clut=struct.unpack_from('<H', p, 0xe)[0]))
    return dict(packets=packets, entry=box.s16(TASK + 0x2e), error=state['error'], returned=state['returned'])


def creation(box, log):
    """800ba984 as 801e67a4 calls it, against the port's slot records."""
    import re
    from unicorn.mips_const import UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_SP
    BLOCK = 0x80190000
    box.reset()
    started = []
    def allocate(bx):
        bx.write(BLOCK, bytes(0x19c)); bx.w32(BLOCK + 4, BLOCK); bx.w32(BLOCK + 0x20, BLOCK); bx.cpu.reg_write(UC_MIPS_REG_V0, BLOCK)
    def make(bx):
        task = bx.cpu.reg_read(UC_MIPS_REG_A0)
        bx.w32(task + 0x20, OBJECT); bx.write(OBJECT, bytes(0x54))
        bx.w32(task + 0x3c, (bx.r32(task + 0x3c) & ~3) | 1)
        bx.w16(task + 0x2c, 0x1000); bx.w16(OBJECT + 6, 0x1000); bx.w16(OBJECT + 8, 0x1000); bx.w16(OBJECT + 0xa, 0x1000)
        bx.w32(task + 0x3c, bx.r32(task + 0x3c) | 0x10000000)
    def start(bx): started.append(bx.cpu.reg_read(UC_MIPS_REG_A1))
    sp = 0x801ff000 - 0x40
    stack = [0x1c0, 0x20, 0, 0, 0, 1, 0, 0, 0, 0]   # 801e67a4's sp+10..+34: [d2a], 20h, 0, 0, 0, a2 = 1, 0, 0, 0, [d2c]
    for k, v in enumerate(stack): box.w32(sp + 0x10 + 4 * k, v)
    state = box.run(0x800ba984, regs={UC_MIPS_REG_A0: 0x801b0000, UC_MIPS_REG_A1: 0, UC_MIPS_REG_A2: 0x1c0, UC_MIPS_REG_A3: 0x100, UC_MIPS_REG_SP: sp},
                    calls={0x8001d1d8: allocate, 0x800242f4: make, 0x800245d8: start}, limit=200000)
    task = BLOCK + 0x38
    retail = dict(scale2c=box.r16(task + 0x2c), scale=[box.r16(OBJECT + 6), box.r16(OBJECT + 8), box.r16(OBJECT + 0xa)], bits3c=box.r32(task + 0x3c) & 0x1000000f,
                  m82=box.r16(task + 0x82), m78=box.r32(task + 0x78), b0=box.r8(task + 0xb0), animation=started[0] if started else None, error=state['error'])
    ports = []
    for line in open(log, errors='replace'):
        m = re.search(r'XENO_BATTLE_SPRITE_MADE slot=(\d+) 2c=(\w+) scale=(\w+),(\w+),(\w+) 3c=(\w+) 82=(\w+) 78=(\w+) b0=(\w+) animation=(-?\d+)', line)
        if m:
            g = m.groups()
            ports.append(dict(slot=int(g[0]), scale2c=int(g[1], 16), scale=[int(g[2], 16), int(g[3], 16), int(g[4], 16)], bits3c=int(g[5], 16) & 0x1000000f,
                              m82=int(g[6], 16), m78=int(g[7], 16), b0=int(g[8], 16), animation=int(g[9])))
    keys = ('scale2c', 'scale', 'bits3c', 'm82', 'm78', 'b0', 'animation')
    equal = sum(1 for p in ports if all(p[k] == retail[k] for k in keys))
    for p in ports:
        if not all(p[k] == retail[k] for k in keys): print('CREATION DIFFER', p, 'retail', retail)
    print(f"BATTLE_SPRITE_CREATION slots={len(ports)} equal={equal} retail=2c:{retail['scale2c']:x} scale:{','.join('%x' % v for v in retail['scale'])} 3c:{retail['bits3c']:x} 82:{retail['m82']:x} 78:{retail['m78']:x} b0:{retail['b0']} animation:{retail['animation']} error={retail['error']}")


def main():
    draws = json.load(open(sys.argv[1]))
    box = SpriteSandbox(); out = []
    total = equal = differ = packets = shadows = routines_eff = errors = 0
    for d in draws:
        retail = run(box, d)
        mine = d['packets']
        same = retail['error'] is None and len(retail['packets']) == len(mine) and all(
            r['entry'] == m['entry'] and r['xy'] == m['xy'] and r['uv'] == m['uv'] and int(r['colour'], 16) == int(m['colour'], 16) and r['page'] == m['page'] and r['clut'] == m['clut']
            for r, m in zip(retail['packets'], mine))
        total += 1; packets += len(mine); shadows += sum(1 for m in mine if int(m['colour'], 16) == 0x2c000000)
        if d['routine'] == '80025258': routines_eff += 1
        if retail['error']: errors += 1
        if same: equal += 1
        else:
            differ += 1
            if differ <= 6:
                print(f"DIFFER tick={d['tick']} {d['name']} routine={d['routine']} error={retail['error']} retail={len(retail['packets'])} port={len(mine)}")
                for r, m in list(zip(retail['packets'], mine))[:3]: print('  retail', r, '\n  port  ', m)
        out.append(dict(tick=d['tick'], name=d['name'], routine=d['routine'], retail=retail, same=same))
    if len(sys.argv) > 2 and not sys.argv[2].startswith('--'): json.dump(out, open(sys.argv[2], 'w'))
    # Outside a battle (800591ad clear) 8001e148 does not build the object matrix (80022038): the kernel draw list's sprite
    # draw 80025258 of the field's children is the same code. Every effect draw whose matrix needs no building (+3c bit 28
    # clear) runs again that way and must give the same packets.
    fe = fsame = 0
    for d in draws:
        if d['routine'] != '80025258' or struct.unpack_from('<I', bytes.fromhex(d['record']), 0x3c)[0] & 0x10000000: continue
        retail = run(box, d, battle=False); fe += 1
        if retail['error'] is None and len(retail['packets']) == len(d['packets']) and all(r['entry'] == m['entry'] and r['xy'] == m['xy'] and r['uv'] == m['uv'] and int(r['colour'], 16) == int(m['colour'], 16) and r['page'] == m['page'] and r['clut'] == m['clut'] for r, m in zip(retail['packets'], d['packets'])): fsame += 1
    print(f"FIELD_CHILD_DRAWS draws={fe} equal={fsame} differ={fe - fsame} (80025258 with 800591ad clear)")
    for arg in sys.argv[2:]:
        if arg.startswith('--creation='): creation(box, arg[11:])
    print(f"BATTLE_SPRITE_DRAWS draws={total} equal={equal} differ={differ} packets={packets} shadow_packets={shadows} effect_draws={routines_eff} errors={errors}")


if __name__ == '__main__': main()
