"""Verify owned Lahan merchant dispatch, stock compaction and price routines."""
from pathlib import Path
import copy
import json
import os
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.shop_rules import ShopRulesCompiler


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_V0,UC_MIPS_REG_S0,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S6,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'disc1.bin') as disc:
        executable=disc.executable();field=unpack(disc.file(36));store=disc.file(disc.dirs[16]+7)
        stock=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]-1))[6])
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        bundle=disc.field(6);script=unpack(bundle[struct.unpack_from('<I',bundle,0x144)[0]:]);actors=struct.unpack_from('<I',script,0x80)[0];code=script[0x84+actors*64:]
        compiler=ShopRulesCompiler(disc);package=compiler.compile()
    assert code[0xb2:0xb6]==bytes.fromhex('fe590180')
    assert struct.unpack_from('<I',field,0x800ae6a0-0x8006faf0+0x59*4)[0]==0x800939a0
    load,size=struct.unpack_from('<II',executable,24)
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,field);cpu.mem_write(0x1c5000,store)
    for boundary in (0x801c6b70,0x801cdf74,0x801d013c):cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x801ff000),begin=boundary,end=boundary)
    dispatch_cases=0
    for merchant in (0,1,39,255,256,32767):
        for pc in (123,65534):
            cpu.mem_write(0xb0078,struct.pack('<I',0x80100000));cpu.mem_write(0xadc00,struct.pack('<I',0x80120000));cpu.mem_write(0x1000cc,struct.pack('<H',pc));cpu.mem_write(0x120000+pc,bytes((0x59,merchant&255,(merchant>>8)|128)))
            cpu.mem_write(0x4f350,struct.pack('<I',17));cpu.mem_write(0xadb64,bytes(4));cpu.mem_write(0xb00c0,bytes(4))
            cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x800939a0,0x801ff000,count=1000)
            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            assert cpu.mem_read(0x59171,1)==bytes((merchant&255,))
            assert struct.unpack('<I',cpu.mem_read(0xadb64,4))[0]==4 and struct.unpack('<I',cpu.mem_read(0xb00c0,4))[0]==1
            assert struct.unpack('<H',cpu.mem_read(0x1000cc,2))[0]==(pc+3)&65535
            assert struct.unpack('<I',cpu.mem_read(0x4f350,4))[0]==18
            dispatch_cases+=1
    # The original menu scans three groups of thirty IDs in each 92-byte
    # merchant record, compacting nonzero IDs and retaining their category.
    assert len(stock)==40*92+4 and stock[-4:]==bytes(4)
    cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));cpu.mem_write(0x101e2c,struct.pack('<I',0x80130000));cpu.mem_write(0x130000,stock)
    for merchant in range(40):
        cpu.mem_write(0x59171,bytes((merchant,)));cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.emu_start(0x801c6a6c,0x801ff000,count=10000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000,(merchant,hex(cpu.reg_read(UC_MIPS_REG_PC)))
        expected=[(item,index//30) for index,item in enumerate(stock[merchant*92:merchant*92+90]) if item]
        assert len(expected)<=48
        assert struct.unpack('<I',cpu.mem_read(0x1d1f50,4))[0]==len(expected)
        assert list(cpu.mem_read(0x101e30,len(expected)))==[item for item,_ in expected]
        assert list(cpu.mem_read(0x101e60,len(expected)))==[category for _,category in expected]
        if merchant==1:assert expected==[(1,2),(6,2),(49,2),(50,2)]
    cpu.mem_write(0x100330,struct.pack('<I',0x80110000));cpu.mem_write(0x11001c,struct.pack('<I',0x80130000));cpu.mem_write(0x130000,items)
    for item,expected_price in ((1,20),(6,100),(49,50),(50,150)):
        cpu.mem_write(0x101e30,bytes((item,)));cpu.reg_write(UC_MIPS_REG_V0,0x80100000);cpu.reg_write(UC_MIPS_REG_S6,0)
        cpu.emu_start(0x801cdf50,0x801ff000,count=100)
        assert cpu.reg_read(UC_MIPS_REG_S4)==expected_price,(item,cpu.reg_read(UC_MIPS_REG_S4),expected_price)
        cpu.reg_write(UC_MIPS_REG_S0,0x80130000+item*16);cpu.emu_start(0x801d0130,0x801ff000,count=100)
        assert cpu.reg_read(UC_MIPS_REG_S3)==expected_price//2
    for price in (0,1,2,3,20,99,100,65535):
        cpu.mem_write(0x130012,struct.pack('<H',price));cpu.mem_write(0x101e30,bytes((1,)));cpu.reg_write(UC_MIPS_REG_V0,0x80100000);cpu.reg_write(UC_MIPS_REG_S6,0)
        cpu.emu_start(0x801cdf50,0x801ff000,count=100);assert cpu.reg_read(UC_MIPS_REG_S4)==price
        cpu.reg_write(UC_MIPS_REG_S0,0x80130010);cpu.emu_start(0x801d0130,0x801ff000,count=100);assert cpu.reg_read(UC_MIPS_REG_S3)==price//2
    # The retail basket commit takes the remaining gold computed by its UI.
    # Supply that budget and the four pending quantities, skipping only sound.
    # Its actual slot search, insertion and byte stack writes remain original.
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x801cac7c,end=0x801cac7c)
    cases=[];purchases=0
    for name,slots,quantities,basket,gold in (
        ('new_basket',[-1]*150,{},[2,0,1,1],2000),
        ('exact_budget_max_stack',[-1]*150,{},[99,0,0,0],1980),
        ('existing_and_new',[1]+[-1]*149,{'1':98},[1,1,0,0],1500),
        ('ordered_holes',[6,-1,1]+[-1]*147,{'1':3,'6':2},[0,1,3,1],2000),
        ('full_existing',list(range(1,151)),{str(i):1 for i in range(1,151)},[1,1,0,0],2000),
        ('fill_last_holes',[i for i in range(1,151) if i not in (49,50)]+[-1,-1],{str(i):1 for i in range(1,151) if i not in (49,50)},[0,0,1,1],2000),
    ):
        cpu.mem_write(0x100450,struct.pack('<I',0x80110000));cpu.mem_write(0x101e30,bytes((1,6,49,50))+bytes(44));cpu.mem_write(0x101e60,bytes((2,2,2,2))+bytes(44));cpu.mem_write(0x114654,bytes(basket)+bytes(44))
        cpu.mem_write(0x6f65a,bytes(0 if item<0 else item for item in slots));cpu.mem_write(0x6f5c4,bytes(0 if item<0 else quantities[str(item)] for item in slots));cpu.mem_write(0x6ef58,struct.pack('<I',gold))
        budget=gold-sum(row['price']*quantity for row,quantity in zip(compiler.stock,basket))
        cpu.reg_write(UC_MIPS_REG_A0,budget);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801cf2a0,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        source_slots=list(cpu.mem_read(0x6f65a,150));source_quantities=list(cpu.mem_read(0x6f5c4,150));expected_inventory={str(item):count for item,count in zip(source_slots,source_quantities) if item and count};expected_slots=[item if item and count else -1 for item,count in zip(source_slots,source_quantities)]
        assert struct.unpack('<I',cpu.mem_read(0x6ef58,4))[0]==budget
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=gold,inventory=quantities,inventory_slots={'0':slots})
        cases.append(dict(name=name,catalog_id='shop',actions=package['actions'],world=world,action='shop.purchase',facts=dict(quantities=basket),expected=[dict(path=['gold'],value=budget),dict(path=['inventory'],value=expected_inventory),dict(path=['inventory_slots','0'],value=expected_slots),dict(path=['shop','result'],value='ok'),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]));purchases+=1
    for name,slots,quantities,basket,gold,status in (
        ('insufficient_gold',[-1]*150,{},[2,0,1,1],239,'insufficient_gold'),
        ('stack_overflow',[1]+[-1]*149,{'1':98},[2,0,0,0],2000,'stack_full'),
        ('atomic_bank_full',[i for i in range(1,151) if i not in (49,50)]+[151,-1],{str(i):1 for i in range(1,152) if i not in (49,50)},[0,0,1,1],2000,'inventory_full'),
    ):
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=gold,inventory=quantities,inventory_slots={'0':slots})
        cases.append(dict(name=name,catalog_id='shop',actions=package['actions'],world=world,action='shop.purchase',facts=dict(quantities=basket),expected=[dict(path=['gold'],value=gold),dict(path=['inventory'],value=quantities),dict(path=['inventory_slots','0'],value=slots),dict(path=['shop','result'],value=status),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]))
    for basket in ([0,0,0,0],[1,0,0],[1,0,0,0,1],[100,0,0,0],[-1,0,0,0],[1.5,0,0,0],['1',0,0,0],[True,0,0,0]):
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=2000,inventory={},inventory_slots={'0':[-1]*150})
        cases.append(dict(name='invalid_'+str(basket),catalog_id='shop',actions=package['actions'],world=world,action='shop.purchase',facts=dict(quantities=basket),rejected=True,expected=[]))
    world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=2000,inventory={'257':2},inventory_slots={'0':[-1]*150,'1':[257]+[-1]*99})
    cases.append(dict(name='other_bank_preserved',catalog_id='shop',actions=package['actions'],world=world,action='shop.purchase',facts=dict(quantities=[1,0,0,0]),expected=[dict(path=['gold'],value=1980),dict(path=['inventory'],value={'1':1,'257':2}),dict(path=['inventory_slots','1'],value=[257]+[-1]*99)]))
    for field,value in (('open',False),('merchant',2),('busy',True)):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True);world['shop'][field]=value;world.update(gold=2000,inventory={},inventory_slots={'0':[-1]*150})
        cases.append(dict(name='permission_'+field,catalog_id='shop',actions=package['actions'],world=world,action='shop.purchase',facts=dict(quantities=[1,0,0,0]),rejected=True,expected=[]))
    for name,gold,basket,next_basket,expected_gold,expected_inventory,expected_slots in (
        ('repeat_purchase',2000,[1,0,0,0],[0,1,0,0],1880,{'1':1,'6':1},[1,6]+[-1]*148),
        ('retry_after_refusal',199,[10,0,0,0],[1,0,0,0],179,{'1':1},[1]+[-1]*149),
    ):
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=gold,inventory={},inventory_slots={'0':[-1]*150})
        cases.append(dict(name=name,catalog_id='shop',actions=package['actions'],world=world,action='shop.purchase',facts=dict(quantities=basket),dispatches=[dict(action='shop.purchase',facts=dict(quantities=next_basket))],expected=[dict(path=['gold'],value=expected_gold),dict(path=['inventory'],value=expected_inventory),dict(path=['inventory_slots','0'],value=expected_slots),dict(path=['shop','result'],value='ok'),dict(path=['shop','busy'],value=False)]))
    with tempfile.TemporaryDirectory(prefix='xeno-shop-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(dict(catalogs={'shop':package['catalog']},cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(Path(__file__).resolve().parents[1]),'res://tests/validate_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=60)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_SHOP_SOURCE_PASS dispatch={dispatch_cases} real_operand_reader=1 merchant_byte=1 menu=4 awaited_flag=1 pc_wrap=1 stock_records=40 lahan_stock=4 prices=4 price_boundaries=8 original_compaction=1 original_buy_and_sell_price=1')
    print(f'XENO_SHOP_PURCHASE_NATIVE_PASS source_baskets={purchases} native_cases={len(cases)} canonical_inventory=1 ordered_slots=1 atomic_failure=1 sound_stub=1 sales_and_ui_unverified=1')


if __name__=='__main__':main()
