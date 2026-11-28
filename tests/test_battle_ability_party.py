# SPDX-License-Identifier: AGPL-3.0-only
"""Original BB080/B14CC/BFA9C ownership and wait-order contracts.

Only child animation/frame/loader calls are stubbed to observe their call order;
this is a native-method contract, not a complete effect or campaign fixture.
"""
import os,struct,sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT),str(ROOT/'tests/battlevm')]
import retail_ai_cases as A
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import *
IMAGE=Path(os.environ.get('XENO_TEST_DISC',ROOT/'disc1.bin'))
@unittest.skipUnless(IMAGE.is_file(),'owned disc required (XENO_TEST_DISC)')
class BattleAbilityPartyTest(unittest.TestCase):
    def native_case(self,kind,keep,gear_ids,mounted):
        box=A.Sandbox(str(IMAGE));uc=box.cpu;events=[];tick=0
        u32=lambda a:struct.unpack('<I',box.r(a,4))[0]
        def w32(a,x):box.w(a,struct.pack('<I',x&0xffffffff))
        def w8(a,x):box.w(a,bytes([x]))
        for s in range(3):
         body=0x801a0000+s*0x200;ctrl=0x801a1000+s*0x200;task=0x801a2000+s*0x100
         box.w(body,bytes(0x100));box.w(ctrl,bytes(0x120));box.w(task,bytes(0x20));w32(0x800ccb3c+s*4,body);w32(body+0x48,1 if s==1 else 0);w32(body+0x6c,task);w32(task+0xc,0x80002000)
         w32(0x800d3368+s*4,ctrl if s!=1 else 0);w8(ctrl+0x34,1)
         box.w(0x800c3eb0+s*0x1c,bytes(0x1c));w8(0x800c3eb0+s*0x1c+8,int(mounted[s]));w8(0x800c3eb0+s*0x1c+6,gear_ids[s])
        actor=0x801a4000;box.w(actor,bytes(0xc0));w32(actor+0xa8,(keep if keep>=0 else 3)<<30);w32(0x800c3e1c,actor)
        def hook(uc,pc,size,_):
         nonlocal tick
         if pc==0x80002000:events.append(['body_end',uc.reg_read(UC_MIPS_REG_A0)])
         elif pc==0x800aa934:events.append(['animation',uc.reg_read(UC_MIPS_REG_A0),uc.reg_read(UC_MIPS_REG_A3)])
         elif pc==0x800be790:
          tick+=1;events.append(['frame',tick]);w32(0x800c35d8,0)
          if tick>=2:
           for s in(0,2):w8(0x801a1000+s*0x200+0x34,0);w8(0x801a1000+s*0x200+0x38,0)
         elif pc==0x800a9ff0:
          s=uc.reg_read(UC_MIPS_REG_A0);events.append(['release',s]);w32(0x800d3368+s*4,0)
         elif pc==0x800b8d04:events.append(['free_bundle'])
         elif pc==0x800bb760:
          s=uc.reg_read(UC_MIPS_REG_A0);events.append(['reload',s]);w32(0x800c35d8,u32(0x800c35d8)+1)
         else:return
         uc.reg_write(UC_MIPS_REG_PC,uc.reg_read(UC_MIPS_REG_RA))
        uc.hook_add(UC_HOOK_CODE,hook)
        def run(pc,a0=0):
         uc.reg_write(UC_MIPS_REG_SP,0x801ff000);uc.reg_write(UC_MIPS_REG_RA,A.RETURN);uc.reg_write(UC_MIPS_REG_A0,a0&0xffffffff);uc.emu_start(pc,A.RETURN,count=200000)
         assert uc.reg_read(UC_MIPS_REG_PC)==A.RETURN
        run(0x800bb080,keep);clear=list(events)
        expected_release=[s for s in range(3) if s!=keep]
        assert [e[1]for e in clear if e[0]=='release']==expected_release
        assert len([e for e in clear if e[0]=='body_end'])==len([s for s in(0,2)if s!=keep])
        assert len([e for e in clear if e[0]=='frame'])==4
        for s in range(3):assert bool(u32(0x800ccb3c+s*4))==(s==1 or s==keep)
        w8(0x800c362c,kind);events=[];run(0x800bfa9c);restore=list(events)
        assert [e[1]for e in restore if e[0]=='reload']==[s for s in range(3)if mounted[s]and gear_ids[s]<17 and not(kind==2 and s==keep)]
        assert box.r(0x800c362c,1)==b'\0'
        assert [e[0]for e in restore[:3]]==['free_bundle','frame','frame']
    def test_kind1_releases_party_bodies_and_restores_mounted_only(self):
        self.native_case(1,-1,(0,2,4),(True,False,True))
    def test_kind2_keeps_actor_and_reloads_other_mounted_party(self):
        self.native_case(2,0,(0,2,4),(True,False,True))
    def test_restore_excludes_native_guest_and_none_gear_ids(self):
        self.native_case(1,-1,(16,17,255),(True,True,True))

    def test_actual_type1_phase_threshold_and_resource138_turn(self):
        with A.XenogearsDisc(str(IMAGE)) as disc:
            raw=disc.file(disc.dirs[13]+62)
        table=struct.unpack_from('<H',raw,2)[0]
        turn=table+struct.unpack_from('<H',raw,table)[0]
        end=table+struct.unpack_from('<H',raw,table+6)[0]
        record=raw[0x32+0x170:0x32+0x2e0]
        self.assertEqual(struct.unpack_from('<I',record,0x104)[0],14800)
        def case(code):
            entities=[({'104':10000,'108':10000,'4c':100,'4e':100}if s<3 else None)for s in range(11)]
            entities[3]={format(a,'x'):int.from_bytes(record[a:a+w],'little')for w,offsets in[(1,A.BYTE_CELLS),(2,A.WORD_CELLS),(4,A.LONG_CELLS)]for a in offsets}
            return dict(code=code.hex(),slot=3,entities=entities,
                        placement=[dict(row=0,member=0,state=0,mounted=s<4)for s in range(12)],
                        memory=dict(cells=[0]*4,words=[0]*8,bytes=[0]*16),seed=3,
                        shared=[0]*256,event=[0]*64,routes=[[0]*4 for _ in range(4)],forced=0,
                        damage=[[0,0]for _ in range(11)],formations=[[0,0]for _ in range(32)])
        box=A.Sandbox(str(IMAGE))
        for hp in(8001,8000,7999):
            c=case(raw[end:]);c['entities'][3]['104']=hp;r=box.run(c)
            self.assertEqual(r['cells'][:2],[hp,8000])
            self.assertEqual(r['bytes'][2],255 if hp<=8000 else 0)
            self.assertEqual(r['entities'][3]['5a'],13 if hp<=8000 else record[0x5a])
        c=case(raw[turn:end]);c['memory']['bytes'][1]=2;c['memory']['bytes'][2]=255;r=box.run(c)
        self.assertEqual(r['bytes'][:3],[7,1,255])
        contexts=bytes.fromhex(r['contexts'])
        self.assertEqual(contexts[0],13)
        self.assertEqual(struct.unpack_from('<H',contexts,4)[0],138)
        self.assertEqual(contexts[8:11],bytes([1,16,67]))
