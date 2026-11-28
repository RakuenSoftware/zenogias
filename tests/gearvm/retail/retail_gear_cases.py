# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the Gear action/animation interpreter: one instruction of the inline switch 800ab0d4 (battle overlay
800aad54) in the MIPS sandbox (tests/battlefx/retail/sandbox.py, GTE modelled) on random controller and skeleton
records, stopped at the first exit (800adeb8 wait, 800adebc next, 800adee8 return). Recorded before/after: controller
record (0x110 bytes), skeleton records (7ch each), the frame words sp+138 (flags) +140 (step) +150 (running) +158
(action ended), the cursor, the resume cursors (+4c +50 +54 +a0 as program offsets) and the kernel random value.
Usage: retail_gear_cases.py OUT.json [opcodes...]"""
import json, random, struct, sys, os
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '../../battlefx/retail'))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_S3, UC_MIPS_REG_S4, UC_MIPS_REG_S5, UC_MIPS_REG_SP, UC_MIPS_REG_V0, UC_MIPS_REG_FP, UC_MIPS_REG_S6

CTRL, SKEL, PROG, SP, POOL = 0x80180000, 0x80181000, 0x80190000, 0x801f0000, 0x800c3d0c
AT = 0x100
HEAD = 0x800ab0d4
EXITS = {0x800adeb8: 'wait', 0x800adebc: 'next', 0x800adee8: 'return'}
CSIZE, RSIZE = 0x110, 0x7c
# Controller pointer fields: skeleton +4, program table +8, bundle +c, cursor +10, sprite bank +18, resume +4c +50 +54,
# call return +a0, bundle part +b4.
CPOINTERS = (0x4, 0x8, 0xc, 0x10, 0x18, 0x4c, 0x50, 0x54, 0xa0, 0xb4)
RESUMES = (0x4c, 0x50, 0x54, 0xa0)
# Skeleton record pointer fields: parent +0, tracks +70 +74 +78.
RPOINTERS = (0x0, 0x70, 0x74, 0x78)


def case(box, rng, code, setup=None):
    """setup(rng, ctrl, skel, prog, frame) may change the records and return {'memory': {address: bytes}} written after
    the reset and {'record': [(address, length)]} read back after the run (case keys 'memory' and 'recorded')."""
    count = rng.randrange(2, 12)
    ctrl = bytearray(rng.randrange(256) for _ in range(CSIZE))
    for p in CPOINTERS: struct.pack_into('<I', ctrl, p, 0)
    resumes = {}
    for p in RESUMES:
        if rng.random() < 0.5: resumes[p] = rng.randrange(0, 0x200, 2); struct.pack_into('<I', ctrl, p, PROG + resumes[p])
    skel = bytearray(rng.randrange(256) for _ in range(count * RSIZE))
    for r in range(count):
        for p in RPOINTERS: struct.pack_into('<I', skel, r * RSIZE + p, 0)
    struct.pack_into('<H', skel, 0xa, count)
    for r in range(count):   # positions within the arena's range (squared distances stay inside the root table)
        for a in range(3): struct.pack_into('<i', skel, r * RSIZE + 0x5c + 4 * a, rng.randrange(-0x2000, 0x2000))
    for a in range(3): struct.pack_into('<h', ctrl, 0x88 + 2 * a, rng.randrange(-0x2000, 0x2000))
    prog = bytearray(rng.randrange(256) for _ in range(0x400)); prog[AT:AT + len(code)] = code
    frame = {0x138: rng.choice([0xffffffff, 0, 1, 4, 0x100, 0x400, 5, rng.randrange(0x800)]), 0x140: rng.choice([0, 1, 1, 2]), 0x150: 1, 0x158: 0}
    extra = (setup(rng, ctrl, skel, prog, frame) if setup else None) or {}
    box.reset()
    for address, data in extra.get('memory', {}).items(): box.write(address, data)
    full = bytearray(ctrl); struct.pack_into('<I', full, 4, SKEL); struct.pack_into('<I', full, 0x10, PROG + AT)
    box.write(CTRL, full); box.write(SKEL, skel); box.write(PROG, prog)
    stack = bytearray(0x200)
    for k, v in frame.items(): struct.pack_into('<I', stack, k, v & 0xffffffff)
    struct.pack_into('<I', stack, 0x130, POOL); struct.pack_into('<I', stack, 0x148, CTRL)
    box.write(SP, stack)
    value = rng.randrange(0x8000)
    def rand(b): b.cpu.reg_write(UC_MIPS_REG_V0, value)
    hit = {}
    def stop(pc, n):
        if pc in EXITS: hit['exit'] = EXITS[pc]; hit['s3'] = box.cpu.reg_read(UC_MIPS_REG_S3); return True
        return False
    log = extra.get('log', [])
    state = box.run(HEAD, stop=stop, regs={UC_MIPS_REG_S3: PROG + AT, UC_MIPS_REG_S5: PROG + AT, UC_MIPS_REG_S4: CTRL, UC_MIPS_REG_SP: SP}, limit=400000, calls={0x8003fa38: rand, **extra.get('calls', {})})
    after = bytearray(box.read(CTRL, CSIZE))
    resumed = {f'{p:x}': (struct.unpack_from('<I', after, p)[0] - PROG) if struct.unpack_from('<I', after, p)[0] else -1 for p in RESUMES}
    for p in CPOINTERS: struct.pack_into('<I', after, p, 0)
    skel_after = bytearray(box.read(SKEL, count * RSIZE))
    for r in range(count):
        for p in RPOINTERS: struct.pack_into('<I', skel_after, r * RSIZE + p, 0)
    out = box.read(SP, 0x200)
    recorded = {f'{a:08x}': box.read(a, n).hex() for a, n in extra.get('record', [])}
    return dict(memory={f'{a:08x}': bytes(d).hex() for a, d in extra.get('memory', {}).items()}, recorded=recorded, count=count, ctrl=ctrl.hex(), skel=skel.hex(), prog=prog.hex(), at=AT, resumes={f'{p:x}': v for p, v in resumes.items()},
                frame={f'{k:x}': v for k, v in frame.items()}, random=value, error=state['error'], exit=hit.get('exit'),
                cursor=(hit['s3'] - PROG) if 's3' in hit else None, ctrl_after=after.hex(), skel_after=skel_after.hex(), resumed=resumed,
                frame_after={f'{k:x}': struct.unpack_from('<I', out, k)[0] for k in (0x138, 0x140, 0x150, 0x158)}, mapped=state.get('mapped'), calls=log)


def record_operand(rng, ctrl, skel, prog, frame):
    """28/29: the operand's record (low byte) inside the skeleton."""
    prog[AT + 2] = rng.randrange(struct.unpack_from('<H', skel, 0xa)[0])


def near_target(rng, ctrl, skel, prog, frame):
    """31: the counter instruction inside the program (its count below its limit or not)."""
    off = rng.randrange(-0x80, 0x80, 2); struct.pack_into('<h', prog, AT + 2, off)
    if off == 0: return
    target = AT + off; prog[target + 1] = rng.randrange(8); struct.pack_into('<h', prog, target + 2, rng.randrange(-2, 9))


def near_point(rng, ctrl, skel, prog, frame):
    """2c/2d: an operand point within the arena's range."""
    for a in range(3): struct.pack_into('<h', prog, AT + 2 + 2 * a, rng.randrange(-0x2000, 0x2000))


SETUPS = {}
# Each handler family adds its operand/record setups (and extra recorded state) in its own module: retail_setups_*.py
# defining SETUPS = {op: fn(rng, ctrl, skel, prog, frame)}.
def small_root(rng, ctrl, skel, prog, frame):
    """75: the goal sometimes straight along the root's heading (the jump taken)."""
    import math
    if rng.random() < 0.5:
        x, z = struct.unpack_from('<i', skel, 0x5c)[0], struct.unpack_from('<i', skel, 0x64)[0]
        heading = struct.unpack_from('<H', skel, 0x56)[0] & 0xfff; d = rng.randrange(100, 2000)
        gx, gz = x - round(d * math.sin(heading * math.tau / 4096)), z - round(d * math.cos(heading * math.tau / 4096))
        struct.pack_into('<hh', ctrl, 0x88, max(-0x8000, min(0x7fff, gx)), 0); struct.pack_into('<h', ctrl, 0x8c, max(-0x8000, min(0x7fff, gz)))


FLOW = {0x75: small_root, 0x2c: near_point, 0x2d: near_point, 0x28: record_operand, 0x29: record_operand, 0x31: near_target}


SETUPS.update(FLOW)
import glob, importlib
for _path in sorted(glob.glob(os.path.join(HERE, 'retail_setups_*.py'))):
    sys.path.insert(0, HERE); SETUPS.update(importlib.import_module(os.path.basename(_path)[:-3]).SETUPS)


def main():
    out = sys.argv[1]; ops = [int(x, 16) for x in sys.argv[2:]]
    rng = random.Random(11); box = Sandbox(); cases = []
    for op in ops:
        for k in range(int(os.environ.get("GEARVM_CASES_PER_OP", "16"))):
            operands = bytes(rng.randrange(256) for _ in range(30))
            arg = rng.choice([0, 1, 2, 0xff, rng.randrange(256)])
            cases.append(dict(op=op, **case(box, rng, bytes([op, arg]) + operands, SETUPS.get(op))))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}, no exit {sum(1 for c in cases if not c["exit"])}')


if __name__ == '__main__': main()
