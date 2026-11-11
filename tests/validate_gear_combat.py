"""Compare native Gear attack levels, Deathblow input, fuel and Charge with retail.

Bounded retail routines run offline as the oracle; the game receives typed state
and commands, never these instructions:

* 80097d5c  party battle initializer (attack level ceiling, folded part bonuses)
* 8009a2d4  turn snapshot (level latch 800d2c34, fuel table 800d2c0c, Charge amount)
* 80083948  Gear attack input (menu 19h), with 80086b88/80086f98/80087af0
* 8009c4b4  attack-level update after each calculated result
* 80082d4c  Charge command (menu 12h)
* 8009ada0  turn-end status results, with 80085618 applying the fuel result (10) at each turn end (80085b58)
"""
import hashlib
import itertools
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack

ENTITY=0x800ccce8
STATE=0x80150000
STUBS=(0x8008189c,0x80080b64,0x800b8da4,0x80077980,0x8009413c,0x8008aa40,0x8008aa74,0x80084854,0x800819a4,0x800898f0,0x8008ac00,0x80076a10,
       0x80086c88,0x800716d8,0x800320e8,0x80087edc,0x800881b8,0x80085388,0x80089c08,0x80085ccc,0x80079840,0x80079ab0,0x80085c88)
REAL=(0x80086b88,0x80086f98,0x80087af0,0x80089c6c,0x80089c9c)
BUTTON={1:6,2:7,3:4,'cancel':5}


class Retail:
    def __init__(self,overlay,records,slot,character):
        from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
        from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A2,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0
        self.registers=(UC_MIPS_REG_A0,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_A2)
        self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);self.cpu.mem_map(0,0x200000)
        self.slot=slot;self.character=character;self.overlay=overlay;self.records=records;self.calls=[];self.seed=0
        def stub(machine,address,size,data):
            if address==0x80085ccc:self.calls.append(('queue',machine.reg_read(UC_MIPS_REG_A2)&0xffff))
            elif address==0x80080b64:self.calls.append(('end',0))
            machine.reg_write(UC_MIPS_REG_V0,0);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        for address in STUBS:self.cpu.hook_add(UC_HOOK_CODE,stub,begin=address,end=address)
        def random(machine,address,size,data):
            self.seed=(self.seed*1103515245+12345)&0xffffffff
            machine.reg_write(UC_MIPS_REG_V0,(self.seed>>16)&32767);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        self.cpu.hook_add(UC_HOOK_CODE,random,begin=0x8003fa38,end=0x8003fa38)

    def write(self,address,data):self.cpu.mem_write(address&0x1fffffff,bytes(data))
    def number(self,address,value,encoding='I'):self.write(address,struct.pack('<'+encoding,value&{'I':0xffffffff,'H':0xffff,'B':0xff}[encoding]))
    def byte(self,address):return self.cpu.mem_read(address&0x1fffffff,1)[0]
    def half(self,address):return struct.unpack('<H',self.cpu.mem_read(address&0x1fffffff,2))[0]
    def call(self,address,argument=0,count=200000):
        a0,sp,ra,pc,_,_=self.registers
        self.cpu.reg_write(a0,argument);self.cpu.reg_write(sp,0x801fe000);self.cpu.reg_write(ra,0x801ff000)
        self.cpu.emu_start(address,0x801ff000,count=count);assert self.cpu.reg_read(pc)==0x801ff000,hex(self.cpu.reg_read(pc))

    def reset(self,gear,*,learned,level,maximum,fuel,disabled,pilot_level=18,progression=0x8000):
        slot=self.slot;entity=ENTITY+slot*0x170
        self.write(0,bytes(0x200000));self.write(0x8006faf0,self.overlay);self.calls=[];self.seed=0
        self.number(0x800c34b0,ENTITY);self.number(0x800c3eac,STATE);self.number(0x800d2d28,0x80158000);self.number(0x800d2db4,0x80160000)
        self.write(0x800d2d24,bytes([0x7f,0x7f,0x7f]));self.number(0x800d2d24+slot,self.character,'B')
        self.number(0x8006ecf8+self.character*32,learned,'H');self.number(0x8006f8ea,progression,'H')
        self.write(ENTITY+0x2228+slot*0x690,self.records[:42*40]);self.write(entity+0xa4,gear)
        self.number(entity+0xa4+0x38,fuel,'H');self.number(entity+0x56,self.character,'B');self.number(entity+0x62,pilot_level,'B');self.number(entity+0x15a,0x80,'B')
        self.number(entity+0x148,level,'B');self.number(entity+0x149,maximum,'B')
        for index in range(16):self.number(STATE+slot*64+0x1c+index*2,disabled&(0x8000>>index),'H')
        self.number(STATE+slot*64+0x3c,slot,'B');self.write(STATE+0x2cc,b'\xff'*7);self.number(STATE+0x2dd,0x19,'B');self.number(STATE+0x2e9,1,'B')
        self.number(0x800d32a1+slot*8,1,'B');self.number(0x800c3e18,1,'B')
        # 8009c4b4 operands: attacker entity, its level bytes, a non-zero result so the post routine exits.
        self.number(0x800c3e04,slot,'B');self.number(0x800c3e00,entity);self.number(0x800c3d3c,entity+0x148);self.number(0x800c3e50,3,'B')
        self.number(0x800c3e34,ENTITY+3*0x170);self.number(0x800d2dc8,ENTITY+3*0x170+0xa4);self.number(ENTITY+0x5fa0+3,4,'B')
        self.call(0x8009a2d4,slot)

    def press(self,code):
        """One source frame of the attack input page, then the idle frame that retires a closed turn."""
        slot=self.slot;entity=ENTITY+slot*0x170;self.calls=[]
        for button in (code,0xff):
            if self.byte(STATE+0x2e1):break
            self.number(0x800d3014,button,'B');self.call(0x80083948,slot)
            for kind,value in list(self.calls):
                if kind!='queue':continue
                self.calls.remove((kind,value));self.calls.append(('record',value))
                self.number(ENTITY+0x5fc2,value,'B');self.call(0x8009c4b4)
        queued=[value for kind,value in self.calls if kind=='record']
        assert len(queued)<=1
        return dict(record=queued[0] if queued else -1,fuel=self.half(entity+0xa4+0x38),level=self.byte(entity+0x148),gauge=self.byte(entity+0x54),
                    ended=bool(self.byte(STATE+0x2e1)),menu=self.byte(STATE+0x2dd))


def verify_scope(overlay):
    """Every call inside the emulated handlers must be an accounted stub or a real routine."""
    for start,end in ((0x80083948,0x80083ff0),(0x80086b88,0x80086c84),(0x80086f98,0x800877d8),(0x80087af0,0x80087ed4)):
        for address in range(start,end,4):
            word=struct.unpack_from('<I',overlay,address-0x8006faf0)[0]
            if word>>26==3:
                target=((address+4)&0xf0000000)|((word&0x3ffffff)<<2)
                assert target in STUBS or target in REAL,hex(target)


def main():
    from unicorn.mips_const import UC_MIPS_REG_A1,UC_MIPS_REG_V0
    root=Path(__file__).resolve().parents[1]
    disc_path=next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')
    with XenogearsDisc(disc_path) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));kernel=disc.file(disc.dirs[16]+1)
        banks=RigAssetImporter.parts(disc.file(disc.dirs[12]+1));campaign=disc.initial_campaign_state()
        encounter=BattleAssetImporter(disc,70,15).native_combat((0,3),mounted_party=(0,3))
        characters={str(character):campaign['character_stats'][str(character)] for character in (0,3)}
        gears={character:campaign['assigned_gears'][str(character)] for character in (0,3)}
        records={character:unpack(banks[16+gears[character]]) for character in (0,3)}
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    verify_scope(overlay)
    # Table 800c34cc maps a record index to its learned bit; the converter assumes identity for 0..14.
    assert overlay[0x800c34cc-0x8006faf0:0x800c34cc-0x8006faf0+15]==bytes(range(15))
    cases=[];entries=[];charges=[];drains=[]
    # Battle entry: retail derives the ceiling from the learned Gear Deathblow word and folds part bonuses.
    for slot,character in ((0,0),(1,3)):
        machine=Retail(overlay,records[character],slot,character);gear=bytearray(kernel[0x978+gears[character]*0xa4:0x978+(gears[character]+1)*0xa4])
        for learned in (0,0x1000,0x1800,0x0400,0x0200,0x0080,0x0040,0x0010,0x1c00|0x380|0x70,0x8008,0xe000):
            for bonus in (0,3):
                gear[0x9c]=bonus*2;gear[0x40:0x42]=struct.pack('<H',4+bonus);gear[0x42:0x44]=struct.pack('<H',bonus);gear[0x4c]=5*bonus;gear[0x4d]=10+bonus;gear[0x54]=bonus;gear[0x56]=bonus
                # +3f holds what the last recalculation wrote (the engine's byte 14, 801d6150); the initializer replaces it
                # with +74 + +56 (80098460..800984ac). +98 gains +4e - +4a (800982bc..800982d0).
                gear[0x3f]=gear[0x74]+7*bonus+1;gear[0x4e]=2*bonus;gear[0x4a]=bonus
                machine.reset(bytes(gear),learned=learned,level=3,maximum=3,fuel=500,disabled=0)
                machine.number(ENTITY+slot*0x170+0x4e,160,'H');machine.number(ENTITY+slot*0x170+0x52,20,'H')
                machine.call(0x80097d5c);base=ENTITY+slot*0x170
                entries.append(dict(name=f'entry_{slot}_{learned:04x}_{bonus}',slot=slot,learned=learned,
                    gear=dict(armour=struct.unpack_from('<H',gear,0x70)[0],armour_bonus=4+bonus,ether_defence=struct.unpack_from('<H',gear,0x72)[0],ether_defence_bonus=bonus,accuracy_bonus=5*bonus,power_bonus=10+bonus,
                              frame_attribute9c=gear[0x9c],frame_attribute9e=gear[0x9e],frame_attribute9f=gear[0x9f],attribute54=bonus,attribute56=bonus,power_scale=gear[0x3f],attribute74=gear[0x74],agility=gear[0x98],attribute4e=gear[0x4e],weight_penalty=gear[0x4a]),
                    level=machine.byte(base+0x148),maximum=machine.byte(base+0x149),armour=machine.half(base+0xa4+0x70),ether_defence=machine.half(base+0xa4+0x72),
                    graze_guard=machine.byte(base+0xa4+0x9c),aim=struct.unpack('<b',bytes([machine.byte(base+0xa4+0x9f)]))[0],amplifier=machine.byte(base+0xa4+0x9e),power_scale=machine.byte(base+0xa4+0x3f),agility=machine.byte(base+0xa4+0x98)))
    sequences=[sequence for length in (1,2,3) for sequence in itertools.product((1,2,3,'cancel'),repeat=length)]
    for slot,character in ((0,0),(1,3)):
        machine=Retail(overlay,records[character],slot,character);gear=kernel[0x978+gears[character]*0xa4:0x978+(gears[character]+1)*0xa4]
        for learned in (0,0x1000,0x1800,0x0800,0x0400,0x0c00,0x1280,0x1ff0) if slot==0 else (0x1000,0x0380):
            maximum=3 if learned&0x70 else 2 if learned&0x380 else 1 if learned&0x1c00 else 0
            for level in range(maximum+1):
                for fuel in (1000,45,25):
                    for disabled in (0,0x8000,0x4000,0x2000,0x6000) if fuel==1000 else (0,):
                        for sequence in sequences:
                            machine.reset(gear,learned=learned,level=level,maximum=maximum,fuel=fuel,disabled=disabled)
                            steps=[]
                            for entry in sequence:
                                result=machine.press(BUTTON[entry]);steps.append(dict(input=0 if entry=='cancel' else entry,**result))
                                if result['ended'] or result['menu']!=0x19:break
                            if len(steps)<len(sequence) and any(case['slot']==slot and case['learned']==learned and case['level']==level and case['fuel']==fuel and case['disabled']==disabled and case['steps']==steps for case in cases[-len(sequences):]):continue
                            cases.append(dict(name=f'input_{slot}_{learned:04x}_{level}_{fuel}_{disabled:04x}_'+'_'.join(str(entry) for entry in sequence),slot=slot,learned=learned,level=level,maximum=maximum,fuel=fuel,disabled=disabled,steps=steps))
        # Charge: entity guard flag, fuel += 30 (+20 per level), capped at the maximum; attack level unchanged.
        for level in (0,1,2,3):
            for fuel,capacity in ((0,1200),(1100,1200),(1185,1200),(1200,1200),(40,50)):
                for status in (0,0x1000):
                    machine.reset(gear,learned=0x1ff0,level=level,maximum=3,fuel=fuel,disabled=0)
                    base=ENTITY+slot*0x170;machine.number(base+0xa4+0x3a,capacity,'H');machine.number(base+0x7c,status,'H');machine.number(base+0xa4+0x82,0x10 if status else 0,'H');machine.number(base+0xa4+0x7c,0x1b0 if status else 0,'H')
                    machine.number(STATE+0x2dd,0x12,'B');machine.number(0x800d3014,4,'B');machine.call(0x80082d4c,slot)
                    charges.append(dict(name=f'charge_{slot}_{level}_{fuel}_{capacity}_{status}',slot=slot,level=level,fuel=fuel,capacity=capacity,status7c=status,gear_status82=0x10 if status else 0,gear_status7c=0x1b0 if status else 0,
                        expected=dict(fuel=machine.half(base+0xa4+0x38),entity_flags=machine.byte(base+0x15a)&0x7f,level=machine.byte(base+0x148),status7c=machine.half(base+0x7c),gear_status7c=machine.half(base+0xa4+0x7c),done=machine.byte(STATE+0x2de))))
        # Turn end (80072220 -> 80085b58): 8009ada0 yields the fuel result; 80085618 applies it (800859cc).
        for gear7c in (0,0x80):
            for gear80 in (0,0x8000):
                for status in (0,0x8000):
                    for fuel,capacity in ((500,1200),(30,1200),(0,49),(1000,2550),(5,65535)):
                        machine.reset(gear,learned=0x1ff0,level=0,maximum=3,fuel=fuel,disabled=0);base=ENTITY+slot*0x170
                        machine.number(base+0xa4+0x3a,capacity,'H');machine.number(base+0x7c,status,'H');machine.number(base+0x120,gear7c,'H');machine.number(base+0x124,gear80,'H')
                        machine.write(0x801f0000,bytes(12));machine.cpu.reg_write(UC_MIPS_REG_A1,0x801f0000);machine.call(0x8009ada0,slot)
                        produced=machine.cpu.reg_read(UC_MIPS_REG_V0);out=struct.unpack('<3I',machine.cpu.mem_read(0x1f0000,12))
                        if produced and out[2]:
                            machine.write(0x800c4000,b'\xff'*11);machine.number(0x800c4000+slot,10,'B');machine.number(0x800c3fe8+slot*2,out[2],'H')
                            machine.number(STATE+0x2da,0,'B');machine.write(0x800d2dcc,bytes(11));machine.number(0x800d2dcc+slot,1,'B');machine.call(0x80085618,0)
                        drains.append(dict(name=f'drain_{slot}_{gear7c:x}_{gear80:x}_{status:x}_{fuel}_{capacity}',slot=slot,gear_status7c=gear7c,gear_status80=gear80,status7c=status,fuel=fuel,capacity=capacity,
                            expected=dict(amount=out[2] if produced else 0,fuel=machine.half(base+0xa4+0x38))))
    fixture=dict(encounter=encounter,characters=characters,entries=entries,cases=cases,charges=charges,drains=drains)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_GEAR_COMBAT_EXPORTED inputs={len(cases)} entries={len(entries)} charges={len(charges)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-gear-combat-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--gear-combat-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_GEAR_COMBAT_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(''.join(line+'\n' for line in result.stdout.splitlines() if line.startswith('XENO_NATIVE_GEAR_COMBAT_PASS')),end='')
    print(f'XENO_RETAIL_GEAR_COMBAT_PASS inputs={len(cases)} entries={len(entries)} charges={len(charges)} drains={len(drains)} source_handlers=7')


if __name__=='__main__':main()
