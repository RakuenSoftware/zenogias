# SPDX-License-Identifier: AGPL-3.0-only
"""hdis.py <code>...: disassembly of a field handler up to its last return (fe xx = 1xx)."""
import sys
exec(open('fdis.py').read())
for a in sys.argv[1:]:
    x = int(a, 16); h = word(0x800ae6a0 + (x & 0xff) * 4) if x >= 0x100 else handlers[x]
    print('=====', a, hex(h))
    seenjr = False
    for i in md.disasm(blob(h, 400 * 4), h):
        if seenjr and i.mnemonic == 'addiu' and i.op_str.startswith('$sp, $sp, -'): break
        if i.mnemonic == 'jr' and i.op_str == '$ra': seenjr = True
        if i.mnemonic != 'nop': print(f'{i.address:08x} {i.mnemonic} {i.op_str}')
