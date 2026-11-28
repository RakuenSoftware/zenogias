# SPDX-License-Identifier: AGPL-3.0-only
"""Execute both owned US battle-return routines and check canonical Gear cleanup."""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_SP
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc, unpack


def main():
    with XenogearsDisc(sys.argv[1]) as disc:
        executable=disc.executable()
        battle = unpack(disc.file(disc.dirs[1] + 14))
        result = disc.file(disc.dirs[16] + 2)
    assert hashlib.sha256(battle).hexdigest() == '1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    assert hashlib.sha256(result + bytes(26624 - len(result))).hexdigest() == 'c0ae90d4db9f81edfe4b856ac234308614c12dd3a9dd7212be92cb4c5b9d14e8'
    cases = []
    offsets = (0x7c, 0x7e, 0x80, 0x82, 0x84, 0x86)
    for victory in (False, True):
        for index in range(128):
            gear = (0, 6, 8, 16)[index % 4]
            maximum, max_fuel = 1801 + index, 1200
            hp = (0, maximum - 1, maximum, maximum + 100)[index % 4]
            fuel = (0, max_fuel - 1, max_fuel, max_fuel + 200)[index // 4 % 4]
            conditions = [((index + lane) * 37) & 0x3fff for lane in range(6)]
            live_conditions = [(0, 0x8000, 0x4000, 0xc000)[index // 16 % 4], *[0xf000 + lane for lane in range(5)]]
            cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
            cpu.mem_map(0, 0x200000)
            load,size=struct.unpack_from("<2I",executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size])
            if victory:
                cpu.mem_write(0x1de000, result)
                cpu.mem_write(0x1e44c4, struct.pack('<2I', 0x80100000, 0x80110000))
                kernel, entities, entry = 0x100000, 0x110000, 0x801e2888
            else:
                cpu.mem_write(0x6faf0, battle)
                kernel, entities, entry = 0x6d634, 0xccce8, 0x8009be0c
            cpu.mem_write(0xd2d24, bytes((0, 255 if victory else 127, 255 if victory else 127)))
            persistent = bytearray(0xa4)
            struct.pack_into('<4H', persistent, 0x4c, 123, 127, 20, 22)
            cpu.mem_write(kernel + 0x26c, bytes(persistent))
            own = bytearray(0xa4)
            struct.pack_into('<2I', own, 0x60, 777, maximum)
            struct.pack_into('<H', own, 0x38, 333)
            struct.pack_into('<H', own, 0x3a, max_fuel)
            for offset, value in zip(offsets, conditions):
                struct.pack_into('<H', own, offset, value)
            cpu.mem_write(kernel + 0x978 + gear * 0xa4, bytes(own))
            live = bytearray(0x170)
            struct.pack_into('<4H', live, 0x4c, 123, 127, 20, 22)
            live[0x56], live[0xa0] = 0, gear
            struct.pack_into('<2I', live, 0xa4 + 0x60, hp, maximum)
            struct.pack_into('<H', live, 0xa4 + 0x38, fuel)
            for offset, value in zip(offsets, live_conditions):
                struct.pack_into('<H', live, 0xa4 + offset, value)
            cpu.mem_write(entities, bytes(live))
            cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
            cpu.reg_write(UC_MIPS_REG_RA, 0x801ff000)
            cpu.emu_start(entry, 0x801ff000, count=10000)
            assert cpu.reg_read(UC_MIPS_REG_PC) == 0x801ff000,(victory,index,hex(cpu.reg_read(UC_MIPS_REG_PC)))
            returned = bytes(cpu.mem_read(kernel + 0x978 + gear * 0xa4, 0xa4))
            cases.append(dict(victory=victory, gear=gear, mounted=bool(index & 1), hp=hp,
                max_hp=maximum, fuel=fuel, max_fuel=max_fuel, conditions=conditions,
                live_conditions=live_conditions, expected_hp=struct.unpack_from('<I', returned, 0x60)[0],
                expected_fuel=struct.unpack_from('<H', returned, 0x38)[0],
                expected_conditions=[struct.unpack_from('<H', returned, offset)[0] for offset in offsets]))
    with tempfile.TemporaryDirectory(prefix='xeno-gear-return-') as temporary:
        fixture = Path(temporary) / 'result-gear-return.json'
        fixture.write_text(json.dumps(dict(gear_returns=cases)))
        subprocess.run(['dotnet', 'run', '--project', 'tests/domain/XenoDomainContracts.csproj', '--', str(fixture)], check=True)
    print(f'XENO_GEAR_RETURN_SOURCE_PASS cases={len(cases)} original_handlers=2 native_calls_stubbed=0')


if __name__ == '__main__':
    main()
