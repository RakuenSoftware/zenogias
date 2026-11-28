# SPDX-License-Identifier: AGPL-3.0-only
"""Conservative static field disassembly using Noah's opcode metadata.
Follows all actor entrypoints and branch/call targets; unknowns stop that path.
"""
from investigate import *
src=(ROOT/'Noah/NoahLib/field/fieldDebugger/atelOpcodes.cpp').read_text()
tables=[{},{}]
for m in re.finditer(r'(m_opcode|m_extendedOpcode)\[(0x[0-9a-fA-F]+)\](.*?);',src,re.S):
 t,op,body=m.groups();args=[];size=1
 for a in re.finditer(r'\.addArgument(\w+)\((.*?)\)|\.addSignControlByte\(\)',body):
  kind=a.group(1) or 'Control'; width=1 if kind in ['Byte','Character','PC','TriggerIndex','Control'] else 2
  args.append((kind,size,width));size+=width
 name=re.search(r'\.setName\("([^"]+)"\)',body)
 tables[t=='m_extendedOpcode'][int(op,16)]=dict(name=name[1] if name else op,size=size,args=args,stop='setOpcodeBreakExecutionFlow' in body)
def trace(raw):
 n=u32(raw,0x80);base=0x84+64*n;code=raw[base:];roots=set(struct.unpack_from('<'+str(n*32)+'H',raw,0x84));queue=list(roots);seen={};unknown=[]
 while queue:
  pc=queue.pop()
  while pc not in seen and 0<=pc<len(code):
   start=pc;op=code[pc];ext=op==254;cur=pc+int(ext)
   if cur>=len(code):break
   op=code[cur];info=tables[ext].get(op)
   if not ext and op==2:
    size=8;info=dict(name='IF',args=[('JumpLocation',6,2)],stop=False)
   elif not ext and op==0x10:
    size=9 if code[cur+1]==0 else 2 if code[cur+1]==1 else 0;info=dict(name='DYNAMIC_10',args=[],stop=False)
   elif not ext and op==0x57:
    mode=code[cur+1]&3;size=11 if mode in [0,1] else 2 if mode==3 else 0;info=dict(name='DYNAMIC_57',args=[],stop=False)
   elif info:size=info['size']
   else:size=0
   if not size or cur+size>len(code):unknown.append((start,hex(op)));break
   vals=[]
   for kind,off,width in info['args']:
    val=int.from_bytes(code[cur+off:cur+off+width],'little');vals.append((kind,val))
    if kind in ['JumpLocation','FunctionEntryPoint']:queue.append(val)
   seen[start]=dict(pc=start,opcode=('fe' if ext else '')+f'{op:02x}',name=info['name'],args=vals,bytes=code[start:cur+size].hex())
   pc=cur+size
   if info['stop'] or (not ext and op==1):break
 return dict(actors=n,code_size=len(code),roots=sorted(roots),instructions=[seen[x] for x in sorted(seen)],unknown=unknown)
if __name__=='__main__':
 d=Disc(ROOT/'disc2.bin')
 for field in [0,722]+list(range(670,684)):
  raw=unpack(d.field(field)[u32(d.field(field),0x144):]);r=trace(raw)
  path=ROOT/f'analysis/disc2/field_{field:03d}';path.mkdir(exist_ok=True)
  (path/'trace.json').write_text(json.dumps(r,indent=2))
  print(field,'actors',r['actors'],'instructions',len(r['instructions']),'unknown',r['unknown'])
  for i in r['instructions']:
   if i['opcode'] in ['16','ba','fe18','fe53','fe54','fc','03']:
    print(' ',i)
