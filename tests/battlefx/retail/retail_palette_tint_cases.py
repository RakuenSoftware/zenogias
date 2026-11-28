# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the battle arena's palette tint (800a6ae8 -> slot modes 0..3: 80025d4c, mode 4: 80026f44): random 15-bit
CLUT words (zero, the STP bit, every channel level), random offsets (the slot's s8 bytes 800c3aaf..b1, raw in 5-bit levels),
modes and weights (800c3aae, 20h - level). 80025d4c(count, source, read, target; red, green, blue, mode, weight) and
80026f44(count, weight, target, source) run on the modelled coprocessor (GPF). The checker compares the engine's per-texel
rule (GeometryTint.Retarget) on the words decoded as the texture decoder decodes them (c * 255 / 31). Colour cases run
800a6884 on 8-bit colours (checked against GeometryTintOffset.Apply).
Usage: retail_palette_tint_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP

SOURCE, TARGET, WORDS = 0x801a0000, 0x801b0000, 64


class TintSandbox(Sandbox):
    GTE_RANGES = Sandbox.GTE_RANGES + ((0x80025d4c, 0x80025fa8), (0x80026f44, 0x80026fe8))


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 400
    box = TintSandbox(); rng = random.Random(8); cases = []
    for c in range(total):
        mode = c % 5
        weight = rng.choice([0, 1, 8, 15, 16, 17, 24, 31, 32, 33, 40, rng.randrange(0, 33)])
        offsets = [rng.choice([0, 0, rng.randrange(-8, 9), rng.randrange(-40, 41)]) for _ in range(3)]
        words = [rng.choice([0, 0x8000, rng.randrange(0, 0x10000), rng.randrange(0, 0x8000) | 0x8000, 0x7fff, 1, 0x20, 0x400]) for _ in range(WORDS)]
        box.reset()
        box.write(SOURCE, struct.pack(f'<{WORDS}H', *words)); box.write(TARGET, struct.pack(f'<{WORDS}H', *words))
        if mode < 4:
            sp = 0x801ff000
            # The callee reads its fifth..ninth arguments at sp + 10h..20h of the caller's frame.
            box.write(sp + 0x10, struct.pack('<5i', offsets[0], offsets[1], offsets[2], mode, weight))
            state = box.run(0x80025d4c, regs={UC_MIPS_REG_A0: WORDS, UC_MIPS_REG_A1: TARGET, UC_MIPS_REG_A2: TARGET, UC_MIPS_REG_A3: TARGET, UC_MIPS_REG_SP: sp}, limit=200000)
        else:
            state = box.run(0x80026f44, regs={UC_MIPS_REG_A0: WORDS, UC_MIPS_REG_A1: weight, UC_MIPS_REG_A2: TARGET, UC_MIPS_REG_A3: SOURCE}, limit=200000)
        result = list(struct.unpack(f'<{WORDS}H', box.read(TARGET, 2 * WORDS)))
        cases.append(dict(mode=mode, weight=weight, offsets=offsets, words=words, result=result, error=state['error']))
    # 800a6884(target, slot, source): the 8-bit colours (the background primitives' colours) of lighting slot 0
    # (800c3aac: enabled, mode, weight, s8 offsets << 3), step truncated toward zero, the result clamped to 0..255.
    colours = []
    for c in range(total):
        mode, weight = c % 5, rng.randrange(0, 33)
        offsets = [rng.choice([0, rng.randrange(-8, 9), rng.randrange(-40, 41)]) for _ in range(3)]
        rgb = [rng.choice([0, 255, rng.randrange(0, 256)]) for _ in range(3)]
        box.reset()
        box.write(0x800c3aac, bytes([1, mode, weight]) + struct.pack('<3b', *offsets))
        box.write(SOURCE, bytes(rgb + [0])); box.write(TARGET, bytes(4))
        state = box.run(0x800a6884, regs={UC_MIPS_REG_A0: TARGET, UC_MIPS_REG_A1: 0, UC_MIPS_REG_A2: SOURCE}, limit=20000)
        colours.append(dict(mode=mode, weight=weight, offsets=offsets, rgb=rgb, result=list(box.read(TARGET, 3)), error=state['error']))
    json.dump(dict(palettes=cases, colours=colours), open(out, 'w'))
    print(f'{len(cases)} palette cases, words {sum(len(c["words"]) for c in cases)}, colour cases {len(colours)}, errors {sum(1 for c in cases + colours if c["error"])}')


if __name__ == '__main__': main()
