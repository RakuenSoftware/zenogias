# SPDX-License-Identifier: AGPL-3.0-only
"""pcs.py <code> [address]: PC updates (+0xcc writes with the add before them) and operand reads of a handler or routine."""
import sys
exec(open('fdis.py').read())
x = int(sys.argv[1], 16)
h = int(sys.argv[2], 16) if len(sys.argv) > 2 else (word(0x800ae6a0 + (x & 0xff) * 4) if x >= 0x100 else handlers[x])
ins = list(md.disasm(blob(h, 500 * 4), h)); seenjr = False; out = []
for k, i in enumerate(ins):
    if seenjr and i.mnemonic == 'addiu' and i.op_str.startswith('$sp, $sp, -'): break
    if i.mnemonic == 'jr' and i.op_str == '$ra': seenjr = True
    text = f'{i.mnemonic} {i.op_str}'
    if 'sh' == i.mnemonic and '0xcc(' in i.op_str or (i.mnemonic == 'addiu' and i.op_str.split(', ')[0] == i.op_str.split(', ')[1]) and not i.op_str.startswith('$sp') or i.mnemonic == 'jal' or (i.mnemonic == 'ori' and '$a0, $zero' in i.op_str) or i.mnemonic == 'lbu':
        print(f'{i.address:08x} {text}')
