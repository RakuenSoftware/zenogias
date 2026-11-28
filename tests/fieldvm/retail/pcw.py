# SPDX-License-Identifier: AGPL-3.0-only
import os
import sys
exec(open('fdis.py').read())
def show(a,n=200):
    ins=list(md.disasm(blob(a,n*4),a)); seenjr=False
    for k,i in enumerate(ins):
        if seenjr and i.mnemonic=='addiu' and i.op_str.startswith('$sp, $sp, -'):break
        if i.mnemonic=='jr' and i.op_str=='$ra':seenjr=True
        if '0xcc(' in i.op_str or (i.mnemonic in('addiu',) and '$v0, $v0' in i.op_str) or i.mnemonic in ('lbu','jal','beq','bne','beqz','bnez','j','jr') or 'ori $a0, $zero' in f'{i.mnemonic} {i.op_str}':
            print(f'{i.address:08x} {i.mnemonic} {i.op_str}')
for a in sys.argv[1:]:
    x=int(a,16); h=word(0x800ae6a0+(x&0xff)*4) if x>=0x100 else handlers[x]
    print('=====',a,hex(h)); show(h)
