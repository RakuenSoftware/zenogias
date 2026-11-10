"""Run the retail routines that pose the party at the start and end of a battle and compare them with the converter.

    .venv/bin/python tests/validate_battle_party_poses.py disc1.bin

Battle end, 800b853c(outcome) (called from 800715f4 after the event's closing run, before the result program):
outcome 0 (victory) and 2 (escape) pose every party sprite in 800ccb3c[0..2] whose current animation (+0xaf) is not the
death animation 0x15; outcome 1 (defeat, or a victory whose event set 800d2d50) poses nobody. Battle load, disc file
2615 801e6bdc..801e6c48: when the entry mode byte 800d36b8 (800b8098) is 0 every party sprite takes the opening
animation. The routines run unmodified in an emulator; their callees are recorded and returned from:
800245d8 (sprite animation), 800bfc80 (retire the sprite's child effects), 800b39c0 (fader), 800be790 (one frame),
800bc404 (battle camera on an actor mask), 800ba8f4 (ground the sprite).
"""
import hashlib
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


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(next((argument for argument in sys.argv[1:] if not argument.startswith('--')),root/'disc1.bin')) as disc:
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
    print(f'XENO_PARTY_POSE_OPENING mode={poses["opening_entry_mode"]} animation={poses["opening"]:#x} other_modes=none down_included=1')
    print(f'XENO_PARTY_POSES_PASS cases={checked} victory={poses["victory"]:#x} escape={poses["escape"]:#x} escape_frames={poses["escape_frames"]:#x} opening={poses["opening"]:#x} down={poses["down"]:#x}')


if __name__=='__main__':main()
