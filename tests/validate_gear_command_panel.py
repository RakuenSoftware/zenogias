# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the native Gear command panel and cockpit decoration with retail 80089af8 / 80088b80 / 80074ab8.

Three retail oracles run offline on the owned battle overlay (the game never runs these instructions):
- latch: 8009a2d4 (the Gear turn setup's stat latch, $s1 = slot as 8007ff14 leaves it) for many entity states;
  the panel's bytes of 800d2c0c are compared with GearCommandPanel.Latch, and the Gear +80h / pilot +84h halfwords it
  leaves (8009a5ec: an empty tank ends the Booster) with XenogearsCombatRules.EmptyTankBooster.
- panel: 80089af8 (all eight builders) and the fuel line 800898f0 build from a latched block, then 80074ab8 draws
  frames with work2 +c7h/+adh; every primitive it adds (AddPrim 80043b48) is compared with GearCockpit.Append.
- decoration: 80088b80 + 80074ab8 every frame for several seeds, with turn resets (8007fec4) and frames without
  +adh; glyphs and the kernel seed 8005a1fc after each frame are compared with GearCockpitDecoration started on that
  seed (the native decoration owns its generator; seed 0 is its battle-start seed, GearCockpitDecoration.InitialSeed).
The boot executable and the overlay are loaded; 8002675c (the font builder, which needs the battle font) is replaced by a
one-part primitive carrying glyph, x, y, and AddPrim 80043b48 only records the primitive. Everything else (8001bd40,
rand 8003fa38, SetSemiTrans 80043bfc, SetShadeTex 80043c24, 8008aaa0) is retail code. The blend
of a primitive is read back from its code byte and texture page after the retail post-processing (80076b68/80076bf0).

  validate_gear_command_panel.py [DISC] [--dump=<cases.json>]
"""
import hashlib
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack

BASE=0x8006faf0
ENTITY=0x800ccce8
WORK=0x80160000
WORK2=0x80158000
ORDER=0x80170000
LATCH=0x800d2c0c
SEED=0x8005a1fc
BUFFER=0x800cb334


class Machine:
    def __init__(self,overlay,executable):
        from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
        from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_SP,UC_MIPS_REG_S1
        self.R=dict(a0=UC_MIPS_REG_A0,a1=UC_MIPS_REG_A1,a2=UC_MIPS_REG_A2,a3=UC_MIPS_REG_A3,ra=UC_MIPS_REG_RA,pc=UC_MIPS_REG_PC,v0=UC_MIPS_REG_V0,sp=UC_MIPS_REG_SP,s1=UC_MIPS_REG_S1)
        self.overlay=overlay;self.executable=executable;self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);self.cpu.mem_map(0,0x200000)
        self.added=[]
        R=self.R
        def ret(cpu,value=None):
            if value is not None:cpu.reg_write(R['v0'],value)
            cpu.reg_write(R['pc'],cpu.reg_read(R['ra']))
        def glyph(cpu,address,size,data):
            sp=cpu.reg_read(R['sp']);x,y=struct.unpack('<ii',cpu.mem_read((sp+0x10)&0x1fffffff,8))
            prim=(cpu.reg_read(R['a2'])+cpu.reg_read(R['a3'])*0x28)&0xffffffff
            record=bytearray(0x28);record[3]=9;record[7]=0x2d
            struct.pack_into('<hh',record,8,x,y);struct.pack_into('<H',record,0x1c,cpu.reg_read(R['a1'])&0xffff)
            self.write(prim,record);ret(cpu,1)
        def add(cpu,address,size,data):
            self.added.append(cpu.reg_read(R['a1']));ret(cpu)
        for address,hook in ((0x8002675c,glyph),(0x80043b48,add)):
            self.cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)

    def write(self,address,data):self.cpu.mem_write(address&0x1fffffff,bytes(data))
    def number(self,address,value,encoding='I'):self.write(address,struct.pack('<'+encoding,value&{'I':0xffffffff,'H':0xffff,'B':0xff}[encoding]))
    def byte(self,address):return self.cpu.mem_read(address&0x1fffffff,1)[0]
    def half(self,address):return struct.unpack('<H',self.cpu.mem_read(address&0x1fffffff,2))[0]
    def shalf(self,address):return struct.unpack('<h',self.cpu.mem_read(address&0x1fffffff,2))[0]
    def word(self,address):return struct.unpack('<I',self.cpu.mem_read(address&0x1fffffff,4))[0]

    def reset(self,seed=0):
        load,size=struct.unpack_from('<II',self.executable,0x18)
        self.write(0,bytes(0x200000));self.write(load,self.executable[2048:2048+size]);self.write(BASE,self.overlay)
        self.number(0x800d2db4,WORK);self.number(0x800d2d28,WORK2);self.number(0x800cb304,ORDER);self.number(0x800d2f5c,0x80180000)
        self.number(SEED,seed);self.number(BUFFER,0)

    def turn(self):
        """8007fec4: the cleared per-turn work area with the decoration point at (160,100)."""
        self.write(WORK,bytes(0x5da4));self.number(WORK+0x5d9c,0xa0,'H');self.number(WORK+0x5d9e,0x64,'H')

    def call(self,address,argument=0,s1=None,count=400000):
        R=self.R;self.cpu.reg_write(R['a0'],argument);self.cpu.reg_write(R['sp'],0x801fe000);self.cpu.reg_write(R['ra'],0x801ff000)
        if s1 is not None:self.cpu.reg_write(R['s1'],s1)
        self.cpu.emu_start(address,0x801ff000,count=count);assert self.cpu.reg_read(R['pc'])==0x801ff000,hex(self.cpu.reg_read(R['pc']))

    def frame(self,panel,decorated,decoration):
        """One per-frame HUD pass: 80088b80 (when asked) then 80074ab8; the glyphs in paint order (AddPrim reversed)."""
        self.number(WORK2+0xc7,panel,'B');self.number(WORK2+0xad,decorated,'B')
        if decoration:self.call(0x80088b80)
        self.added.clear();self.call(0x80074ab8)
        glyphs=[]
        for prim in reversed(self.added):
            code=self.byte(prim+7)
            if code==0:continue  # a cleared primitive (an empty slot of a fixed-size array): GPU no-op
            assert code&0xfc==0x2c,(hex(prim),hex(code))
            if code&2:
                blend=(self.half(prim+0x16)>>5)&3
                assert blend in (1,2) and code&1==0 and bytes(self.cpu.mem_read((prim+4)&0x1fffffff,3))==b'\x80\x80\x80',hex(prim)
            else:
                assert code&1 and self.half(prim+0x16)==0;blend=0
            glyphs.append([self.half(prim+0x1c),self.shalf(prim+8),self.shalf(prim+0xa),blend])
        self.number(BUFFER,self.word(BUFFER)^1)
        return glyphs


def latch_cases(machine):
    rng=random.Random(0x8009a2d4);cases=[]
    def one(slot,**f):
        machine.reset(seed=f['seed']);entity=ENTITY+slot*0x170;gear=entity+0xa4
        for offset,key,encoding in ((0x7c,'status7c','H'),(0x80,'status80','H'),(0x38,'fuel','H'),(0x3a,'max_fuel','H'),(0x3c,'engine_output','B'),
                                    (0x3f,'power_scale','B'),(0x12,'power_trait0','B'),(0x22,'power_trait2','B'),(0x60,'hp','I'),(0x64,'max_hp','I'),
                                    (0x98,'agility','B'),(0x99,'defence_loss','B')):
            machine.number(gear+offset,f[key],encoding)
        for offset,key in ((0x56,'command_loadout'),(0x54,'hyper_gauge'),(0x62,'pilot_level'),(0xa0,'gear_id'),(0x148,'attack_level')):machine.number(entity+offset,f[key],'B')
        machine.number(entity+0x162,f['mode_turns'],'B');machine.number(0x8006f8ea,0x4000 if f['advanced'] else 0,'H')
        machine.number(entity+0x84,f['status84'],'H')
        machine.call(0x8009a2d4,slot,s1=slot)
        f=dict(f,slot=slot,offence=machine.half(LATCH+0x1e),status_icons=machine.half(LATCH+0x24),level=machine.byte(LATCH+0x28),
               agility_out=machine.byte(LATCH+0x29),loss_out=machine.byte(LATCH+0x2a),booster=machine.byte(LATCH+0x2c),chance=machine.half(LATCH+0x2e),
               status80_out=machine.half(gear+0x80),status84_out=machine.half(entity+0x84))
        cases.append(f)
    def sample(**fixed):
        max_hp=rng.choice((10,99,1000,5000,12000,99999,rng.randrange(10,200000)))
        f=dict(seed=rng.getrandbits(32),status7c=rng.getrandbits(16),status80=rng.getrandbits(16),status84=rng.getrandbits(16),fuel=rng.choice((0,1,149,150,151,1200,rng.getrandbits(16))),
               max_fuel=rng.choice((1200,1201,0,7,rng.getrandbits(16))),engine_output=rng.getrandbits(8),power_scale=rng.getrandbits(8),
               power_trait0=rng.getrandbits(8),power_trait2=rng.getrandbits(8),command_loadout=rng.choice((0,4,4,5,rng.getrandbits(8))),
               agility=rng.getrandbits(8),defence_loss=rng.getrandbits(8),hp=rng.choice((max_hp,0,1,max_hp-1,rng.randrange(0,max_hp+1),max_hp+5)),max_hp=max_hp,
               hyper_gauge=rng.choice((0,1,10,50,95,250,rng.getrandbits(8))),pilot_level=rng.choice((49,50,51,99,1,rng.getrandbits(8))),
               gear_id=rng.choice((0,1,3,15,0xff,rng.getrandbits(8))),attack_level=rng.choice((0,1,2,3,3,4)),mode_turns=rng.choice((1,2,3)),advanced=rng.random()<0.75)
        f.update(fixed);return f
    for slot in range(3):
        for hp in (5000,4999,4500,4501,1,0):one(slot,**sample(hp=hp,max_hp=5000,pilot_level=60,gear_id=0,advanced=True,hyper_gauge=10))
        for index in range(220):one(slot,**sample())
    return cases


def panel_cases(machine):
    rng=random.Random(0x80089af8);cases=[]
    fixed=[dict(status_icons=0,booster=0,level=0,offence=0,chance=0,defence_loss=0,agility=0),
           dict(status_icons=0xf800,booster=1,level=3,offence=65535,chance=99,defence_loss=255,agility=255),
           dict(status_icons=0x8800,booster=0,level=4,offence=40,chance=7,defence_loss=9,agility=99),
           dict(status_icons=0x1000,booster=1,level=1,offence=10000,chance=10,defence_loss=10,agility=100),
           dict(status_icons=0x07ff,booster=0,level=2,offence=9999,chance=100,defence_loss=100,agility=105),
           dict(status_icons=0x4000,booster=0,level=5,offence=1,chance=12345,defence_loss=99,agility=9),
           dict(status_icons=0x2000,booster=0,level=255,offence=123,chance=65535,defence_loss=1,agility=10)]
    for index in range(150):
        fixed.append(dict(status_icons=rng.getrandbits(16),booster=rng.getrandbits(1),level=rng.choice((0,1,2,3,4,rng.getrandbits(8))),
                          offence=rng.choice((rng.getrandbits(16),rng.randrange(0,1000))),chance=rng.choice((rng.randrange(0,100),rng.getrandbits(16))),
                          defence_loss=rng.getrandbits(8),agility=rng.getrandbits(8)))
    for number,values in enumerate(fixed):
        slot=number%3;machine.reset();machine.turn();entity=ENTITY+slot*0x170
        fuel,maximum=rng.choice(((1170,1200),(0,0),(65535,65535),(9,10000),(rng.getrandbits(16),rng.getrandbits(16))))
        machine.number(entity+0xdc,fuel,'H');machine.number(entity+0xde,maximum,'H')
        machine.number(LATCH+0x1e,values['offence'],'H');machine.number(LATCH+0x24,values['status_icons'],'H');machine.number(LATCH+0x28,values['level'],'B')
        machine.number(LATCH+0x29,values['agility'],'B');machine.number(LATCH+0x2a,values['defence_loss'],'B');machine.number(LATCH+0x2c,values['booster'],'B')
        machine.number(LATCH+0x2e,values['chance'],'H')
        machine.number(BUFFER,number&1)
        machine.call(0x80089af8,slot);machine.call(0x800898f0,slot)
        if number<12:flags=[(1,1)]*45+[(1,0)]*3+[(0,0)]*2
        else:flags=[(1,1),(1,0)]
        frames=[dict(panel=p,decorated=d,glyphs=machine.frame(p,d,False)) for p,d in flags]
        cases.append(dict(values,slot=slot,fuel=fuel,max_fuel=maximum,frames=frames))
    return cases


def decoration_cases(machine):
    runs=[];rng=random.Random(0x80088b80)
    for seed in (0,1,0x12345678,0xdeadbeef,0x8005a1fc,rng.getrandbits(32)):
        machine.reset(seed=seed);machine.turn();frames=[]
        for index in range(1600):
            turn=index>0 and rng.random()<1/250
            if turn:machine.turn()
            decorated=0 if rng.random()<0.03 else 1
            glyphs=machine.frame(0,decorated,True)
            frames.append(dict(turn=turn,decorated=decorated,seed=machine.word(SEED),glyphs=glyphs))
        runs.append(dict(seed=seed,frames=frames))
    return runs


def main():
    root=Path(__file__).resolve().parents[1]
    disc_path=next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')
    dump=next((argument[7:] for argument in sys.argv[1:] if argument.startswith('--dump=')),None)
    with XenogearsDisc(disc_path) as disc:overlay=unpack(disc.file(disc.dirs[1]+14));executable=disc.executable()
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
    machine=Machine(overlay,executable)
    fixture=dict(latch=latch_cases(machine),panel=panel_cases(machine),decoration=decoration_cases(machine))
    panel_glyphs=sum(len(frame['glyphs']) for case in fixture['panel'] for frame in case['frames'])
    frames=sum(len(run['frames']) for run in fixture['decoration']);decoration_glyphs=sum(len(frame['glyphs']) for run in fixture['decoration'] for frame in run['frames'])
    glides=sum(1 for run in fixture['decoration'] for frame in run['frames'] if any(glyph[1]!=160 or glyph[2]!=100 for glyph in frame['glyphs'] if glyph[0]==0xb9))
    lines=[f'XENO_RETAIL_GEAR_PANEL_LATCH_PASS cases={len(fixture["latch"])} booster_cleared={sum(1 for case in fixture["latch"] if case["status80"]&0x8000 and not case["status80_out"]&0x8000)} source=8009a2d4,8009a5ec',
           f'XENO_RETAIL_GEAR_COMMAND_PANEL_PASS cases={len(fixture["panel"])} glyphs={panel_glyphs} source=80089af8',
           f'XENO_RETAIL_GEAR_COCKPIT_DECORATION_PASS runs={len(fixture["decoration"])} frames={frames} off_centre={glides} glyphs={decoration_glyphs} source=80088b80']
    if dump:
        Path(dump).write_text(json.dumps(fixture));print(f'dumped {dump}');print('\n'.join(line.replace('_PASS','_DUMPED') for line in lines));return
    with tempfile.TemporaryDirectory(prefix='xeno-gear-panel-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--gear-command-panel-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=900)
        assert result.returncode==0 and 'XENO_NATIVE_GEAR_COMMAND_PANEL_PASS' in result.stdout and 'XENO_NATIVE_GEAR_COCKPIT_DECORATION_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(''.join(line+'\n' for line in result.stdout.splitlines() if line.startswith('XENO_NATIVE_GEAR_')),end='')
    print('\n'.join(lines))


if __name__=='__main__':main()
