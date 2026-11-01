#!/usr/bin/env python3
"""Read-only Xenogears raw-disc inventory. Offsets follow Noah's US loader.
FAT indices are zero-based table entries, including directory markers.
"""
import sys, pathlib, struct, hashlib, json, re
ROOT=pathlib.Path(__file__).resolve().parent
u32=lambda b,o:struct.unpack_from('<I',b,o)[0]
def unpack(b):
 n=u32(b,0)
 b=b+bytes(32)
 if n>16000000: raise ValueError('implausible output size')
 out=bytearray(); p=4
 while len(out)<n:
  flags=b[p];p+=1
  for bit in range(8):
   if flags&(1<<bit):
    lo,hi=b[p:p+2];p+=2; off=lo+((hi&15)<<8); length=(hi>>4)+3
    if off==0 or off>len(out):raise ValueError('invalid backreference')
    for _ in range(length):out.append(out[-off])
   else:out.append(b[p]);p+=1
   if len(out)>=n:break
 return bytes(out[:n])
def decode(b):
 chars={0:'\0',1:'\n',2:'<END>\n',16:' ',17:'+',18:',',19:'-',20:'.',21:'/',58:'[',59:']',60:'=',87:'!',88:'"',89:'#',90:'%',91:'&',92:"'",93:'(',94:')',95:':',96:'?'}
 out='';p=0
 while p<len(b):
  c=b[p];p+=1
  if 22<=c<=31:out+=chr(c-22+48)
  elif 32<=c<=57:out+=chr(c-32+65)
  elif 61<=c<=86:out+=chr(c-61+97)
  elif c==15:
   if p<len(b):
    sub=b[p];p+=1;out+=f'<CTRL:{sub:02x}>'
    if sub==5 and p<len(b):out+=f'<NAME:{b[p]}>';p+=1
  else:out+=chars.get(c,f'<{c:02x}>')
 return out
class Disc:
 def __init__(self,path):
  self.f=open(path,'rb')
  self.path=path
  t=self.read(24,32768)
  self.entries=[(int.from_bytes(t[i:i+3],'little'),struct.unpack_from('<i',t,i+3)[0]) for i in range(0,len(t)-6,7)]
  self.dirs=struct.unpack('<61h',self.read(40,122))
 def read(self,s,n):
  out=bytearray()
  while n>0:
   self.f.seek(s*2352+24);out+=self.f.read(min(n,2048));n-=2048;s+=1
  return bytes(out)
 def file(self,i):
  s,n=self.entries[i]
  if n<0 or s in (0,0xffffff):return b''
  return self.read(s,n)
 def field(self,i):return self.file(self.dirs[4]+i*2+182)
def run(disc):
 d=Disc(ROOT/f'disc{disc}.bin'); dest=ROOT/f'analysis/disc{disc}';dest.mkdir(parents=True,exist_ok=True)
 print('disc',disc,'identifier',d.read(23,32),'directories',d.dirs)
 manifest=[]
 for i,(s,n) in enumerate(d.entries):
  if s==0xffffff:break
  b=d.file(i)
  manifest.append(dict(fat_index=i,sector=s,size=n,sha256=hashlib.sha256(b).hexdigest() if b else None))
  if b:
   for word in (b'Dminia',b'Lakan',b'Kalerlen',b'Bethlehem',b'Fall of Solaris'):
    # ASCII and game-encoded text
    enc=bytes((c-65+32 if 65<=c<=90 else c-97+61 if 97<=c<=122 else 16 if c==32 else c) for c in word)
    for kind,needle in [('ascii',word),('game',enc)]:
     pos=b.find(needle)
     if pos>=0:
      print('HIT',i,word,kind,hex(pos));(dest/f'fat_{i:04d}.bin').write_bytes(b);(dest/f'fat_{i:04d}.decoded.txt').write_text(decode(b))
 (dest/'manifest.json').write_text(json.dumps(manifest,indent=2))
 (dest/'directories.json').write_text(json.dumps(d.dirs))
 for field in list(range(658,684))+[0]:
  b=d.field(field)
  if len(b)<0x150:print('field',field,'short',len(b));continue
  fd=dest/f'field_{field:03d}';fd.mkdir(exist_ok=True)
  (fd/'bundle.bin').write_bytes(b)
  for name,ptr in [('script',0x144),('dialog',0x14c)]:
   try:
    raw=unpack(b[u32(b,ptr):]);(fd/f'{name}.bin').write_bytes(raw)
    if name=='dialog':(fd/'dialog.decoded.txt').write_text(decode(raw))
   except (ValueError,IndexError,struct.error) as e:print(field,name,str(e))
  print('field',field,'size',len(b),'sha',hashlib.sha256(b).hexdigest()[:12])
if __name__=='__main__':
 for disc in map(int,sys.argv[1:]):run(disc)
