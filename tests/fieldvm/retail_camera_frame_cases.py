"""Retail oracle for the field camera's frame update (FieldCamera.Frame).

Runs the frame update 80073230 of the field overlay in the MIPS sandbox of retail_field_cases.py over generated camera
blocks (800af880..800afa48), the release count 800b21d8 and the mode counters 800adbac / 800adbb0, in script mode
(1) and in modes outside 0..2 (both skip the follow update and reach the common tail 80072d74 + heading mask). The C#
test (`FieldVmTests camera-frame --cases=<file>`) runs FieldCamera.Frame on the same state and compares every
register; the drawn points, goals and the shake offset (engine presentation) are not compared.

usage: retail_camera_frame_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC
sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base

FRAME, COUNTERS = 0x80073230, 0x800adbac


def block(rng):
    data = bytearray.fromhex(base.camera_block(rng))
    struct.pack_into('<h', data, 0xb4, rng.choice([1, 1, 1, 3, -1]))                         # mode 800af934
    struct.pack_into('<H', data, 0xbc, rng.choice([0, 1, 2, 3, rng.randrange(0x10000)]))      # moving 800af93c
    for offset in (0xbe, 0xe0): struct.pack_into('<h', data, offset, rng.choice([0, 1, 2, 30, -1]))
    flags = struct.unpack_from('<I', data, 0x158)[0]
    struct.pack_into('<I', data, 0x158, flags | (0x10 if rng.random() < 0.5 else 0))          # follow flags 800af9d8
    struct.pack_into('<h', data, 0x190, rng.choice([0, 1, 2, 20, -1]))                        # distance ticks 800afa10
    struct.pack_into('<h', data, 0x1a8, rng.choice([0, 1, 1]))                                # shake active 800afa28
    struct.pack_into('<h', data, 0x1aa, rng.choice([0, 1, 5, -1]))                            # shake ticks 800afa2a
    struct.pack_into('<h', data, 0x1ac, rng.choice([0, 1]))                                   # shake ends 800afa2c
    return data.hex()


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 1000
    box = base.Sandbox(image); cpu = box.cpu; rng = random.Random(20261113); cases = []
    for _ in range(count):
        case = dict(camera=block(rng), release=rng.choice([0, 0, 1, 2]), counters=[rng.randrange(8), rng.randrange(0x50)], seed=rng.randrange(1 << 32))
        cpu.mem_write(0, box.snapshot)
        box.w(base.CAMERA, bytes.fromhex(case['camera'])); box.w(base.RELEASE, struct.pack('<I', case['release']))
        box.w(COUNTERS, struct.pack('<2I', *case['counters'])); box.w(0x8005a1fc, struct.pack('<I', case['seed']))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(FRAME, base.RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != base.RETURN: raise RuntimeError('80073230 did not return')
        case['after'] = dict(camera=box.r(base.CAMERA, base.CAMERA_SIZE).hex(), release=struct.unpack('<I', box.r(base.RELEASE, 4))[0],
                             counters=list(struct.unpack('<2I', box.r(COUNTERS, 8))))
        cases.append(case)
    # The follow update's rotation 800726e8 alone (modes 0 and 2 call it first, 80073328): the camera block, the held pad
    # 800afe9c; 800c268c is set so its debug draw call 80284ea4 (outside the loaded code) is skipped.
    for _ in range(count):
        data = bytearray.fromhex(block(rng))
        struct.pack_into('<h', data, 0xb4, rng.choice([0, 2]))
        data[0x174] = rng.choice([0, 0, 0xff, 1 << rng.randrange(8), rng.randrange(256)])                  # avoided sectors 800af9f4
        data[0x175] = rng.choice([0, 0, 0xff, 1 << rng.randrange(8), rng.randrange(256)])                  # stop sectors 800af9f5
        struct.pack_into('<h', data, 0x176, rng.choice([0, 0, 0, 1, 8, 3]))                                # turn frames 800af9f6
        struct.pack_into('<i', data, 0x16c, rng.choice([-0x400000, 0x400000, 0, rng.randrange(-0x1000000, 0x1000000)]))
        struct.pack_into('<i', data, 0x158, struct.unpack_from('<i', data, 0x158)[0] & ~0x8000 if rng.random() < 0.7 else struct.unpack_from('<i', data, 0x158)[0] | 0x8000)
        case = dict(camera=data.hex(), release=0, counters=[0, 0], seed=0, rotate=rng.choice([0, 4, 8, 12, 0, rng.randrange(0x10000)]))
        cpu.mem_write(0, box.snapshot)
        box.w(base.CAMERA, bytes(data)); box.w(0x800afe9c, struct.pack('<H', case['rotate'])); box.w(0x800c268c, struct.pack('<I', 1))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, base.RETURN)
        cpu.emu_start(0x800726e8, base.RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != base.RETURN: raise RuntimeError('800726e8 did not return')
        case['after'] = dict(camera=box.r(base.CAMERA, base.CAMERA_SIZE).hex(), release=0, counters=[0, 0])
        cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail camera frame cases')


if __name__ == '__main__':
    main()
