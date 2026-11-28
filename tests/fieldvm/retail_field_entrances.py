# SPDX-License-Identifier: AGPL-3.0-only
"""Original 8009fa54 entrance decoding, including source rows beyond the declared entrance list.

Only placement (8009e574) and variable reads (800a3018) are supplied by this function-level harness.
The decoder, source-word reads, raw layer write, camera and facing code execute from the retail overlay.
Actual complete612 startup/OFF/redirect is a separate whole-field receipt, not claimed by this harness.

usage: retail_field_entrances.py disc1.bin rows.json
"""
import json
import struct
import sys
from pathlib import Path

from retail_mover_cases import MoverSandbox, ENTITIES, s32
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_V0

image, output = sys.argv[1:3]
box = MoverSandbox(image)
buffer = 0x80180000
variables = {6: 1, 8: 0}
placement = []


def supplied(cpu, address, size, user):
    if address == 0x8009e574:
        placement.append((s32(cpu.reg_read(UC_MIPS_REG_A0)), s32(cpu.reg_read(UC_MIPS_REG_A1)), struct.unpack('<h', box.r(ENTITIES + 0x10, 2))[0]))
    else:
        cpu.reg_write(UC_MIPS_REG_V0, variables[cpu.reg_read(UC_MIPS_REG_A0)])
    cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))


for address in (0x8009e574, 0x800a3018):
    box.cpu.hook_add(UC_HOOK_CODE, supplied, begin=address, end=address)
box.w(0x800b0078, struct.pack('<I', ENTITIES))
rows = []
with XenogearsDisc(image) as disc:
    for field, entries in ((612, (0, 1, 2, 5, -1)), (105, (0, 1))):
        archive = disc.field(field)
        script = unpack(archive[struct.unpack_from('<I', archive, 0x144)[0]:])
        code = 0x84 + 64 * struct.unpack_from('<I', script, 0x80)[0]
        box.w(buffer, script)
        box.w(0x800adc00, struct.pack('<I', buffer + code))
        for entry in entries:
            placement.clear()
            box.call(0x8009fa54, entry)
            x, z, layer = placement[-1]
            row = dict(field=field, entry=entry, x=x, z=z, layer=layer,
                       heading=struct.unpack('<H', box.r(0x800af9e6, 2))[0],
                       facing=struct.unpack('<H', box.r(ENTITIES + 0x106, 2))[0],
                       get6=variables[6], get8=variables[8], declared=(struct.unpack_from('<H', script, 0x84)[0] - 1) // 7)
            rows.append(row)
Path(output).write_text(json.dumps(rows, indent=2) + '\n')
print('RETAIL_FIELD_ENTRANCES_PASS rows=%d raw_hidden_layer=%d' % (len(rows), rows[3]['layer']))
