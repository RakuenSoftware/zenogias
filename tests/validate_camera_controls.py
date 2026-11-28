# SPDX-License-Identifier: AGPL-3.0-only
"""Check camera control/rate conversion against the owner's retail US field overlay."""
import itertools
from pathlib import Path
import struct
import sys

from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_SP

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc, unpack


def main():
    root = Path(__file__).resolve().parents[1]
    with XenogearsDisc(Path(sys.argv[1]) if len(sys.argv) > 1 else root / 'disc1.bin') as disc:
        executable = disc.executable()
        overlay = unpack(disc.file(36))
    base, table = 0x8006faf0, 0x800ae2a0
    functions = {opcode: struct.unpack_from('<I', overlay, table - base + opcode * 4)[0] for opcode in (0x76, 0x77, 0x9b, 0xa1)}
    assert functions == {0x76: 0x80093a68, 0x77: 0x80093a98, 0x9b: 0x8008fd40, 0xa1: 0x8009a670}, 'Requires the original US field overlay.'
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0, 0x200000)
    load, size = struct.unpack_from('<II', executable, 24)
    cpu.mem_write(load & 0x1fffffff, executable[2048:2048 + size])
    cpu.mem_write(base & 0x1fffffff, overlay)
    cpu.mem_write(0xb0078, struct.pack('<I', 0x80150000))
    cpu.mem_write(0xadc00, struct.pack('<I', 0x80140000))
    cpu.mem_write(0xadbf8, struct.pack('<I', 0x80160000))
    controls = 0
    for opcode, flags in itertools.product((0x76, 0x77), range(0, 65536, 257)):
        cpu.mem_write(0xaf9d8, struct.pack('<I', flags))
        cpu.mem_write(0x1500cc, struct.pack('<H', 0x1234))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        cpu.emu_start(functions[opcode], 0x801ff000, count=100000)
        assert cpu.reg_read(UC_MIPS_REG_PC) == 0x801ff000
        assert struct.unpack('<I', cpu.mem_read(0xaf9d8, 4))[0] == (flags & 0x7fff if opcode == 0x76 else flags | 0x8000)
        assert struct.unpack('<H', cpu.mem_read(0x1500cc, 2))[0] == 0x1235
        controls += 1
    rates = 0
    for unsigned, target, eye in itertools.product((False, True), (0, 1, 12, 32767, 65535), (0, 2, 255, 65535)):
        cpu.mem_write(0x160000, b'\0' * 0x100)
        # getVar's sign table is a bit per halfword; 0 means signed, 1 unsigned.
        cpu.mem_write(0x160040, struct.pack('<I', 3 if unsigned else 0))
        cpu.mem_write(0xc3e68, struct.pack('<HH', target, eye))
        cpu.mem_write(0x140000, bytes([0x9b]) + struct.pack('<HH', 0x400, 0x402))
        cpu.mem_write(0x1500cc, b'\0\0')
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        cpu.emu_start(functions[0x9b], 0x801ff000, count=100000)
        assert cpu.reg_read(UC_MIPS_REG_PC) == 0x801ff000
        expected = [value if unsigned or value < 32768 else value - 65536 for value in (target, eye)]
        expected = [1 if value == 0 else value for value in expected]
        assert struct.unpack('<ii', cpu.mem_read(0xaf984, 8)) == tuple(expected)
        assert struct.unpack('<H', cpu.mem_read(0x1500cc, 2))[0] == 5
        rates += 1
    stops = 0
    for mask in range(256):
        cpu.mem_write(0x140000, bytes([0xa1]) + struct.pack('<H', 0x8000 | mask))
        cpu.mem_write(0x1500cc, b'\0\0')
        cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
        cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000)
        cpu.emu_start(functions[0xa1], 0x801ff000, count=100000)
        assert cpu.reg_read(UC_MIPS_REG_PC) == 0x801ff000
        assert cpu.mem_read(0xaf9f5, 1)[0] == mask
        assert struct.unpack('<H', cpu.mem_read(0x1500cc, 2))[0] == 3
        stops += 1
    response_ticks = 0
    for rate, start, goal in itertools.product((1, 2, 12, 255, 65535, -1, -12), (-6553600, -65537, -1, 0, 1, 65537, 6553600), (-6547047, -65537, -1, 0, 1, 65537, 6547047)):
        cpu.mem_write(0xaf9d8, b'\0' * 4)
        cpu.mem_write(0xb21d8, b'\0' * 4)
        cpu.mem_write(0xafa28, b'\0\0')
        cpu.mem_write(0xaf984, struct.pack('<ii', rate, rate))
        cpu.mem_write(0xaf880, struct.pack('<8i',start,start,start,0,start,start,start,0))
        cpu.mem_write(0xaf8b0, struct.pack('<8i',goal,goal,goal,0,goal,goal,goal,0))
        exact = start
        for tick in range(16):
            delta = ((goal - exact + 2**31) % 2**32) - 2**31
            difference = delta >> 16
            distance_square = ((difference * difference + 2**31) % 2**32) - 2**31
            rate_square = ((rate * rate + 2**31) % 2**32) - 2**31
            if exact >> 16 != goal >> 16 and distance_square >= rate_square:
                step = (abs(delta) // abs(rate)) * (-1 if (delta < 0) != (rate < 0) else 1)
                exact = ((exact + step + 2**31) % 2**32) - 2**31
            cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
            cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000)
            cpu.emu_start(0x80072d74, 0x801ff000, count=100000)
            assert cpu.reg_read(UC_MIPS_REG_PC) == 0x801ff000
            assert struct.unpack('<8i', cpu.mem_read(0xaf880, 32)) == (exact,exact,exact,0,exact,exact,exact,0), (rate, start, goal, tick)
            response_ticks += 1
    print(f'RETAIL_CAMERA_CONTROLS_PASS lock_cases={controls} rate_cases={rates} stop_masks={stops} response_ticks={response_ticks} exact_signed_division=1 signed_square_overflow=1 no_target_snap=1')


if __name__ == '__main__':
    main()
