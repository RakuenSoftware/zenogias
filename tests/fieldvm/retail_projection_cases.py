# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field camera's view matrix and the one screen projection: runs the look-at 80073750, the chain
80072150 (roll, world rotation, offset, scale -> 800afa64), the actor matrix 80072254 and 8007f814 (CompMatrix + RTPS)
over generated camera and actor words, with every COP2 instruction of the executable and the overlay run by a full
geometry coprocessor model (psx_gte_model.FullGte). The C# test (`FieldVmTests projection`) compares
FieldCamera.ViewMatrix, FieldProjection.ActorMatrix and FieldProjection.ActorPoint with the results.

Inputs: eye, target (16.16, the look-at's arguments), up 800af8a0, roll 800af9d0, world angles 800afa54, offset
800afa5c, scale 800afac4, actor rotation (field entity +0x50) and position (+0x20), script entity scale +0xf4..+0xf8,
the lift and H. OFX/OFY are 160/112 (16.16).

usage: retail_projection_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_0, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP, UC_MIPS_REG_RA

sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox, BASE, ACTORS, ENTITIES, RETURN
from psx_gte_model import FullGte

EYE, TARGET, OUT = 0x80173000, 0x80173010, 0x80173020


class GteSandbox(Sandbox):
    def __init__(self, image):
        super().__init__(image)
        self.gte = FullGte()
        exe_load = 0x80010000
        for begin, end in ((exe_load, 0x80060000), (BASE, BASE + 0x40000)):
            data = self.r(begin, end - begin)
            for offset in range(0, len(data), 4):
                word = struct.unpack_from('<I', data, offset)[0]
                address = begin + offset
                if word >> 26 in (0x12, 0x32, 0x3a) and address not in self.words:
                    if word >> 26 == 0x12 and not (word & 1 << 25) and (word >> 21 & 31) not in (0, 2, 4, 6): continue
                    self.words[address] = word
                    self.cpu.hook_add(UC_HOOK_CODE, self.coprocessor, begin=address, end=address)
        self.snapshot = bytes(self.cpu.mem_read(0, 0x200000))

    def coprocessor(self, cpu, address, size, user):
        word, gte = self.words[address], self.gte
        operation, target, register = word >> 26, UC_MIPS_REG_0 + (word >> 16 & 31), word >> 11 & 31
        if operation == 0x12:
            kind = word >> 21 & 31
            if word & 1 << 25: gte.command(word)
            elif kind == 0: cpu.reg_write(target, gte.read_data(register))
            elif kind == 2: cpu.reg_write(target, gte.read_control(register))
            elif kind == 4: gte.write_data(register, cpu.reg_read(target))
            elif kind == 6: gte.write_control(register, cpu.reg_read(target))
        else:
            memory = (cpu.reg_read(UC_MIPS_REG_0 + (word >> 21 & 31)) + ((word & 0xffff) ^ 0x8000) - 0x8000) & 0x1fffffff
            if operation == 0x32: gte.write_data(word >> 16 & 31, struct.unpack('<I', cpu.mem_read(memory, 4))[0])
            else: cpu.mem_write(memory, struct.pack('<I', gte.read_data(word >> 16 & 31) & 0xffffffff))
        cpu.reg_write(UC_MIPS_REG_PC, address + 4)


def call(box, address, *arguments):
    cpu = box.cpu
    for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), arguments): cpu.reg_write(register, value & 0xffffffff)
    cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
    cpu.emu_start(address, RETURN, count=400000)
    if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{address:08x} did not return')


def matrix(box, address):
    rotation = list(struct.unpack('<9h', box.r(address, 18))); translation = list(struct.unpack('<3i', box.r(address + 20, 12)))
    return rotation + translation


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 2000
    box = GteSandbox(image); rng = random.Random(20261114); cases = []
    def fixed(span): return (rng.randrange(-span, span) << 16) | rng.randrange(0x10000)
    for _ in range(count):
        box.cpu.mem_write(0, box.snapshot); box.gte = FullGte()
        box.gte.ofx, box.gte.ofy = 160 << 16, 112 << 16
        span = rng.choice([200, 2000, 8000, 20000])
        eye = [fixed(span) for _ in range(3)]; target = [e + (rng.randrange(-3000, 3000) << 16) + rng.randrange(0x10000) for e in eye]
        up = rng.choice([[0, 0x1000 << 16, 0], [0, 0x1000 << 16, 0], [fixed(4096) for _ in range(3)]])
        roll = rng.choice([[0, 0, 0], [0, 0, 0], [rng.randrange(-0x8000, 0x8000) for _ in range(3)]])
        world = rng.choice([[0, 0, 0], [0, 0, 0], [rng.randrange(-0x8000, 0x8000) for _ in range(3)]])
        offset = rng.choice([[0, 0, 0], [rng.randrange(-0x8000, 0x8000) for _ in range(3)]])
        scale = rng.choice([0x3000, 0x3000, 0x1000, rng.randrange(0x10000)])
        angles = [rng.choice([0, rng.randrange(0x10000)]) for _ in range(3)]
        scales = rng.choice([[0x1000] * 3, [rng.randrange(0x4000) for _ in range(3)]])
        position = [rng.choice([rng.randrange(-span, span), rng.randrange(-0x8000, 0x8000)]) for _ in range(3)]
        lift, h = rng.choice([-0x40, 0, -0x80]), rng.choice([0x100, 0x180, 0x200, rng.randrange(1, 0x400)])
        box.gte.h = h
        box.w(EYE, struct.pack('<3i', *eye)); box.w(TARGET, struct.pack('<3i', *target)); box.w(0x800af8a0, struct.pack('<3i', *up))
        box.w(0x800af9d0, struct.pack('<3h', *roll)); box.w(0x800afa54, struct.pack('<3h', *world)); box.w(0x800afa5c, struct.pack('<3h', *offset))
        box.w(0x800afac4, struct.pack('<i', scale))
        call(box, 0x80073750, 0x800af990, EYE, TARGET, 0x800af8a0)
        look = matrix(box, 0x800af990)
        call(box, 0x80072150)
        view = matrix(box, 0x800afa64)
        box.w(0x800afb10, struct.pack('<I', ACTORS)); box.w(ACTORS + 0x4c, struct.pack('<I', ENTITIES))
        box.w(ACTORS + 0x50, struct.pack('<3H', *angles)); box.w(ENTITIES + 0xf4, struct.pack('<3h', *[s16 for s16 in scales]))
        call(box, 0x80072254, 0)
        box.w(ACTORS + 0x20, struct.pack('<3i', *position))
        model = matrix(box, ACTORS + 0xc)
        call(box, 0x8007f814, 0, OUT, OUT + 4, lift & 0xffffffff)
        point = list(struct.unpack('<2i', box.r(OUT, 8)))
        cases.append(dict(eye=eye, target=target, up=up, roll=roll, world=world, offset=offset, scale=scale, angles=angles, scales=scales,
                          position=position, lift=lift, h=h, look=look, view=view, model=model, point=point))
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail projection cases')


if __name__ == '__main__':
    main()
