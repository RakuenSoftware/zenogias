# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle: run every field-script opcode handler of the field overlay in a MIPS sandbox and record
how far it moves the script PC (script entity +0xcc).

Layout used (all from the overlay): opcode table 800ae2a0, fe sub-table 800ae6a0 (dispatch 800869b8),
current script entity 800b0078, current field entity 800b06b8, actor id 800afd1c, script code base
800adc00, script file 800adbf8, actor count 800adbfc, actor array 800afb10 (stride 0x5c, +0x4c script entity),
variable bank 800c3a68.

For each opcode several operand fills are tried; the observed PC deltas are reported. A handler that
sets the PC from an operand shows a large delta (the fill value); a waiting handler shows 0.
"""
import json, random, struct, sys
import os; ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../..')); sys.path.insert(0, ROOT)
from unicorn import Uc, UcError, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED, UC_HOOK_INTR
from unicorn.mips_const import *
from oracle.xenogears_disc import XenogearsDisc, unpack

BASE = 0x8006faf0
RETURN = 0x80001000
SCRIPT_FILE, ACTORS, ENTITIES = 0x80180000, 0x80190000, 0x801a0000
START_PC = 0x200
ACTOR_COUNT = 8

with XenogearsDisc(os.environ.get('XENO_DISC1','/home/virant/dev/wol/xeno/disc1.bin')) as disc:
    overlay = unpack(disc.file(36)); exe = disc.executable()
load, size = struct.unpack_from('<II', exe, 24)


def build():
    cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0, 0x200000)
    cpu.mem_map(0x1f800000, 0x10000)  # scratchpad and I/O
    cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size])
    cpu.mem_write(BASE & 0x1fffffff, overlay)
    cpu.mem_write(RETURN & 0x1fffffff, struct.pack('<2I', 0, 0))
    for bios in (0xa0, 0xb0, 0xc0): cpu.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
    return cpu


def w32(cpu, a, v): cpu.mem_write(a & 0x1fffffff, struct.pack('<I', v & 0xffffffff))
def r16(cpu, a): return struct.unpack('<H', cpu.mem_read(a & 0x1fffffff, 2))[0]
def r32(cpu, a): return struct.unpack('<I', cpu.mem_read(a & 0x1fffffff, 4))[0]


def table(address, count):
    return [struct.unpack_from('<I', overlay, address - BASE + i * 4)[0] for i in range(count)]


MAIN, EXT = table(0x800ae2a0, 256), table(0x800ae6a0, 0xe3)


class Prober:
    def __init__(self):
        self.cpu = build()
        self.snapshot = bytes(self.cpu.mem_read(0, 0x200000))

    def run(self, code, flags_seed):
        cpu = self.cpu
        cpu.mem_write(0, self.snapshot)
        rng = random.Random(flags_seed)
        # script file: signedness bitmap, actor count, entry tables, code
        header = bytearray(0x84 + 64 * ACTOR_COUNT)
        struct.pack_into('<I', header, 0x80, ACTOR_COUNT)
        for actor in range(ACTOR_COUNT):
            for slot in range(32): struct.pack_into('<H', header, 0x84 + actor * 64 + slot * 2, 0x40 + slot)
        cpu.mem_write(SCRIPT_FILE & 0x1fffffff, bytes(header))
        code_base = SCRIPT_FILE + len(header)
        body = bytearray(0x1000); body[START_PC:START_PC + len(code)] = code
        cpu.mem_write(code_base & 0x1fffffff, bytes(body))
        w32(cpu, 0x800adbf8, SCRIPT_FILE); w32(cpu, 0x800adc00, code_base); w32(cpu, 0x800adbfc, ACTOR_COUNT)
        w32(cpu, 0x800afb10, ACTORS); w32(cpu, 0x800afb0c, ACTOR_COUNT)
        for actor in range(ACTOR_COUNT):
            entity = ENTITIES + actor * 0x200
            w32(cpu, ACTORS + actor * 0x5c + 0x4c, entity)
            cpu.mem_write((entity + 0xcc) & 0x1fffffff, struct.pack('<H', START_PC))
        w32(cpu, 0x800b0078, ENTITIES); w32(cpu, 0x800b06b8, ACTORS); w32(cpu, 0x800afd1c, 0)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        steps = [0]
        def count(uc, address, size, data):
            steps[0] += 1
        hook = cpu.hook_add(UC_HOOK_CODE, count)
        mapped = []
        def unmapped(uc, access, address, size, value, data):
            page = address & ~0xfff
            try: uc.mem_map(page, 0x1000); mapped.append(page); return True
            except UcError: return False
        trap = [None]
        def interrupt(uc, number, data):
            trap[0] = uc.reg_read(UC_MIPS_REG_PC); uc.emu_stop()
        hooks = [hook, cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped), cpu.hook_add(UC_HOOK_INTR, interrupt)]
        error = None
        address = MAIN[code[0]]
        for attempt in range(64):
            trap[0] = None
            try:
                cpu.emu_start(address, RETURN, count=max(1, 200000 - steps[0]))
            except UcError as failure:
                error = str(failure); break
            if trap[0] is None: break
            address = trap[0] + 4; error = f'trap at {trap[0]:08x}'
        for h in hooks: cpu.hook_del(h)
        for page in mapped: cpu.mem_unmap(page, 0x1000)
        pc = r16(cpu, ENTITIES + 0xcc)
        returned = cpu.reg_read(UC_MIPS_REG_PC) == RETURN
        return dict(delta=pc - START_PC, returned=returned, error=error, steps=steps[0])


def fills(seed):
    rng = random.Random(seed)
    yield 'zero', bytes(40)
    yield 'imm', bytes([0x00, 0x80] * 20)
    yield 'ff', bytes([0xff] * 40)
    for k in range(5): yield f'rand{k}', bytes(rng.randrange(256) for _ in range(40))


def probe(prefix):
    prober = Prober(); results = {}
    for name, fill in fills(1):
        code = prefix + fill
        results[name] = prober.run(code, 0)
    return results


def main():
    out = {}
    for op in range(256):
        if op == 0xfe: continue
        out[f'{op:02x}'] = dict(handler=f'{MAIN[op]:08x}', runs=probe(bytes([op])))
        print(f'{op:02x}', {k: v['delta'] if v['returned'] else f"x{v['delta']}" for k, v in out[f'{op:02x}']['runs'].items()}, flush=True)
    for op in range(0xe3):
        out[f'fe{op:02x}'] = dict(handler=f'{EXT[op]:08x}', runs=probe(bytes([0xfe, op])))
        print(f'fe{op:02x}', {k: v['delta'] if v['returned'] else f"x{v['delta']}" for k, v in out[f'fe{op:02x}']['runs'].items()}, flush=True)
    json.dump(out, open('probe_lengths.json', 'w'), indent=1)


if __name__ == "__main__" and "probe_state" not in sys.argv[0]:
    main()
