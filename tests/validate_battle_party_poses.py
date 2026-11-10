"""Run the retail routines that pose the party at the start and end of a battle and compare them with the converter.

    .venv/bin/python tests/validate_battle_party_poses.py disc1.bin

Battle end, 800b853c(outcome) (called from 800715f4 after the event's closing run, before the result program):
outcome 0 (victory) and 2 (escape) pose every party sprite in 800ccb3c[0..2] whose current animation (+0xaf) is not the
death animation 0x15; outcome 1 (defeat, or a victory whose event set 800d2d50) poses nobody. Battle load, disc file
2615 801e6bdc..801e6c48: when the entry mode byte 800d36b8 (800b8098) is 0 every party sprite takes the opening
animation. The routines run unmodified in an emulator; their callees are recorded and returned from:
800245d8 (sprite animation), 800bfc80 (retire the sprite's child effects), 800b39c0 (fader), 800be790 (one frame),
800bc404 (battle camera on an actor mask), 800ba8f4 (ground the sprite).

Opening flight: for every party sprite bank, animation 0x17 runs with the retail handlers of each operation that moves
the sprite (kernel 8001fbe4 for bc d8/a9/aa/a3/a1/8a, battle 800ba768 for op 89, mover 80022cdc per tick) on a flat
floor, in both facings, and the converted drawing program (BattleEffectCompiler.party_opening) must issue the same
operations with the same values; the retail landing comes after exactly the flight ticks the converted jump computes.
Gear bodies: the only store of a sprite into 800ccb3c is 801e6890 (801e67a4), so no Gear is posed.
"""
import hashlib
import math
import struct
import sys
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack

PARTY=0x800ccb3c
STUBS={0x800245d8:'animation',0x800bfc80:'retire_children',0x800b39c0:'fader',0x800be790:'frame',0x800bc404:'camera',0x800ba8f4:'ground'}


def machine(executable,overlay,loader):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size])
    cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x1e4000,loader)
    return cpu


def run(cpu,start,stop,arguments=(),limit=20000):
    from unicorn import UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP
    calls=[]
    def stub(machine,address,size,context):
        a=[machine.reg_read(register) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3)]
        stack=struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+0x10)&0x1fffffff,4))[0]
        calls.append((STUBS[address],*a,stack))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    for address in STUBS:cpu.hook_add(UC_HOOK_CODE,stub,begin=address,end=address)
    for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1),arguments):cpu.reg_write(register,value&0xffffffff)
    reached=[]
    def finish(machine,address,size,context):reached.append(address);machine.emu_stop()
    cpu.hook_add(UC_HOOK_CODE,finish,begin=stop,end=stop)
    cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    cpu.emu_start(start,0x801ff000,count=limit)
    assert reached==[stop],hex(cpu.reg_read(UC_MIPS_REG_PC))
    return calls


def party(cpu,animations):
    """Party sprites at 80110000+slot*0x200 with their current animation byte; None leaves the slot empty."""
    pointers=[]
    for slot,animation in enumerate(animations):
        if animation is None:pointers.append(0);continue
        sprite=0x80110000+slot*0x200;cpu.mem_write((sprite&0x1fffffff)+0xaf,bytes([animation&255]));pointers.append(sprite)
    cpu.mem_write(PARTY&0x1fffffff,struct.pack('<3I',*pointers))
    return pointers


HOME=(0x200,-0x40,0x80)
GROUND_STUBS=(0x800a5914,0x800a579c,0x800a5870)


def call(cpu,function,arguments,limit=200000):
    """Run one routine to its return. The ground lookups answer a flat floor at the home height."""
    from unicorn import UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0
    if not getattr(cpu,'ground_hooked',False):
        def ground(machine,address,size,context):
            if address==0x800a5870:
                vector=machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff;machine.mem_write(vector+2,struct.pack('<h',HOME[1]))
            machine.reg_write(UC_MIPS_REG_V0,0);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        for address in GROUND_STUBS:cpu.hook_add(UC_HOOK_CODE,ground,begin=address,end=address)
        # The two GTE routines the jump uses: Square0 (8004a414, MAC = IR*IR per component) and SquareRoot0
        # (80048c4c); the emulator has no coprocessor 2.
        def square(machine,address,size,context):
            source,target=(machine.reg_read(register)&0x1fffffff for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1))
            values=struct.unpack('<3i',machine.mem_read(source,12))
            machine.mem_write(target,struct.pack('<3i',*(((value<<16)>>16)**2 for value in values)))
            machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        def root(machine,address,size,context):
            machine.reg_write(UC_MIPS_REG_V0,math.isqrt(machine.reg_read(UC_MIPS_REG_A0)));machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,square,begin=0x8004a414,end=0x8004a414);cpu.hook_add(UC_HOOK_CODE,root,begin=0x80048c4c,end=0x80048c4c)
        cpu.ground_hooked=True
    for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2),arguments):cpu.reg_write(register,value&0xffffffff)
    cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    cpu.emu_start(function,0x801ff000,count=limit)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000,hex(cpu.reg_read(UC_MIPS_REG_PC))


def opening_flight(executable,overlay,loader,raw,mirrored):
    """Run party animation 0x17 with the retail handlers up to its landing. The sprite VM's own control flow (frames,
    calls, waits) is followed here; every operation that moves the sprite runs its handler: the kernel table
    800183d8 (8001fbe4) for bc/a9/aa/a3/a1/8a, battle 800ba768 for 89, and the per-tick mover 80022cdc (horizontal
    step, then 80022b2c's vertical step and ground contact). The core is a battle party sprite: scale +2c and
    +82 0x2000 (the converter's scale 2 and velocity unit), speed 0x100 in +ac, +3a cleared (80023840)."""
    cpu=machine(executable,overlay,loader);core=0x80110000;base=core&0x1fffffff
    cpu.mem_write(base,struct.pack('<3i',HOME[0]<<16,HOME[1]<<16,HOME[2]<<16))
    cpu.mem_write(base+0x2c,struct.pack('<h',0x2000));cpu.mem_write(base+0x82,struct.pack('<h',0x2000))
    cpu.mem_write(base+0xac,struct.pack('<I',0x100<<7|(4 if mirrored else 0)))
    call(cpu,0x800ba8f4,(core,))
    word=lambda offset:struct.unpack('<i',cpu.mem_read(base+offset,4))[0]
    half=lambda offset:struct.unpack('<h',cpu.mem_read(base+offset,2))[0]
    assert half(0x84)==HOME[1]
    animations=struct.unpack_from('<I',raw,4)[0]
    header=animations+struct.unpack_from('<H',raw,animations+2+0x17*2)[0]
    pc=header+2+struct.unpack_from('<H',raw,header+2)[0];calls=[];tick=0;events=[]
    def advance(ticks):
        nonlocal tick
        for _ in range(ticks):call(cpu,0x80022cdc,(core,));tick+=1
    operand=0x801fd000
    def kernel(op,arguments):
        cpu.mem_write(operand&0x1fffffff,bytes(arguments));call(cpu,0x8001fbe4,(core,op,operand))
    while True:
        op=raw[pc];start=pc;pc+=1
        if op==0xe2:calls.append(pc+2);pc=start+struct.unpack_from('<h',raw,pc)[0]
        elif op==0x85:pc=calls.pop()
        elif op==0xbe:advance(((struct.unpack_from('<H',raw,pc)[0]>>11)&15)+1);pc+=2
        elif op<0x40:advance((op&15)+1)
        elif op==0xbc:
            kernel(op,raw[pc:pc+1]);events.append(('bc',raw[pc],(half(0xa0),half(0xa2),half(0xa4)),(half(2),half(6),half(0xa))));pc+=1
        elif op in (0xa9,0xaa):
            before=(word(0),word(4));kernel(op,raw[pc:pc+1]);pc+=1
            events.append((hex(op),(word(0)-before[0])>>16,(word(4)-before[1])>>16))
        elif op==0xa3:kernel(op,raw[pc:pc+1]);pc+=1;events.append(('a3',word(0x1c)))
        elif op==0xa1:kernel(op,raw[pc:pc+1]);pc+=1;events.append(('a1',word(0x10)))
        elif op==0x89:
            vy,gravity=word(0x10),word(0x1c);origin=(word(0),word(4),word(8))
            call(cpu,0x800ba768,(core,));events.append(('89',tick,vy,gravity,origin,(word(0xc),word(0x10),word(0x14),word(0x18))))
        elif op==0x86:
            while word(0x10)<0:advance(1)
        elif op==0x87:
            while half(6)<half(0x84):advance(1)
        elif op==0x8a:kernel(op,b'');events.append(('landed',tick,(word(0),word(4),word(8)),(word(0xc),word(0x14))));return events
        elif op==0xb0:pc+=1
        elif op==0xcc:pc+=2
        elif op==0xa7:advance(raw[pc]+2);pc+=1
        else:raise AssertionError(f'unexpected opening operation {op:#x} at {start:#x}')


def check_openings(disc,executable,overlay,loader):
    """Each party sprite's opening flight against its converted drawing program."""
    from asset_pipeline.battle_effects import BattleEffectCompiler
    from asset_pipeline.character_assets import CharacterAssetImporter
    from asset_pipeline.rig_assets import RigAssetImporter
    K=65536*64;checked=0;landings=set()
    for character,number in enumerate(BattleAssetImporter.PARTY_SPRITE_FILES):
        raw=disc.file(disc.dirs[45]+number-2)
        effects=BattleEffectCompiler(disc,{},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        bank=f'party.base.{character}';effects.sources[bank]=RigAssetImporter.parts(raw)[0];effects.sprites[bank]=CharacterAssetImporter(raw,motion_hz=60,view_axis='x',mirror_positive=True)
        root=effects.party_opening(character,0,BattleAssetImporter.PARTY_POSES['opening'])
        flow=next(flow for flow in effects.catalog if flow['id']==root['flow']['id'])
        ordered=sorted((key for key in flow['nodes'] if not key.endswith('.waiting')),key=int)
        converted=[];commands=[command for key in ordered for edge in flow['nodes'][key]['transitions'] for command in edge.get('commands',[])]
        landing=next(index for index,command in enumerate(commands) if command['type']=='actor.motion_wait' and command['args']['component']=='ground_clearance')
        for command in commands[:landing]:
            args=command['args']
            if command['type']=='actor.offset':converted.append(('offset',round(args['offset']['x']*64),round(args['offset']['y']*64),bool(args.get('mirror_x'))))
            elif command['type']=='actor.motion' and args.get('capture_destination'):converted.append(('capture',args['destination_from_actor']==root['actor']))
            elif command['type']=='actor.motion' and args.get('ballistic'):converted.append(('ballistic',))
            elif command['type']=='actor.motion' and 'velocity_y' in args:converted.append(('vy',round(-args['velocity_y']*K/60)))
            elif command['type']=='actor.motion' and 'acceleration' in args:converted.append(('gravity',round(-args['acceleration'][1]*K/3600)))
        for mirrored in (False,True):
            events=opening_flight(executable,overlay,loader,raw,mirrored)
            expected=[]
            for event in events:
                if event[0]=='bc':
                    assert event[1]==0xd8 and event[2]==event[3]==HOME,event
                    expected.append(('capture',True))
                elif event[0]=='0xa9':expected.append(('offset',-event[1] if mirrored else event[1],0,True))
                elif event[0]=='0xaa':expected.append(('offset',0,-event[2],False))
                elif event[0]=='a3':expected.append(('gravity',event[1]))
                elif event[0]=='a1':expected.append(('vy',event[1]))
                elif event[0]=='89':
                    expected.append(('ballistic',))
                    _,launch,vy,gravity,origin,velocity=event
                    flight=-((vy*2)//gravity if vy*2*gravity>=0 else -((-vy*2)//gravity))
                    assert flight>0
                elif event[0]=='landed':
                    _,landed,position,_=event
                    # The converted jump (FieldSceneMotion Ballistic) aims at the recorded destination, the
                    # home position, and lands after the same flight ticks.
                    assert position[1]==HOME[1]<<16 and abs((position[0]>>16)-HOME[0])<=1 and position[2]>>16==HOME[2],(character,position)
                    landings.add((character,landed-launch,flight))
            assert converted==expected[:len(converted)] and len(converted)==len(expected),(character,mirrored,converted,expected)
            checked+=1
    print(f'XENO_PARTY_OPENING_FLIGHT characters={len(BattleAssetImporter.PARTY_SPRITE_FILES)} runs={checked} landings={sorted({(ticks,flight) for _,ticks,flight in landings})}')
    for _,ticks,flight in landings:assert ticks in (flight,flight+1),landings
    return checked


def party_sprite_writers(overlay,loader):
    """Every store into the party/enemy sprite table 800ccb3c (800c3eb0+8c8c) in the battle overlay and its loader:
    returns (address, stored register) for the stores of a value other than zero."""
    from capstone import Cs,CS_ARCH_MIPS,CS_MODE_MIPS32,CS_MODE_LITTLE_ENDIAN
    md=Cs(CS_ARCH_MIPS,CS_MODE_MIPS32|CS_MODE_LITTLE_ENDIAN);md.skipdata=True;found=[]
    for base,code in ((0x8006faf0,overlay),(0x801e4000,loader)):
        instructions=list(md.disasm(code,base))
        for index,instruction in enumerate(instructions):
            if instruction.mnemonic=='ori' and instruction.op_str.endswith('$zero, 0x8c8c'):
                offset=instruction.op_str.split(',')[0];pointer=None
                for following in instructions[index+1:index+8]:
                    operands=[part.strip() for part in following.op_str.split(',')]
                    if following.mnemonic=='addu' and offset in operands[1:] and pointer is None:pointer=operands[0];continue
                    if following.mnemonic not in ('sw','sh','sb') and operands[0] in (offset,pointer):break
                    if following.mnemonic=='sw' and pointer and operands[1]==f'({pointer})' and operands[0]!='$zero':found.append((following.address,operands[0]))
    return found


def main():
    root=Path(__file__).resolve().parents[1]
    disc_path=next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')
    with XenogearsDisc(disc_path) as disc:
        executable=disc.executable();overlay=unpack(disc.file(disc.dirs[1]+14));loader=disc.file(2615)
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    poses=BattleAssetImporter.PARTY_POSES;checked=0
    # Battle end. Party member 1 is down (animation 0x15); slot 2 is empty.
    for outcome,name in ((0,'victory'),(1,'defeat'),(2,'escape')):
        cpu=machine(executable,overlay,loader);sprites=party(cpu,(1,0x15,None))
        calls=run(cpu,0x800b853c,0x800b8684,(outcome,))
        posed=[(call[1],call[2]) for call in calls if call[0]=='animation']
        expected=poses.get(name)
        standing=[sprite for sprite,animation in zip(sprites,(1,0x15,None)) if animation is not None and animation!=poses['down']]
        assert posed==([(sprite,expected) for sprite in standing] if expected is not None else []),(name,posed)
        if name=='victory':assert [call[1:4] for call in calls if call[0]=='retire_children']==[(sprite,0,2) for sprite in standing]
        if name=='escape':
            fader=[call for call in calls if call[0]=='fader']
            assert fader==[('fader',0x28,2,0xff,0xff,0xff)] and poses['escape_frames']==0x28,fader
            assert sum(call[0]=='frame' for call in calls)==poses['escape_frames']
            # The fader is raised before the party turns, and the frames run after it.
            assert [call[0] for call in calls].index('fader')<[call[0] for call in calls].index('animation')
        checked+=1
        print(f'XENO_PARTY_POSE_END outcome={name} posed={[hex(value) for _,value in posed]} skipped_down=1 calls={[call[0] for call in calls if call[0]!="frame"]}')
    # Battle load: the opening animation for every party sprite, but only in entry mode 0.
    for mode in range(6):
        cpu=machine(executable,overlay,loader);sprites=party(cpu,(1,0x15,None));cpu.mem_write(0xd36b8,bytes([mode]))
        calls=run(cpu,0x801e6bdc,0x801e6c4c)
        posed=[(call[1],call[2]) for call in calls if call[0]=='animation']
        expected=[(sprite,poses['opening']) for sprite in sprites if sprite] if mode==poses['opening_entry_mode'] else []
        assert posed==expected,(mode,posed)
        assert [call[1] for call in calls if call[0]=='ground']==[sprite for sprite,_ in expected]
        checked+=1
    # The opening grounds the sprite and records its own position as its destination before the animation starts.
    cpu=machine(executable,overlay,loader);sprites=party(cpu,(1,None,None))
    cpu.mem_write((sprites[0]&0x1fffffff)+2,struct.pack('<hhhhh',HOME[0],0,HOME[1],0,HOME[2]))
    run(cpu,0x801e6bdc,0x801e6c4c)
    assert struct.unpack('<3h',cpu.mem_read((sprites[0]&0x1fffffff)+0xa0,6))==HOME
    with XenogearsDisc(disc_path) as disc:checked+=check_openings(disc,executable,overlay,loader)
    # Only 801e67a4 (801e6890) fills the table, called for the on-foot party slots (801e6b2c: slot byte +8, mounted,
    # is zero) and the enemy sprites (801e6770). A Gear body has no entry, so neither the opening nor the end poses
    # reach it; the battle overlay only clears entries.
    writers=party_sprite_writers(overlay,loader)
    assert writers==[(0x801e6890,'$a1')],writers
    print(f'XENO_PARTY_POSE_GEAR_BODIES sprite_table_writers={[hex(address) for address,_ in writers]} gear_bodies_posed=0')
    print(f'XENO_PARTY_POSE_OPENING mode={poses["opening_entry_mode"]} animation={poses["opening"]:#x} other_modes=none down_included=1')
    print(f'XENO_PARTY_POSES_PASS cases={checked} victory={poses["victory"]:#x} escape={poses["escape"]:#x} escape_frames={poses["escape_frames"]:#x} opening={poses["opening"]:#x} down={poses["down"]:#x}')


if __name__=='__main__':main()
