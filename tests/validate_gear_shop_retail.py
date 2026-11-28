# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the Gear merchant (menu request 5) with the owned US Gear shop program, kernel directory 16 file 8 (base 801c5000).

The retail screens run under unicorn on scripted pad codes, the same way tests/validate_shop_retail.py runs the merchant
(the frame routine here is 801cc1c4, the sound call 801cb498; codes are consumed where the screens read work+0x325:
801d4e50 buy rows, 801d2390 sell rows, 801ccaf4 yes/no). Retail routines proven here:
  801c6e74  stock lists: Gear merchant 80059171's 100-byte record of menu bundle part 7 (work+0x1e90) -> W450+0x4720 +
            0x14 * kind, 20 ids each, copied from record +0x14 / +0 / +0x28 / +0x50 / +0x3c for kinds 0..4 (armour, frame,
            engine, accessory, weapon), counts 801d908c + 4 * kind
  801c6a54  part tables: container 16/0 members 16 / 18 / 17 / 19 / 42 -> work+0x330 [8] frames (24 bytes, price +0xa) /
            [0xc] engines (16, +0xa) / [0x10] armour (20, +4) / [0x14] accessories (28, +4) / [0x18] weapons (20, +8)
  801d498c  buy screen (page a0: 0 parts, kind = work+0x338; 1 goods, kind 3 + work+0x338); 801d2b74 row prices: a part
            row costs its price, the pilot's current part (Gear 801d9084's record +8 / +2 / +3) is taken back at half
            its price (801d2c9c..801d2e94); 801d44fc purchase commit (kind table 801c5098): gold = the gold left (capped
            at 9999999), kinds 0..2 write Gear record +8 / +2 / +3, kind 3 adds to bank 0x221a / 0x2184, kind 4 to bank
            0x2120 / 0x20bc (each slot capped at 99, first empty slot otherwise)
  801d2804  sell screen (work+0x338 0 accessories, 1 weapons; rows 801d2054), 801d1f20 sale commit: gold + half the
            price per unit (capped at 9999999), the bank slot's count reduced, a zero count clears the id
The typed owner (GearShopState over DiscMenuCatalogs) must list the same stock per kind, and its Buy / Sell, applied to
the rows and counts retail committed (purchases) or sold (sales), must reach retail's gold, Gear part ids and banks 3 / 4
(--gear-shop-retail-cases in the domain contracts).
"""
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.containers import parts as container_parts
from oracle.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE,UC_HOOK_MEM_READ
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0

P=lambda address:address&0x1fffffff
BASE,SAVE=0x801c5000,0x8006d634
WORK,W450,S330,FLAGS,MISC,HEAP=0x80180000,0x80100000,0x80190000,0x80191000,0x80192000,0x80106000
TABLES,STOCK,FONT=0x801f0000,0x801b0000,0x801b8000
GOLD,GEARS,PILOT=0x1924,0x978,0x801d9084
# C# category, ids, quantities, slots: weapons (kind 4), accessories (kind 3).
BANKS=((3,0x2120,0x20bc,100),(4,0x221a,0x2184,150))
CONSUME={0x801d4e50,0x801d2390,0x801ccaf4}
# Part tables: work+0x330 offset, container member, stride, price offset, rows.
PARTS={8:(16,24,0xa),0xc:(18,16,0xa),0x10:(17,20,4),0x14:(19,28,4),0x18:(42,20,8)}

class GearShop:
    def __init__(self,overlay,parts,stock,font):
        self.overlay,self.parts,self.stock,self.font=overlay,parts,stock,font
        cpu=self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        for address in (0x8002675c,0x80031bdc,0x8003f8e8,0x801cc1c4,0x801cb498):cpu.hook_add(UC_HOOK_CODE,self.code,begin=address,end=address)
        for address in (WORK+0x325,P(WORK+0x325)):cpu.hook_add(UC_HOOK_MEM_READ,self.read,begin=address,end=address)
        cpu.hook_add(UC_HOOK_CODE,self.commit,begin=0x801d44fc,end=0x801d44fc)
    def reset(self):
        cpu=self.cpu;cpu.mem_write(0,bytes(0x200000))
        cpu.mem_write(P(0x80010000),struct.pack('<2I',0x03e00008,0x00001021)*((0x50000-0x10000)//8))
        cpu.mem_write(P(BASE),self.overlay);cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
        for offset,pointer in ((0x330,S330),(0x450,W450),(0x33c,FLAGS),(0x428,FLAGS+0x200),(0x350,MISC),(0x348,MISC+0x2000),(0x1e20,MISC+0x4000),(0x1d4,MISC+0x8000),(0x32c,MISC+0xa000),(0x390,MISC+0xc000),(0x440,MISC+0xd000),(0x444,MISC+0xd400),(0x448,MISC+0xd800),(0x44c,MISC+0xdc00),(0x458,MISC+0xe000),(0x45c,MISC+0xe400),(0x558,MISC+0xe800)):
            cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
        address=TABLES
        for offset,data in self.parts.items():cpu.mem_write(P(address),data);cpu.mem_write(P(S330+offset),struct.pack('<I',address));address+=(len(data)+15)&~15
        cpu.mem_write(P(STOCK),self.stock);cpu.mem_write(P(WORK+0x1e90),struct.pack('<I',STOCK))
        cpu.mem_write(P(FONT),self.font);cpu.mem_write(P(WORK+0x2dc),struct.pack('<I',FONT))
        self.feed=[];self.consumed=[];self.sites=[];self.frames=0;self.heap=HEAP;self.commits=[]
    def commit(self,emulator,address,size,_):
        rows=bytes(emulator.mem_read(P(WORK+0x1e30),0x30));kinds=bytes(emulator.mem_read(P(WORK+0x1e60),0x30));counts=bytes(emulator.mem_read(P(W450+0x4654),0x30))
        self.commits.append(dict(gold=emulator.reg_read(UC_MIPS_REG_A0),rows=[[kinds[r],rows[r],counts[r]] for r in range(0x30) if rows[r] and counts[r] and kinds[r]<5]))
    def code(self,emulator,address,size,_):
        if address==0x8002675c:
            font=emulator.reg_read(UC_MIPS_REG_A0);glyph=emulator.reg_read(UC_MIPS_REG_A1)&0xffff
            offset=struct.unpack('<H',emulator.mem_read(P(font+4+glyph*2),2))[0]
            emulator.reg_write(UC_MIPS_REG_V0,struct.unpack('<h',emulator.mem_read(P(font+offset),2))[0]&0xffffffff)
        elif address==0x80031bdc:
            size=(emulator.reg_read(UC_MIPS_REG_A0)+15)&~15
            if self.heap+size>WORK:self.heap=HEAP
            pointer=self.heap;self.heap+=size
            emulator.mem_write(P(pointer),bytes(size));emulator.reg_write(UC_MIPS_REG_V0,pointer)
        elif address==0x8003f8e8:emulator.mem_write(P(emulator.reg_read(UC_MIPS_REG_A0)),bytes(emulator.reg_read(UC_MIPS_REG_A1)))
        elif address==0x801cc1c4:
            self.frames+=1;emulator.mem_write(P(WORK+0x325),bytes((0xfe,)));emulator.mem_write(P(WORK+0x329),bytes(1))
            window=struct.unpack('<I',emulator.mem_read(P(WORK+0x390),4))[0];emulator.mem_write(P(window+0x11),b'\x01')
            if self.frames>100000:emulator.emu_stop()
        emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
    def read(self,emulator,access,address,size,value,_):
        pc=emulator.reg_read(UC_MIPS_REG_PC)
        if pc in CONSUME:
            code=self.feed.pop(0) if self.feed else (4 if self.sites and self.sites[-1]==pc and self.consumed[-1]==2 else 2) if pc==0x801ccaf4 else 5
            self.consumed.append(code);self.sites.append(pc);emulator.mem_write(P(WORK+0x325),bytes((code,)))
    def call(self,function,count,until=0x801ff000,arguments=()):
        cpu=self.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value)
        try:cpu.emu_start(function,until,count=count)
        except Exception as error:raise AssertionError(f'{error} at {cpu.reg_read(UC_MIPS_REG_PC):08x} ra {cpu.reg_read(UC_MIPS_REG_RA):08x}')
        # Unicorn reports the last executed address when it stops on `until` right after a delay slot.
        assert cpu.reg_read(UC_MIPS_REG_PC) in (until,until-4),f'{cpu.reg_read(UC_MIPS_REG_PC):08x} frames={self.frames} inputs={list(zip(map(hex,self.sites),self.consumed))[:30]}'
    def open(self,merchant):
        """801c6e74 up to its release of the merchant file (801c7118): the five lists and their counts."""
        self.reset();self.cpu.mem_write(P(0x80059171),bytes((merchant,)))
        self.call(0x801c6e74,2000000,until=0x801c7118)
        lists=[list(self.cpu.mem_read(P(W450+0x4720+0x14*kind),20)) for kind in range(5)]
        counts=[struct.unpack('<I',self.cpu.mem_read(P(0x801d908c+4*kind),4))[0] for kind in range(5)]
        return [items[:count] for items,count in zip(lists,counts)]

def typed(save,gear):
    record=GEARS+gear*0xa4
    return dict(gold=struct.unpack_from('<I',save,GOLD)[0],frame=save[record+2],engine=save[record+3],armour=save[record+8],
                banks=[[[save[ids+slot],save[quantities+slot]] for slot in range(count)] for _,ids,quantities,count in BANKS])

def main():
    root=Path(__file__).resolve().parents[1]
    image=sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin'
    sessions_per_merchant=int(next((a[11:] for a in sys.argv if a.startswith('--sessions=')),'24'))
    with XenogearsDisc(image) as disc:
        overlay=disc.file(disc.dirs[16]+8);tables=container_parts(disc.file(disc.dirs[16]))
        bundle=container_parts(disc.file(disc.dirs[16]-1))
    parts={offset:unpack(tables[member]) for offset,(member,_,_) in PARTS.items()}
    rows={offset:len(parts[offset])//stride for offset,(_,stride,_) in PARTS.items()}
    shop=GearShop(overlay,parts,unpack(bundle[7]),unpack(bundle[2]))
    generator=random.Random(0x47454152)
    merchants=[];sessions=[]
    for merchant in range(30):
        lists=shop.open(merchant);merchants.append(dict(merchant=merchant,lists=lists))
        # Merchant 15's weapon list names weapon 101 of the 100-row table (the typed owner refuses that merchant).
        if not any(lists) or merchant==15:continue
        for trial in range(sessions_per_merchant):
            save=bytearray(0x2400);gear=generator.randrange(16);character=generator.randrange(11)
            for member in range(11):save[0x26c+member*0xa4+0xa0]=0xff
            save[0x26c+character*0xa4+0xa0]=gear
            record=GEARS+gear*0xa4
            save[record+2]=generator.randrange(1,min(180,rows[8]));save[record+3]=generator.randrange(1,min(150,rows[0xc]));save[record+8]=generator.randrange(1,min(150,rows[0x10]))
            if generator.random()<0.3:
                # The pilot already owns a stocked part (no trade-in difference) now and then.
                kind=generator.randrange(3)
                if lists[kind]:save[record+(8,2,3)[kind]]=generator.choice(lists[kind])
            for _,ids,quantities,count in BANKS:
                used=set()
                for slot in generator.sample(range(count),generator.randrange(0,25)):
                    item=generator.randrange(1,100 if count==100 else 150)
                    if item in used:continue
                    used.add(item);save[ids+slot]=item;save[quantities+slot]=generator.choice((1,2,97,98,99,generator.randrange(1,100)))
                if generator.random()<0.4:
                    # Stocked goods in the bank (stack limits, sales).
                    for item in (lists[3] if count==150 else lists[4])[:4]:
                        if item in used:continue
                        slot=next(s for s in range(count) if save[ids+s]==0);used.add(item);save[ids+slot]=item;save[quantities+slot]=generator.choice((1,50,97,98,99))
            gold=generator.choice((0,40,1000,30000,generator.randrange(200000),9999000,9999999,generator.randrange(10000000)))
            struct.pack_into('<I',save,GOLD,gold)
            plan=generator.choice(('part','part','goods','goods','sell'))
            if plan=='part':
                page,select=0,generator.randrange(3)
                inputs=[generator.choice((1,1,3,0,2)) for _ in range(generator.randrange(0,6))]+[4,generator.choice((2,2,0)),4]
            elif plan=='goods':
                page,select=1,generator.randrange(2)
                inputs=[generator.choice((0,0,0,0,1,1,3,2)) for _ in range(generator.randrange(1,40))]+[4,generator.choice((2,2,0)),4]
            else:
                page,select=None,generator.randrange(2)
                inputs=[generator.choice((0,0,0,1,1,3,2)) for _ in range(generator.randrange(1,40))]+[4,generator.choice((2,2,0)),4]
            shop.open(merchant);shop.cpu.mem_write(P(SAVE),bytes(save));shop.cpu.mem_write(P(PILOT),bytes((gear,)));shop.cpu.mem_write(P(WORK+0x338),bytes((select,)))
            shop.feed=list(inputs)
            if page is None:shop.call(0x801d2804,60000000,arguments=(1,))
            else:shop.call(0x801d498c,60000000,arguments=(page,1 if page==0 else 0))
            after=bytes(shop.cpu.mem_read(P(SAVE),0x2400))
            # The screens recalculate the pilot's Gear record (801d6150 / 801d5f94 on entry): its derived words change too.
            allowed=set(range(GOLD,GOLD+4))|set(range(record,record+0xa4))
            for _,ids,quantities,count in BANKS:allowed|=set(range(ids,ids+count))|set(range(quantities,quantities+count))
            changed=[offset for offset in range(0x2400) if after[offset]!=save[offset] and offset not in allowed]
            assert not changed,(merchant,trial,[hex(offset) for offset in changed])
            sessions.append(dict(merchant=merchant,character=character,gear=gear,plan=plan,select=select,inputs=shop.consumed,commits=shop.commits,before=typed(save,gear),after=typed(after,gear)))
    upgrades=sum(1 for s in sessions for c in s['commits'] for r in c['rows'] if r[0]<3)
    goods=sum(1 for s in sessions for c in s['commits'] for r in c['rows'] if r[0]>=3)
    sales=sum(1 for s in sessions if s['plan']=='sell' and s['after']['gold']!=s['before']['gold'])
    trade=sum(1 for s in sessions for c in s['commits'] for r in c['rows'] if r[0]<3 and s['before'][('armour','frame','engine')[r[0]]]!=r[1])
    with tempfile.TemporaryDirectory(prefix='xeno-gear-shop-retail-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(merchants=merchants,sessions=sessions)))
        keep=next((a[7:] for a in sys.argv if a.startswith('--keep=')),None)
        if keep:Path(keep).write_text(path.read_text())
        result=subprocess.run(['dotnet','run','--no-build','--project','tests/domain/XenoDomainContracts.csproj','--','--gear-shop-retail-cases='+str(path),'--disc-image='+image],cwd=root,capture_output=True,text=True,timeout=900)
        assert result.returncode==0 and 'XENO_NATIVE_GEAR_SHOP_RETAIL_PASS' in result.stdout,result.stdout[-4000:]+result.stderr[-4000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_GEAR_SHOP_RETAIL_PASS' in line))
    print(f'XENO_RETAIL_GEAR_SHOP_PASS merchants={len(merchants)} stock_rows={sum(len(l) for m in merchants for l in m["lists"])} sessions={len(sessions)} '
          f'part_purchases={upgrades} trade_ins={trade} goods_rows={goods} sales={sales} inputs={sum(len(s["inputs"]) for s in sessions)} '
          f'lists=801c6e74 buy=801d498c prices=801d2b74 purchase=801d44fc sell=801d2804 sale=801d1f20')

if __name__=='__main__':
    main()
