# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for battle effect (sprite task) instruction lengths.

The battle sprite VM step 800c11cc (installed over the kernel step 800248d4 while byte 800591ad is set) reads the opcode
at task +64. Opcodes below 80h are drawing opcodes (one byte). Opcodes 80h.. dispatch through the battle table 80070c14
+ (op-80h)*4; entries 800c1fe4 call the kernel handler 8001fbe4 (table 800183d8 + (op-8ah)*4). Unless a handler moves
the cursor itself, 800c1ffc then advances +64 by the length table byte 8004fc40[op]. c3/ec/f9 (800c1488) and e8
(800c136c) dispatch a sub-opcode through 800b3f04 (table 80070850 + (sub-1)*4, subs 1..6bh).

This runs one instruction per opcode (and per sub-opcode under each prefix) over several operand fills and records the
cursor advance at the loop head 800c11f4, the wait counter +9e and whether the step returned.
"""
import json, random, struct, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, table, byte, RETURN
from unicorn.mips_const import UC_MIPS_REG_A0

TASK, PROG, LOCALS, OTHER = 0x80180000, 0x80190100, 0x801a0000, 0x801b0000
STEP, HEAD = 0x800c11cc, 0x800c11f4
MAIN = table(0x80070c14, 0x7c)
SUB = table(0x80070850, 0x6b)
KERNEL = table(0x800183d8, 0x73)
LENGTH = [byte(0x8004fc40 + i) for i in range(256)]


def fills(seed):
    rng = random.Random(seed)
    yield 'zero', bytes(16)
    yield 'one', bytes([1] + [0] * 15)
    yield 'imm', bytes([0x02, 0x00] * 8)
    yield 'ff', bytes([0xff] * 16)
    for k in range(4): yield f'rand{k}', bytes(rng.randrange(256) for _ in range(16))


def run_one(box, code):
    box.reset()
    task = bytearray(0x200)
    struct.pack_into('<I', task, 0x64, PROG)
    struct.pack_into('<I', task, 0x88, LOCALS)
    for field in (0x24, 0x40, 0x4c, 0x74, 0x7c, 0x84): struct.pack_into('<I', task, field, OTHER + field * 0x100)
    box.write(TASK, task)
    body = bytearray(0x400); body[0x100:0x100 + len(code)] = code
    box.write(PROG - 0x100, body)
    state = box.run(STEP, stop=lambda pc, n: pc == HEAD and n >= 2, regs={UC_MIPS_REG_A0: TASK}, limit=300000)
    return dict(delta=box.r32(TASK + 0x64) - PROG, wait=box.s16(TASK + 0x9e), head=state['stopped'] == HEAD,
                returned=state['returned'], error=state['error'], steps=state['steps'])


def probe(box, prefix):
    return {name: run_one(box, prefix + fill) for name, fill in fills(1)}


def summary(runs): return {k: (v['delta'] if v['head'] or v['returned'] else f"x{v['delta']}") for k, v in runs.items()}


def main():
    box = Sandbox(); out = {}
    for op in range(0x80, 0x100):
        handler = MAIN[op - 0x80] if op - 0x80 < len(MAIN) else 0x800c1fe4
        kernel = KERNEL[op - 0x8a] if 0x8a <= op < 0x8a + len(KERNEL) else None
        if op in (0xc3, 0xec, 0xf9, 0xe8): continue
        out[f'{op:02x}'] = dict(handler=f'{handler:08x}', kernel=f'{kernel:08x}' if kernel else None, table=LENGTH[op], runs=probe(box, bytes([op])))
        print(f'{op:02x}', LENGTH[op], summary(out[f'{op:02x}']['runs']), flush=True)
    for prefix in (0xc3, 0xec, 0xf9, 0xe8):
        for sub in range(1, 0x6c):
            key = f'{prefix:02x}{sub:02x}'
            out[key] = dict(handler=f'{SUB[sub - 1]:08x}', table=LENGTH[prefix], runs=probe(box, bytes([prefix, sub]) if prefix != 0xe8 else bytes([prefix, sub])))
            print(key, LENGTH[prefix], summary(out[key]['runs']), flush=True)
    json.dump(out, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'probe_effect_lengths.json'), 'w'), indent=1)


if __name__ == '__main__': main()
