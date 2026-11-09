"""Compare Gear invocation recipients and targets with the owned US handler."""
import hashlib
from pathlib import Path
import struct
import sys
from types import SimpleNamespace
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_FP,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_S0,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S6,UC_MIPS_REG_V1,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.gear_events import GearEventCompiler


def main():
    with XenogearsDisc(sys.argv[1]) as disc:overlay=unpack(disc.file(38))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
    source_cases=0
    for action in (0,38,67):
        machine=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);machine.mem_map(0,0x200000);machine.mem_write(0x6faf0,overlay)
        machine.mem_write(0x120008,struct.pack('<I',0x80140000));machine.mem_write(0x120208,struct.pack('<I',0x80141000))
        machine.mem_write(0x140000+action*4,struct.pack('<I',0x80150000));machine.mem_write(0x141000+action*4,struct.pack('<I',0x80151000));machine.mem_write(0xc3e30,struct.pack('<H',1<<5))
        machine.hook_add(UC_HOOK_CODE,lambda m,*_:m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA)),begin=0x800aad54,end=0x800aad54)
        for register,value in ((UC_MIPS_REG_A0,0x80120000),(UC_MIPS_REG_A1,0x80120200),(UC_MIPS_REG_A2,0),(UC_MIPS_REG_A3,action),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):machine.reg_write(register,value)
        machine.emu_start(0x800aa934,0x801ff000,count=1000)
        assert struct.unpack('<I',machine.mem_read(0x120010,4))[0]==0x80151000
        assert struct.unpack('<H',machine.mem_read(0x12010a,2))[0]==1<<5
        actor_actions=[[]]+[b'actor' for _ in range(80)];source_actions=[[]]+[b'source' for _ in range(80)]
        own=SimpleNamespace(data2=[actor_actions,b''],parts=lambda value:value);source=SimpleNamespace(data2=[source_actions,b''],parts=lambda value:value)
        converted=GearEventCompiler(own,action,'0',target='5',script_rig=source)
        assert converted.code==b'source' and converted.target=='5' and converted.poses==[]
        source_cases+=1
    null_cases=0
    for recipient,source in ((0,0x80120000),(0x80120000,0),(0,0)):
        for action in (0,25,38,67):
            machine=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);machine.mem_map(0,0x200000);machine.mem_write(0x6faf0,overlay);before=bytes([0xa5])*0x200;machine.mem_write(0x120000,before)
            for register,value in ((UC_MIPS_REG_A0,recipient),(UC_MIPS_REG_A1,source),(UC_MIPS_REG_A2,0),(UC_MIPS_REG_A3,action),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):machine.reg_write(register,value)
            machine.emu_start(0x800aa934,0x801ff000,count=1000)
            assert bytes(machine.mem_read(0x120000,len(before)))==before
            null_cases+=1
    party_model_cases=0
    for gear,expected in ((0,1),(4,15)):
        machine=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);machine.mem_map(0,0x200000);machine.mem_write(0x6faf0,overlay)
        machine.hook_add(UC_HOOK_CODE,lambda m,*_:(m.reg_write(UC_MIPS_REG_V0,0x80160000),m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA))),begin=0x80031bdc,end=0x80031bdc)
        for register,value in ((UC_MIPS_REG_SP,0x801fc000),(UC_MIPS_REG_V1,gear),(UC_MIPS_REG_S4,0)):machine.reg_write(register,value)
        machine.emu_start(0x800a95b0,0x800a95f8,count=1000)
        assert machine.reg_read(UC_MIPS_REG_S0)==expected
        assert overlay[0x800c3508-0x8006faf0+gear*2]==expected
        party_model_cases+=1
    fade_cases=0
    for bank in range(3):
        machine=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);machine.mem_map(0,0x200000);machine.mem_write(0x6faf0,overlay)
        machine.mem_write(0x5919c,struct.pack('<I',0x80150000));machine.mem_write(0x1200b0,struct.pack('<I',0x80151000));machine.mem_write(0x1200b4,struct.pack('<I',0x80152000))
        for pointer in (0x151000,0x152000):machine.mem_write(pointer+8,struct.pack('<I',0x80150000))
        machine.mem_write(0x150014,struct.pack('<H',19));machine.mem_write(0x140000,bytes((7,23)));calls=[]
        def fade(m,*_):
            calls.append(tuple(m.reg_read(r) for r in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2)));m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA))
        machine.hook_add(UC_HOOK_CODE,fade,begin=0x8003a3b8,end=0x8003a3b8)
        for register,value in ((UC_MIPS_REG_SP,0x801fc000),(UC_MIPS_REG_S3,0x80140000),(UC_MIPS_REG_S4,0x80120000),(UC_MIPS_REG_S6,bank)):machine.reg_write(register,value)
        machine.emu_start(0x800aca04,0x800adebc,count=1000)
        assert calls==[(19<<16|7,0,23)],(bank,calls)
        compiler=GearEventCompiler.__new__(GearEventCompiler);compiler.code=bytes((0x3c,bank,7,23,2,0));compiler.rig=SimpleNamespace(default_pose=0,scale=.125,data1=[b'',b'',bytes(4)],resource='enemy',base_sound_source=2,base_sound_name='enemy',auxiliary_data={9:b''},parts=lambda data:[b''])
        compiler.action=85;compiler.actor='4';compiler.origin='3';compiler.target='0';compiler.bank=compiler.initial_bank=9;compiler.poses=[];compiler.extra=None;compiler.id='fade';compiler.context={}
        program=compiler.compile();command=program['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands'][0]
        kind,number,asset=(('sound',7,'resident.7'),('gear_base_sound',519,'gear.base.enemy.7'),('gear_sound',2311,'gear.aux.9.7'))[bank]
        assert command==dict(type='sound.volume',args=dict(asset=asset,volume=0,ticks=23))
        assert (kind,number,'sound/'+asset) in program['audio_requests']
        fade_cases+=1
    mode_cases=0
    for mode in (0,1):
        cpu.mem_write(0x120022,bytes((mode,)));cpu.mem_write(0x140000,bytes.fromhex('1000'))
        for register,value in ((UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_S3,0x80140000),(UC_MIPS_REG_S4,0x80120000)):cpu.reg_write(register,value)
        cpu.emu_start(0x800ac838,0x800adebc if mode else 0x800ad594,count=100)
        assert cpu.reg_read(UC_MIPS_REG_PC)==(0x800adebc if mode else 0x800ad594)
        mode_cases+=1
    calls=[]
    def invoke(machine,*_):
        calls.append(tuple(machine.reg_read(register) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A3)))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,invoke,begin=0x800aa934,end=0x800aa934)
    for slot in range(13):cpu.mem_write(0xd3368+slot*4,struct.pack('<I',0x80120000+slot*0x200))
    cpu.mem_write(0x120820,bytes((4,5)));cpu.mem_write(0xc3d40,bytes((3,)));cpu.mem_write(0xc3e30,struct.pack('<H',1<<5))
    cases=0
    for recipient in (0xfd,0xfe,0xff,0,3):
        for selector in (0xfd,0xfe,0xff,0,3):
            calls.clear();cpu.mem_write(0x140000,bytes((selector,38)))
            for register,value in ((UC_MIPS_REG_SP,0x801fc000),(UC_MIPS_REG_S3,0x80140000),(UC_MIPS_REG_S4,0x80120800),(UC_MIPS_REG_S6,recipient)):cpu.reg_write(register,value)
            cpu.emu_start(0x800ab778,0x800adee8 if recipient==0xfd else 0x800adebc,count=10000)
            assert len(calls)==1,calls
            compiler=GearEventCompiler.__new__(GearEventCompiler)
            compiler.code=bytes((0x14,recipient,selector,38,2,0));compiler.rig=SimpleNamespace(default_pose=0,scale=.125,data1=[b'',b'',bytes(4)])
            compiler.action=85;compiler.actor='4';compiler.origin='3';compiler.target='5';compiler.bank=compiler.initial_bank=None;compiler.poses=[];compiler.extra=None;compiler.id='invocation';compiler.context={}
            args=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands'][0]['args']
            actual=tuple((value-0x80120000)//0x200 for value in calls[0][:2])+(calls[0][2],)
            assert actual==(int(args['actor']),int(args['target']),args['action']),(recipient,selector,actual,args)
            assert args['tail']==(recipient==0xfd)
            cases+=1
    empty_cases=0
    cpu.mem_write(0xc3e30,bytes(2))
    for selector in (0xfd,0xfe,0xff,0,3):
        calls.clear();cpu.mem_write(0x140000,bytes((selector,38)))
        for register,value in ((UC_MIPS_REG_SP,0x801fc000),(UC_MIPS_REG_S3,0x80140000),(UC_MIPS_REG_S4,0x80120800),(UC_MIPS_REG_S6,0xff)):cpu.reg_write(register,value)
        cpu.emu_start(0x800ab778,0x800adebc,count=10000)
        assert calls==[],calls
        compiler.code=bytes((0x14,0xff,selector,38,2,0));compiler.context=dict(damage_type=-1)
        assert compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands']==[]
        empty_cases+=1
    reactions=[]
    def reaction(machine,*_):
        reactions.append(tuple(machine.reg_read(register) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2)))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,reaction,begin=0x800aa454,end=0x800aa454)
    cpu.mem_write(0xc360c,struct.pack('<I',1))
    cpu.mem_write(0x140000,bytes((0,0,8,0,0,10,11,8,9,1)))
    reaction_cases=0
    for mask in (0,1,9):
        for damage in (0,2,4,5,6,7,255):
            reactions.clear();cpu.mem_write(0x12090a,struct.pack('<H',mask));cpu.mem_write(0xc4000,bytes((damage,))*13)
            for register,value in ((UC_MIPS_REG_SP,0x801fc000),(UC_MIPS_REG_S0,0x80140000),(UC_MIPS_REG_S3,0x80120800)):cpu.reg_write(register,value)
            cpu.emu_start(0x800aeae0,0x800aee58,count=10000)
            animation={0:10,2:1,4:9,5:8}.get(damage)
            expected=[] if animation is None else [(slot,1<<3,animation) for slot in range(13) if mask&(1<<slot)]
            assert reactions==expected,(mask,damage,reactions,expected)
            reaction_cases+=1
    camera_calls=[]
    def camera(machine,*_):
        camera_calls.append(tuple(machine.reg_read(register) for register in (UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3)))
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    def height(machine,*_):
        from unicorn.mips_const import UC_MIPS_REG_V0
        machine.reg_write(UC_MIPS_REG_V0,1000);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,camera,begin=0x800b0164,end=0x800b0164)
    cpu.hook_add(UC_HOOK_CODE,height,begin=0x800aa600,end=0x800aa600)
    cpu.mem_write(0x120804,struct.pack('<I',0x80160000))
    camera_cases=0
    for enabled in (0,1):
        for opcode in (0x65,0x66,0x67):
            camera_calls.clear();cpu.mem_write(0xc3df8,bytes((enabled,)))
            cpu.mem_write(0x140000,bytes.fromhex('00fd000c0008') if opcode!=0x67 else bytes.fromhex('0000602000000001'))
            cpu.mem_write(0x1fc130,struct.pack('<I',0x80170000))
            for register,value in ((UC_MIPS_REG_SP,0x801fc000),(UC_MIPS_REG_S3,0x80140000),(UC_MIPS_REG_S4,0x80120800),(UC_MIPS_REG_S6,1),(UC_MIPS_REG_FP,opcode)):cpu.reg_write(register,value)
            cpu.emu_start(0x800ad990 if opcode==0x67 else 0x800ad724,0x800adebc,count=10000)
            assert len(camera_calls)==1 and camera_calls[0][0]==(0 if opcode==0x67 else opcode-0x5e),camera_calls
            assert cpu.mem_read(0xc3df8,1)==bytes((enabled,))
            camera_cases+=1
    print(f'XENO_RETAIL_GEAR_INVOCATIONS_PASS cases={cases} independent_script_sources={source_cases} mesh_loading_modes={mode_cases} null_mecha_requests={null_cases} sound_fade_banks={fade_cases} party_gear_model_banks={party_model_cases} original_selector=1 original_recipient_loop=1 independent_targets=1 tail_handoff=1 empty_recipient_masks={empty_cases} reaction_masks={reaction_cases} inactive_camera_commands={camera_cases}')


if __name__=='__main__':main()
