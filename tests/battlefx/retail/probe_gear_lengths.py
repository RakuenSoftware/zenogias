# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for Gear action/animation program instruction lengths.

The interpreter is inline in the battle overlay's Gear controller update: 800ab0d4 reads a u16 at the program cursor
s3 (opcode = low byte, argument = high byte), s3 += 2, opcodes below 76h dispatch through 8007056c + op*4, the rest go
to 800adeb4 (s3 -= 2: stop on the instruction). Each handler leaves through 800adeb8 (s3 = s5, the instruction start:
wait and retry next frame), 800adebc (continue while the stack flag +150 is set; 0 = yield after this instruction) or
800adee8 (return without storing the cursor). The cursor is stored to controller +10 at 800adecc.

This runs one instruction per opcode with the cursor register s3 = s5 = the instruction, controller s4, over several
operand fills, and records the cursor at the first exit point.
"""
import json, random, struct, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, table
from unicorn.mips_const import *

CTRL, PROG, OTHER, SP = 0x80180000, 0x80190100, 0x801b0000, 0x801f0000
HEAD = 0x800ab0d4
EXITS = {0x800adeb8: 'wait', 0x800adebc: 'next', 0x800adee8: 'return'}
TABLE = table(0x8007056c, 0x76)


def fills(seed):
    rng = random.Random(seed)
    yield 'zero', bytes(32)
    yield 'one', bytes([1, 0] * 16)
    yield 'imm', bytes([0x04, 0x00] * 16)
    yield 'ff', bytes([0xff] * 32)
    for k in range(4): yield f'rand{k}', bytes(rng.randrange(256) for _ in range(32))


def run_one(box, code, frame=None):
    box.reset()
    ctrl = bytearray(0x200)
    for field in range(0, 0x20, 4): struct.pack_into('<I', ctrl, field, OTHER + field * 0x200)
    struct.pack_into('<I', ctrl, 0x10, PROG)
    box.write(CTRL, ctrl)
    body = bytearray(0x400); body[0x100:0x100 + len(code)] = code
    box.write(PROG - 0x100, body)
    stack = bytearray(0x200); struct.pack_into('<I', stack, 0x150, 1); struct.pack_into('<i', stack, 0x138, 0); struct.pack_into('<I', stack, 0x140, 1)
    for k, v in (frame or {}).items(): struct.pack_into('<I', stack, k, v)
    box.write(SP, stack)
    hit = {}
    def stop(pc, n):
        if pc in EXITS: hit['exit'] = EXITS[pc]; hit['s3'] = box.cpu.reg_read(UC_MIPS_REG_S3); return True
        return False
    state = box.run(HEAD, stop=stop, regs={UC_MIPS_REG_S3: PROG, UC_MIPS_REG_S5: PROG, UC_MIPS_REG_S4: CTRL, UC_MIPS_REG_SP: SP}, limit=300000)
    # run() resets SP; write it again through the regs argument order: regs are applied after the default SP.
    return dict(delta=(hit.get('s3', 0) - PROG) if hit else None, exit=hit.get('exit'), returned=state['returned'], error=state['error'], steps=state['steps'])


def main():
    box = Sandbox(); out = {}
    for op in range(0x76):
        runs = {name: run_one(box, bytes([op, fill[0]]) + fill[1:]) for name, fill in fills(1)}
        out[f'{op:02x}'] = dict(handler=f'{TABLE[op]:08x}', runs=runs)
        print(f'{op:02x}', {k: f"{v['delta']}{(v['exit'] or 'X')[0]}" for k, v in runs.items()}, flush=True)
    json.dump(out, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'probe_gear_lengths.json'), 'w'), indent=1)


if __name__ == '__main__' and len(sys.argv) == 1: main()


def stubbed(ops):
    """The cursor lives in the callee-saved register s3, so a called function cannot move it (it restores s3); only its
    return value can steer the handler. Handlers whose callees do not finish in the sandbox are rerun with every call of
    the interpreter body stubbed to return v0 in {0, 1, a zeroed block}."""
    import re
    from sandbox import RETURN
    text = open('/home/virant/dev/wol/xeno-agents/gear-combat2-work/battle.asm').read()
    targets = {int(m, 16) for m in re.findall(r'^800a[b-d][0-9a-f]{3} jal 0x([0-9a-f]{8})', text, re.M)} | {int(m, 16) for m in re.findall(r'^800ad[0-9a-e][0-9a-f]{2} jal 0x([0-9a-f]{8})', text, re.M)}
    box = Sandbox(); out = {}
    for op in ops:
        runs = {}
        for value in (0, 1, 0x801c0000):
            def ret(b, v=value): b.cpu.reg_write(UC_MIPS_REG_V0, v)
            stubs = {t: ret for t in targets}
            for name, fill in fills(1):
                original = box.run
                box.run = lambda start, stop=None, regs=None, limit=400000, calls=None, o=original: o(start, stop, regs, limit, stubs)
                runs[f'{name}.v{value:x}'] = run_one(box, bytes([op, fill[0]]) + fill[1:])
                box.run = original
        out[f'{op:02x}'] = dict(handler=f'{TABLE[op]:08x}', stubbed=sorted(f'{t:08x}' for t in targets), runs=runs)
        print(f'{op:02x}', sorted({(v['delta'], v['exit']) for v in runs.values()}, key=str), flush=True)
    json.dump(out, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'probe_gear_stubbed.json'), 'w'), indent=1)


if __name__ == '__main__' and len(sys.argv) > 1 and sys.argv[1] == 'stubbed': stubbed([int(x, 16) for x in sys.argv[2:]])
