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
from asset_pipeline.field_events import FieldEventCompiler,compile_disc_field
from asset_pipeline.shop_assets import ShopAssetImporter
from asset_pipeline.title_menu import extract_title_menu


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_V0,UC_MIPS_REG_S0,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S6,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'disc1.bin') as disc:
        executable=disc.executable();field=unpack(disc.file(36));store=disc.file(disc.dirs[16]+7)
        stock=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]-1))[6])
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        bundle=disc.field(6);script=unpack(bundle[struct.unpack_from('<I',bundle,0x144)[0]:]);actors=struct.unpack_from('<I',script,0x80)[0];code=script[0x84+actors*64:]
        compiler=ShopRulesCompiler(disc);package=compiler.compile()
        field_package=compile_disc_field(disc,6,initial_progress=6)
        assert not field_package['errors'] and all(name in field_package['actions'] for name in ('shop.purchase','shop.sale'))
        shop_edges=[edge for flow in field_package['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] if any(command['type']=='shop.open' for command in edge.get('commands',[]))]
        assert len(shop_edges)==1 and shop_edges[0]['source']['pc']==0xb2 and shop_edges[0]['source']['bytes']=='fe590180'
        with tempfile.TemporaryDirectory(prefix='xeno-shop-interface-') as folder:
            from PIL import Image
            import hashlib
            assets=ShopAssetImporter(disc).install(folder);folder=Path(folder)
            interface=json.loads((folder/assets['shop.interface']['file']).read_text())
            assert len(interface['glyphs'])==385
            original,_=extract_title_menu(disc)
            for name,identifier in (('new_game',291),('continue',292),('sound',293),('cursor',264),('orb',265),('orb_selected',278)):
                quads=interface['glyphs'][str(identifier)]['quads'];assert len(quads)==1
                quad=quads[0]
                with Image.open(folder/assets[quad['texture']]['file']) as image:
                    image=image.convert('RGBA')
                    if quad['flip_x']:image=image.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
                    if quad['flip_y']:image=image.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
                    assert image.size==original[name][0].size and image.tobytes()==original[name][0].tobytes(),name
                assert quad['offset']==original[name][1]['offset'],name
            # Buy spans two polygons; Sell/Exit are single image strips.
            # Larger menu pieces need the full eighteen-polygon path.
            assert [len(interface['glyphs'][str(identifier)]['quads']) for identifier in (309,310,311)]==[2,1,1]
            assert max(len(glyph['quads']) for glyph in interface['glyphs'].values())==18
            for record in assets.values():assert hashlib.sha256((folder/record['file']).read_bytes()).hexdigest()==record['sha256']
            interface_images=len(assets)-1
    assert code[0xb2:0xb6]==bytes.fromhex('fe590180')
    assert struct.unpack_from('<I',field,0x800ae6a0-0x8006faf0+0x59*4)[0]==0x800939a0
    load,size=struct.unpack_from('<II',executable,24)
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,field);cpu.mem_write(0x1c5000,store)
    for boundary in (0x801c6b70,0x801cdf74,0x801d013c,0x801d10a4):cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x801ff000),begin=boundary,end=boundary)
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
    # Keep the original menu construction/control instructions. Substitute
    # only glyph packet emission and frame presentation, capturing their API.
    cpu.mem_write(0x100350,struct.pack('<I',0x80150000));cpu.mem_write(0x10033c,struct.pack('<I',0x80160000));cpu.mem_write(0x1002dc,struct.pack('<I',0x80170000))
    draw_calls=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(draw_calls.append(dict(glyph=machine.reg_read(UC_MIPS_REG_A1),origin=list(struct.unpack('<ii',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,8))),scale=struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+24)&0x1fffffff,4))[0])),machine.reg_write(UC_MIPS_REG_V0,len(interface['glyphs'][str(machine.reg_read(UC_MIPS_REG_A1))]['quads'])),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8002675c,end=0x8002675c)
    presentation_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x801cb014,end=0x801cb014)
    cpu.reg_write(UC_MIPS_REG_A0,4);cpu.reg_write(UC_MIPS_REG_A1,0x801d1f54);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    cpu.emu_start(0x801cc024,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    assert [call['glyph'] for call in draw_calls]==[265,265,266,309,265,266,267,309,310,309,310,311]
    assert all(call['origin']==interface['main_menu']['origin'] and call['scale']==interface['main_menu']['scale'] for call in draw_calls)
    cpu.hook_del(presentation_hook)
    for stub in (0x801cc024,0x801cbc88,0x801cc54c,0x801cbcf0,0x801c6430):cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=stub,end=stub)
    selected=[];inputs=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.mem_write(0x100325,bytes((inputs.pop(0),))),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cb014,end=0x801cb014)
    selection_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(selected.append(machine.mem_read(0x100336,1)[0]),machine.reg_write(UC_MIPS_REG_V0,0),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cc97c,end=0x801cc97c)
    navigation_cases=0;navigation=[]
    for sequence,selection in (([4],2),([1,4],1),([1,1,4],0),([1,1,1,4],2),([3,4],0),([3,3,4],1),([3,3,3,4],2),([5],None)):
        inputs[:]=sequence;selected.clear();cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801ccad8,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and not inputs
        assert selected==([] if selection is None else [selection]),(sequence,selected,selection)
        navigation.append((sequence,selection))
        navigation_cases+=1
    cpu.hook_del(selection_hook)
    destinations=[]
    for address,destination in ((0x801d1ca4,'sell'),(0x801cf780,'buy')):
        cpu.hook_add(UC_HOOK_CODE,lambda machine,*_,destination=destination:(destinations.append(destination),machine.reg_write(UC_MIPS_REG_V0,0),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=address,end=address)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x801d1f10,end=0x801d1f10)
    for selection in range(3):
        destinations.clear();cpu.mem_write(0x100336,bytes((selection,)));cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801cc97c,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert destinations==([] if selection==0 else [interface['main_menu']['selection_actions'][selection]])
        assert cpu.reg_read(UC_MIPS_REG_V0)==(0 if selection==0 else 1)
    # Run the original sale-list builder up to its first presentation call.
    # Consumables use category 2. Bit 0x10 at item record +6 hides an item;
    # neither a zero price nor other flag bits makes it ineligible.
    sale_list_cases=0
    for flags,price in ((0,0),(0,1),(0,20),(0x10,20),(0x11,20),(0xef,0)):
        records=bytearray(items);records[16+6]=flags;struct.pack_into('<H',records,16+2,price)
        cpu.mem_write(0x130000,bytes(records));cpu.mem_write(0x140000,bytes((1,0,1,1)));cpu.mem_write(0x140100,bytes((3,3,0,2)))
        cpu.reg_write(UC_MIPS_REG_A0,4);cpu.reg_write(UC_MIPS_REG_A1,0x80140000);cpu.reg_write(UC_MIPS_REG_A2,0x80140100);cpu.reg_write(UC_MIPS_REG_A3,2)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.mem_write(0x1fe010,struct.pack('<III',1,0,0))
        cpu.emu_start(0x801d0e68,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        frame=0x1fe000-0xd0
        ids,counts=struct.unpack('<I',cpu.mem_read(frame+0x60,4))[0],struct.unpack('<I',cpu.mem_read(frame+0x78,4))[0]
        count=struct.unpack('<I',cpu.mem_read(frame+0x90,4))[0] if not flags&0x10 else 0
        # The zero-result path never initializes the UI's count field.
        assert cpu.mem_read(ids&0x1fffffff,4)==(bytes(4) if flags&0x10 else bytes((1,1,0,0)))
        assert cpu.mem_read(counts&0x1fffffff,4)==(bytes(4) if flags&0x10 else bytes((3,2,0,0)))
        assert count==(0 if flags&0x10 else 2)
        sale_list_cases+=1
    cpu.mem_write(0x130000,items)
    # Sale confirmation commits the selected quantities against the original
    # ordered bank. Exhausted stacks clear IDs in place, retaining later slots.
    sale_baskets=0;sale_cases=[]
    for name,ids,counts,sold,gold in (
        ('partial',[1,6,49],[3,2,1],[1,0,0],100),
        ('exhausted_hole',[1,6,49],[3,2,1],[3,0,1],100),
        ('preexisting_hole',[1,0,6,50],[2,0,3,1],[0,0,2,1],200),
        ('cap',[1],[99],[99],9999990),
        ('empty_basket',[1,6],[2,3],[0,0],100),
        ('last_slot',[0]*149+[1],[0]*149+[3],[0]*149+[2],100),
    ):
        capacity=150;ids=ids+[0]*(capacity-len(ids));counts=counts+[0]*(capacity-len(counts));sold=sold+[0]*(capacity-len(sold))
        revenue=sum((struct.unpack_from('<H',items,item*16+2)[0]>>1)*quantity for item,quantity in zip(ids,sold))
        cpu.mem_write(0x140000,bytes(ids));cpu.mem_write(0x140100,bytes(sold));cpu.mem_write(0x6f65a,bytes(ids));cpu.mem_write(0x6f5c4,bytes(counts))
        cpu.reg_write(UC_MIPS_REG_A0,gold+revenue);cpu.reg_write(UC_MIPS_REG_A1,0x80140000);cpu.reg_write(UC_MIPS_REG_A2,0x80140100);cpu.reg_write(UC_MIPS_REG_A3,capacity)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.mem_write(0x1fe010,struct.pack('<IIIII',0x8006f65a,0x8006f5c4,0,1,0))
        cpu.emu_start(0x801d0c18,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000,name
        expected_counts=[count-quantity for count,quantity in zip(counts,sold)]
        assert list(cpu.mem_read(0x6f5c4,capacity))==expected_counts,name
        assert list(cpu.mem_read(0x6f65a,capacity))==[item if count else 0 for item,count in zip(ids,expected_counts)],name
        assert struct.unpack('<I',cpu.mem_read(0x6ef58,4))[0]==min(9999999,gold+revenue),name
        if any(sold):
            world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=gold,inventory={str(item):count for item,count in zip(ids,counts) if item},inventory_slots={'0':[item if item else -1 for item in ids]})
            sale_cases.append(dict(name='sale_'+name,catalog_id='shop',actions=package['actions'],world=world,action='shop.sale',facts=dict(quantities=sold),expected=[dict(path=['gold'],value=min(9999999,gold+revenue)),dict(path=['inventory'],value={str(item):count for item,count in zip(ids,expected_counts) if item}),dict(path=['inventory_slots','0'],value=[item if count else -1 for item,count in zip(ids,expected_counts)]),dict(path=['shop','result'],value='ok'),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]))
        sale_baskets+=1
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
    for name,ids,inventory,basket,status in (
        ('empty_slot',[-1]*150,{},[1]+[0]*149,'unavailable'),
        ('missing_count',[1]+[-1]*149,{},[1]+[0]*149,'unavailable'),
        ('too_many',[1]+[-1]*149,{'1':2},[3]+[0]*149,'unavailable'),
        ('atomic_second_missing',[1,6]+[-1]*148,{'1':2,'6':1},[1,2]+[0]*148,'unavailable'),
        ('outside_bank',[257]+[-1]*149,{'257':2},[1]+[0]*149,'unsellable'),
    ):
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=100,inventory=inventory,inventory_slots={'0':ids})
        sale_cases.append(dict(name='sale_'+name,catalog_id='shop',actions=package['actions'],world=world,action='shop.sale',facts=dict(quantities=basket),expected=[dict(path=['gold'],value=100),dict(path=['inventory'],value=inventory),dict(path=['inventory_slots','0'],value=ids),dict(path=['shop','result'],value=status),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]))
    unsellable=next(int(item) for item,record in compiler.sale_records.items() if not record['allowed'])
    world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=100,inventory={str(unsellable):2},inventory_slots={'0':[unsellable]+[-1]*149})
    sale_cases.append(dict(name='sale_flagged_item',catalog_id='shop',actions=package['actions'],world=world,action='shop.sale',facts=dict(quantities=[1]+[0]*149),expected=[dict(path=['gold'],value=100),dict(path=['inventory'],value={str(unsellable):2}),dict(path=['inventory_slots','0'],value=[unsellable]+[-1]*149),dict(path=['shop','result'],value='unsellable')]))
    for basket in ([0]*150,[1]+[0]*148,[1]+[0]*150,[100]+[0]*149,[-1]+[0]*149,[1.5]+[0]*149,['1']+[0]*149,[True]+[0]*149):
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=100,inventory={'1':99},inventory_slots={'0':[1]+[-1]*149})
        sale_cases.append(dict(name='sale_invalid_'+str(basket[:2])+'_'+str(len(basket)),catalog_id='shop',actions=package['actions'],world=world,action='shop.sale',facts=dict(quantities=basket),rejected=True,expected=[]))
    for field,value in (('open',False),('merchant',2),('busy',True)):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True);world['shop'][field]=value;world.update(gold=100,inventory={'1':2},inventory_slots={'0':[1]+[-1]*149})
        sale_cases.append(dict(name='sale_permission_'+field,catalog_id='shop',actions=package['actions'],world=world,action='shop.sale',facts=dict(quantities=[1]+[0]*149),rejected=True,expected=[]))
    world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=100,inventory={'1':2,'257':2},inventory_slots={'0':[1]+[-1]*149,'1':[257]+[-1]*99})
    sale_cases.append(dict(name='sale_then_repurchase',catalog_id='shop',actions=package['actions'],world=world,action='shop.sale',facts=dict(quantities=[2]+[0]*149),dispatches=[dict(action='shop.purchase',facts=dict(quantities=[1,0,0,0]))],expected=[dict(path=['gold'],value=100),dict(path=['inventory'],value={'1':1,'257':2}),dict(path=['inventory_slots','0'],value=[1]+[-1]*149),dict(path=['inventory_slots','1'],value=[257]+[-1]*99),dict(path=['shop','result'],value='ok')]))
    cases+=sale_cases
    header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
    session=FieldEventCompiler(bytes(header)+bytes.fromhex('fe59018087098000'),field=6).compile()
    catalogs={'shop':package['catalog'],'shop.field':[session['flow']]+package['catalog']}
    for name,receipts,dispatches,opened,count,result,gold,quantity in (
        ('field_shop_wait',[],[],True,0,'',100,0),
        ('field_shop_purchase',[],[dict(action='shop.purchase',facts=dict(quantities=[1,0,0,0]))],True,0,'ok',80,1),
        ('field_shop_close',[dict(type='shop.open',args=dict(merchant=1))],[],False,1,'',100,0),
    ):
        world=copy.deepcopy(package['world']);world.update(menu_open=False,gold=100,inventory={'1':0},inventory_slots={'0':[-1]*150},vars=session['variables'],entities={'0':dict(initialized=False)},initialized_count=0)
        cases.append(dict(name=name,catalog_id='shop.field',actions={'field.test':{},**package['actions']},world=world,action='field.test',receipts=receipts,dispatches=dispatches,expected_command_counts={} if receipts else {'shop.open':1},expected=[dict(path=['shop','open'],value=opened),dict(path=['menu_open'],value=opened),dict(path=['initialized_count'],value=count),dict(path=['vars','0'],value=9 if receipts else 0),dict(path=['gold'],value=gold),dict(path=['inventory','1'],value=quantity),dict(path=['shop','result'],value=result)]))
    # Retain the complete original merchant routine as well as the isolated
    # opcode check: greeting, first-visit flag, shop wait, farewell and return.
    merchant_flow=next(flow for flow in field_package['catalog'] if flow['id']=='field.6.actor.11.script.2')
    catalogs['shop.merchant']=[merchant_flow]+package['catalog']
    for first_visit in (True,False):
        for closing in (False,True):
            world=copy.deepcopy(field_package['world']);world['first_tick']=True;world['requests']['11.2']['requested']=1;world['vars']['1030']=0 if first_visit else 1
            receipts=[dict(type='dialogue.wait',facts=dict(choice=0))]
            if closing:receipts += [dict(type='shop.open',args=dict(merchant=1)),dict(type='dialogue.wait',facts=dict(choice=0))]
            cases.append(dict(name=f'merchant_first_{first_visit}_closed_{closing}',catalog_id='shop.merchant',actions={'field.test':{},**package['actions']},world=world,action='field.test',receipts=receipts,expected=[dict(path=['shop','open'],value=not closing),dict(path=['menu_open'],value=not closing),dict(path=['vars','1030'],value=1),dict(path=['requests','11.2','completed'],value=1 if closing else 0),dict(path=['gold'],value=world['gold']),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots'])]))
    menu_cases=[]
    for sequence,selection in navigation:
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=100,inventory={'1':2},inventory_slots={'0':[1]+[-1]*149})
        closing=selection in (None,0);page='main' if closing else interface['main_menu']['selection_actions'][selection]
        menu_cases.append(dict(name='main_menu_'+str(sequence),catalog_id='shop',actions=package['actions'],world=world,action='shop.main_input',facts=dict(button=sequence[0]),dispatches=[dict(action='shop.main_input',facts=dict(button=button)) for button in sequence[1:]],expected=[dict(path=['shop','selection'],value=2 if selection is None else selection),dict(path=['shop','page'],value=page),dict(path=['shop','close_requested'],value=closing),dict(path=['gold'],value=100),dict(path=['inventory'],value={'1':2}),dict(path=['inventory_slots','0'],value=[1]+[-1]*149)]))
    for button in (0,2,6,-1,1.5,'1',True):
        world=copy.deepcopy(package['world']);world['shop']['open']=True
        menu_cases.append(dict(name='main_invalid_'+str(button),catalog_id='shop',actions=package['actions'],world=world,action='shop.main_input',facts=dict(button=button),rejected=True,expected=[]))
    for field,value in (('open',False),('merchant',2),('busy',True),('page','buy'),('page','sell'),('close_requested',True)):
        world=copy.deepcopy(package['world']);world['shop']['open']=True;world['shop'][field]=value
        menu_cases.append(dict(name='main_permission_'+field+'_'+str(value),catalog_id='shop',actions=package['actions'],world=world,action='shop.main_input',facts=dict(button=1),rejected=True,expected=[]))
    cases+=menu_cases
    for case in cases:case['configuration']=package['configuration']
    with tempfile.TemporaryDirectory(prefix='xeno-shop-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(Path(__file__).resolve().parents[1]),'res://tests/validate_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=60)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_SHOP_SOURCE_PASS dispatch={dispatch_cases} real_operand_reader=1 merchant_byte=1 menu=4 awaited_flag=1 pc_wrap=1 stock_records=40 lahan_stock=4 prices=4 price_boundaries=8 original_compaction=1 original_buy_and_sell_price=1')
    print(f'XENO_SHOP_SALE_SOURCE_PASS eligibility={sale_list_cases} baskets={sale_baskets} item_flag_0x10=1 zero_price_allowed=1 ordered_holes=1 gold_cap=9999999 sound_stub=1')
    print(f'XENO_SHOP_PURCHASE_NATIVE_PASS source_baskets={purchases} native_cases={len(cases)-len(sale_cases)-len(menu_cases)-7} canonical_inventory=1 ordered_slots=1 atomic_failure=1 sound_stub=1 ui_unverified=1')
    print(f'XENO_SHOP_SALE_NATIVE_PASS source_baskets={sale_baskets-1} native_cases={len(sale_cases)} canonical_inventory=1 ordered_slots=1 atomic_failure=1 ui_unverified=1')
    print('XENO_SHOP_FIELD_NATIVE_PASS field=6 source_pc=0xb2 translation_errors=0 cases=7 original_merchant_routine=1 first_and_repeat_greetings=1 awaited_session=1 purchase_while_open=1 source_continuation_on_close=1 ui_unverified=1')
    print(f'XENO_SHOP_INTERFACE_ASSETS_PASS glyphs=385 textures={interface_images} independent_title_pixel_comparisons=6 shop_labels=3 max_polygons=18 installed_hashes=1 presentation_unverified=1')
    print(f'XENO_SHOP_MENU_SOURCE_PASS draw_calls={len(draw_calls)} origin=160,150 scale=4096 navigation={navigation_cases} initial_selection=2 initial_action=buy dispatch=3 wrapping=1 cancel_without_transaction=1 presentation_stub=1')
    print(f'XENO_SHOP_MENU_NATIVE_PASS source_sequences={len(navigation)} cases={len(menu_cases)} initial_action=buy canonical_inventory_unchanged=1 presentation_unverified=1')


if __name__=='__main__':main()
