"""Compare canonical C# Gear recalculation with the owned US Gear-shop code.

Runs original 801d6150 and its five callees with real equipment tables and
kernel memory. No native call, arithmetic, or ability calculation is stubbed.
"""
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.gear_equipment import GearEquipmentImporter,GearMerchantImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from capstone import Cs,CS_ARCH_MIPS,CS_MODE_MIPS32,CS_MODE_LITTLE_ENDIAN
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_A2

FIELDS={
 'FrameId':(2,'B'),'EngineId':(3,'B'),'PrimaryWeaponId':(4,'B'),'SecondaryWeaponId':(5,'B'),'TertiaryWeaponId':(7,'B'),'ArmourId':(8,'B'),'WeaponId':(12,'B'),
 'Hp':(0x60,'I'),'MaxHp':(0x64,'I'),'Fuel':(0x38,'H'),'MaxFuel':(0x3a,'H'),'Status7c':(0x7c,'H'),'Agility':(0x98,'B'),
 'EngineOutput':(0x3c,'B'),'EngineScale':(0x3d,'B'),'EngineResponse':(0x3e,'B'),'PowerScale':(0x3f,'B'),
 'ArmourBonus':(0x40,'H'),'EtherDefenceBonus':(0x42,'H'),'AccessoryWeight':(0x44,'H'),'AbilityFlags':(0x48,'H'),'WeightPenalty':(0x4a,'B'),
 'AccuracyBonus':(0x4c,'B'),'PowerBonus':(0x4d,'B'),'Attribute4e':(0x4e,'B'),'SpecialOptions':(0x4f,'B'),
 'ElementFire':(0x50,'B'),'ElementWater':(0x51,'B'),'ElementWind':(0x52,'B'),'ElementEarth':(0x53,'B'),
 'Attribute54':(0x54,'B'),'Attribute55':(0x55,'B'),'Attribute56':(0x56,'B'),'Attribute57':(0x57,'B'),
 'WeaponFlags0':(0x5c,'B'),'WeaponFlags1':(0x5d,'B'),'WeaponFlags2':(0x5e,'B'),'WeaponFlags3':(0x5f,'B'),
 'Weight':(0x68,'H'),'AilmentMask':(0x6e,'H'),'Armour':(0x70,'H'),'EtherDefence':(0x72,'H'),'WeightCapacity':(0x75,'B'),
 'Status7e':(0x7e,'H'),'Status80':(0x80,'H'),'Status82':(0x82,'H'),'Status84':(0x84,'H'),'Status86':(0x86,'H'),
 'FrameAttribute9d':(0x9d,'B'),'FrameAttribute9e':(0x9e,'B'),'FrameAttribute9f':(0x9f,'B'),
 **{f'{name}{slot}':(offset+slot*8,fmt) for slot in range(3) for name,offset,fmt in [('PowerTrait',0x12,'B'),('WeaponStatusMask',0x10,'H'),('WeaponAccuracy',0x13,'B'),('WeaponStatusChance',0x14,'B')]}}


def record(raw,gear):
 return dict(Id=gear,**{name:struct.unpack_from('<'+fmt,raw,offset)[0] for name,(offset,fmt) in FIELDS.items()},Accessories=list(raw[9:12]),StatusDurations=list(raw[0x88:0x98]))


def main():
 with XenogearsDisc(sys.argv[1]) as disc:
  merchant=GearMerchantImporter(disc,2).export_catalog();catalog=GearEquipmentImporter(disc).export_catalog()
  if catalog['PilotNames']!=['Fei','Elly','Citan','Bart','Billy','Rico','Emeralda','Chu-Chu','Maria','Citan','Emeralda']:raise SystemExit('Pilot names were not decoded from the menu glyph slots: '+repr(catalog['PilotNames']))
  exe=disc.executable();overlay=disc.file(disc.dirs[16]+8);kernel=disc.file(disc.dirs[16]+1)
  parts=RigAssetImporter.parts(disc.file(disc.dirs[16]));tables={member:unpack(parts[member]) for member in (16,17,18,19,42)}
 cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
 load,size=struct.unpack_from('<II',exe,24);cpu.mem_write(load&0x1fffffff,exe[2048:2048+size]);cpu.mem_write(0x1c5000,overlay)
 for offset,member,at in ((8,16,0x100000),(12,18,0x110000),(16,17,0x120000),(20,19,0x130000),(24,42,0x140000)):
  cpu.mem_write(at,tables[member]);cpu.mem_write(0x150000+offset,struct.pack('<I',at|0x80000000))
 pilotmap=overlay[0x120f4:0x120f4+20];rng=random.Random(0x6150);cases=[]
 # Cover every original accessory, every component record, multi-weapon Gears,
 # byte/word overflow, resource clamps and all pilot ability combinations.
 for index in range(750):
  gear=(0,4,5,13,2,6,7,8,9,10,11,12,14,16)[index%14];pilot=pilotmap[gear]
  state=bytearray(kernel);at=0x978+gear*0xa4
  if index>=2:
   state[at+2]=index%180;state[at+3]=index%150;state[at+8]=(index*7)%150
   state[at+9:at+12]=bytes((index%150,(index*19)%150,(index*37)%150))
   for offset in (4,5,7,12):state[at+offset]=rng.randrange(100)
   state[at+0x75]=rng.randrange(256)
   struct.pack_into('<II',state,at+0x60,rng.randrange(0x100000000),0xffffffff);struct.pack_into('<HH',state,at+0x38,rng.randrange(65536),65535)
   for offset in (0x7e,0x80,0x82,0x84,0x86):struct.pack_into('<H',state,at+offset,rng.randrange(65536))
  abilities=rng.randrange(65536);flags=rng.randrange(65536)
  struct.pack_into('<H',state,0x16c4+pilot*32,abilities);struct.pack_into('<H',state,0x16da+pilot*32,flags)
  state[0x26c+pilot*0xa4+0xa0]=gear
  before=record(state[at:at+0xa4],gear)
  cpu.mem_write(0x6d634,bytes(state));cpu.reg_write(UC_MIPS_REG_A0,0x80150000);cpu.reg_write(UC_MIPS_REG_A1,gear);cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
  cpu.emu_start(0x801d6150,0x801fff00,count=100000)
  if cpu.reg_read(UC_MIPS_REG_PC)!=0x801fff00:raise AssertionError('Original Gear recalculation did not return.')
  expected=record(bytes(cpu.mem_read(0x6dfac+gear*0xa4,0xa4)),gear)
  cases.append(dict(pilot=pilot,before=before,abilities=abilities,command_flags=flags,expected=expected,expected_abilities=struct.unpack('<H',cpu.mem_read(0x6d634+0x16c4+pilot*32,2))[0],expected_command_flags=struct.unpack('<H',cpu.mem_read(0x6d634+0x16da+pilot*32,2))[0]))
 # Execute the complete original service function. These hooks only supply
 # menu drawing/audio and the user's Yes/No answers; every resource/gold write
 # and price/partial-refill calculation still runs on the original CPU code.
 service_cases=[]
 for fuel,hp,gold,partial in ((1200,1800,100,True),(1200,1,100,True),(1199,1,100,True),(999,1,100,True),(0,1,15,True),(0,1,9,True),(0,1,0,True),(0,1,15,False)):
  cpu.mem_write(0x6d634,kernel);cpu.mem_write(0x625a0,struct.pack('<I',0x80150000));cpu.mem_write(0x15033c,struct.pack('<I',0x80160000));cpu.mem_write(0x1d9084,b'\0')
  cpu.mem_write(0x6dfac+0x38,struct.pack('<H',fuel));cpu.mem_write(0x6dfac+0x60,struct.pack('<I',hp));cpu.mem_write(0x6ef58,struct.pack('<I',gold))
  def presentation(machine,address,size,context):
   question=machine.reg_read(UC_MIPS_REG_A0)
   machine.reg_write(UC_MIPS_REG_V0,int(address==0x801ccc18 and (question!=169 or partial)))
   machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
  hooks=[cpu.hook_add(UC_HOOK_CODE,presentation,begin=address,end=address) for address in (0x801c90e0,0x801d0d4c,0x801d0c20,0x801cc1c4,0x801cc31c,0x801ccc18,0x801cb498,0x801cc4dc,0x801c9054)]
  cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00);cpu.emu_start(0x801d5398,0x801fff00,count=100000)
  assert cpu.reg_read(UC_MIPS_REG_PC)==0x801fff00
  for hook in hooks:cpu.hook_del(hook)
  service_cases.append(dict(fuel=fuel,hp=hp,gold=gold,partial=partial,expected_fuel=struct.unpack('<H',cpu.mem_read(0x6dfac+0x38,2))[0],expected_hp=struct.unpack('<I',cpu.mem_read(0x6dfac+0x60,4))[0],expected_gold=struct.unpack('<I',cpu.mem_read(0x6ef58,4))[0]))
 # The two original row presenters return old trade-in and new part prices.
 # Supply only their font/image/audio/allocation boundaries and retain the
 # original compatibility/equipped-owner checks and table/price instructions.
 price_cases=[];disassembler=Cs(CS_ARCH_MIPS,CS_MODE_MIPS32|CS_MODE_LITTLE_ENDIAN)
 for gear in (0,4):
  prices={}
  for handler,end in ((0x801d2b74,0x801d3558),(0x801d3c78,0x801d44fc)):
   cpu.mem_write(0x6d634,kernel);cpu.mem_write(0x625a0,struct.pack('<I',0x80160000));cpu.mem_write(0x160330,struct.pack('<I',0x80150000));cpu.mem_write(0x160450,struct.pack('<I',0x80170000));cpu.mem_write(0x16033c,struct.pack('<I',0x80180000));cpu.mem_write(0x1d9084,bytes([gear]))
   calls={int(instruction.op_str,16) for instruction in disassembler.disasm(overlay[handler-0x801c5000:end-0x801c5000],handler) if instruction.mnemonic=='jal'}-{0x801c527c,0x801d1078,0x801c5260}
   def presentation(machine,address,size,context):
    machine.reg_write(UC_MIPS_REG_V0,0x801a0000 if address==0x80031bdc else 0);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
   hooks=[cpu.hook_add(UC_HOOK_CODE,presentation,begin=address,end=address) for address in calls]
   for stock in merchant['Stock']:
    kind,item=stock['Kind'],stock['Item'];cpu.mem_write(0x161e30,bytes([item])+bytes(47));cpu.mem_write(0x161e60,bytes([kind])+bytes(47))
    cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_A1,9999 if handler==0x801d2b74 else 0);cpu.reg_write(UC_MIPS_REG_A2,0x80190000);cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
    cpu.emu_start(handler,0x801fff00,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801fff00
    prices.setdefault((kind,item),{})['trade_in' if handler==0x801d2b74 else 'price']=cpu.reg_read(UC_MIPS_REG_V0)
   for hook in hooks:cpu.hook_del(hook)
  for (kind,item),values in prices.items():price_cases.append(dict(gear=gear,kind=kind,item=item,**values))
 with tempfile.TemporaryDirectory(prefix='xeno-gear-equipment-') as directory:
  path=Path(directory)/'source.json';path.write_text(json.dumps(dict(catalog=catalog,merchant=merchant,cases=cases,services=service_cases,prices=price_cases),separators=(',',':')))
  subprocess.run(['dotnet','run','--no-restore','--project',str(Path(__file__).parent/'domain/XenoDomainContracts.csproj'),'--','--gear-equipment='+str(path)],check=True)
 print('XENO_GEAR_EQUIPMENT_NATIVE_PASS original_recalculation_calls=5 recalculation_hooks=0 equipment_members=16,18,17,19,42 original_records=730 service_cases=8 price_presentations=16')


if __name__=='__main__':main()
