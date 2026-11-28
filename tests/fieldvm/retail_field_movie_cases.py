# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field MOVIE opcodes (fe60, fea0, fe67, fe61, fe85, fecb, fecc).

Runs the original handlers in the same MIPS sandbox as retail_field_cases.py. The handlers only write memory (the
operand readers 800acdec / 8009cf78.. / 800acdb8 and the variable store 800a3074 run as they are), so a case is the
before/after of the movie words: the request block 800c3a20..800c3a3b, 800adb70 request, 800adb74 state, 800adb7c
started, 800adb80 flags, 800adb84 stop requests, 800b06a0 frame, and 800adbdc (field running, read by fe60/fea0).

usage: retail_field_movie_cases.py disc1.bin out.json [per-opcode]
"""
import json, random, struct, sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base

BLOCK, BLOCK_SIZE = 0x800c3a20, 0x1c
WORDS = dict(request=0x800adb70, state=0x800adb74, started=0x800adb7c, flags=0x800adb80, stops=0x800adb84, frame=0x800b06a0)


class MovieSandbox(base.Sandbox):
    def run(self, case):
        movie = case['movie']
        original = self.w
        def prepare():
            original(BLOCK, bytes.fromhex(movie['block']))
            for name, address in WORDS.items(): original(address, struct.pack('<i', movie[name]))
            original(0x800adbdc, struct.pack('<i', -1 if movie['running'] else 0))
        start = self.cpu.emu_start
        def emu_start(*args, **kwargs):
            prepare(); return start(*args, **kwargs)
        self.cpu.emu_start = emu_start
        try: after = super().run(case)
        finally: self.cpu.emu_start = start
        after['movie'] = dict(block=self.r(BLOCK, BLOCK_SIZE).hex(), **{name: struct.unpack('<i', self.r(address, 4))[0] for name, address in WORDS.items()})
        return after


def operand(rng, literals):
    if rng.random() < 0.7: return struct.pack('<H', 0x8000 | rng.choice(literals))
    return struct.pack('<H', base.variable(rng))


def instruction(rng, op):
    sub = op & 0xff
    if sub == 0x60:
        return bytes([0xfe, sub]) + operand(rng, [0, 13, 7, rng.randrange(0x40)]) + operand(rng, [0, 0, rng.randrange(0x7fff)]) + operand(rng, [1, 100, 1500, rng.randrange(0x7fff)]) \
            + operand(rng, [0, 1, 2, 0x82, 0x81, 0x41, 0xc2, rng.randrange(0x100), rng.randrange(0x8000)])
    if sub == 0xa0:
        flags = rng.choice([0xf8, 0xf8, rng.randrange(256)])
        def signed(mask, literals): return struct.pack('<H', rng.choice(literals) & 0xffff) if flags & mask else struct.pack('<H', base.variable(rng))
        return bytes([0xfe, sub]) + signed(0x80, [0, 5, 40, -1]) + signed(0x40, [0, 36000, -29536, 1200]) + signed(0x20, [1, 300, 1000]) \
            + signed(0x10, [100, 400, 2000]) + signed(0x08, [0xff, 0, 3, 17]) + bytes([flags])
    if sub == 0x67:
        return bytes([0xfe, sub]) + operand(rng, [6, 0, 40]) + operand(rng, [0, 11100, 12600]) + operand(rng, [1, 808, 958]) + operand(rng, [60, 1000, 1261]) \
            + operand(rng, [0, 1, 0xfe, 0x40, 0x41, 0x7e, rng.randrange(0x8000)]) + operand(rng, [0x200, 0x2c0, 0]) + operand(rng, [0, 0x100]) + operand(rng, [0x140]) + operand(rng, [0xe0, 0xf0])
    if sub == 0x85: return bytes([0xfe, sub]) + struct.pack('<H', base.variable(rng))
    if sub in (0x61, 0xcb, 0xcc): return bytes([0xfe, sub])
    raise ValueError(op)


OPCODES = [0x160, 0x1a0, 0x167, 0x161, 0x185, 0x1cb, 0x1cc]


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 100
    box = MovieSandbox(image); rng = random.Random(20261113); cases = []
    for op in OPCODES:
        for _ in range(per):
            block = bytearray(rng.randrange(256) for _ in range(BLOCK_SIZE))
            case = dict(code=instruction(rng, op).hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(base.ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], pad=0, accumulated=0, ended=rng.randrange(2),
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=[base.random_entity(rng) for _ in range(base.ACTOR_COUNT)],
                        camera=base.camera_block(rng), screen=base.screen_block(rng), release=rng.randrange(4), positions=[[rng.randrange(-0x40000000, 0x40000000) for _ in range(3)] for _ in range(base.ACTOR_COUNT)],
                        movie=dict(block=block.hex(), request=rng.choice([0, 1]), state=rng.choice([0, 0, 1, 2]), started=rng.choice([0, 0, 1]), flags=rng.choice([0, 0x40, 0x80, 0xc0]),
                                   stops=rng.choice([0, 0, 1, 5]), frame=rng.choice([0, 1, rng.randrange(0x10000), rng.randrange(-0x8000, 0)]), running=rng.random() < 0.8))
            case['after'] = box.run(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail movie cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
