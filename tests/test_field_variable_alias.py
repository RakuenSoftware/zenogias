# SPDX-License-Identifier: AGPL-3.0-only
"""Original field heap/unchecked-store evidence for aliases into the party sprite buffers.

The allocation sequence follows 80085890 then 80077c98; this is a bounded
allocation/store contract, not a played field startup or campaign transition.
"""
import os
import struct
import sys
import unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT),str(ROOT/'tests'),str(ROOT/'tests/fieldvm')]
from retail_field_frame import Field, BSS, P
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1
from oracle.xenogears_disc import XenogearsDisc
IMAGE=Path(os.environ.get('XENO_TEST_DISC',ROOT/'disc1.bin'))
@unittest.skipUnless(IMAGE.is_file(),'owned disc required (XENO_TEST_DISC)')
class FieldVariableAliasTest(unittest.TestCase):
    def test_raw_store_hits_party_buffer_without_masking(self):
        f=Field(str(IMAGE),1,[],field=73,entry=0);f.boot_state()
        with XenogearsDisc(str(IMAGE)) as disc:
            sound_size=len(disc.file(disc.dirs[4]+0xa8-2))
        sound=f.call(0x80031bdc,sound_size,0);f.call(0x800320a4,sound)
        slots=[]
        for _ in range(3):
            bank=f.call(0x80031bdc,0x14000,0);f.call(0x800320a4,bank);slots.append(bank)
        self.assertEqual(sound,BSS[1]+12)
        self.assertEqual(slots[0],sound+((sound_size+3)&~3)+8)
        self.assertEqual(slots[1]-slots[0],0x14008)
        self.assertEqual(slots[2]-slots[1],0x14008)
        target=0x800c3a68+0x8004
        self.assertEqual(target-slots[0],0x85c)
        f.cpu.mem_write(0x000c3a6c,struct.pack('<H',0x2222))
        f.cpu.mem_write(target&0x1fffffff,struct.pack('<H',0xa55a))
        f.call(0x800a3074,0x8004,4)
        self.assertEqual(f.cpu.mem_read(target&0x1fffffff,2),b'\x04\x00')
        self.assertEqual(f.cpu.mem_read(0x000c3a6c,2),b'\x22\x22')
    def test_same_mode_retains_bank_until_original_reload(self):
        # Real original field73 startup establishes its buffers and loaded human-mode word.
        # This is a resource-boundary contract, not chronological campaign arrival.
        f=Field(str(IMAGE),1,[],field=73,entry=0);f.run()
        bank=f.w32(0x8005a414)
        def halfword(address):return struct.unpack('<H',f.cpu.mem_read(P(address),2))[0]
        decodes=[]
        def decoded(cpu,address,size,user):
            decodes.append((cpu.reg_read(UC_MIPS_REG_A0),cpu.reg_read(UC_MIPS_REG_A1)))
        f.cpu.hook_add(UC_HOOK_CODE,decoded,begin=0x80032eb4,end=0x80032eb4)
        original=halfword(bank+0x85c)
        f.call(0x800a3074,0x8004,4)
        self.assertEqual(halfword(bank+0x85c),4)
        self.assertEqual(f.w32(0x8004f31c),1)
        f.call(0x8001b044);f.call(0x8001b3a8)
        self.assertEqual(halfword(bank+0x85c),4)
        self.assertEqual(decodes,[])
        # The original explicit reload reads the files into those same fixed buffers.
        f.call(0x8001b158,0);f.call(0x8001b3a8)
        self.assertEqual(halfword(bank+0x85c),original)
        self.assertTrue(any(destination==bank for source,destination in decodes))
if __name__=='__main__':unittest.main()
