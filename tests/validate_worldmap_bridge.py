# SPDX-License-Identifier: AGPL-3.0-only
"""Native Yggdrasil bridge menu request80071890..8007197c, with the program exit record8009b6e4.
Isolated original-MIPS module fixtures; not an earned campaign traversal.
"""
import argparse,sys,struct,json,itertools
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import Sandbox,STATE,RETURN
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('disc',type=Path)
parser.add_argument('--export-cases',type=Path)
args=parser.parse_args();cases=[]
with XenogearsDisc(args.disc) as d:
 b=Sandbox(d)
 b.write(0x8007197c,struct.pack('<2I',0x08000000|(RETURN>>2&0x3ffffff),0))
 # Native normal field-return record used by 8007194c, consumed at80071160.
 row=b.read(0x8009b6e4,16)
 print('BRIDGE_RECORD',row.hex(), 'field_entry',struct.unpack_from('<2H',row,8),flush=True)
 for fade,requested,enabled,mode in itertools.product((0,1),(0,1),(0,1),(0,4,5,7,8)):
  # mode0/menu cases don't belong to bridge branch; isolate modes4..7 for baseline.
  if mode<4:continue
  b.word(0x8009c178,fade);b.word(0x8009d804,requested);b.word(0x8009d554,enabled);b.word(0x8009be10,mode)
  b.word(0x8009d7cc,0x7777);b.word(0x8009d7d8,0x5555);b.half(STATE+0x1834,0x4001)
  b.call(0x80071890)
  after=dict(enabled=b.word(0x8009d554),requested=b.word(0x8009d804),outcome=b.word(0x8009d7cc),record=b.word(0x8009d7d8)&0xffffffff,flags=b.half(STATE+0x1834)&0xffff)
  want=fade==0 and requested!=0 and enabled!=0 and 4<=mode<8
  assert (after['record']==0x8009b6e4)==want,(fade,requested,enabled,mode,after)
  assert after['flags']==(0x6001 if want else 0x4001),after
  if want:assert after['enabled']==0 and after['outcome']==0,after
  cases.append(dict(fade=fade,requested=requested,enabled=enabled,mode=mode,after=after))
if args.export_cases: args.export_cases.write_text(json.dumps(dict(record=row.hex(),cases=cases)))
print('XENO_WORLDMAP_BRIDGE_NATIVE_PASS',len(cases),'cases')
