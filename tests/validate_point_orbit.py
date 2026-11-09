"""Compare original point-orbit instructions with their ordinary typed flow mutations."""
import struct,sys,math,hashlib,os,json,tempfile,subprocess,random
from pathlib import Path
root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.field_events import FieldEventCompiler
from unicorn import *
from unicorn.mips_const import *
with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as d:b=d.executable();overlay=unpack(d.file(36))
assert hashlib.sha256(b).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);load,size=struct.unpack_from('<II',b,24);cpu.mem_write(load&0x1fffffff,b[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
cpu.mem_write(0xb0078,struct.pack('<I',0x80120000));cpu.mem_write(0xadc00,struct.pack('<I',0x80130000));cpu.mem_write(0xadbf8,struct.pack('<I',0x80140000));cpu.mem_write(0xaf93a,struct.pack('<h',4096))
data=[0]*32;control=[0]*32;commands=set()
def signed(x,bits=32):return ((x+(1<<(bits-1)))&((1<<bits)-1))-(1<<(bits-1))
def instruction(machine,address,*_):
 word=int.from_bytes(machine.mem_read(address&0x1fffffff,4),'little');opcode=word>>26;rs=word>>21&31;rt=word>>16&31;rd=word>>11&31
 if opcode==0x12:
  if rs==0:machine.reg_write(UC_MIPS_REG_0+rt,data[rd]&0xffffffff)
  elif rs==2:machine.reg_write(UC_MIPS_REG_0+rt,control[rd]&0xffffffff)
  elif rs==4:data[rd]=signed(machine.reg_read(UC_MIPS_REG_0+rt))
  elif rs==6:control[rd]=signed(machine.reg_read(UC_MIPS_REG_0+rt))
  elif rs>=16:
   commands.add(hex(word));assert word&63==0x12,hex(word)
   mx=(word>>17)&3;cv=(word>>13)&3;v=(word>>15)&3;shift=12 if word&0x80000 else 0;assert mx==0 and cv==3,(hex(word),mx,cv,v)
   packed=b''.join(struct.pack('<I',x&0xffffffff) for x in control[:5]);matrix=struct.unpack('<9h',packed[:18]);vector=[signed(x,16) for x in data[9:12]] if v==3 else [signed(data[v*2],16),signed(data[v*2]>>16,16),signed(data[v*2+1],16)]
   for row in range(3):
    value=sum(matrix[row*3+i]*vector[i] for i in range(3));value=signed(value,44)>>shift;data[25+row]=signed(value);data[9+row]=min(32767,max(0 if word&0x400 else -32768,value))
  else:raise ValueError(('COP',hex(word)))
 elif opcode in(0x32,0x3a):
  pointer=(machine.reg_read(UC_MIPS_REG_0+rs)+signed(word&65535,16))&0x1fffffff
  if opcode==0x32:data[rt]=signed(int.from_bytes(machine.mem_read(pointer,4),'little'))
  else:machine.mem_write(pointer,struct.pack('<I',data[rt]&0xffffffff))
 else:return
 machine.reg_write(UC_MIPS_REG_PC,address+4)
def noop(machine,*_):machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
for address in(0x8004960c,0x800496ac):cpu.hook_add(UC_HOOK_CODE,noop,begin=address,end=address)
cpu.hook_add(UC_HOOK_CODE,instruction)
random.seed(7)
inputs=[((32767,-32768,-1),-32768,32767,32767),((-32768,32767,1),32767,-32768,-32768),((0,0,0),0,0,100),((12,-34,56),512,45,100),((-100,200,-300),-987,-21,491),((1500,-40,800),1024,20,450)]+[(tuple(random.randint(-32768,32767) for _ in range(3)),random.randint(-32768,32767),random.randint(-360,360),random.randint(-2000,2000)) for _ in range(40)]
header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1);cases=[]
for number,(origin,heading,pitch,radius) in enumerate(inputs):
 for flags in ([0xfc] if number>=20 else [0x1c+(mask<<5) for mask in range(8)]):
  for alias in (False,True):
   ordered=(origin[0],origin[2],origin[1]);operands=[value&65535 if flags&mask else 0x400+index*2 for index,(value,mask) in enumerate(zip(ordered,(0x80,0x40,0x20)))]
   destinations=(0x402,0x404,0x400) if alias else (0x420,0x422,0x424)
   code=bytes([0xeb])+struct.pack('<6H',*operands,heading&65535,pitch&65535,radius&65535)+bytes([flags])+struct.pack('<3H',*destinations)
   cpu.mem_write(0x130000,code);cpu.mem_write(0x1200cc,bytes(2));cpu.mem_write(0xc3e68,struct.pack('<3h',*ordered));cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
   cpu.emu_start(0x800910c0,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
   actual=[struct.unpack('<h',cpu.mem_read(0xc3a68+offset,2))[0] for offset in destinations]
   compiled=FieldEventCompiler(bytes(header)+code+bytes([0]),field=50).compile();variables=dict(compiled['variables'])
   for index,(value,mask) in enumerate(zip(ordered,(0x80,0x40,0x20))):
    if not flags&mask:variables[str(0x400+index*2)]=value
   world=dict(vars=variables,entities={'0':dict(initialized=False,enabled=True,update_tick=0,flags0=0,flags4=0,destination=dict(x=0,z=0),dialogue_style=dict(x=0,y=0,width=0,height=0,flags=0))},initialized_count=0)
   world.update(character_stats={str(i):dict(hp=1,max_hp=1,ep=0,max_ep=0) for i in range(11)},available_party=[0],assigned_gears={},mounted={},party=[0],gold=0,random_seed=0,inventory={},inventory_slots={str(category):[-1]*capacity for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS})
   cases.append(dict(name=f'orbit_{number}_{flags}_{alias}',catalog=[compiled['flow']],world=world,ticks=0,expected=[dict(path=['vars',str(offset)],value=value) for offset,value in zip(destinations,actual)],source=dict(field=50,variable_signed={key:True for key in variables}),interactions={}))
# The source table exactly matches rounded 12-bit sine/cosine for every heading.
load,size=struct.unpack_from('<II',b,24);table=struct.unpack_from('<8192h',b,2048+0x800523f0-load)
for angle in range(4096):assert table[angle*2:angle*2+2]==(round(math.sin(angle*math.tau/4096)*4096),round(math.cos(angle*math.tau/4096)*4096))
with tempfile.TemporaryDirectory(prefix='xeno-point-orbit-') as folder:
 path=Path(folder)/'cases.json';path.write_text(json.dumps(cases))
 result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/native_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=120)
 assert result.returncode==0 and 'XENO_NATIVE_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
print(f'XENO_RETAIL_POINT_ORBIT_PASS cases={len(cases)} trig_angles=4096 native_handler=1 native_rotation_matrix=1 mvmva_commands={len(commands)} captured_origins=1 aliased_destinations=1 constant_folding=1')
