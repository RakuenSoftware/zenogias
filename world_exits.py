# SPDX-License-Identifier: AGPL-3.0-only
from investigate import *
rows=[]
for disc in [1,2]:
 d=Disc(ROOT/f'disc{disc}.bin')
 files=sorted((ROOT/f'analysis/disc{disc}').glob('unpacked_*.bin'))
 for f in files:
  b=f.read_bytes();base=u32(b,4);p=base+u32(b,base+4)
  namebase=u32(b,0x1c)
  def label(idx):
   if idx<0:return ''
   try:
    off=struct.unpack_from('<H',b,namebase+4+idx*2)[0]
    return decode(b[namebase+off:]).split('\0')[0]
   except: return '?'
  for group in range(4):
   start=base+u32(b,p+group*4)
   for j in range(500):
    loc=start+16*j;r=struct.unpack_from('<8h',b,loc)
    if r[4]==-1:break
    row=dict(disc=disc,file=f.name,offset=loc,group=group,x=r[0],y=r[1],width=r[2],height=r[3],destination_field=r[4],parameter=r[5],label_index=r[6],exit_type=r[7],label=label(r[6]))
    rows.append(row)
    if 'Bethlehem' in row['label'] or 650<=r[4]<=683:print(row)
(ROOT/'analysis/world-exits.json').write_text(json.dumps(rows,indent=2))
print('total exits',len(rows))
