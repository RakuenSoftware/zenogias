"""Retail oracle for enemy reaction programs (program 2) and their published inputs.

Emulates the original battle overlay (disc file dirs[1]+14 at 8006faf0) and the
boot executable under Unicorn; nothing is approximated by a model unless the
model is asserted against that emulation first.

1. 80079840(attacker, target) publishes the AI inputs of an enemy target:
   word[7] (800d342e + e*64) = 80089c08(attacker), bytes[9..13] (800d3439..)
   = 800d2ca4..a8 and byte[14] (800d343e) = 1 when the attacker's current
   target ([800c3eac] + attacker*64 + 3c) is in the defeated mask 800c48e8.
2. 80079ab0(slot) runs the enemy's reaction program on every disc enemy set
   that has one (sets 0..75, program 2) under varied inputs. Each run becomes a
   case for the compiled native decision (tests/domain EnemyDecisionContracts).
3. 80087af0(attacker, input), one party attack input, runs with only the
   target evaluation 800941a4 replaced: the replacement writes a packet and
   then enters the real descriptor writer 80099fb0. The call order evaluation
   -> 80079840 -> 80079ab0 -> 80085c88 (commit) and the effect of a reaction
   on the uncommitted packet are asserted on the original code.
"""
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_enemy import BattleEnemyCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack

BASE=0x8006faf0
ENTITY=0x800ccce8;ENTITY_SIZE=0x170
RETURN=0x801ff000;STACK=0x801fe000
SEED=0x8005a1fc
PROGRAM_AT=0x80140000
ROUTES=0x80130000
STATE=0x80100000
DEAD_POINTER=0x80150000


def phys(address):return address&0x1fffffff


class Machine:
    def __init__(self,overlay,executable):
        from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
        from unicorn import mips_const
        self.r=mips_const;self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);self.cpu.mem_map(0,0x200000)
        load=struct.unpack_from('<I',executable,24)[0];size=struct.unpack_from('<I',executable,28)[0]
        self.cpu.mem_write(phys(load),executable[2048:2048+size]);self.cpu.mem_write(phys(BASE),overlay)
        self.cpu.mem_write(phys(0x800c3eac),struct.pack('<I',STATE));self.cpu.mem_write(phys(0x800d3364),struct.pack('<I',ROUTES))
        self.cpu.mem_write(phys(0x800d2d28),struct.pack('<I',DEAD_POINTER))
        self.calls=[];self.hooks={}
        self.cpu.hook_add(UC_HOOK_CODE,self._code)
    def _code(self,cpu,address,size,data):
        hook=self.hooks.get(address)
        if hook is not None:hook(self)
    def u8(self,address):return self.cpu.mem_read(phys(address),1)[0]
    def u16(self,address):return struct.unpack('<H',self.cpu.mem_read(phys(address),2))[0]
    def u32(self,address):return struct.unpack('<I',self.cpu.mem_read(phys(address),4))[0]
    def w8(self,address,value):self.cpu.mem_write(phys(address),bytes((value&255,)))
    def w16(self,address,value):self.cpu.mem_write(phys(address),struct.pack('<H',value&0xffff))
    def w32(self,address,value):self.cpu.mem_write(phys(address),struct.pack('<I',value&0xffffffff))
    def leave(self,value=None):
        if value is not None:self.cpu.reg_write(self.r.UC_MIPS_REG_V0,value)
        self.cpu.reg_write(self.r.UC_MIPS_REG_PC,self.cpu.reg_read(self.r.UC_MIPS_REG_RA))
    def call(self,function,*arguments,count=200000):
        registers=(self.r.UC_MIPS_REG_A0,self.r.UC_MIPS_REG_A1,self.r.UC_MIPS_REG_A2,self.r.UC_MIPS_REG_A3)
        for register,value in zip(registers,arguments):self.cpu.reg_write(register,value)
        self.cpu.reg_write(self.r.UC_MIPS_REG_RA,RETURN);self.cpu.reg_write(self.r.UC_MIPS_REG_SP,STACK)
        self.cpu.emu_start(function,RETURN,count=count)
        if self.cpu.reg_read(self.r.UC_MIPS_REG_PC)!=RETURN:raise AssertionError(f'{function:#x} did not return.')
        return self.cpu.reg_read(self.r.UC_MIPS_REG_V0)
    # Combatant fields read by the reaction programs and their runner.
    def entity(self,slot,offset):return ENTITY+slot*ENTITY_SIZE+offset
    def place(self,state):
        for slot in range(12):
            data=state['battle_slots'][str(slot)]
            if slot<11:
                self.w8(0x800d2dcc+slot,int(data['filled']));self.w8(0x800d32a1+slot*8,int(data['mounted']))
            self.w8(0x800c3eb7+slot*28,(data.get('hidden_state',0x80) if data['hidden'] else 0));self.w8(0x800c3eb4+slot*28,data['row'])
            if slot<11:
                self.w16(self.entity(slot,0x4c),data['hp']);self.w16(self.entity(slot,0x7c),data['status7c']);self.w16(self.entity(slot,0x84),data['status84'])
                self.w16(self.entity(slot,0x34),data.get('status34',0))
            if 'damage_type' in data:self.w8(0x800d2c88+slot,data['damage_type']);self.w32(0x800d2c54+slot*4,data['damage_amount'])
        self.w32(SEED,state['random_seed'])
        for enemy,memory in state['battle_ai']['enemies'].items():
            index=int(enemy)-3
            for cell,value in memory['bytes'].items():self.w8(0x800d3430+index*64+int(cell),value)
            for cell,value in memory['words'].items():self.w16(0x800d3420+index*64+int(cell)*2,value)
        for origin in range(4):
            for target in range(4):self.w8(ROUTES+0x140+origin*64+target*8,0xff)


def world(seed,enemy):
    slots={str(i):dict(filled=i in (0,1,2,3,4,5),hidden=False,mounted=False,row=0 if i<3 else 1,status7c=0,status84=0,hp=300+i) for i in range(12)}
    slots['11'].update(filled=False,hp=0)
    return dict(random_seed=seed,battle_slots=slots,battle_ai=dict(enemies={str(enemy):dict(bytes={str(i):0 for i in range(16)},words={str(i):0 for i in range(8)})}))


def reaction_programs(disc):
    """Every enemy set and type with a program-2 entry, keyed by the set file."""
    for number in range(76):
        source=disc.file(disc.dirs[13]+number*2)
        if len(source)<0x32:continue
        pointers=struct.unpack_from('<8H',source)
        for enemy_type,table in enumerate(pointers):
            if not 0x32<=table<len(source)-8:continue
            relative=struct.unpack_from('<H',source,table+4)[0]
            if relative in (0,65535) or relative<8:continue
            body=source[table+relative:table+relative+4]
            if body==bytes(4):continue
            yield number,enemy_type,source,table+relative


def publish_oracle(machine,cases):
    """80079840 against an independent statement of its four outputs."""
    checked=0
    for attacker in range(3):
        for target in (1,3,6,10):
            for current in (3,6,10,11):
                for defeated in (0,1<<current if current<11 else 0,0x7ff):
                    descriptor=[(0x11*attacker+target*7+current+k*29)&255 for k in range(5)]
                    e=target-3
                    for k in range(64):machine.w8(0x800d3420+max(e,0)*64+k,0xa5)
                    for k,value in enumerate(descriptor):machine.w8(0x800d2ca4+k,value)
                    machine.w16(0x800c48e8,defeated);machine.w8(STATE+attacker*64+0x3c,current)
                    machine.call(0x80079840,attacker,target)
                    if target<3:
                        assert all(machine.u8(0x800d3420+k)==0xa5 for k in range(64)),'A party target received enemy inputs.'
                        continue
                    memory=bytes(machine.cpu.mem_read(phys(0x800d3420+e*64),64))
                    expected=bytearray([0xa5]*64)
                    expected[0xe:0x10]=struct.pack('<H',1<<attacker)
                    expected[0x19:0x1e]=bytes(descriptor)
                    expected[0x1e]=int(current<11 and bool(defeated&(1<<current)))
                    assert memory==bytes(expected),(attacker,target,current,defeated,memory.hex(),bytes(expected).hex())
                    checked+=1
    print(f'XENO_REACTION_PUBLISH_SOURCE_PASS cases={checked} word7=attacker_mask bytes9_13=800d2ca4 byte14=current_target_defeated party_target_untouched=1')


def reaction_oracle(machine,disc,cases):
    """Run 80079ab0 on every disc reaction program; record native cases."""
    programs=0;runs=0;rejected=[];queued=0;ends=0;misses=0
    for number,enemy_type,source,entry in reaction_programs(disc):
        slot=3+(enemy_type%8 if enemy_type<8 else 0)
        slot=min(slot,10)
        try:compiled=BattleEnemyCompiler.from_enemy_set(source,enemy_type,slot,program=2)
        except ValueError as error:rejected.append((number,enemy_type,str(error)));continue
        if compiled is None:continue
        try:catalog=compiled.compile()
        except ValueError as error:rejected.append((number,enemy_type,str(error)));continue
        programs+=1;e=slot-3
        variants=[]
        for seed in (0,1,77,0x12345678):
            for descriptor in (0x00,0x10,0x40,0x11,0x80):
                for flags in (0,2):
                    variants.append((seed,descriptor,flags))
        for index,(seed,descriptor,flags) in enumerate(variants):
            state=world(seed,slot)
            if slot not in (3,4,5):state['battle_slots'][str(slot)].update(filled=True)
            memory=state['battle_ai']['enemies'][str(slot)]
            for cell in range(16):memory['bytes'][str(cell)]=(index*37+cell*11)&255 if cell not in (9,11,14) else 0
            memory['bytes']['9']=descriptor;memory['bytes']['11']=flags
            for cell in (0,1,3,4):memory['bytes'][str(cell)]=(0,1,2,0x80,0xff,0xc0,0xd0,0xa4,6)[(index+cell)%9]
            for cell in range(8):memory['words'][str(cell)]=(1<<(index%3)) if cell==7 else ((1<<((index+cell)%6))|((index*cell)&0x700))
            state['battle_slots'][str(slot)].update(damage_type=index%3,damage_amount=40+index,hp=(0,1,500)[index%3])
            machine.place(state)
            machine.w32(0x800d3408+e*64,PROGRAM_AT+entry);machine.cpu.mem_write(phys(PROGRAM_AT),source)
            machine.w8(0x800c3d18+e*4,1)
            for k in range(0x100):machine.w8(0x800d2e5c+k,0xee)
            appended=[]
            machine.hooks[0x800793f0]=lambda m:(appended.append(m.cpu.reg_read(m.r.UC_MIPS_REG_A0)),m.leave())
            result=machine.call(0x80079ab0,slot)&255
            del machine.hooks[0x800793f0]
            contexts=bytes(machine.cpu.mem_read(phys(0x800d2e5c),0x100))
            leading=0
            while leading<32 and contexts[leading*8]!=0:leading+=1
            assert appended==([slot] if contexts[0] else []),(number,enemy_type,appended)
            expected=[(['random_seed'],machine.u32(SEED)),(['battle_ai','reaction_ends_turn'],result),(['battle_ai','plan_length'],leading)]
            expected+=[(['battle_ai','enemies',str(slot),'bytes',str(cell)],machine.u8(0x800d3430+e*64+cell)) for cell in range(16)]
            expected+=[(['battle_ai','enemies',str(slot),'words',str(cell)],machine.u16(0x800d3420+e*64+cell*2)) for cell in range(8)]
            expected+=[(['battle_ai','contexts',str(row),str(column)],contexts[row*8+column]) for row in range(min(32,leading+1)) for column in range(8)]
            expected+=[(['battle_slots',str(slot),'damage_type'],machine.u8(0x800d2c88+slot)),(['battle_slots',str(slot),'damage_amount'],machine.u32(0x800d2c54+slot*4))]
            expected+=[(['battle_layout','accessible',str(origin),str(target)],int(machine.u8(ROUTES+0x140+origin*64+target*8)==0)) for origin in range(4) for target in range(4)]
            # 80079ab0 zeroes all 0x100 context bytes before it runs.
            assert all(value==0 for value in contexts[(leading+1)*8:]) or leading==32
            queued+=bool(leading);ends+=result;misses+=machine.u8(0x800d2c88+slot)==4 and index%3!=4
            state['battle_ai']['reaction_slot']=slot
            cases.append(dict(name=f'reaction_{number}_{enemy_type}_{index}',catalog=[catalog],world=state,configuration=dict(transition_budget=1024),expected=[dict(path=path,value=value) for path,value in expected]))
            runs+=1
    for item in rejected:print('XENO_REACTION_REJECTED',*item)
    print(f'XENO_REACTION_PROGRAM_SOURCE_PASS programs={programs} runs={runs} queued_runs={queued} ends_turn_runs={ends} rejected={len(rejected)}')
    return rejected


def gate_oracle(machine,source,entry):
    """80079ab0 returns 0 untouched for a dead (+7c 8000) target without +34 bit 800."""
    results=[]
    for status,flag,enabled in ((0x8000,0,1),(0x8000,0x800,1),(0,0,1),(0,0,0),(0x4000,0,1)):
        machine.w16(machine.entity(3,0x7c),status);machine.w16(machine.entity(3,0x34),flag);machine.w8(0x800c3d18,enabled)
        machine.w32(0x800d3408,PROGRAM_AT+entry);machine.cpu.mem_write(phys(PROGRAM_AT),source)
        for k in range(0x100):machine.w8(0x800d2e5c+k,0xee)
        for k in range(16):machine.w8(0x800d3430+k,0)
        machine.w8(0x800d3439,0x40)
        result=machine.call(0x80079ab0,3)&255
        ran=machine.u8(0x800d3433)==0xff
        results.append((status,flag,enabled,ran,machine.u8(0x800d2e5c),machine.u8(0x800d2e5d)))
    # Dead without the bit: nothing runs and the context bytes stay as they were.
    assert results[0][3:]==(False,0xee,0xee),results[0]
    # Dead with the bit, alive and stunned enemies run their program.
    assert results[1][3] and results[2][3] and results[4][3],results
    # Without the program flag only the first context byte is cleared.
    assert results[3][3:]==(False,0,0xee),results[3]
    print('XENO_REACTION_GATE_SOURCE_PASS dead_without_34_800=skipped dead_with_34_800=runs program_flag_off=first_context_byte_only')


def attack_oracle(machine,vargas,entry):
    """80087af0 with only the evaluation 800941a4 replaced."""
    outcomes=[]
    # A reaction that turns the uncommitted packet into a miss, one that ends the turn, and Vargas.
    synthetic={'miss':bytes.fromhex('80000000 69000000 fdffffff'),'ends':bytes.fromhex('80000000 62000000 fdffffff'),'delay':bytes.fromhex('80000000 01040000 01000e00 fdffffff')}
    for name,(source,start) in dict(vargas=(vargas,entry),**{key:(code,0) for key,code in synthetic.items()}).items():
        for gear,descriptor,element in ((-1,(0x10,0x02,0x00,0x05),0x3000),(-1,(0x40,0x00,0x01,0x00),0x7000),(-1,(0x22,0x01,0x00,0x07),0),(7,(0x10,0x00,0x00,0x00),0x5000)):
            machine.calls=[]
            attacker,target=0,3
            state=world(5,target);machine.place(state)
            # A Gear input (80083f00): the caller leaves the record in +2dc and 80087af0 adds one.
            machine.w8(0x800d32a1+attacker*8,int(gear>=0))
            for k in range(64):machine.w8(0x800d3420+k,0)
            machine.w8(0x800c3e18,1)
            machine.w8(STATE+0x2dc,max(gear,0));machine.w8(STATE+0x2da,2);machine.w8(STATE+attacker*64+0x3c,target)
            machine.w32(0x800d3408,PROGRAM_AT+start);machine.cpu.mem_write(phys(PROGRAM_AT),source);machine.w8(0x800c3d18,1)
            gearAt=0x80170000
            if gear<0:machine.w16(machine.entity(attacker,0x8c),element);machine.w16(machine.entity(attacker,0x8e),0);machine.w16(gearAt+0x84,0)
            else:machine.w16(machine.entity(attacker,0x8c),0);machine.w16(machine.entity(attacker,0x8a),0);machine.w16(gearAt+0x84,element)
            machine.w32(0x800d2d6c,gearAt)
            machine.w16(0x800c48e8,1<<target)
            hp=machine.u16(machine.entity(target,0x4c))
            recordAt=0x80160000;machine.cpu.mem_write(phys(recordAt),bytes(0x20)+bytes(descriptor)+bytes(8))
            def evaluate(m,recordAt=recordAt,attacker=attacker,target=target,writer=0x8009c9c4 if gear>=0 else 0x80099fb0):
                # Replacement for 800941a4: one damage packet, then the real
                # descriptor writer 80099fb0 returning to 800941a4's caller.
                m.calls.append(('evaluate',m.u8(0x800d2ca9),m.u16(0x800d2c94),m.u8(0x800d2caa),m.u16(0x800c48e8)))
                m.w32(0x800d2c54+target*4,25);m.w8(0x800d2c88+target,0)
                m.w32(0x800c3dfc,recordAt);m.w32(0x800c3e00,ENTITY+attacker*ENTITY_SIZE);m.w32(0x800c34b0,ENTITY)
                m.cpu.reg_write(m.r.UC_MIPS_REG_PC,writer)
            machine.hooks={0x800941a4:evaluate,
                0x80079840:lambda m:m.calls.append(('publish',m.cpu.reg_read(m.r.UC_MIPS_REG_A0)&255,m.cpu.reg_read(m.r.UC_MIPS_REG_A1)&255)),
                0x80079ab0:lambda m:m.calls.append(('reaction',m.cpu.reg_read(m.r.UC_MIPS_REG_A0)&255,m.u8(0x800d2c88+3),m.u16(m.entity(3,0x4c)))),
                0x80085c88:lambda m:m.calls.append(('commit',m.u8(0x800d2c88+3)))}
            # Input 1 (the first strength) from chain state 0: 800c34b3[0*3+1] is the next state.
            result=machine.call(0x80087af0,attacker,1,count=2000000)&255
            machine.hooks={}
            kinds=[call[0] for call in machine.calls]
            assert kinds==['evaluate','publish','reaction','commit'],machine.calls
            chain=machine.u8(STATE+0x2dc)
            assert machine.calls[0][3]==chain-1 and machine.calls[0][4]==0,(machine.calls[0],chain)
            published=[machine.u8(0x800d3439+k) for k in range(6)]
            elemental=descriptor[2] if descriptor[2]&0x3f else descriptor[2]|(element>>12)
            assert published==[descriptor[0],descriptor[1],elemental,descriptor[3],chain-1,0],(name,published,descriptor)
            assert machine.u16(0x800d342e)==1,'word[7] is not the attacker mask.'
            assert machine.calls[2][2]==0 and machine.calls[2][3]==hp,'The reaction saw a committed packet.'
            after=machine.u16(machine.entity(target,0x4c))
            if name=='miss':assert machine.calls[3][1]==4 and after==hp and result==0,(machine.calls,after,hp)
            elif name=='ends':assert after==hp-25 and result==1,(after,hp,result)
            else:assert after==hp-25 and result==0,(name,after,hp,result)
            queued=[machine.u8(0x800c402f+index*0x48) for index in range(2,6)]
            if gear>=0:assert chain==gear+1 and published[4]==gear,(chain,published)
            outcomes.append((name,gear,published,machine.u8(0x800d3433),machine.u8(0x800d3434),queued[:3],result))
    for outcome in outcomes:print('XENO_REACTION_ATTACK',*outcome)
    vargas_runs=[outcome for outcome in outcomes if outcome[0]=='vargas']
    # Vargas: byte9 0x10 -> byte3 0x80, 0x40 -> byte3 0xff, otherwise byte4 + 1.
    assert [run[3] for run in vargas_runs][:2]==[0x80,0xff] and vargas_runs[2][4]==1 and vargas_runs[3][3]==0x80,vargas_runs
    delay=[outcome for outcome in outcomes if outcome[0]=='delay']
    # The reaction's queue record follows the attack record (index 2): record 3 is a delay record.
    assert all(run[5][1]!=0xff for run in delay),delay
    print(f'XENO_REACTION_ATTACK_SOURCE_PASS runs={len(outcomes)} order=evaluate,publish,reaction,commit defeated_mask_cleared=1 miss_before_commit=1 ends_turn_return=1 descriptor_element=foot,gear gear_record=2dc vargas=1')


def main():
    root=Path(__file__).resolve().parents[1]
    disc_path=next((Path(argument.split('=',1)[1]) for argument in sys.argv if argument.startswith('--disc=')),root/'disc1.bin')
    cases=[]
    with XenogearsDisc(disc_path) as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));executable=disc.executable()
        machine=Machine(overlay,executable)
        publish_oracle(machine,cases)
        vargas=disc.file(disc.dirs[13]+3*2);table=struct.unpack_from('<8H',vargas)[5];entry=table+struct.unpack_from('<H',vargas,table+4)[0]
        assert entry==0xfe6
        gate_oracle(Machine(overlay,executable),vargas,entry)
        attack_oracle(Machine(overlay,executable),vargas,entry)
        reaction_oracle(Machine(overlay,executable),disc,cases)
        # The installed Vargas battle (field 199, formation 5) for the native turn-cycle contract.
        from asset_pipeline.battle_assets import BattleAssetImporter
        vargas_package=BattleAssetImporter(disc,199,5).native_combat()
        assert [(decision['source']['slot'],decision['source']['program']) for decision in vargas_package['decisions']]==[(3,0),(3,2),(3,3)]
        # The same encounter with a reaction that executes opcode 62 (sets 18 and 45 reach it; their battles do
        # not install): 80079ab0 returns 1 and the on-foot caller 80081fac closes the attacker's turn.
        import copy
        ending=copy.deepcopy(vargas_package);code=bytes.fromhex('80000000 62000000 fdffffff')
        compiler=BattleEnemyCompiler(code,0,len(code),3);compiler.program=2;flow=compiler.compile()
        original=next(decision for decision in ending['decisions'] if decision['source']['program']==2)
        flow.update({key:original[key] for key in ('repeatable','when','on_end')})
        ending['decisions']=[flow if decision is original else decision for decision in ending['decisions']]
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(cases));print(f'XENO_REACTION_CASES_EXPORTED cases={len(cases)}');return
    if '--no-native' in sys.argv:return
    with tempfile.TemporaryDirectory(prefix='xeno-enemy-reactions-') as temporary:
        fixture=Path(temporary)/'reaction-cases.json';fixture.write_text(json.dumps(cases))
        encounter=Path(temporary)/'vargas.json';encounter.write_text(json.dumps(vargas_package))
        ends=Path(temporary)/'vargas-ends.json';ends.write_text(json.dumps(ending))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--enemy-cases='+str(fixture),'--reaction-encounter='+str(encounter),'--reaction-ends-encounter='+str(ends)],cwd=root,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_ENEMY_DECISIONS_PASS' in result.stdout and 'XENO_REACTION_ENCOUNTER_PASS' in result.stdout and 'XENO_REACTION_ENDS_TURN_PASS' in result.stdout,result.stdout+result.stderr
        for line in result.stdout.splitlines():
            if line.startswith(('XENO_NATIVE_ENEMY_DECISIONS_PASS','XENO_REACTION_')):print(line)


if __name__=='__main__':main()
