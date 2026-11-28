# SPDX-License-Identifier: AGPL-3.0-only
"""Check the Battling motion decoder against the retail motion code.

Unicorn runs the program's own motion builder 8008b13c and stepper 8008b730
(disc file 35 unpacked at 8006faf0, beside the kernel executable at 80010000)
on the real motions of the owned disc's Gear files:

* the Gear file is placed in RAM as the loader leaves it and a synthetic node
  array stands in for the skeleton: one 0x9c-byte node per bone, reached the
  way the builder reaches it (root node +4 -> payload +4 -> bone pointers);
* 8008b13c(motion, record, root) binds every constant and track to its node
  word (rotation node+0x44.., translation node+0x2c..) and rewinds. Its two
  kernel calls, the heap-tag setter 800324b8 and malloc 80031bdc, are replaced
  in the emulated RAM by a return and a bump allocator; nothing else is stubbed;
* 8008b730(record, 1, 0) then advances one frame at a time with no blend, and
  after every call all six channel words of every bone are compared with
  `expand_motion(decode_motion(...))`, the data `motions.bin` is written from.
  Every node word starts as a sentinel, so an unwritten channel also fails;
* each motion is then rewound (8008b0d8) and replayed in strides of 2..4
  frames, which exercises the repeat counters across calls.

The stepper must return 1 exactly on the call that reaches the last frame.
Original data stays local; only counts are printed.
"""
import argparse
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import numpy as np
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_LITTLE_ENDIAN, UC_MODE_MIPS32
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_RA, UC_MIPS_REG_SP, UC_MIPS_REG_V0

from oracle.battling import GEAR_COUNT, PROGRAM_BASE, battling_program, expand_motion, gear_container, gear_model_file
from oracle.xenogears_disc import XenogearsDisc, unpack

BUILD, REWIND, STEP = 0x8008b13c, 0x8008b0d8, 0x8008b730
HEAP_TAG, MALLOC = 0x800324b8, 0x80031bdc
PHYSICAL = 0x1fffffff
GEAR_FILE = 0x80100000
ROOT, PAYLOAD, BONES, NODES, RECORD = 0x80140000, 0x80140100, 0x80140200, 0x80141000, 0x80140080
HEAP_CURSOR, HEAP = 0x80150000, 0x80150010
RETURN = 0x8014fff0
NODE_SIZE = 0x9c
SENTINEL = 0x5a5a
# `jr $ra; nop`, and a bump allocator: v0 = *cursor; *cursor += (a0 + 3) & ~3.
RETURN_CODE = struct.pack('<2I', 0x03e00008, 0)
MALLOC_CODE = struct.pack('<8I', 0x3c080000 | HEAP_CURSOR >> 16, 0x8d020000 | HEAP_CURSOR & 0xffff, 0x24840003, 0x00042082, 0x00042080, 0x00444821,
                          0x03e00008, 0xad090000 | HEAP_CURSOR & 0xffff)


class Machine:
    def __init__(self, disc):
        executable = disc.executable()
        program = battling_program(disc)
        self.uc = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        self.uc.mem_map(0, 0x200000)  # KSEG0 addresses reach physical RAM.
        self.write(struct.unpack_from('<I', executable, 24)[0], executable[2048:])
        self.write(PROGRAM_BASE, program)
        self.write(HEAP_TAG, RETURN_CODE)
        self.write(MALLOC, MALLOC_CODE)
        self.instructions = 0

    def write(self, address, data):
        self.uc.mem_write(address & PHYSICAL, bytes(data))

    def read(self, address, size):
        return bytes(self.uc.mem_read(address & PHYSICAL, size))

    def call(self, address, a0=0, a1=0, a2=0):
        self.uc.reg_write(UC_MIPS_REG_SP, 0x801ff000)
        self.uc.reg_write(UC_MIPS_REG_RA, RETURN)
        for register, value in ((UC_MIPS_REG_A0, a0), (UC_MIPS_REG_A1, a1), (UC_MIPS_REG_A2, a2)):
            self.uc.reg_write(register, value)
        self.uc.emu_start(address, RETURN, count=4000000)
        return self.uc.reg_read(UC_MIPS_REG_V0)

    def load_gear(self, data, bones):
        self.write(GEAR_FILE, data)
        # Root node +4 -> payload; payload +4 -> bone node pointers (8008b15c..8008b164).
        self.write(ROOT, bytes(NODE_SIZE))
        self.write(ROOT + 4, struct.pack('<I', PAYLOAD))
        self.write(PAYLOAD, struct.pack('<2I', bones, BONES))
        self.write(BONES, struct.pack(f'<{bones}I', *[NODES + bone * NODE_SIZE for bone in range(bones)]))

    def reset_nodes(self, bones):
        self.write(NODES, struct.pack('<H', SENTINEL) * (bones * NODE_SIZE // 2))

    def channels(self, bones):
        """Rotation (node+0x44..) and translation (node+0x2c..) words of every bone."""
        raw = np.frombuffer(self.read(NODES, bones * NODE_SIZE), dtype='<i2').reshape(bones, NODE_SIZE // 2)
        return np.concatenate([raw[:, 0x44 // 2:0x44 // 2 + 3], raw[:, 0x2c // 2:0x2c // 2 + 3]], axis=1)


def check_motion(machine, bones, offset, motion, stride):
    """Play one motion in strides of `stride` frames; returns the number of compared poses."""
    expected = np.frombuffer(expand_motion(bones, motion), dtype='<i2').reshape(motion['frames'], bones, 6)
    if stride == 1:
        machine.reset_nodes(bones)
        machine.write(HEAP_CURSOR, struct.pack('<I', HEAP))
        machine.write(RECORD, bytes(0x14))
        machine.call(BUILD, GEAR_FILE + offset, RECORD, ROOT)
    else:
        machine.call(REWIND, RECORD)
    frame = poses = 0
    while frame < motion['frames']:
        frame = min(motion['frames'], frame + stride)
        finished = machine.call(STEP, RECORD, stride, 0)
        actual = machine.channels(bones)
        if not np.array_equal(actual, expected[frame - 1]):
            bone, channel = np.argwhere(actual != expected[frame - 1])[0]
            raise AssertionError(f'motion {offset:#x} frame {frame - 1} bone {bone} channel {channel}: retail {actual[bone, channel]} decoder {expected[frame - 1][bone, channel]}')
        assert finished == (1 if frame == motion['frames'] else 0), f'motion {offset:#x}: stepper returned {finished} at frame {frame}'
        poses += 1
    return poses


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--gears', type=int, nargs='*', default=list(range(GEAR_COUNT)), help='Gear ids to check (default: all 49)')
    args = parser.parse_args()
    motions = frames = channels = replays = 0
    with XenogearsDisc(args.disc) as disc:
        machine = Machine(disc)
        for gear in args.gears:
            data = unpack(gear_model_file(disc, gear))
            container = gear_container(data)
            bones = len(container['bones'])
            machine.load_gear(data, bones)
            offsets = struct.unpack_from('<48I', data, struct.unpack_from('<I', data, 8)[0] + 4)
            for number, offset in enumerate(sorted(set(offsets))):
                motion = container['motions'][offsets.index(offset)]
                poses = check_motion(machine, bones, offset, motion, 1)
                assert poses == motion['frames']
                replays += check_motion(machine, bones, offset, motion, 2 + number % 3)
                motions += 1
                frames += poses
                channels += poses * bones * 6
    print(f'XENO_BATTLING_MOTION_OK gears={len(args.gears)} motions={motions} frames={frames} channel_values={channels} stride_replays={replays} '
          f'builder=8008b13c stepper=8008b730 mismatches=0')


if __name__ == '__main__':
    main()
