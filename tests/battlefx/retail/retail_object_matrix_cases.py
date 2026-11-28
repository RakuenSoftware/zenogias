# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for 80022038 (-> 80022090), the object matrix the model draws (80025718 / 800257f0) build: a task with +3c
bit 28 set, +3a (the motion scale) 0 or random, +40 bit 0 random, its object (+20) with random angles +00..+04 and scales +06..+0a. RotMatrix 8003f738,
ScaleMatrixL 8004974c and MulMatrix0 8004920c run on the modelled coprocessor (ScaleMatrix 80049dcc is plain CPU code). Recorded: the object's +0c rotation (nine
s16) and the task's +3c after. The C# runner (`objectmatrixcases`) checks BattleEffectVm.ObjectRotation.
Usage: retail_object_matrix_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0

TASK, OBJECT = 0x80180000, 0x801a0000


class MatrixSandbox(Sandbox):
    GTE_RANGES = Sandbox.GTE_RANGES + ((0x8004920c, 0x8004931c),)


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 400
    box = MatrixSandbox(); rng = random.Random(17); cases = []
    for c in range(total):
        box.reset()
        angles = [rng.randrange(-0x8000, 0x8000) for _ in range(3)]
        scales = [rng.choice([0x1000, 0x3e00, rng.randrange(0, 0x2000), rng.randrange(-0x1000, 0x1000)]) for _ in range(3)]
        bit0 = rng.randrange(2); motion = rng.choice([0, 0, rng.randrange(0x10000), rng.randrange(0x2000)])
        task = bytearray(0xb4); struct.pack_into('<H', task, 0x3a, motion); struct.pack_into('<I', task, 0x20, OBJECT); struct.pack_into('<I', task, 0x3c, 0x14000002); struct.pack_into('<I', task, 0x40, 0x1e000 | bit0)
        box.write(TASK, bytes(task)); box.write(OBJECT, struct.pack('<6h', *angles, *scales) + bytes(0x48))
        state = box.run(0x80022038, regs={UC_MIPS_REG_A0: TASK}, limit=200000)
        cases.append(dict(angles=angles, scales=scales, bit0=bit0, motion=motion, rotation=list(struct.unpack('<9h', box.read(OBJECT + 0xc, 18))), after=box.r32(TASK + 0x3c), error=state['error']))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
