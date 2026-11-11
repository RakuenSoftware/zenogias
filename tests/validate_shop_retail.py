"""Compare the merchant (menu request 4) with the owned US merchant program, kernel directory 16 file 7 (base 801c5000).

The retail program runs under unicorn from its main control 801ccad8 on scripted pad codes (the code the frame routine
801cb014 leaves at work+0x325, consumed where the screens read it: 801ccb50 main, 801cfab8 buy, 801d1db4 sell
categories, 801d1264 sell rows, 801d16a4 equipped owner, 801cb940 yes/no). Everything in the program runs; the
executable's routines are stubbed (they draw, play sounds or load files) except the allocator 80031bdc and memset
8003f8e8. Retail routines proven here:
  801c6a6c  stock list: merchant 80059171's record of menu bundle part 6 (92 bytes: weapons +0, accessories +30,
            items +60, 30 ids each) -> work+0x1e30 ids / +0x1e60 kinds (0 weapon, 1 accessory, 2 item), count 801d1f50
  801c58f4  members (run to 801c5a48, before its picture loads): work+0x30c[c] = bit c of save+0x1d30 & save+0x1d32 & 0x7ff (801c50b0)
  801c6828  record tables: menu table container 16/0 members 1 / 2 / 0 -> work+0x330 [0] / [4] / [0x1c]
  801cdd14 / 801ceb3c  buy rows: price = weapon record +4, accessory / item record +2; affordable when price <= the
            gold left; a row's count + owned + 1 must stay below 100 (801cfe48)
  801cf2a0  purchase commit: gold = the gold left (capped at 9999999), every stock row's count added to the bank slots
            holding its id (each capped at 99) or put in the first empty slot (id 0)
  801d0e68  sell rows, 801d0c18 sale commit: gold = gold + total (capped at 9999999), counts taken from the bank slots;
            equipped sale (801d17a8: the members of save+0x1d30 & save+0x1d32 & 0x7ff, record accessories +0x74..0x76)
            clears the first matching accessory
Retail never refuses a purchase for a full bank (801cf2a0 drops the item when no slot is empty, the gold is spent);
the typed owner refuses it (InventoryFull). Not reachable: a bank holds more slots than its kind has ids (items 150 slots /
149 ids, weapons 100 / 99, accessories 200 / 199) and ids never repeat, so a bank with room for every id never fills.
The same pad codes then drive the typed owner (ShopState over DiscMenuCatalogs, the disc tables) in the domain
contracts (--shop-retail-cases), which must reach the same gold, banks and accessories.
"""
import json
import os
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE,UC_HOOK_MEM_READ
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0

P=lambda address:address&0x1fffffff
BASE,SAVE=0x801c5000,0x8006d634
WORK,W450,S330,FLAGS,MISC,HEAP=0x80180000,0x80100000,0x80190000,0x80191000,0x80192000,0x80106000
RW,RA,RI,STOCK,FONT=0x801a0000,0x801a4000,0x801a8000,0x801b0000,0x801b8000
GOLD=0x1924
# (C# category, ids, quantities, slots): items, weapons, accessories.
BANKS=((0,0x2026,0x1f90,150),(1,0x1d9c,0x1d38,100),(2,0x1ec8,0x1e00,200))
CONSUME={0x801ccb50,0x801cfab8,0x801d1db4,0x801d1264,0x801d16a4,0x801cb940}
IDLE=0xfe

class Merchant:
    def __init__(self,overlay,weapons,accessories,items,stock,font):
        cpu=self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        self.overlay=overlay
        self.records=(weapons,accessories,items);self.stock=stock;self.font=font
        self.feed=[];self.consumed=[];self.sites=[];self.frames=0;self.heap=HEAP
        for address in (0x8002675c,0x80031bdc,0x8003f8e8,0x801cb014,0x801cac7c):cpu.hook_add(UC_HOOK_CODE,self.code,begin=address,end=address)
        for address in (WORK+0x325,P(WORK+0x325)):cpu.hook_add(UC_HOOK_MEM_READ,self.read,begin=address,end=address)
    def reset(self):
        cpu=self.cpu;cpu.mem_write(0,bytes(0x200000))
        # The executable's routines: return 0 (jr ra / move v0,zero at every word pair).
        cpu.mem_write(P(0x80010000),struct.pack('<2I',0x03e00008,0x00001021)*((0x50000-0x10000)//8))
        cpu.mem_write(P(BASE),self.overlay);cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
        for offset,pointer in ((0x330,S330),(0x450,W450),(0x33c,FLAGS),(0x428,FLAGS+0x200),(0x350,MISC),(0x348,MISC+0x2000),(0x1e20,MISC+0x4000),(0x1d4,MISC+0x8000),(0x32c,MISC+0xa000),(0x390,MISC+0xc000),(0x444,MISC+0xd000),(0x448,MISC+0xd100),(0x44c,MISC+0xd200)):
            cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
        for address,data in zip((RW,RA,RI),self.records):cpu.mem_write(P(address),data)
        cpu.mem_write(P(STOCK),self.stock);cpu.mem_write(P(WORK+0x1e2c),struct.pack('<I',STOCK))
        cpu.mem_write(P(FONT),self.font);cpu.mem_write(P(WORK+0x2dc),struct.pack('<I',FONT))
        self.feed=[];self.consumed=[];self.sites=[];self.frames=0;self.heap=HEAP
    def tables(self):
        cpu=self.cpu
        for offset,address in ((0,RW),(4,RA),(0x1c,RI)):cpu.mem_write(P(S330+offset),struct.pack('<I',address))
    def code(self,emulator,address,size,_):
        if address==0x8002675c:
            # Draws glyph a1 of font a0 and returns its polygon count (the glyph record's first halfword); screens add
            # these counts (the equipped selector counts its members this way, 801cd5d0 -> W450+0x46a5).
            font=emulator.reg_read(UC_MIPS_REG_A0);glyph=emulator.reg_read(UC_MIPS_REG_A1)&0xffff
            offset=struct.unpack('<H',emulator.mem_read(P(font+4+glyph*2),2))[0]
            emulator.reg_write(UC_MIPS_REG_V0,struct.unpack('<h',emulator.mem_read(P(font+offset),2))[0]&0xffffffff)
        elif address==0x80031bdc:
            # The executable's allocator. Presentation buffers the frame routine would release are never freed here, so the
            # heap is a ring over its own region (blocks a screen keeps are freed through 800320e8 before the ring returns).
            size=(emulator.reg_read(UC_MIPS_REG_A0)+15)&~15
            if self.heap+size>WORK:self.heap=HEAP
            pointer=self.heap;self.heap+=size
            emulator.mem_write(P(pointer),bytes(size));emulator.reg_write(UC_MIPS_REG_V0,pointer)
        elif address==0x8003f8e8:emulator.mem_write(P(emulator.reg_read(UC_MIPS_REG_A0)),bytes(emulator.reg_read(UC_MIPS_REG_A1)))
        elif address==0x801cb014:
            # One frame: no new pad code, fades (work+0x329) and window openings (work[0x390]+0x11) finished.
            self.frames+=1;emulator.mem_write(P(WORK+0x325),bytes((IDLE,)));emulator.mem_write(P(WORK+0x329),bytes(1))
            window=struct.unpack('<I',emulator.mem_read(P(WORK+0x390),4))[0];emulator.mem_write(P(window+0x11),b'\x01')
            if self.frames>100000:emulator.emu_stop()
        emulator.reg_write(UC_MIPS_REG_PC,emulator.reg_read(UC_MIPS_REG_RA))
    def read(self,emulator,access,address,size,value,_):
        pc=emulator.reg_read(UC_MIPS_REG_PC)
        if pc in CONSUME:
            # After the script: leave. A yes/no window (801cb940) answers yes then accepts (5 there answers no and stays).
            code=self.feed.pop(0) if self.feed else (4 if self.sites and self.sites[-1]==pc and self.consumed[-1]==2 else 2) if pc==0x801cb940 else 5
            self.consumed.append(code);self.sites.append(pc);emulator.mem_write(P(WORK+0x325),bytes((code,)))
    def call(self,function,count,until=0x801ff000):
        cpu=self.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        try:cpu.emu_start(function,until,count=count)
        except Exception as error:raise AssertionError(f"{error} at {cpu.reg_read(UC_MIPS_REG_PC):08x} ra {cpu.reg_read(UC_MIPS_REG_RA):08x}")
        assert cpu.reg_read(UC_MIPS_REG_PC)==until,f'{cpu.reg_read(UC_MIPS_REG_PC):08x} frames={self.frames} consumed={list(zip(map(hex,self.sites),self.consumed))[:24]} left={self.feed[:5]}'
    def open(self,merchant):
        self.reset();self.cpu.mem_write(P(0x80059171),bytes((merchant,)))
        self.call(0x801c6a6c,2000000);self.tables()
        count=struct.unpack('<I',self.cpu.mem_read(P(0x801d1f50),4))[0]
        ids=self.cpu.mem_read(P(WORK+0x1e30),count);kinds=self.cpu.mem_read(P(WORK+0x1e60),count)
        return list(ids),list(kinds)

def typed(save):
    return dict(gold=struct.unpack_from('<I',save,GOLD)[0],
                banks=[[[save[ids+slot],save[quantities+slot]] for slot in range(count)] for _,ids,quantities,count in BANKS],
                accessories=[list(save[0x26c+character*0xa4+0x74:0x26c+character*0xa4+0x77]) for character in range(11)])

def main():
    root=Path(__file__).resolve().parents[1]
    image=sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin'
    sessions_per_merchant=int(next((a[11:] for a in sys.argv if a.startswith('--sessions=')),'12'))
    with XenogearsDisc(image) as disc:
        overlay=disc.file(disc.dirs[16]+7);tables=RigAssetImporter.parts(disc.file(disc.dirs[16]))
        bundle=RigAssetImporter.parts(disc.file(disc.dirs[16]-1));stock=unpack(bundle[6]);font=unpack(bundle[2])
        weapons,accessories,items=unpack(tables[1]),unpack(tables[2]),unpack(tables[0])
    shop=Merchant(overlay,weapons,accessories,items,stock,font)
    price=lambda kind,item:struct.unpack_from('<H',(weapons,accessories,items)[kind],item*16+(4 if kind==0 else 2))[0]
    generator=random.Random(0x53484f50)
    merchants=[];sessions=[]
    for merchant in range(40):
        ids,kinds=shop.open(merchant)
        # The typed catalogue's stock: C# category (1 weapon, 2 accessory, 0 item) * 256 + id, with the record price.
        merchants.append(dict(merchant=merchant,stock=[dict(item=(1,2,0)[kind]*256+item,price=price(kind,item)) for item,kind in zip(ids,kinds)]))
        for trial in range(sessions_per_merchant):
            save=bytearray(0x2400)
            mode=generator.choice(('sparse','sparse','owned','full','rich','fullbuy','stack'))
            for category,ids_at,quantities_at,count in BANKS:
                limit=(150,100,200)[category]
                stocked=[row['item']&255 for row in merchants[-1]['stock'] if row['item']>>8==category]
                used=set();slots=list(range(count))
                fill=count if mode in ('full','fullbuy') else generator.randrange(0,min(count,40))
                for slot in generator.sample(slots,fill):
                    candidates=[i for i in stocked if i not in used] if mode in ('owned','stack') and generator.random()<0.6 else []
                    item=generator.choice(candidates) if candidates else generator.randrange(1,limit)
                    if item in used:continue
                    used.add(item);save[ids_at+slot]=item;save[quantities_at+slot]=generator.choice((97,98,99)) if mode=='stack' else generator.choice((1,2,50,97,98,99,generator.randrange(1,100)))
            gold=generator.choice((0,15,300,5000,generator.randrange(100000),9999990,9999999)) if mode not in ('rich','fullbuy','stack') else generator.randrange(100000,10000000)
            struct.pack_into('<I',save,GOLD,gold)
            for character in range(11):
                for slot in range(3):save[0x26c+character*0xa4+0x74+slot]=generator.choice((0,0,generator.randrange(1,150)))
            # 801d1794: the owner selector's row 0 is character 0 whatever work+0x30c says (rows k > 0 count members from 1):
            # character 0 stays a member, as on every retail route.
            struct.pack_into('<H',save,0x1d30,generator.randrange(0,0x800)|1);struct.pack_into('<H',save,0x1d32,generator.choice((0xffff,generator.randrange(0x10000)|1)))
            inputs=[]
            plan='buy' if mode in ('fullbuy','stack') else generator.choice(('buy','sell','equipped','random'))
            if plan=='buy':inputs=[4]+[generator.choice((0,0,0,1,1,3,2)) for _ in range(generator.randrange(1,30))]+[4,generator.choice((2,0)),4]
            elif plan=='sell':inputs=[1,4]+[generator.choice((1,3))]*generator.randrange(0,3)+[4]+[generator.choice((0,0,1,3,2)) for _ in range(generator.randrange(1,30))]+[4,generator.choice((2,0)),4]
            elif plan=='equipped':inputs=[1,4,3,4]+[generator.choice((0,2,4))]*generator.randrange(0,3)+[4]+[generator.choice((0,0,1,3,2)) for _ in range(generator.randrange(1,8))]+[4,generator.choice((2,0)),4]
            else:inputs=[generator.choice((0,1,2,3,4,4,0,0,5)) for _ in range(generator.randrange(5,60))]
            inputs+= [generator.choice((0,1,2,3,4)) for _ in range(generator.randrange(0,10))]
            shop.open(merchant);shop.cpu.mem_write(P(SAVE),bytes(save));shop.call(0x801c58f4,2000000,until=0x801c5a48);shop.feed=list(inputs)
            shop.call(0x801ccad8,60000000)
            after=bytes(shop.cpu.mem_read(P(SAVE),0x2400))
            changed=[offset for offset in range(0x2400) if after[offset]!=save[offset]]
            allowed=set(range(GOLD,GOLD+4))
            for _,ids_at,quantities_at,count in BANKS:allowed|=set(range(ids_at,ids_at+count))|set(range(quantities_at,quantities_at+count))
            for character in range(11):allowed|=set(range(0x26c+character*0xa4+0x74,0x26c+character*0xa4+0x77))
            assert all(offset in allowed for offset in changed),(merchant,trial,[hex(o) for o in changed if o not in allowed])
            sessions.append(dict(merchant=merchant,recruited=struct.unpack_from('<H',save,0x1d30)[0],frame_mask=struct.unpack_from('<H',save,0x1d32)[0],
                                 inputs=shop.consumed,before=typed(save),after=typed(after)))
    bought=sum(1 for s in sessions if s['after']['gold']<s['before']['gold'])
    sold=sum(1 for s in sessions if s['after']['gold']>s['before']['gold'] or (s['after']['gold']==s['before']['gold']==9999999 and s['after']['banks']!=s['before']['banks']))
    equipped=sum(1 for s in sessions if s['after']['accessories']!=s['before']['accessories'])
    with tempfile.TemporaryDirectory(prefix='xeno-shop-retail-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(merchants=merchants,sessions=sessions)))
        keep=next((a[7:] for a in sys.argv if a.startswith('--keep=')),None)
        if keep:Path(keep).write_text(path.read_text())
        result=subprocess.run(['dotnet','run','--no-build','--project','tests/domain/XenoDomainContracts.csproj','--','--shop-retail-cases='+str(path),'--disc-image='+image],cwd=root,capture_output=True,text=True,timeout=900)
        assert result.returncode==0 and 'XENO_NATIVE_SHOP_RETAIL_PASS' in result.stdout,result.stdout[-4000:]+result.stderr[-4000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_SHOP_RETAIL_PASS' in line))
    print(f'XENO_RETAIL_SHOP_PASS merchants={len(merchants)} stock_rows={sum(len(m["stock"]) for m in merchants)} sessions={len(sessions)} purchases={bought} sales={sold} equipped_sales={equipped} '
          f'inputs={sum(len(s["inputs"]) for s in sessions)} stock=801c6a6c control=801ccad8 buy=801cf780 purchase=801cf2a0 sell=801d0e68 sale=801d0c18')

if __name__=='__main__':
    main()
