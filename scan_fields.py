# SPDX-License-Identifier: AGPL-3.0-only
from investigate import *
for disc in [1,2]:
 d=Disc(ROOT/f'disc{disc}.bin'); out=ROOT/f'analysis/disc{disc}'; fields=[]
 for f in range(994):
  b=d.field(f)
  if len(b)<0x150:continue
  try:
   raw=unpack(b[u32(b,0x14c):]);text=decode(raw)
   script=unpack(b[u32(b,0x144):])
  except (ValueError,IndexError,struct.error):continue
  fields.append(dict(field=f,fat_index=d.dirs[4]+f*2+182,bundle_sha256=hashlib.sha256(b).hexdigest(),script_sha256=hashlib.sha256(script).hexdigest(),dialog_sha256=hashlib.sha256(raw).hexdigest(),script_size=len(script),dialog_size=len(raw)))
  fd=out/'dialogs';fd.mkdir(exist_ok=True);(fd/f'{f:03d}.txt').write_text(text)
  for word in ['Dminia','Lakan','Kalerlen','Bethlehem','Fall of Solaris','Shevat\'s Move','Waiting Death','Xenogears Wakes']:
   if word.lower() in text.lower():print('HIT',disc,f,word)
 (out/'fields.json').write_text(json.dumps(fields,indent=2))
 # Raw independent file decompression, to find non-field tables
 for i,(sector,n) in enumerate(d.entries):
  if n<=4 or n>2000000 or sector in [0,0xffffff]:continue
  b=d.file(i)
  try:raw=unpack(b)
  except (ValueError,IndexError,struct.error):continue
  text=decode(raw)
  for word in ['Dminia','Lakan','Kalerlen','Bethlehem','Fall of Solaris','Shevat\'s Move','Waiting Death','Xenogears Wakes']:
   if word.lower() in text.lower() or word.encode() in raw:
    print('FILE HIT',disc,i,word);(out/f'unpacked_{i:04d}.bin').write_bytes(raw);(out/f'unpacked_{i:04d}.txt').write_text(text)
 print('parsed fields',disc,len(fields))
