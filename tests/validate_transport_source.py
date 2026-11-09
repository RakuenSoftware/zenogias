"""Compare transport drawing, audio operands and model drift with the owned US code."""
import hashlib
from pathlib import Path
import struct
import sys
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_GP, UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_SP, UC_MIPS_REG_V0, UC_MIPS_REG_S0, UC_MIPS_REG_S2, UC_MIPS_REG_S4

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.field_events import FieldEventCompiler,compile_disc_field
from asset_pipeline.field_assets import FieldAssetImporter


def main():
    with XenogearsDisc(sys.argv[1]) as disc:
        overlay=unpack(disc.file(36));executable=disc.executable()
        assert hashlib.sha256(overlay).hexdigest()=='38a1ce829a6f094c505f67143d6ace2d328418c65425a7383991179467e1fdfc'
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        load,size=struct.unpack_from('<II',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
        cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
        allocations=[];stopped=[];sounds=[];operands={}
        def hook(machine,address,*_):
            if address==0x800a8314:pass # Texture IO is supplied by the original TIM below.
            elif address==0x80032498:pass # Allocation debug tag.
            elif address==0x80031bdc:
                assert machine.reg_read(UC_MIPS_REG_A0)==0x1108
                pointer=0x80160000+len(allocations)*0x2000;allocations.append(pointer);machine.reg_write(UC_MIPS_REG_V0,pointer)
            elif address==0x8003a20c:stopped.append(machine.reg_read(UC_MIPS_REG_A0))
            elif address==0x800acdec:machine.reg_write(UC_MIPS_REG_V0,operands[machine.reg_read(UC_MIPS_REG_A0)])
            elif address==0x800855c8:sounds.append(tuple(machine.reg_read(register) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3)))
            machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        for address in (0x800a8314,0x80032498,0x80031bdc,0x8003a20c,0x800acdec,0x800855c8):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
        cpu.emu_start(0x800a8ba4,0x801fff00,count=50000)
        assert len(allocations)==2 and bytes(cpu.mem_read(0x160000,0x1108))==bytes(cpu.mem_read(0x162000,0x1108))
        import tempfile
        with tempfile.TemporaryDirectory(prefix='xeno-observer-oracle-') as temporary:
            document=FieldAssetImporter(disc,63).export(temporary);drawings=document['screen_drawings'][0]['drawings']
            assert len(drawings)==109
            for index,drawing in enumerate(drawings):
                polygon=cpu.mem_read(0x160000+index*40,40)
                x,y=struct.unpack_from('<2h',polygon,8);right,bottom=struct.unpack_from('<2h',polygon,32)
                assert drawing['offset']==[x,y] and drawing['size']==[right-x,bottom-y]
                assert drawing['flip_x']==(polygon[12]>polygon[20]) and drawing['flip_y']==(polygon[13]>polygon[29])
                page=struct.unpack_from('<H',polygon,22)[0]
                assert drawing['blend']=={1:'add',2:'subtract'}[(page>>5)&3]
        cpu.mem_write(0xb0078,struct.pack('<I',0x80120000));cpu.mem_write(0xadc00,struct.pack('<I',0x80140000))
        drift_cases=0
        for vector in ((0,-8400,0),(17,-31,49),(-5,0,12)):
            source=bytes((0x1d,))+struct.pack('<3hB',*vector,0xe0)
            cpu.mem_write(0x140000,source);cpu.mem_write(0x1200cc,bytes(2));cpu.mem_write(0xb21d2,bytes(1))
            cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00);cpu.emu_start(0x800984ec,0x801fff00,count=1000)
            actual=struct.unpack('<3h',cpu.mem_read(0xb21ae,6));assert actual==vector and cpu.mem_read(0xb21d2,1)[0]==0x80
            script=bytearray(132+64);struct.pack_into('<I',script,128,1);script.extend(bytes((0xfe,))+source+bytes((0,)))
            converted=FieldEventCompiler(bytes(script),63,static_models=(18,)).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands']
            assert converted==[dict(type='actor.motion',args=dict(actor='18',velocity=[actual[0]*30/64,-actual[2]*30/64,actual[1]*30/64]),**{'await':False})]
            drift_cases+=1
        for mask in range(16):
            operands.clear();operands[1]=mask;stopped.clear();cpu.mem_write(0x1200cc,bytes(2))
            cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00);cpu.emu_start(0x8008f394,0x801fff00,count=1000)
            assert struct.unpack('<H',cpu.mem_read(0xb233c,2))[0]==mask
            cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00);cpu.emu_start(0x800864f0,0x801fff00,count=1000)
            assert stopped==[channel*2 for channel in range(4) if not mask&(1<<channel)]
        for asset,pan,volume,channel in ((292,20,90,3),(293,96,40,4)):
            operands.clear();operands.update({1:asset,3:pan,5:volume,7:channel});sounds.clear();cpu.mem_write(0x1200cc,bytes(2))
            cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00);cpu.emu_start(0x8008f558,0x801fff00,count=1000)
            assert sounds==[(asset,volume,pan,channel)]
            script=bytearray(132+64);struct.pack_into('<I',script,128,1);script.extend(bytes.fromhex('fe66')+struct.pack('<4H',asset|0x8000,10,12,channel|0x8000)+bytes((0,)))
            edge=FieldEventCompiler(bytes(script),63).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            assert edge['commands'][0]['args']==dict(asset=asset,channel=channel)
            assert [(effect['value_path'],effect['scale'],effect['offset']) for effect in edge['effects']]==[(['vars','10'],1/64,-1),(['vars','12'],1/127,0)]
        # Retail collision/talk branches choose script2 at priority3 and
        # script3 at priority4. Either may be interrupted by a scene request1.
        program=compile_disc_field(disc,56,party=[0,2],reachable_only=True)
        for address in (0x80083afc,0x80083b64,0x80083d30,0x80083d80):
            cpu.emu_start(address,address+8,count=2)
            slot=cpu.reg_read(UC_MIPS_REG_S2);priority=cpu.reg_read(UC_MIPS_REG_S4)
            cpu.mem_write(0x120090,bytes(4));cpu.reg_write(UC_MIPS_REG_S0,0x80120000);cpu.reg_write(UC_MIPS_REG_V0,0x1234)
            cpu.emu_start(0x80083ff0,0x80084014,count=20)
            flags=struct.unpack('<I',cpu.mem_read(0x120090,4))[0]
            assert (flags>>18)&15==priority
            action=program['actions'].get(f'field.interact.4.{slot}')
            if action is None:
                field=disc.field(56);script=unpack(field[struct.unpack_from('<I',field,0x144)[0]:]);actors=struct.unpack_from('<I',script,0x80)[0]
                entry=struct.unpack_from('<H',script,0x84+4*64+slot*2)[0]
                assert entry==0 or script[0x84+actors*64+entry]==0
                expected=slot+1
            else:expected=next(effect['value'] for effect in action['effects'] if effect.get('path')==['requests',f'4.{slot}','priority'])
            assert expected==priority and priority>1
        # Source actor aliases use the live field-party address table, not
        # character IDs. The FE43/44 handlers control and reset that party trail.
        for address,value in ((0xb0078,0x80120000),(0xadc00,0x80130000),(0xafb10,0x80110000),(0x110004,0x80140000),(0x11004c,0x80120000),(0xb226c,0),(0xafd1c,7)):
            cpu.mem_write(address,struct.pack('<I',value))
        cpu.mem_write(0x5a444,struct.pack('<3I',4,5,255))
        for selector,expected in ((0,0),(0xfb,7),(0xfd,255),(0xfe,5),(0xff,4)):
            cpu.mem_write(0x130000,bytes((7,selector,0)));cpu.mem_write(0x1200cc,bytes(2))
            cpu.reg_write(UC_MIPS_REG_A0,1);cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(0x8009cdb4,0x801fff00,count=1000)
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801fff00 and cpu.reg_read(UC_MIPS_REG_V0)==expected
        for entry,expected in ((0x8009b15c,1),(0x8009b184,0)):
            cpu.mem_write(0x1200cc,struct.pack('<H',1));cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.reg_write(UC_MIPS_REG_RA,0x801fff00)
            cpu.emu_start(entry,0x801fff00,count=10000)
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801fff00 and cpu.mem_read(0xb21cf,1)[0]==expected and struct.unpack('<H',cpu.mem_read(0x1200cc,2))[0]==2
        print('XENO_FIELD_PARTY_SOURCE_PASS actor_selectors=5 immediate_follow=1 reset_follow=1 original_handlers=1')
        print(f'XENO_TRANSPORT_SOURCE_PASS observer_quads=109 model_drift_cases={drift_cases} sound_retirement_masks=16 dynamic_sound_cases=2 interaction_priority_cases=4 original_us_handlers=1')


if __name__=='__main__':main()
