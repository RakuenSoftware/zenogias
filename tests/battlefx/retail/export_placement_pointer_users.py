# SPDX-License-Identifier: AGPL-3.0-only
"""Original MIPS Gear result/placement oracle. Pass an output directory; uses existing retail sandbox.
No cards, campaign state, or runtime mutations.
"""
import sys
from pathlib import Path
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
output=Path(sys.argv[1]);output.mkdir(parents=True,exist_ok=True)
from sandbox import OVERLAY,BASE
from capstone import *
m=Cs(CS_ARCH_MIPS,CS_MODE_MIPS32|CS_MODE_LITTLE_ENDIAN);m.skipdata=True
a=list(m.disasm(OVERLAY,BASE));out=[]
for k,i in enumerate(a):
 if i.mnemonic=='addiu' and i.op_str.endswith(', 0x3eb0'):
  # Export through the next function return, bounded to 180 instructions. Pointer provenance is reviewed manually.
  end=k+180
  for j in range(k+1,min(len(a),end)):
   if a[j].mnemonic=='jr' and a[j].op_str=='$ra':end=j+2;break
  out.append('\n'.join(f'{x.address:08x} {x.mnemonic} {x.op_str}'for x in a[k:end]))
(output/'metadata-pointer-users.asm').write_text('\n\n'.join(out)+'\n')
# Store instructions to reserved offsets, grouped by base pointer initializer.
for block in out:
 lines=block.splitlines();hits=[]
 for line in lines:
  if any(' '+s+' ' in line for s in ['sb','sh','sw']):
   operand=line.split(', ',1)[-1]
   try:offset=int(operand.split('(')[0],0)
   except ValueError:continue
   if offset in [12,13,20,21,22,23,24,25]:hits.append(line)
 if hits:print(lines[0]+'\n'+'\n'.join(hits))
