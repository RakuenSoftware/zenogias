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
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_V0,UC_MIPS_REG_S0,UC_MIPS_REG_S1,UC_MIPS_REG_S2,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S5,UC_MIPS_REG_S6,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'disc1.bin') as disc:
        executable=disc.executable();field=unpack(disc.file(36));store=disc.file(disc.dirs[16]+7)
        stock=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]-1))[6])
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        equipment_raw=disc.file(disc.dirs[16]);equipment_bundle=RigAssetImporter.parts(equipment_raw);equipment_records={1:unpack(equipment_bundle[1]),2:unpack(equipment_bundle[2])}
        bundle=disc.field(6);script=unpack(bundle[struct.unpack_from('<I',bundle,0x144)[0]:]);actors=struct.unpack_from('<I',script,0x80)[0];code=script[0x84+actors*64:]
        compiler=ShopRulesCompiler(disc);package=compiler.compile()
        field_package=compile_disc_field(disc,6,initial_progress=6)
        assert not field_package['errors'] and all(name in field_package['actions'] for name in ('shop.purchase','shop.sale'))
        shop_edges=[edge for flow in field_package['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] if any(command['type']=='shop.open' for command in edge.get('commands',[]))]
        assert len(shop_edges)==1 and shop_edges[0]['source']['pc']==0xb2 and shop_edges[0]['source']['bytes']=='fe590180'
        with tempfile.TemporaryDirectory(prefix='xeno-shop-interface-') as folder:
            from PIL import Image
            import hashlib
            importer=ShopAssetImporter(disc);assets=importer.install(folder);folder=Path(folder)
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
            window_texture_checks=0
            for box in interface['windows']['buy']:
                for quad in box['quads']:
                    if not quad['texture'].endswith('-average'):continue
                    glyph=interface['glyphs'][str(quad['glyph'])]['quads'][0];base=importer.textures[glyph['texture'].removeprefix('graphics/shop.ui.')];cx,cy=glyph['clut'];palette=importer.vram[cy*1024+cx:cy*1024+cx+16]
                    expected_alpha=bytes(0 if palette[index]==0 else 128 if palette[index]&0x8000 else 255 for index in base.tobytes())
                    with Image.open(folder/assets[quad['texture']]['file']) as image:assert image.getchannel('A').tobytes()==expected_alpha
                    window_texture_checks+=1
            row_raster_pixels={}
            count_raster_pixels={}
            for quantity,label in interface['counts'].items():
                with Image.open(folder/assets[label['texture']]['file']) as image:count_raster_pixels[int(quantity)]=image.convert('RGBA').tobytes()
            sale_raster_pixels={}
            for group in ('names','row_counts','sale_prices'):
                for identifier,label in interface[group].items():
                    with Image.open(folder/assets[label['texture']]['file']) as image:sale_raster_pixels[group,identifier]=image.convert('RGBA').tobytes()
            for row in compiler.stock:
                for kind in ('names','prices'):
                    key=interface[kind][str(row['item'])]['texture']
                    with Image.open(folder/assets[key]['file']) as image:row_raster_pixels[key]=image.convert('RGBA').tobytes()
            # Execute the original name lookups and one-line font rasterizer.
            # Only font allocation bookkeeping is substituted; the packed
            # pixel output, outline and glyph advances remain original code.
            name_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);name_cpu.mem_map(0,0x200000)
            name_load,name_size=struct.unpack_from('<II',executable,24);name_cpu.mem_write(name_load&0x1fffffff,executable[2048:2048+name_size])
            name_cpu.mem_write(0x120000,unpack(disc.file(disc.dirs[1]+4)));name_cpu.mem_write(0x59360,struct.pack('<I',0x80190000))
            name_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x800320a4,end=0x800320a4)
            name_cpu.reg_write(UC_MIPS_REG_A0,0x80120000);name_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);name_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);name_cpu.emu_start(0x80033558,0x801ff000,count=10000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            name_cpu.mem_write(0x173000,importer.character_codes);name_cpu.mem_write(0x190000+27*4,struct.pack('<I',0x80173000))
            source_name_pointers=0;source_name_pixels=0;source_digit_pixels=0;colors=((0,0,0,0),(238,238,238,255),(49,33,132,255),(238,238,238,255))
            for bank,member,lookup,address in ((0,22,0x80033818,0x80150000),(1,23,0x80033848,0x80151000),(2,17,0x800337e8,0x80152000)):
                table=importer.names[bank];name_cpu.mem_write(address&0x1fffffff,table);name_cpu.mem_write(0x190000+member*4,struct.pack('<I',address))
                for item in range(1,importer.name_limits[bank]):
                    name_cpu.reg_write(UC_MIPS_REG_A0,item);name_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);name_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);name_cpu.emu_start(lookup,0x801ff000,count=1000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    offset=struct.unpack_from('<H',table,4+item*2)[0];assert name_cpu.reg_read(UC_MIPS_REG_V0)==address+offset;source_name_pointers+=1
                    encoded=table[offset:table.index(0,offset)];identifier=str(bank*256+item)
                    if encoded in (b'',b'\x01'):assert identifier not in interface['names'];continue
                    label=interface['names'][identifier];name_cpu.mem_write(0x130000,encoded+b'\0');name_cpu.mem_write(0x140000,bytes(4096))
                    for register,value in ((UC_MIPS_REG_A0,0x80130000),(UC_MIPS_REG_A1,0x80140000),(UC_MIPS_REG_A2,36),(UC_MIPS_REG_A3,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
                    name_cpu.emu_start(0x80034eac,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    width=name_cpu.reg_read(UC_MIPS_REG_V0);assert label['size']==[width,13],(identifier,label['size'],width);packed=bytes(name_cpu.mem_read(0x140000,4096))
                    rgba=bytes(component for y in range(13) for x in range(width) for component in colors[(packed[y*80+x//2]>>((x%2)*4))&15])
                    with Image.open(folder/assets[label['texture']]['file']) as image:assert image.convert('RGBA').tobytes()==rgba,identifier
                    source_name_pixels+=1
            for digit in range(10):
                name_cpu.mem_write(0x130000,bytes((22+digit,0)));name_cpu.mem_write(0x140000,bytes(4096))
                for register,value in ((UC_MIPS_REG_A0,0x80130000),(UC_MIPS_REG_A1,0x80140000),(UC_MIPS_REG_A2,36),(UC_MIPS_REG_A3,1),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
                name_cpu.emu_start(0x80034eac,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                label=interface['digits'][str(digit)];width=name_cpu.reg_read(UC_MIPS_REG_V0);assert label['size']==[width,13];packed=bytes(name_cpu.mem_read(0x140000,4096))
                rgba=bytes(component for y in range(13) for x in range(width) for component in colors[(packed[y*80+x//2]>>((x%2)*4+2))&3])
                with Image.open(folder/assets[label['texture']]['file']) as image:assert image.convert('RGBA').tobytes()==rgba,digit
                source_digit_pixels+=1
            source_shop_text_pixels=0
            for table,identifiers,group,cells,address in ((importer.descriptions,[row['item'] for row in compiler.stock],'descriptions',57,0x80174000),(importer.menu_text,[124],'text',24,0x80175000),(importer.menu_text,list(range(140,155)),'text',54,0x80175000)):
                name_cpu.mem_write(address&0x1fffffff,table)
                for identifier in identifiers:
                    name_cpu.reg_write(UC_MIPS_REG_A0,address);name_cpu.reg_write(UC_MIPS_REG_A1,identifier);name_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);name_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);name_cpu.emu_start(0x80033728,0x801ff000,count=1000)
                    offset=struct.unpack_from('<H',table,4+identifier*2)[0];assert name_cpu.reg_read(UC_MIPS_REG_V0)==address+offset
                    name_cpu.mem_write(0x140000,bytes(4096))
                    for register,value in ((UC_MIPS_REG_A0,address+offset),(UC_MIPS_REG_A1,0x80140000),(UC_MIPS_REG_A2,cells),(UC_MIPS_REG_A3,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
                    name_cpu.emu_start(0x80034eac,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    width=name_cpu.reg_read(UC_MIPS_REG_V0);label=interface[group][str(identifier)];assert label['size']==[width,13]
                    packed=bytes(name_cpu.mem_read(0x140000,4096));stride=((cells|1)+3)*2;rgba=bytes(component for y in range(13) for x in range(width) for component in colors[(packed[y*stride+x//2]>>((x%2)*4))&3])
                    with Image.open(folder/assets[label['texture']]['file']) as image:assert image.convert('RGBA').tobytes()==rgba
                    source_shop_text_pixels+=1
    assert code[0xb2:0xb6]==bytes.fromhex('fe590180')
    assert struct.unpack_from('<I',field,0x800ae6a0-0x8006faf0+0x59*4)[0]==0x800939a0
    load,size=struct.unpack_from('<II',executable,24)
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,field);cpu.mem_write(0x1c5000,store)
    boundary_hooks={}
    for boundary in (0x801c6b70,0x801cdf74,0x801d013c,0x801d10a4):boundary_hooks[boundary]=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x801ff000),begin=boundary,end=boundary)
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
    destinations=[];destination_hooks=[]
    for address,destination in ((0x801d1ca4,'sell'),(0x801cf780,'buy')):
        destination_hooks.append(cpu.hook_add(UC_HOOK_CODE,lambda machine,*_,destination=destination:(destinations.append(destination),machine.reg_write(UC_MIPS_REG_V0,0),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=address,end=address))
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x801d1f10,end=0x801d1f10)
    for selection in range(3):
        destinations.clear();cpu.mem_write(0x100336,bytes((selection,)));cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801cc97c,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert destinations==([] if selection==0 else [interface['main_menu']['selection_actions'][selection]])
        assert cpu.reg_read(UC_MIPS_REG_V0)==(0 if selection==0 else 1)
    for hook in destination_hooks:cpu.hook_del(hook)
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
    from unicorn.mips_const import UC_MIPS_REG_T4
    sell_list_source=[]
    excluded=next(int(item) for item,record in compiler.sale_records.items() if not record['allowed'])
    for name,ids,quantities in (
        ('empty',[-1]*150,{}),
        ('ordered_holes',[6,-1,1,50,49]+[-1]*145,{'6':2,'1':3,'50':1,'49':4}),
        ('excluded_and_empty',[excluded,6,1]+[-1]*147,{str(excluded):2,'6':0,'1':5}),
        ('last_slot',[-1]*149+[1],{'1':1}),
        ('all_defined_items',list(range(1,150))+[-1],{str(item):item%99+1 for item in range(1,150)}),
        ('zero_price',[47,48]+[-1]*148,{'47':2,'48':3}),
    ):
        cpu.mem_write(0x140000,bytes(0 if item<0 else item for item in ids));cpu.mem_write(0x140100,bytes(0 if item<0 else quantities.get(str(item),0) for item in ids))
        cpu.reg_write(UC_MIPS_REG_A0,150);cpu.reg_write(UC_MIPS_REG_A1,0x80140000);cpu.reg_write(UC_MIPS_REG_A2,0x80140100);cpu.reg_write(UC_MIPS_REG_A3,2)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.mem_write(0x1fe010,struct.pack('<III',1,0,0))
        cpu.emu_start(0x801d0e68,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        frame=0x1fe000-0xd0;count=cpu.reg_read(UC_MIPS_REG_T4)
        source_ids=struct.unpack('<I',cpu.mem_read(frame+0x60,4))[0];source_counts=struct.unpack('<I',cpu.mem_read(frame+0x78,4))[0]
        compact=list(cpu.mem_read(source_ids&0x1fffffff,count));counts=list(cpu.mem_read(source_counts&0x1fffffff,count))
        expected=[item for item in ids if item>0 and quantities.get(str(item),0)>0 and compiler.sale_records[str(item)]['allowed']]
        assert compact==expected and counts==[quantities[str(item)] for item in compact],name
        entries=[dict(item=item,slot=ids.index(item),count=quantity,price=compiler.sale_records[str(item)]['price']) for item,quantity in zip(compact,counts)]
        sell_list_source.append((name,ids,quantities,entries))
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
    # The row renderer's availability byte is a signed budget/price compare.
    # Stack capacity is checked separately by the quantity handler below.
    cpu.hook_del(boundary_hooks[0x801cdf74])
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x801ff000),begin=0x801cdf98,end=0x801cdf98)
    availability_source=[]
    for gold,pending in [(gold,0) for gold in (0,19,20,49,50,99,100,149,150,200,9999999)]+[(200,1),(200,9)]:
        remaining=gold-pending*20;flags=[]
        for row in compiler.stock:
            cpu.mem_write(0x1fe060,struct.pack('<I',remaining));cpu.mem_write(0x1fe068,struct.pack('<I',row['price']));cpu.mem_write(0x140200,b'\xff')
            from unicorn.mips_const import UC_MIPS_REG_S7
            cpu.reg_write(UC_MIPS_REG_S7,0x80140200);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
            cpu.emu_start(0x801cdf74,0x801ff000,count=100);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            flag=cpu.mem_read(0x140200,1)[0];assert flag==(128 if remaining>=row['price'] else 0)
            flags.append(flag)
        availability_source.append((gold,pending,remaining,flags+[0]*4))
    buy_source=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x801ff000),begin=0x801cff04,end=0x801cff04)
    for button,cursor,pending,owned,gold,expected_cursor,expected_pending in (
        (1,0,0,0,100,1,0),(1,7,0,0,100,7,0),(3,0,0,0,100,0,0),(3,3,0,0,100,2,0),
        (0,0,0,0,100,0,1),(2,0,2,0,100,0,1),(2,0,0,0,100,0,0),
        (0,0,98,0,3000,0,99),(0,0,99,0,3000,0,99),(0,0,1,98,3000,0,1),(0,0,0,0,19,0,0),
    ):
        cpu.mem_write(0x100450,struct.pack('<I',0x80110000));cpu.mem_write(0x114654,bytes((pending,))+bytes(47));cpu.mem_write(0x100325,bytes((button,)));cpu.mem_write(0x1d1f50,struct.pack('<I',4));cpu.mem_write(0x1d2260,struct.pack('<H',owned))
        cpu.mem_write(0x1fe028,bytes((1 if gold-pending*20>=20 else 0,))+bytes(7));cpu.mem_write(0x1fe040,struct.pack('<I',20))
        for register,value in ((UC_MIPS_REG_S1,1),(UC_MIPS_REG_S2,0),(UC_MIPS_REG_S3,cursor),(UC_MIPS_REG_S4,pending*20),(UC_MIPS_REG_S5,gold-pending*20),(UC_MIPS_REG_SP,0x801fe000)):
            cpu.reg_write(register,value)
        cpu.emu_start(0x801cfaac,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        source_cursor=cpu.reg_read(UC_MIPS_REG_S3);source_pending=cpu.mem_read(0x114654,1)[0];source_cost=cpu.reg_read(UC_MIPS_REG_S4)
        assert (source_cursor,source_pending,source_cost)==(expected_cursor,expected_pending,expected_pending*20),(button,cursor,pending,owned,gold,source_cursor,source_pending,source_cost)
        assert cpu.reg_read(UC_MIPS_REG_S2)==0 and cpu.reg_read(UC_MIPS_REG_S5)==gold-source_cost
        buy_source.append((button,cursor,pending,owned,gold,source_cursor,source_pending,source_cost))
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
    checkout_source=[];prompt=[];commits=[];answer=[0]
    prompt_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(prompt.append(machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_V0,answer[0]),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cba50,end=0x801cba50)
    commit_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(commits.append(machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cf2a0,end=0x801cf2a0)
    for stub in (0x801cf678,0x801cb13c,0x801cb2fc):cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=stub,end=stub)
    for button,pending,confirmed,expected_prompt,exited,bought in ((4,0,False,None,False,False),(4,1,False,0x8f,False,False),(4,1,True,0x8f,True,True),(5,0,False,None,True,False),(5,1,False,0x8c,False,False),(5,1,True,0x8c,True,False)):
        prompt.clear();commits.clear();answer[0]=int(confirmed);inputs[:]=[255];cpu.mem_write(0x100325,bytes((button,)))
        for register,value in ((UC_MIPS_REG_S1,1),(UC_MIPS_REG_S2,0),(UC_MIPS_REG_S3,0),(UC_MIPS_REG_S4,pending*20),(UC_MIPS_REG_S5,100-pending*20),(UC_MIPS_REG_SP,0x801fe000)):
            cpu.reg_write(register,value)
        cpu.emu_start(0x801cfaac,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert prompt==([] if expected_prompt is None else [expected_prompt])
        assert commits==([80] if bought else []) and (cpu.reg_read(UC_MIPS_REG_S1)==0)==exited
        checkout_source.append((button,pending,confirmed,expected_prompt,exited,bought))
    cpu.hook_del(prompt_hook);cpu.hook_del(commit_hook)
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
    buy_cases=[]
    for button,cursor,pending,owned,gold,source_cursor,source_pending,source_cost in buy_source:
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy',cursor=cursor,basket=[pending,0,0,0],basket_cost=pending*20);world.update(gold=gold,inventory={'1':owned},inventory_slots={'0':([1]+[-1]*149 if owned else [-1]*150)})
        buy_cases.append(dict(name=f'buy_input_{button}_{cursor}_{pending}_{owned}_{gold}',catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_input',facts=dict(button=button),expected=[dict(path=['shop','cursor'],value=source_cursor),dict(path=['shop','basket'],value=[source_pending,0,0,0]),dict(path=['shop','basket_cost'],value=source_cost),dict(path=['gold'],value=gold),dict(path=['inventory'],value={'1':owned}),dict(path=['inventory_slots'],value=world['inventory_slots'])]))
    for button,cost,page in ((4,0,'buy'),(4,20,'buy_confirm'),(5,0,'main'),(5,20,'buy_cancel')):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy',basket=[1 if cost else 0,0,0,0],basket_cost=cost);world.update(gold=100,inventory={})
        buy_cases.append(dict(name=f'buy_prompt_{button}_{cost}',catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_input',facts=dict(button=button),expected=[dict(path=['shop','page'],value=page),dict(path=['shop','basket_cost'],value=cost),dict(path=['gold'],value=100),dict(path=['inventory'],value={})]))
    for button,pending,confirmed,prompt,exited,bought in checkout_source:
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy',basket=[pending,0,0,0],basket_cost=pending*20);world.update(gold=100,inventory={'1':0},inventory_slots={'0':[-1]*150})
        buy_cases.append(dict(name=f'buy_checkout_{button}_{pending}_{confirmed}',catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_input',facts=dict(button=button),dispatches=[] if prompt is None else [dict(action='shop.buy_decide',facts=dict(confirm=confirmed))],expected=[dict(path=['shop','page'],value='main' if exited else 'buy'),dict(path=['gold'],value=80 if bought else 100),dict(path=['inventory','1'],value=1 if bought else 0),dict(path=['inventory_slots','0'],value=[1]+[-1]*149 if bought else [-1]*150),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]))
    world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=100,inventory={},inventory_slots={'0':[-1]*150})
    buy_cases.append(dict(name='buy_full_control_sequence',catalog_id='shop',actions=package['actions'],world=world,action='shop.main_input',facts=dict(button=4),dispatches=[dict(action='shop.buy_input',facts=dict(button=0)),dict(action='shop.buy_input',facts=dict(button=0)),dict(action='shop.buy_input',facts=dict(button=2)),dict(action='shop.buy_input',facts=dict(button=4)),dict(action='shop.buy_decide',facts=dict(confirm=True))],expected=[dict(path=['shop','page'],value='main'),dict(path=['gold'],value=80),dict(path=['inventory'],value={'1':1}),dict(path=['inventory_slots','0'],value=[1]+[-1]*149),dict(path=['shop','result'],value='ok')]))
    world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=200,inventory={},inventory_slots={'0':[-1]*150})
    buy_cases.append(dict(name='buy_two_rows',catalog_id='shop',actions=package['actions'],world=world,action='shop.main_input',facts=dict(button=4),dispatches=[dict(action='shop.buy_input',facts=dict(button=0)),dict(action='shop.buy_input',facts=dict(button=1)),dict(action='shop.buy_input',facts=dict(button=0)),dict(action='shop.buy_input',facts=dict(button=4)),dict(action='shop.buy_decide',facts=dict(confirm=True))],expected=[dict(path=['shop','page'],value='main'),dict(path=['gold'],value=80),dict(path=['inventory'],value={'1':1,'6':1}),dict(path=['inventory_slots','0'],value=[1,6]+[-1]*148)]))
    world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy_confirm',basket=[1,0,0,0],basket_cost=20);world.update(gold=100,inventory={},inventory_slots={'0':[-1]*150})
    buy_cases.append(dict(name='buy_reentry_clears_basket',catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_decide',facts=dict(confirm=True),dispatches=[dict(action='shop.main_input',facts=dict(button=4))],expected=[dict(path=['shop','page'],value='buy'),dict(path=['shop','cursor'],value=0),dict(path=['shop','basket'],value=[0,0,0,0]),dict(path=['shop','basket_cost'],value=0),dict(path=['shop','result'],value=''),dict(path=['gold'],value=80),dict(path=['inventory'],value={'1':1})]))
    for action,facts in ([('shop.buy_input',dict(button=button)) for button in (-1,6,1.5,'0',True)]+[('shop.buy_decide',dict(confirm=confirm)) for confirm in (0,1,'true',None)]+[('shop.buy_decide',{})]):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy' if action=='shop.buy_input' else 'buy_confirm',basket=[1,0,0,0],basket_cost=20);world.update(gold=100,inventory={},inventory_slots={'0':[-1]*150})
        buy_cases.append(dict(name=action+'_invalid_'+str(facts),catalog_id='shop',actions=package['actions'],world=world,action=action,facts=facts,rejected=True,expected=[]))
    for action,page,field,value in (('shop.buy_input','buy','busy',True),('shop.buy_input','buy','open',False),('shop.buy_input','buy','page','main'),('shop.buy_decide','buy_confirm','busy',True),('shop.buy_decide','buy_confirm','open',False),('shop.buy_decide','buy_confirm','page','buy')):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page=page,basket=[1,0,0,0],basket_cost=20);world['shop'][field]=value;world.update(gold=100,inventory={},inventory_slots={'0':[-1]*150})
        buy_cases.append(dict(name=action+'_permission_'+field+'_'+str(value),catalog_id='shop',actions=package['actions'],world=world,action=action,facts=dict(button=0) if action=='shop.buy_input' else dict(confirm=True),rejected=True,expected=[]))
    for gold,owned,status in ((19,0,'insufficient_gold'),(100,99,'stack_full')):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy_confirm',basket=[1,0,0,0],basket_cost=20);world.update(gold=gold,inventory={'1':owned},inventory_slots={'0':[1]+[-1]*149 if owned else [-1]*150})
        buy_cases.append(dict(name='buy_checkout_refused_'+status,catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_decide',facts=dict(confirm=True),expected=[dict(path=['shop','page'],value='buy'),dict(path=['shop','result'],value=status),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[]),dict(path=['gold'],value=gold),dict(path=['inventory'],value={'1':owned}),dict(path=['inventory_slots'],value=world['inventory_slots'])]))
    cases+=buy_cases
    availability_cases=[]
    for gold,pending,remaining,flags in availability_source:
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy',basket=[pending,0,0,0],basket_cost=pending*20);world.update(gold=gold,inventory={},inventory_slots={'0':[-1]*150})
        availability_cases.append(dict(name=f'buy_availability_{gold}_{pending}',catalog_id='shop',actions={'field.test':{},**package['actions']},world=world,action='field.test',expected=[dict(path=['shop','remaining_gold'],value=remaining),dict(path=['shop','buy_available'],value=flags),dict(path=['shop','availability_gold'],value=gold),dict(path=['shop','availability_cost'],value=pending*20),dict(path=['gold'],value=gold),dict(path=['inventory'],value={})]))
    world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='buy');world.update(gold=100,inventory={},inventory_slots={'0':[-1]*150})
    availability_cases.append(dict(name='buy_availability_refresh_after_edit',catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_input',facts=dict(button=0),dispatches=[dict(action='shop.buy_input',facts=dict(button=0))],expected=[dict(path=['shop','remaining_gold'],value=60),dict(path=['shop','buy_available'],value=[128,0,128,0,0,0,0,0]),dict(path=['shop','availability_cost'],value=40),dict(path=['gold'],value=100),dict(path=['inventory'],value={})]))
    cases+=availability_cases
    sell_list_cases=[]
    for name,ids,quantities,entries in sell_list_source:
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell',sell_entries=[dict(slot=149,item=6,count=99,price=50)],sell_count=1,sell_basket=[1]*150,sell_cost=100,cursor=7,scroll=10);world.update(gold=100,inventory={**quantities,'257':2},inventory_slots={'0':ids,'1':[257]+[-1]*99})
        sell_list_cases.append(dict(name='sell_list_'+name,catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_items',expected=[dict(path=['shop','page'],value='sell_items'),dict(path=['shop','busy'],value=False),dict(path=['shop','sell_entries'],value=entries),dict(path=['shop','sell_count'],value=len(entries)),dict(path=['shop','sell_basket'],value=[0]*150),dict(path=['shop','sell_cost'],value=0),dict(path=['shop','cursor'],value=0),dict(path=['shop','scroll'],value=0),dict(path=['gold'],value=100),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots'])]))
    for field,value in (('open',False),('merchant',2),('busy',True),('page','main'),('page','buy'),('close_requested',True)):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell');world['shop'][field]=value
        sell_list_cases.append(dict(name='sell_list_permission_'+field+'_'+str(value),catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_items',rejected=True,expected=[]))
    cases+=sell_list_cases
    from unicorn.mips_const import UC_MIPS_REG_FP
    for boundary in (0x801d10ac,0x801d10b0):cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x801ff000),begin=boundary,end=boundary)
    sell_input_source=[]
    for button,cursor,scroll,count,pending,owned,price,expected_cursor,expected_scroll,expected_pending in (
        (1,0,0,4,0,2,10,1,0,0),(1,7,0,4,0,2,10,7,0,0),(1,7,0,10,0,2,10,7,1,0),(1,7,2,10,0,2,10,7,2,0),
        (3,0,0,4,0,2,10,0,0,0),(3,3,0,4,0,2,10,2,0,0),(3,0,2,10,0,2,10,0,1,0),
        (0,0,0,1,0,2,10,0,0,1),(0,0,0,1,2,2,10,0,0,2),(2,0,0,1,1,2,10,0,0,0),(2,0,0,1,0,2,10,0,0,0),
        (0,0,0,1,1,2,0,0,0,2),
    ):
        cpu.mem_write(0x100325,bytes((button,)));cpu.mem_write(0x140000,b'\x01'+bytes(7));cpu.mem_write(0x140100,bytes((owned-pending,))+bytes(149));cpu.mem_write(0x140200,bytes((pending,))+bytes(149))
        cpu.mem_write(0x1fe070,struct.pack('<I',0x80140000));cpu.mem_write(0x1fe078,struct.pack('<I',0x80140100));cpu.mem_write(0x1fe088,struct.pack('<I',price));cpu.mem_write(0x1fe090,struct.pack('<I',count))
        for register,value in ((UC_MIPS_REG_S0,scroll),(UC_MIPS_REG_S1,1),(UC_MIPS_REG_S2,cursor),(UC_MIPS_REG_S3,pending*price),(UC_MIPS_REG_S4,100+pending*price),(UC_MIPS_REG_S7,0x80140200),(UC_MIPS_REG_FP,0x801fe000),(UC_MIPS_REG_SP,0x801fd000)):
            cpu.reg_write(register,value)
        cpu.emu_start(0x801d1258,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        source_cursor=cpu.reg_read(UC_MIPS_REG_S2);source_scroll=cpu.reg_read(UC_MIPS_REG_S0);source_pending=cpu.mem_read(0x140200,1)[0];source_cost=cpu.reg_read(UC_MIPS_REG_S3)
        assert (source_cursor,source_scroll,source_pending,source_cost)==(expected_cursor,expected_scroll,expected_pending,expected_pending*price)
        assert cpu.mem_read(0x140100,1)[0]==owned-source_pending and cpu.reg_read(UC_MIPS_REG_S4)==100+source_cost
        sell_input_source.append((button,cursor,scroll,count,pending,owned,price,source_cursor,source_scroll,source_pending,source_cost))
    sell_checkout_source=[];sale_prompts=[];sale_commits=[];sale_answer=[0]
    sale_prompt_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(sale_prompts.append(machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_V0,sale_answer[0]),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cba50,end=0x801cba50)
    sale_commit_hook=cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(sale_commits.append(machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801d0c18,end=0x801d0c18)
    for button,pending,price,confirmed,expected_prompt,exited,sold in ((4,0,10,False,None,False,False),(4,1,10,False,0x95,False,False),(4,1,10,True,0x95,True,True),(5,0,10,False,None,True,False),(5,1,10,False,0x92,False,False),(5,1,10,True,0x92,True,False),(4,1,0,True,None,False,False),(5,1,0,True,None,True,False)):
        sale_prompts.clear();sale_commits.clear();sale_answer[0]=int(confirmed);cpu.mem_write(0x100325,bytes((button,)));cpu.mem_write(0x1fe028,struct.pack('<I',150))
        for register,value in ((UC_MIPS_REG_S0,0),(UC_MIPS_REG_S1,1),(UC_MIPS_REG_S2,0),(UC_MIPS_REG_S3,pending*price),(UC_MIPS_REG_S4,100+pending*price),(UC_MIPS_REG_S7,0x80140200),(UC_MIPS_REG_FP,0x801fe000),(UC_MIPS_REG_SP,0x801fd000)):
            cpu.reg_write(register,value)
        cpu.emu_start(0x801d1258,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert sale_prompts==([] if expected_prompt is None else [expected_prompt])
        assert sale_commits==([110] if sold else []) and (cpu.reg_read(UC_MIPS_REG_S1)==0)==exited
        sell_checkout_source.append((button,pending,price,confirmed,expected_prompt,exited,sold))
    cpu.hook_del(sale_prompt_hook);cpu.hook_del(sale_commit_hook)
    sell_input_cases=[]
    for button,cursor,scroll,count,pending,owned,price,source_cursor,source_scroll,source_pending,source_cost in sell_input_source:
        item=1 if price else 47;entries=[dict(slot=3+index,item=item if index==0 else index+1,count=owned,price=price) for index in range(count)]
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell_items',cursor=cursor,scroll=scroll,sell_count=count,sell_entries=entries,sell_basket=[0]*3+[pending]+[0]*146,sell_cost=pending*price);world.update(gold=100,inventory={str(item):owned},inventory_slots={'0':[-1]*3+[item]+[-1]*146})
        sell_input_cases.append(dict(name=f'sell_input_{button}_{cursor}_{scroll}_{count}_{pending}_{price}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_input',facts=dict(button=button),expected=[dict(path=['shop','cursor'],value=source_cursor),dict(path=['shop','scroll'],value=source_scroll),dict(path=['shop','sell_basket'],value=[0]*3+[source_pending]+[0]*146),dict(path=['shop','sell_cost'],value=source_cost),dict(path=['gold'],value=100),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots'])]))
    for button,cost,page in ((4,0,'sell_items'),(4,10,'sell_confirm'),(5,0,'sell'),(5,10,'sell_cancel')):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell_items',sell_cost=cost);world.update(gold=100,inventory={})
        sell_input_cases.append(dict(name=f'sell_prompt_{button}_{cost}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_input',facts=dict(button=button),expected=[dict(path=['shop','page'],value=page),dict(path=['gold'],value=100),dict(path=['inventory'],value={})]))
    world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='main',sell_category=0);world.update(gold=100,inventory={'1':2,'6':3},inventory_slots={'0':[-1,1,-1,6]+[-1]*146})
    sell_input_cases.append(dict(name='sell_full_control_sequence',catalog_id='shop',actions=package['actions'],world=world,action='shop.main_input',facts=dict(button=1),dispatches=[dict(action='shop.main_input',facts=dict(button=4)),dict(action='shop.sell_category_input',facts=dict(button=4)),dict(action='shop.sell_input',facts=dict(button=0)),dict(action='shop.sell_input',facts=dict(button=1)),dict(action='shop.sell_input',facts=dict(button=0)),dict(action='shop.sell_input',facts=dict(button=4)),dict(action='shop.sell_decide',facts=dict(confirm=True))],expected=[dict(path=['shop','page'],value='sell'),dict(path=['shop','sell_category'],value=3),dict(path=['shop','result'],value='ok'),dict(path=['gold'],value=160),dict(path=['inventory'],value={'1':1,'6':2}),dict(path=['inventory_slots','0'],value=[-1,1,-1,6]+[-1]*146),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]))
    world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell');world.update(gold=100,inventory={'47':2,'1':1},inventory_slots={'0':[-1,47,-1,1]+[-1]*146})
    sell_input_cases.append(dict(name='sell_zero_and_priced_items',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_items',dispatches=[dict(action='shop.sell_input',facts=dict(button=0)),dict(action='shop.sell_input',facts=dict(button=1)),dict(action='shop.sell_input',facts=dict(button=0)),dict(action='shop.sell_input',facts=dict(button=4)),dict(action='shop.sell_decide',facts=dict(confirm=True))],expected=[dict(path=['shop','page'],value='sell'),dict(path=['gold'],value=110),dict(path=['inventory'],value={'47':1,'1':0}),dict(path=['inventory_slots','0'],value=[-1,47]+[-1]*148)]))
    world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell');world.update(gold=100,inventory={'1':1,'257':2},inventory_slots={'0':[-1]*3+[1]+[-1]*146,'1':[257]+[-1]*99})
    sell_input_cases.append(dict(name='sell_exhausted_stack_reentry',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_items',dispatches=[dict(action='shop.sell_input',facts=dict(button=0)),dict(action='shop.sell_input',facts=dict(button=4)),dict(action='shop.sell_decide',facts=dict(confirm=True)),dict(action='shop.sell_items')],expected=[dict(path=['shop','page'],value='sell_items'),dict(path=['shop','sell_entries'],value=[]),dict(path=['shop','result'],value=''),dict(path=['shop','sell_count'],value=0),dict(path=['shop','sell_basket'],value=[0]*150),dict(path=['shop','sell_cost'],value=0),dict(path=['gold'],value=110),dict(path=['inventory'],value={'1':0,'257':2}),dict(path=['inventory_slots','0'],value=[-1]*150),dict(path=['inventory_slots','1'],value=[257]+[-1]*99)]))
    for button,pending,price,confirmed,prompt,exited,sold in sell_checkout_source:
        item=1 if price else 47
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell_items',sell_entries=[dict(slot=3,item=item,count=2,price=price)],sell_count=1,sell_basket=[0]*3+[pending]+[0]*146,sell_cost=pending*price);world.update(gold=100,inventory={str(item):2},inventory_slots={'0':[-1]*3+[item]+[-1]*146})
        sell_input_cases.append(dict(name=f'sell_checkout_{button}_{pending}_{price}_{confirmed}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_input',facts=dict(button=button),dispatches=[] if prompt is None else [dict(action='shop.sell_decide',facts=dict(confirm=confirmed))],expected=[dict(path=['shop','page'],value='sell' if exited else 'sell_items'),dict(path=['gold'],value=110 if sold else 100),dict(path=['inventory'],value={str(item):1 if sold else 2}),dict(path=['inventory_slots'],value=world['inventory_slots']),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]))
    for action,facts in ([('shop.sell_input',dict(button=button)) for button in (-1,6,1.5,'0',True)]+[('shop.sell_decide',dict(confirm=confirm)) for confirm in (0,1,'true',None)]+[('shop.sell_decide',{})]):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell_items' if action=='shop.sell_input' else 'sell_confirm')
        sell_input_cases.append(dict(name=action+'_invalid_'+str(facts),catalog_id='shop',actions=package['actions'],world=world,action=action,facts=facts,rejected=True,expected=[]))
    for action,page,field,value in (('shop.sell_input','sell_items','busy',True),('shop.sell_input','sell_items','open',False),('shop.sell_input','sell_items','page','sell'),('shop.sell_decide','sell_confirm','busy',True),('shop.sell_decide','sell_confirm','open',False),('shop.sell_decide','sell_confirm','page','sell_items')):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page=page);world['shop'][field]=value
        sell_input_cases.append(dict(name=action+'_permission_'+field+'_'+str(value),catalog_id='shop',actions=package['actions'],world=world,action=action,facts=dict(button=0) if action=='shop.sell_input' else dict(confirm=True),rejected=True,expected=[]))
    cases+=sell_input_cases
    category_dispatch=[];equipped_calls=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(category_dispatch.append(dict(capacity=machine.reg_read(UC_MIPS_REG_A0),ids=machine.reg_read(UC_MIPS_REG_A1),quantities=machine.reg_read(UC_MIPS_REG_A2),category=machine.reg_read(UC_MIPS_REG_A3),bank_mode=struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,4))[0])),machine.reg_write(UC_MIPS_REG_V0,1),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801d0e68,end=0x801d0e68)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(equipped_calls.append(True),machine.reg_write(UC_MIPS_REG_V0,1),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801d1658,end=0x801d1658)
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x801d1968,end=0x801d1968)
    for selection,bank in ((0,None),(1,2),(2,1),(3,0)):
        category_dispatch.clear();equipped_calls.clear();cpu.mem_write(0x100338,bytes((selection,)));cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801d1b18,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        if bank is None:assert equipped_calls==[True] and not category_dispatch
        else:
            _,ids,quantities,capacity=next(row for row in XenogearsDisc.INVENTORY_BANKS if row[0]==bank)
            assert not equipped_calls and category_dispatch==[dict(capacity=capacity,ids=0x8006d634+ids,quantities=0x8006d634+quantities,category={0:2,1:0,2:1}[bank],bank_mode=1)]
    for stub in (0x801cc278,0x801cc720,0x801cb340):cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=stub,end=stub)
    category_selected=[]
    cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(category_selected.append(machine.mem_read(0x100338,1)[0]),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801d1b18,end=0x801d1b18)
    category_source=[]
    for sequence,selection in (([4,5],3),([1,4,5],2),([1,1,4,5],1),([1,1,1,4,5],0),([1,1,1,1,4,5],3),([3,4,5],0),([3,3,4,5],1),([3,3,3,4,5],2),([5],None)):
        inputs[:]=sequence;category_selected.clear();cpu.mem_write(0x10033a,b'\x04');cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        cpu.emu_start(0x801d1ca4,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and not inputs,(sequence,hex(cpu.reg_read(UC_MIPS_REG_PC)),inputs,category_selected)
        assert category_selected==([] if selection is None else [selection])
        category_source.append((sequence if selection is None else sequence[:-1],selection))
    category_cases=[]
    for sequence,selection in category_source:
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell');world.update(gold=100,available_party=[0],party_frame_mask=65535,inventory={'1':2},inventory_slots={**{str(bank):[-1]*capacity for bank,_,_,capacity in XenogearsDisc.INVENTORY_BANKS},'0':[-1,1]+[-1]*148})
        page='main' if selection is None else ('sell_equipped' if selection==0 else 'sell_items')
        expected=[dict(path=['shop','page'],value=page),dict(path=['shop','sell_category'],value=3 if selection is None else selection),dict(path=['shop','busy'],value=False),dict(path=['gold'],value=100),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots'])]
        if selection==3:expected += [dict(path=['shop','sell_entries'],value=[dict(slot=1,item=1,count=2,price=10)]),dict(path=['shop','sell_count'],value=1)]
        category_cases.append(dict(name='sell_category_'+str(sequence),catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_category_input',facts=dict(button=sequence[0]),dispatches=[dict(action='shop.sell_category_input',facts=dict(button=button)) for button in sequence[1:]],expected=expected))
    for button in (0,2,6,-1,1.5,'1',True):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell')
        category_cases.append(dict(name='sell_category_invalid_'+str(button),catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_category_input',facts=dict(button=button),rejected=True,expected=[]))
    for field,value in (('open',False),('merchant',2),('busy',True),('page','main'),('page','sell_items'),('close_requested',True)):
        world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell');world['shop'][field]=value
        category_cases.append(dict(name='sell_category_permission_'+field+'_'+str(value),catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_category_input',facts=dict(button=4),rejected=True,expected=[]))
    cases+=category_cases
    loader_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);loader_cpu.mem_map(0,0x200000);loader_cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);loader_cpu.mem_write(0x1c5000,store)
    loader_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));loader_cpu.mem_write(0x100330,struct.pack('<I',0x80110000));loader_cpu.mem_write(0x100450,struct.pack('<I',0x80111000));loader_heap=[0x120000];loader_inputs=[];loader_files=[]
    loader_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.reg_write(UC_MIPS_REG_V0,len(equipment_raw)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x800288ec,end=0x800288ec)
    loader_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.reg_write(UC_MIPS_REG_V0,0x80000000+loader_heap[0]),loader_heap.__setitem__(0,(loader_heap[0]+machine.reg_read(UC_MIPS_REG_A0)+15)&~15),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x80031bdc,end=0x80031bdc)
    loader_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(loader_files.append(machine.reg_read(UC_MIPS_REG_A0)),machine.mem_write(machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff,equipment_raw),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x800295d8,end=0x800295d8)
    for address in (0x80028a60,0x800320e8):loader_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=address,end=address)
    loader_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:loader_inputs.append(machine.reg_read(UC_MIPS_REG_A0)),begin=0x80032e88,end=0x80032e88)
    for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):loader_cpu.reg_write(register,value)
    loader_cpu.emu_start(0x801c6828,0x801ff000,count=5000000);assert loader_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and loader_files==[2]
    offsets=struct.unpack_from('<56I',equipment_raw,4);members=(1,2,0,39,40,41);assert loader_inputs==[0x80120000+offsets[member] for member in members]
    # Retail reads the complete archive. Unused trailing bytes can consume
    # the next member's header; the imported stat records must still match.
    for pointer,member in ((0x110000,1),(0x110004,2),(0x11001c,0),(0x115634,39),(0x115638,40),(0x115630,41)):
        address=struct.unpack('<I',loader_cpu.mem_read(pointer,4))[0]&0x1fffffff;declared=struct.unpack_from('<I',equipment_bundle[member])[0];original=unpack(equipment_raw[offsets[member]:]);actual=bytes(loader_cpu.mem_read(address,declared));assert actual==original,(member,hex(address),declared)
        if member in (0,1,2):assert actual[:declared//16*16]==unpack(equipment_bundle[member])[:declared//16*16]
    assert unpack(equipment_bundle[0])==items
    equipment_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);equipment_cpu.mem_map(0,0x200000);equipment_cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);equipment_cpu.mem_write(0x1c5000,store)
    equipment_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));equipment_cpu.mem_write(0x100330,struct.pack('<I',0x80110000));equipment_cpu.mem_write(0x110000,struct.pack('<II',0x80130000,0x80134000));equipment_cpu.mem_write(0x130000,equipment_records[1]);equipment_cpu.mem_write(0x134000,equipment_records[2])
    for boundary in (0x801d013c,0x801d10a4):equipment_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,0x801ff000),begin=boundary,end=boundary)
    equipment_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x801cac7c,end=0x801cac7c)
    equipment_cases=[];equipment_prices=0;equipment_baskets=0;equipment_lists=0
    for bank,kind,capacity,source_category,price_start in ((1,'weapons',100,0,0x801d0044),(2,'accessories',200,1,0x801d00ac)):
        prices={}
        for item in range(1,len(equipment_records[bank])//16):
            equipment_cpu.reg_write(UC_MIPS_REG_S0,item);equipment_cpu.emu_start(price_start,0x801ff000,count=100);assert equipment_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            prices[item]=equipment_cpu.reg_read(UC_MIPS_REG_S3);assert prices[item]==compiler.equipment_sale_records[bank][str(bank*256+item)]['price'];equipment_prices+=1
        positive=next(item for item,price in prices.items() if price>0)
        _,ids_offset,qty_offset,_=next(row for row in XenogearsDisc.INVENTORY_BANKS if row[0]==bank)
        ids_address=0x8006d634+ids_offset;qty_address=0x8006d634+qty_offset
        for name,raw_ids,counts,pending,gold in (
            ('partial',[1,2],[3,2],[1,0],100),('exhausted_holes',[1,0,2],[2,0,1],[2,0,1],100),('ordered_holes',[2,0,1],[2,0,2],[1,0,1],100),
            ('last_slot',[0]*(capacity-1)+[1],[0]*(capacity-1)+[1],[0]*(capacity-1)+[1],100),('gold_cap',[positive],[99],[99],9999990),
            ('all_defined',list(prices),[1]*len(prices),[1]*len(prices),100),
        ):
            raw_ids=raw_ids+[0]*(capacity-len(raw_ids));counts=counts+[0]*(capacity-len(counts));pending=pending+[0]*(capacity-len(pending))
            equipment_cpu.mem_write(0x140000,bytes(raw_ids));equipment_cpu.mem_write(0x140100,bytes(counts))
            equipment_cpu.reg_write(UC_MIPS_REG_A0,capacity);equipment_cpu.reg_write(UC_MIPS_REG_A1,0x80140000);equipment_cpu.reg_write(UC_MIPS_REG_A2,0x80140100);equipment_cpu.reg_write(UC_MIPS_REG_A3,source_category);equipment_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);equipment_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);equipment_cpu.mem_write(0x1fe010,struct.pack('<III',1,0,0))
            equipment_cpu.emu_start(0x801d0e68,0x801ff000,count=100000);assert equipment_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            frame=0x1fe000-0xd0;count=equipment_cpu.reg_read(UC_MIPS_REG_T4);compact_ptr=struct.unpack('<I',equipment_cpu.mem_read(frame+0x60,4))[0];quantity_ptr=struct.unpack('<I',equipment_cpu.mem_read(frame+0x78,4))[0]
            compact=list(equipment_cpu.mem_read(compact_ptr&0x1fffffff,count));compact_counts=list(equipment_cpu.mem_read(quantity_ptr&0x1fffffff,count))
            entries=[dict(item=bank*256+item,slot=raw_ids.index(item),count=quantity,price=prices[item]) for item,quantity in zip(compact,compact_counts)]
            initial_inventory={str(bank*256+item):quantity for item,quantity in zip(raw_ids,counts) if item};initial_slots=[bank*256+item if item else -1 for item in raw_ids]
            world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='sell');world.update(gold=gold,inventory={**initial_inventory,'1':3},inventory_slots={str(bank):initial_slots,'0':[1]+[-1]*149})
            equipment_cases.append(dict(name=f'equipment_list_{kind}_{name}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_'+kind,expected=[dict(path=['shop','page'],value='sell_items'),dict(path=['shop','active_sale_bank'],value=bank),dict(path=['shop','sell_entries'],value=entries),dict(path=['shop','sell_count'],value=count),dict(path=['shop','sell_basket'],value=[0]*capacity),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots'])]));equipment_lists+=1
            equipment_cpu.mem_write(0x140100,bytes(pending));equipment_cpu.mem_write(ids_address&0x1fffffff,bytes(raw_ids));equipment_cpu.mem_write(qty_address&0x1fffffff,bytes(counts));equipment_cpu.mem_write(0x6ef58,struct.pack('<I',gold))
            budget=gold+sum(prices.get(item,0)*quantity for item,quantity in zip(raw_ids,pending))
            equipment_cpu.reg_write(UC_MIPS_REG_A0,budget);equipment_cpu.reg_write(UC_MIPS_REG_A1,0x80140000);equipment_cpu.reg_write(UC_MIPS_REG_A2,0x80140100);equipment_cpu.reg_write(UC_MIPS_REG_A3,capacity);equipment_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);equipment_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);equipment_cpu.mem_write(0x1fe010,struct.pack('<IIIII',ids_address,qty_address,0,1,0))
            equipment_cpu.emu_start(0x801d0c18,0x801ff000,count=1000000);assert equipment_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            source_ids=list(equipment_cpu.mem_read(ids_address&0x1fffffff,capacity));source_counts=list(equipment_cpu.mem_read(qty_address&0x1fffffff,capacity));source_gold=struct.unpack('<I',equipment_cpu.mem_read(0x6ef58,4))[0]
            assert source_counts==[count-quantity for count,quantity in zip(counts,pending)] and source_gold==min(9999999,budget)
            expected_inventory={**initial_inventory,'1':3}
            for item,quantity in zip(raw_ids,source_counts):
                if item:expected_inventory[str(bank*256+item)]=quantity
            equipment_cases.append(dict(name=f'equipment_sale_{kind}_{name}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sale_'+kind,facts=dict(quantities=pending),expected=[dict(path=['gold'],value=source_gold),dict(path=['inventory'],value=expected_inventory),dict(path=['inventory_slots',str(bank)],value=[bank*256+item if item else -1 for item in source_ids]),dict(path=['inventory_slots','0'],value=[1]+[-1]*149),dict(path=['shop','result'],value='ok'),dict(path=['shop','busy'],value=False)]));equipment_baskets+=1
        logical=bank*256+positive;world=copy.deepcopy(package['world']);world['shop'].update(open=True,page='main');world.update(gold=100,inventory={'1':3,str(logical):2},inventory_slots={'0':[1]+[-1]*149,str(bank):[-1,logical]+[-1]*(capacity-2)})
        dispatches=[dict(action='shop.main_input',facts=dict(button=4))]+[dict(action='shop.sell_category_input',facts=dict(button=1))]*(1 if bank==1 else 2)+[dict(action='shop.sell_category_input',facts=dict(button=4)),dict(action='shop.sell_input',facts=dict(button=0)),dict(action='shop.sell_input',facts=dict(button=4)),dict(action='shop.sell_decide',facts=dict(confirm=True))]
        equipment_cases.append(dict(name='equipment_full_checkout_'+kind,catalog_id='shop',actions=package['actions'],world=world,action='shop.main_input',facts=dict(button=1),dispatches=dispatches,expected=[dict(path=['shop','page'],value='sell'),dict(path=['shop','active_sale_bank'],value=bank),dict(path=['shop','result'],value='ok'),dict(path=['gold'],value=100+prices[positive]),dict(path=['inventory'],value={'1':3,str(logical):1}),dict(path=['inventory_slots'],value=world['inventory_slots'])]))
        for name,selected_ids,selected_quantities,pending,status in (
            ('too_many',[bank*256+1],{str(bank*256+1):2},[3],'unavailable'),
            ('wrong_bank',[1],{},[1],'unsellable'),
            ('atomic_second_shortage',[bank*256+1,bank*256+2],{str(bank*256+1):2,str(bank*256+2):1},[1,2],'unavailable'),
        ):
            world=copy.deepcopy(package['world']);world['shop']['open']=True;world.update(gold=100,inventory={'1':3,**selected_quantities},inventory_slots={'0':[1]+[-1]*149,str(bank):selected_ids+[-1]*(capacity-len(selected_ids))})
            equipment_cases.append(dict(name=f'equipment_refusal_{kind}_{name}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sale_'+kind,facts=dict(quantities=pending+[0]*(capacity-len(pending))),expected=[dict(path=['gold'],value=100),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots']),dict(path=['shop','result'],value=status),dict(path=['shop','busy'],value=False),dict(path=['shop','draft_inventory'],value={}),dict(path=['shop','draft_slots'],value=[])]))
        for pending in ([1]+[0]*(capacity-2),[1]+[0]*capacity,[100]+[0]*(capacity-1),[True]+[0]*(capacity-1)):
            world=copy.deepcopy(package['world']);world['shop']['open']=True
            equipment_cases.append(dict(name=f'equipment_invalid_{kind}_{len(pending)}_{pending[0]}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sale_'+kind,facts=dict(quantities=pending),rejected=True,expected=[]))
    cases+=equipment_cases
    main_samples=[];main_draw=[]
    equipment_cpu.mem_write(0x100350,struct.pack('<I',0x80150000));equipment_cpu.mem_write(0x10033c,struct.pack('<I',0x80160000));equipment_cpu.mem_write(0x100348,struct.pack('<I',0x80180000))
    equipment_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(main_draw.append(dict(glyph=machine.reg_read(UC_MIPS_REG_A1),origin=list(struct.unpack('<ii',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,8))))),machine.reg_write(UC_MIPS_REG_V0,len(interface['glyphs'][str(machine.reg_read(UC_MIPS_REG_A1))]['quads'])),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8002675c,end=0x8002675c)
    for selection in range(3):
        main_draw.clear();equipment_cpu.reg_write(UC_MIPS_REG_A0,3);equipment_cpu.reg_write(UC_MIPS_REG_A1,selection);equipment_cpu.reg_write(UC_MIPS_REG_A2,0x801d1f54);equipment_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);equipment_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        equipment_cpu.emu_start(0x801cc54c,0x801ff000,count=10000);assert equipment_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        expected=[]
        for index,entry in enumerate(interface['main_menu']['entries']):expected += [dict(glyph=entry['orb']+(13 if index==selection else 0),origin=[160,150]),dict(glyph=entry['label'],origin=[160,150])]
        expected.append(dict(glyph=264,origin=interface['main_menu']['cursors'][selection]));assert main_draw==expected
        main_samples.append(dict(page='main',selection=selection,calls=copy.deepcopy(main_draw),draw_calls=[copy.deepcopy(main_draw[index]) for index in (4,2,0,5,3,1,6)]))
    equipment_cpu.mem_write(0x100354,struct.pack('<I',0x80170000));equipment_cpu.mem_write(0x100336,b'\1');equipment_cpu.mem_write(0x10033a,b'\4')
    equipment_cpu.mem_write(0x1001d4,struct.pack('<I',0x80190000));cursor_submissions=[]
    equipment_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(cursor_submissions.append(machine.reg_read(UC_MIPS_REG_A1)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x80043b48,end=0x80043b48)
    for selection in range(4):
        main_draw.clear();equipment_cpu.mem_write(0x100338,bytes((selection,)))
        for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):equipment_cpu.reg_write(register,value)
        equipment_cpu.emu_start(0x801cc720,0x801ff000,count=10000);assert equipment_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        expected=[]
        for index,entry in enumerate(interface['sell_menu']['entries']):expected += [dict(glyph=entry['orb']+(13 if index==selection else 0),origin=[160,150]),dict(glyph=entry['label'],origin=[160,150])]
        expected.append(dict(glyph=264,origin=interface['sell_menu']['cursors'][selection]));assert main_draw==expected
        main_samples.append(dict(page='sell',selection=selection,calls=copy.deepcopy(main_draw),draw_calls=[copy.deepcopy(main_draw[index]) for index in (6,4,2,0,7,5,3,1,8)]))
        cursor_submissions.clear();equipment_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);equipment_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);equipment_cpu.emu_start(0x801c8e28,0x801ff000,count=1000);assert equipment_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert cursor_submissions==[0x80180128,0x80180000]
    # Keep the complete retail buy-row setup and font blits. Substitute heap
    # ownership and GPU upload/wait only, capturing final row rectangles.
    name_cpu.mem_write(0x1c5000,store);name_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));name_cpu.mem_write(0x100450,struct.pack('<I',0x80110000));name_cpu.mem_write(0x100330,struct.pack('<I',0x80160000));name_cpu.mem_write(0x16001c,struct.pack('<I',0x80161000));name_cpu.mem_write(0x161000,items)
    name_cpu.mem_write(0x101e30,bytes((1,6,49,50))+bytes(44));name_cpu.mem_write(0x101e60,bytes((2,2,2,2))+bytes(44));name_cpu.mem_write(0x114654,bytes((2,0,1,0))+bytes(44));name_cpu.mem_write(0x180000,bytes(4096))
    name_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.reg_write(UC_MIPS_REG_V0,0x80180000),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x80031bdc,end=0x80031bdc)
    for address in (0x800320e8,0x80044894,0x800445d0):name_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=address,end=address)
    row_rects=[];row_glyphs=[]
    name_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:row_rects.append(dict(origin=[machine.reg_read(UC_MIPS_REG_A1),machine.reg_read(UC_MIPS_REG_A2)],size=[machine.reg_read(UC_MIPS_REG_A3),struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,4))[0]],packed=bytes(machine.mem_read(0x180000,1040)))),begin=0x801c6e90,end=0x801c6e90)
    name_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(row_glyphs.append(dict(glyph=machine.reg_read(UC_MIPS_REG_A1),origin=list(struct.unpack('<ii',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,8))))),machine.reg_write(UC_MIPS_REG_V0,1),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8002675c,end=0x8002675c)
    name_cpu.reg_write(UC_MIPS_REG_A0,0);name_cpu.reg_write(UC_MIPS_REG_A1,100);name_cpu.reg_write(UC_MIPS_REG_A2,0x801a0000);name_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);name_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    name_cpu.emu_start(0x801cdd14,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    assert len(row_rects)==8 and name_cpu.mem_read(0x1a0000,8)==bytes((128,128,128,0,0,0,0,0))
    buy_rasters=[]
    for index,row in enumerate(compiler.stock):
        for column,kind,x,plane in ((0,'name',36,0),(1,'price',140,2)):
            rectangle=row_rects[index*2+column];assert rectangle['origin']==[x,50+index*13]
            label=interface['names' if kind=='name' else 'prices'][str(row['item'])];assert rectangle['size']==label['size'],(index,kind,rectangle['size'],label['size'])
            # Compare source name/price bit planes with the installed rasters.
            packed=rectangle['packed'];width=rectangle['size'][0];rgba=bytes(component for y in range(13) for pixel in range(width) for component in colors[(packed[y*80+pixel//2]>>((pixel%2)*4+plane))&3])
            assert row_raster_pixels[label['texture']]==rgba
            buy_rasters.append(dict(texture=label['texture'],origin=rectangle['origin'],size=rectangle['size'],brightness=1 if index<3 else .25,blend='mix' if index<3 else 'add'))
    assert row_glyphs==[dict(glyph=241,origin=[180,54]),dict(glyph=2,origin=[196,54]),dict(glyph=241,origin=[180,80]),dict(glyph=1,origin=[196,80])]
    for flag,brightness,semi,abr in ((129,128,0,0),(1,32,2,1)):
        name_cpu.mem_write(0x185000,bytes(256));name_cpu.reg_write(UC_MIPS_REG_A0,0x80185000);name_cpu.reg_write(UC_MIPS_REG_A1,0);name_cpu.reg_write(UC_MIPS_REG_A2,128);name_cpu.reg_write(UC_MIPS_REG_A3,flag);name_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);name_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        name_cpu.emu_start(0x801c5a7c,0x801ff000,count=10000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert name_cpu.mem_read(0x185004,3)==bytes((brightness,))*3 and name_cpu.mem_read(0x185007,1)[0]&2==semi
        assert (struct.unpack('<H',name_cpu.mem_read(0x185016,2))[0]>>5)&3==abr
    buy_samples=[dict(shop=dict(page='buy',stock=compiler.stock,basket=[2,0,1,0],buy_available=[128,128,128,0,0,0,0,0]),rasters=buy_rasters,glyphs=copy.deepcopy(row_glyphs))]
    for pending,expected_glyphs in (([12,99,0,0],[(241,180,54),(1,188,54),(2,196,54),(241,180,67),(9,188,67),(9,196,67)]),([0,0,0,0],[])):
        row_rects.clear();row_glyphs.clear();name_cpu.mem_write(0x114654,bytes(pending)+bytes(44))
        for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,100),(UC_MIPS_REG_A2,0x801a0000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
        name_cpu.emu_start(0x801cdd14,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert row_glyphs==[dict(glyph=glyph,origin=[x,y]) for glyph,x,y in expected_glyphs]
        assert len(row_rects)==8
        buy_samples.append(dict(shop=dict(page='buy',stock=compiler.stock,basket=pending,buy_available=[128,128,128,0,0,0,0,0]),rasters=buy_rasters,glyphs=copy.deepcopy(row_glyphs)))
    # Retain the retail cursor clock, row placement and frame selection.
    # Font preparation supplies the already-verified 8x11 glyph geometry;
    # polygon emission is captured rather than sent to a PlayStation GPU.
    cursor_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cursor_cpu.mem_map(0,0x200000);cursor_cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cursor_cpu.mem_write(0x1c5000,store)
    cursor_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));cursor_cpu.mem_write(0x100444,struct.pack('<I',0x80150000));cursor_cpu.mem_write(0x10033c,struct.pack('<I',0x80160000));cursor_cpu.mem_write(0x150070,struct.pack('<I',4))
    cursor_calls=[];cursor_rects=[]
    cursor_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(cursor_calls.append(machine.reg_read(UC_MIPS_REG_A1)),machine.reg_write(UC_MIPS_REG_V0,1),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8002675c,end=0x8002675c)
    cursor_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(cursor_rects.append(dict(origin=[machine.reg_read(UC_MIPS_REG_A1),machine.reg_read(UC_MIPS_REG_A2)],size=[machine.reg_read(UC_MIPS_REG_A3),struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,4))[0]])),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801c6e90,end=0x801c6e90)
    cursor_samples=[]
    for tick in range(60):
        row=tick%8;cursor_cpu.mem_write(0x150008,struct.pack('<hh',0,0));cursor_cpu.mem_write(0x150010,struct.pack('<h',8));cursor_cpu.mem_write(0x150022,struct.pack('<h',11))
        for register,value in ((UC_MIPS_REG_A0,row),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_A2,0),(UC_MIPS_REG_A3,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cursor_cpu.reg_write(register,value)
        cursor_cpu.emu_start(0x801c7178,0x801ff000,count=1000);assert cursor_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        glyph=351-((tick+1)//6)%5;assert cursor_calls[-1]==glyph and cursor_rects[-1]==dict(origin=[28,50+13*row],size=[8,11])
        assert interface['glyphs'][str(glyph)]['quads'][0]['offset']==[0,0] and interface['glyphs'][str(glyph)]['quads'][0]['size']==[8,11]
        cursor_samples.append(dict(glyph=glyph,origin=cursor_rects[-1]['origin'],size=[8,11]))
    for sample in buy_samples:sample['shop']['cursor']=0;sample['source_tick']=0;sample['cursor']=cursor_samples[0]
    for tick in (4,5,10,11,17,23,29,59):
        sample=copy.deepcopy(buy_samples[0]);sample['shop']['cursor']=tick%8;sample['source_tick']=tick;sample['cursor']=cursor_samples[tick];buy_samples.append(sample)
    window_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);window_cpu.mem_map(0,0x200000);window_cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);window_cpu.mem_write(0x1c5000,store);window_cpu.mem_write(0x1b0000,importer.font)
    window_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));window_cpu.mem_write(0x1002dc,struct.pack('<I',0x801b0000));window_cpu.mem_write(0x10033c,struct.pack('<I',0x80110000))
    for index,glyph in enumerate((254,259,256,257)):
        polygon=interface['glyphs'][str(glyph)]['quads'][0];u,v=polygon['uv'];tx,ty=polygon['tpage'];cx,cy=polygon['clut'];depth=polygon['depth']
        window_cpu.mem_write(0x10046c+index*24,struct.pack('<6I',1,depth,cx,cy,(tx&0xffc0)+(u>>(4 if depth==0 else 2)),(ty&0xff00)+v))
    window_parts=0
    for box in interface['windows']['buy']+interface['windows']['confirmation']:
        window_cpu.mem_write(0x100364+box['id']*4,struct.pack('<I',0x80120000));window_cpu.mem_write(0x120000,bytes(0x720))
        for register,value in ((UC_MIPS_REG_A0,box['id']),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):window_cpu.reg_write(register,value)
        window_cpu.emu_start(0x801c7370,0x801ff000,count=100000);assert window_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        for register,value in ((UC_MIPS_REG_A0,box['id']),(UC_MIPS_REG_A1,box['origin'][0]),(UC_MIPS_REG_A2,box['origin'][1]),(UC_MIPS_REG_A3,box['size'][0]),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):window_cpu.reg_write(register,value)
        window_cpu.mem_write(0x1fe010,struct.pack('<4I',box['size'][1],1,4,int(box['ornament'])));window_cpu.emu_start(0x801c875c,0x801ff000,count=100000);assert window_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        raw=bytes(window_cpu.mem_read(0x120000,0x720))
        locations=[(0,0x510),(80,0x530),(160,0x550),(240,0x570),(0x140,0x590),(0x190,0x5b0),(0x1e0,0x5d0),(0x230,0x5f0),(0x280,0x610),(0x2d0,0x630),(0x320,0x650),(0x370,0x670)]
        if box['ornament']:locations += [(0x410,0x6d0),(0x460,0x6f0),(0x3c0,0x6b0)]
        assert len(locations)==len(box['quads'])
        for (poly,vertices),quad in zip(locations,box['quads']):
            points=[struct.unpack_from('<hhh',raw,vertices+part*8) for part in range(4)];xs=[point[0]+160 for point in points];ys=[point[1]+112 for point in points]
            assert quad['offset']==[min(xs),min(ys)] and quad['size']==[max(xs)-min(xs),max(ys)-min(ys)]
            assert quad['flip_x']==(xs[1]<xs[0]) and quad['flip_y']==(ys[2]<ys[0])
            glyph=interface['glyphs'][str(quad['glyph'])]['quads'][0];cx,cy=glyph['clut'];assert struct.unpack_from('<H',raw,poly+14)[0]==cy*64+cx//16
            assert raw[poly+7]&2==(0 if poly in (0x3c0,0x410,0x460) else 2)
            window_parts+=1
        assert list(raw[0x4b4:0x4b7])==[104]*3 and raw[0x4b7]&2==2
        points=[struct.unpack_from('<hhh',raw,0x690+part*8) for part in range(4)];assert [points[0][0]+160,points[0][1]+112]==box['origin'] and [points[3][0]-points[0][0],points[3][1]-points[0][1]]==box['size']
    window_cpu.mem_write(0x10075e,bytes((interface['text']['124']['size'][0],)))
    for register,value in ((UC_MIPS_REG_A0,2),(UC_MIPS_REG_A1,0x801006e0),(UC_MIPS_REG_A2,0x801d1fd4),(UC_MIPS_REG_A3,0x801d1fe8),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):window_cpu.reg_write(register,value)
    window_cpu.mem_write(0x1fe010,struct.pack('<4I',0x8011000c,0,0,1));window_cpu.emu_start(0x801cbcf0,0x801ff000,count=10000);assert window_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    assert list(struct.unpack('<hh',window_cpu.mem_read(0x1006e8,4)))==interface['buy_rows']['stored_label']['origin']
    name_cpu.mem_write(0x114630,struct.pack('<I',0x80174000))
    name_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.reg_write(UC_MIPS_REG_V0,0),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cdba0,end=0x801cdba0)
    for cursor,row in enumerate(compiler.stock):
        for register,value in ((UC_MIPS_REG_A0,cursor),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_A2,0x801a0000),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
        name_cpu.emu_start(0x801ceb3c,0x801cee14,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801cee14
        name_cpu.emu_start(0x801cee14,0x801cee38,count=1000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801cee38
        assert row_rects[-1]['origin']==interface['buy_rows']['description_origin'] and row_rects[-1]['size']==interface['descriptions'][str(row['item'])]['size']
    stored_source=0
    for quantity in range(100):
        name_cpu.mem_write(0x6f65a,bytes(149)+bytes((1 if quantity else 0,)));name_cpu.mem_write(0x6f5c4,bytes(149)+bytes((quantity,)))
        for register,value in ((UC_MIPS_REG_A0,2),(UC_MIPS_REG_A1,1),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
        name_cpu.emu_start(0x801ce91c,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert struct.unpack('<H',name_cpu.mem_read(0x1d2260,2))[0]==quantity
        rectangle=row_rects[-1];assert rectangle['origin']==interface['buy_rows']['stored_count_origin'] and rectangle['size']==interface['counts'][str(quantity)]['size']
        packed=rectangle['packed'];rgba=bytes(component for y in range(13) for pixel in range(16) for component in colors[(packed[y*80+pixel//2]>>((pixel%2)*4+2))&3]);assert rgba==count_raster_pixels[quantity]
        stored_source+=1
    details_cases=[]
    for cursor in range(8):
        for quantity in (0,9,99):
            world=copy.deepcopy(package['world']);inventory={str(row['item']):quantity for row in compiler.stock} if quantity else {};ids=[row['item'] for row in compiler.stock] if quantity else []
            world.update(gold=1000,inventory=inventory,inventory_slots={'0':ids+[-1]*(150-len(ids))});world['shop'].update(open=True,page='buy',cursor=cursor)
            details_cases.append(dict(name=f'stored_count_{cursor}_{quantity}',catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_input',facts=dict(button=4),expected=[dict(path=['shop','stored_count'],value=quantity if cursor<len(compiler.stock) else 0),dict(path=['shop','details_cursor'],value=cursor),dict(path=['shop','detail_item'],value=compiler.stock[cursor]['item'] if cursor<len(compiler.stock) else 0),dict(path=['inventory'],value=inventory),dict(path=['inventory_slots','0'],value=world['inventory_slots']['0'])]))
    world=copy.deepcopy(package['world']);world.update(gold=1000,inventory={'1':3},inventory_slots={'0':[1]+[-1]*149});world['shop'].update(open=True,page='buy',cursor=0)
    details_cases.append(dict(name='stored_count_refresh_after_purchase',catalog_id='shop',actions=package['actions'],world=world,action='shop.buy_input',facts=dict(button=4),dispatches=[dict(action='shop.purchase',facts=dict(quantities=[2,0,0,0]))],expected=[dict(path=['shop','stored_count'],value=5),dict(path=['inventory','1'],value=5)]))
    cases.extend(details_cases)
    for index,sample in enumerate(buy_samples):
        sample['rasters']=copy.deepcopy(buy_rasters);cursor=sample['shop']['cursor']
        if cursor<len(compiler.stock):
            label=interface['descriptions'][str(compiler.stock[cursor]['item'])];sample['rasters'].append(dict(texture=label['texture'],origin=[44,18],size=label['size'],brightness=1,blend='mix'))
        label=interface['text']['124'];sample['rasters'].append(dict(texture=label['texture'],origin=[236,126],size=label['size'],brightness=1,blend='mix'))
        quantity=(0,1,9,10,99)[index%5] if cursor<len(compiler.stock) else 0;sample['shop']['stored_count']=quantity;label=interface['counts'][str(quantity)];sample['rasters'].append(dict(texture=label['texture'],origin=[248,142],size=label['size'],brightness=1,blend='mix'))
    confirmation_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);confirmation_cpu.mem_map(0,0x200000);confirmation_cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);confirmation_cpu.mem_write(0x1c5000,store);confirmation_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));confirmation_cpu.mem_write(0x100428,struct.pack('<I',0x80140000))
    confirmation_inputs=[]
    confirmation_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.mem_write(0x100325,bytes((confirmation_inputs.pop(0),))),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cb014,end=0x801cb014)
    confirmation_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=0x801cac7c,end=0x801cac7c)
    confirmation_cases=[];confirmation_sequences=[]
    for sequence,accepted in (([4],False),([2,4],True),([2,0,4],False),([0,2,4],True),([2,5],False),([5],False),([1,4],False),([3,4],False)):
        confirmation_inputs[:]=sequence;confirmation_cpu.mem_write(0x140142,bytes((0,1)))
        for register,value in ((UC_MIPS_REG_A0,1),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):confirmation_cpu.reg_write(register,value)
        confirmation_cpu.emu_start(0x801cb894,0x801ff000,count=10000);assert confirmation_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and not confirmation_inputs and confirmation_cpu.reg_read(UC_MIPS_REG_V0)==int(accepted)
        confirmation_sequences.append((sequence,accepted))
        for page in ('buy_confirm','buy_cancel','sell_confirm','sell_cancel'):
            world=copy.deepcopy(package['world']);world.update(gold=100,inventory={'1':3},inventory_slots={'0':[1]+[-1]*149});world['shop'].update(open=True,page=page,basket=[1,0,0,0],basket_cost=20,sell_basket=[1]+[0]*149,sell_cost=10)
            buying=page.startswith('buy');committed=accepted and page.endswith('confirm');gold=100+((-20 if buying else 10) if committed else 0);quantity=3+((1 if buying else -1) if committed else 0)
            confirmation_cases.append(dict(name=f'confirmation_{page}_{sequence}',catalog_id='shop',actions=package['actions'],world=world,action='shop.confirm_input',facts=dict(button=sequence[0]),dispatches=[dict(action='shop.confirm_input',facts=dict(button=button)) for button in sequence[1:]],expected=[dict(path=['shop','page'],value=('main' if buying else 'sell') if accepted else ('buy' if buying else 'sell_items')),dict(path=['gold'],value=gold),dict(path=['inventory','1'],value=quantity),dict(path=['inventory_slots','0'],value=[1]+[-1]*149),dict(path=['shop','busy'],value=False)]))
    for source in equipment_cases:
        if not source['name'].startswith('equipment_full_checkout_'):continue
        case=copy.deepcopy(source);case['name']+='confirmed_with_source_controls';case['dispatches']=case['dispatches'][:-1]+[dict(action='shop.confirm_input',facts=dict(button=2)),dict(action='shop.confirm_input',facts=dict(button=4))];confirmation_cases.append(case)
    for page,action,cost_key in (('buy','shop.buy_input','basket_cost'),('sell_items','shop.sell_input','sell_cost')):
        world=copy.deepcopy(package['world']);world.update(gold=100,inventory={'1':3},inventory_slots={'0':[1]+[-1]*149});world['shop'].update(open=True,page=page,confirmation=True);world['shop'][cost_key]=20
        confirmation_cases.append(dict(name='confirmation_reopens_on_no_'+page,catalog_id='shop',actions=package['actions'],world=world,action=action,facts=dict(button=4),expected=[dict(path=['shop','confirmation'],value=False),dict(path=['shop','page'],value='buy_confirm' if page=='buy' else 'sell_confirm'),dict(path=['gold'],value=100),dict(path=['inventory','1'],value=3)]))
    cases.extend(confirmation_cases)
    window_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.reg_write(UC_MIPS_REG_V0,0x80130000),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x80031bdc,end=0x80031bdc)
    for register,value in ((UC_MIPS_REG_A0,2),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):window_cpu.reg_write(register,value)
    window_cpu.emu_start(0x801cb13c,0x801ff000,count=10000);assert window_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    confirmation_cursors={}
    for index,key in ((2,'yes'),(3,'no')):
        poly=bytes(window_cpu.mem_read(0x130000+index*80,40));x,y=struct.unpack_from('<hh',poly,8);right,bottom=struct.unpack_from('<hh',poly,32)
        assert [x,y]==[interface['confirmation']['cursors'][key][0],interface['confirmation']['cursors'][key][1]-16] and [right-x,bottom-y]==[16,16]
        confirmation_cursors[key]=dict(glyph=264,origin=[x,y],size=[16,16])
    dialog_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);dialog_cpu.mem_map(0,0x200000);dialog_cpu.mem_write(0,bytes(name_cpu.mem_read(0,0x200000)));dialog_cpu.mem_write(0x1b0000,importer.font);dialog_cpu.mem_write(0x1002dc,struct.pack('<I',0x801b0000));dialog_cpu.mem_write(0x1002e0,struct.pack('<I',0x80175000));dialog_cpu.mem_write(0x10033c,struct.pack('<I',0x80161000));dialog_cpu.mem_write(0x161000,bytes(256));dialog_cpu.mem_write(0x10046c,bytes(window_cpu.mem_read(0x10046c,96)))
    heap=[0x120000];dialog_rects=[];total_glyphs=[]
    dialog_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.reg_write(UC_MIPS_REG_V0,0x80000000+heap[0]),heap.__setitem__(0,(heap[0]+machine.reg_read(UC_MIPS_REG_A0)+79)&~15),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x80031bdc,end=0x80031bdc)
    for address in (0x800320e8,0x80044894,0x800445d0):dialog_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=address,end=address)
    dialog_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.mem_write((struct.unpack('<I',machine.mem_read(0x100390,4))[0]&0x1fffffff)+17,b'\1'),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cb014,end=0x801cb014)
    dialog_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:dialog_rects.append(dict(origin=[machine.reg_read(UC_MIPS_REG_A1),machine.reg_read(UC_MIPS_REG_A2)],size=[machine.reg_read(UC_MIPS_REG_A3),struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,4))[0]])),begin=0x801c6e90,end=0x801c6e90)
    dialog_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:total_glyphs.append(dict(glyph=machine.reg_read(UC_MIPS_REG_A1),origin=list(struct.unpack('<ii',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,8))))),begin=0x8002675c,end=0x8002675c)
    for page,identifiers in interface['confirmation']['text'].items():
        dialog_rects.clear();heap[0]=0x120000
        for register,value in ((UC_MIPS_REG_A0,identifiers[0]),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):dialog_cpu.reg_write(register,value)
        dialog_cpu.emu_start(0x801cb384,0x801ff000,count=1000000);assert dialog_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert dialog_rects==[dict(origin=origin,size=interface['text'][str(identifier)]['size']) for origin,identifier in zip(interface['confirmation']['origins'],identifiers)]
        for accepted in (False,True):
            total=20 if page.startswith('buy') else 10;glyphs_for_total=[]
            if page.endswith('_confirm'):
                total_glyphs.clear()
                for register,value in ((UC_MIPS_REG_A0,total),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):dialog_cpu.reg_write(register,value)
                dialog_cpu.emu_start(0x801cf678,0x801ff000,count=10000);assert dialog_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                glyphs_for_total=copy.deepcopy(total_glyphs);digits=str(total);assert glyphs_for_total==[dict(glyph=int(digit),origin=[107+(9-len(digits)+index)*8,84]) for index,digit in enumerate(digits)]
            rasters=[dict(texture=interface['text'][str(identifier)]['texture'],origin=origin,size=interface['text'][str(identifier)]['size'],brightness=1,blend='mix') for identifier,origin in zip(identifiers,interface['confirmation']['origins'])]
            buy_samples.append(dict(shop=dict(page=page,confirmation=accepted,basket_cost=total,sell_cost=total),source_tick=0,rasters=rasters,glyphs=glyphs_for_total,cursor=confirmation_cursors['yes' if accepted else 'no']))
    name_cpu.mem_write(0x160000,struct.pack('<II',0x80162000,0x80164000));name_cpu.mem_write(0x162000,equipment_records[1]);name_cpu.mem_write(0x164000,equipment_records[2])
    sell_view_cases=[];sell_row_pixels=0;sell_header_checks=0
    for bank,source_category in ((0,2),(1,0),(2,1)):
        for scroll,cursor in ((0,0),(1,7)):
            raw_ids=list(range(1,10));owned=[99]*9;pending=[0,1,9,10,99,2,0,1,12];remaining=[count-quantity for count,quantity in zip(owned,pending)]
            name_cpu.mem_write(0x178000,bytes(raw_ids)+bytes(191));name_cpu.mem_write(0x178100,bytes((source_category,))*9+bytes(191));name_cpu.mem_write(0x178200,bytes(pending)+bytes(191));name_cpu.mem_write(0x178300,bytes(remaining)+bytes(191));row_rects.clear();row_glyphs.clear()
            for register,value in ((UC_MIPS_REG_A0,scroll),(UC_MIPS_REG_A1,0x80178000),(UC_MIPS_REG_A2,0x80178100),(UC_MIPS_REG_A3,0x80178200),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
            name_cpu.mem_write(0x1fe010,struct.pack('<I',0x80178300));name_cpu.emu_start(0x801d05bc,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and len(row_rects)==16
            expected_view=[];rasters=[]
            for row,index in enumerate(range(scroll,scroll+8)):
                item=bank*256+raw_ids[index];expected_view.append(dict(item=item,slot=index,count=99,price=importer.sale_prices[item],remaining=remaining[index],pending=pending[index]))
                for column,group,identifier,x,plane in ((0,'names',str(item),36,0),(1,'row_counts',str(remaining[index]),140,2)):
                    rectangle=row_rects[row*2+column];label=interface[group].get(identifier);assert rectangle['origin']==[x,50+row*13]
                    if label is None:assert rectangle['size']==[0,13];continue
                    assert rectangle['size']==label['size'];packed=rectangle['packed'];width=label['size'][0];rgba=bytes(component for y in range(13) for pixel in range(width) for component in colors[(packed[y*80+pixel//2]>>((pixel%2)*4+plane))&3]);assert rgba==sale_raster_pixels[group,identifier]
                    rasters.append(dict(texture=label['texture'],origin=rectangle['origin'],size=label['size'],brightness=1,blend='mix'));sell_row_pixels+=1
            source_glyphs=copy.deepcopy(row_glyphs);selected=bank*256+raw_ids[scroll+cursor];row_rects.clear()
            for register,value in ((UC_MIPS_REG_A0,selected%256),(UC_MIPS_REG_A1,source_category),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
            name_cpu.emu_start(0x801cff58,0x801d03a4,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801d03a4 and len(row_rects)==2
            packed=bytes(name_cpu.mem_read(0x180000,1560))
            for rectangle,group,origin,plane in zip(row_rects,('names','sale_prices'),([44,18],[152,18]),(0,2)):
                label=interface[group].get(str(selected));assert rectangle['origin']==origin
                if label is None:assert rectangle['size']==[0,13];continue
                assert rectangle['size']==label['size'];width=label['size'][0];rgba=bytes(component for y in range(13) for pixel in range(width) for component in colors[(packed[y*120+pixel//2]>>((pixel%2)*4+plane))&3]);assert rgba==sale_raster_pixels[group,str(selected)]
                rasters.append(dict(texture=label['texture'],origin=origin,size=label['size'],brightness=1,blend='mix'));sell_header_checks+=1
            entries=[dict(item=bank*256+item,slot=index,count=99,price=importer.sale_prices[bank*256+item]) for index,item in enumerate(raw_ids)]
            capacity=(150,100,200)[bank];world=copy.deepcopy(package['world']);world.update(gold=100,inventory={str(bank*256+item):99 for item in raw_ids},inventory_slots={str(bank):[bank*256+item for item in raw_ids]+[-1]*(capacity-9)});world['shop'].update(open=True,page='sell_items',active_sale_bank=bank,cursor=cursor,scroll=scroll,sell_count=9,sell_entries=entries,sell_basket=pending+[0]*(capacity-9))
            sell_view_cases.append(dict(name=f'sell_view_{bank}_{scroll}',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_input',facts=dict(button=4),expected=[dict(path=['shop','sell_view'],value=expected_view),dict(path=['shop','sell_view_dirty'],value=False),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots'])]))
            updated=copy.deepcopy(expected_view);updated[cursor]['pending']+=1;updated[cursor]['remaining']-=1
            sell_view_cases.append(dict(name=f'sell_view_refresh_{bank}_{scroll}',catalog_id='shop',actions=package['actions'],world=copy.deepcopy(world),action='shop.sell_input',facts=dict(button=0),expected=[dict(path=['shop','sell_view'],value=updated),dict(path=['gold'],value=100),dict(path=['inventory'],value=world['inventory'])]))
            buy_samples.append(dict(shop=dict(page='sell_items',sell_view=expected_view,cursor=cursor),source_tick=0,rasters=rasters,glyphs=source_glyphs,cursor=dict(glyph=351,origin=[28,50+cursor*13],size=[8,11])))
    hole_case=copy.deepcopy(sell_view_cases[2]);hole_case['name']='sell_view_canonical_holes';hole_case['world']['inventory_slots']['0']=[-1]*150;hole_case['world']['shop']['sell_basket']=[0]*150
    for index,slot in enumerate((0,2,4,6,8,10,12,14,149)):
        entry=hole_case['world']['shop']['sell_entries'][index];entry['slot']=slot;hole_case['world']['inventory_slots']['0'][slot]=entry['item'];hole_case['world']['shop']['sell_basket'][slot]=pending[index]
        if index>0:hole_case['expected'][0]['value'][index-1]['slot']=slot
    hole_case['expected'][-1]['value']=hole_case['world']['inventory_slots'];sell_view_cases.append(hole_case)
    for address in (0x178000,0x178100,0x178200,0x178300):name_cpu.mem_write(address,bytes(200))
    row_rects.clear();row_glyphs.clear()
    for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,0x80178000),(UC_MIPS_REG_A2,0x80178100),(UC_MIPS_REG_A3,0x80178200),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
    name_cpu.mem_write(0x1fe010,struct.pack('<I',0x80178300));name_cpu.emu_start(0x801d05bc,0x801ff000,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and not row_rects and not row_glyphs
    for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,2),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):name_cpu.reg_write(register,value)
    name_cpu.emu_start(0x801cff58,0x801d03a4,count=1000000);assert name_cpu.reg_read(UC_MIPS_REG_PC)==0x801d03a4 and [(rectangle['origin'],rectangle['size']) for rectangle in row_rects]==[([44,18],[0,13]),([152,18],[40,13])]
    world=copy.deepcopy(package['world']);world.update(gold=100,inventory={},inventory_slots={'0':[-1]*150});world['shop'].update(open=True,page='sell_items',cursor=7)
    sell_view_cases.append(dict(name='sell_view_empty',catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_input',facts=dict(button=4),expected=[dict(path=['shop','sell_view'],value=[]),dict(path=['inventory'],value={}),dict(path=['inventory_slots','0'],value=[-1]*150)]))
    label=interface['sale_prices']['0'];buy_samples.append(dict(shop=dict(page='sell_items',sell_view=[],cursor=7),source_tick=0,rasters=[dict(texture=label['texture'],origin=[152,18],size=label['size'],brightness=1,blend='mix')],glyphs=[],cursor=dict(glyph=351,origin=[28,141],size=[8,11])))
    cases.extend(sell_view_cases)
    dialog_rects.clear();heap[0]=0x120000
    for register,value in ((UC_MIPS_REG_A0,152),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):dialog_cpu.reg_write(register,value)
    dialog_cpu.emu_start(0x801cb384,0x801ff000,count=1000000);assert dialog_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    selector=interface['equipped_selector'];assert dialog_rects==[dict(origin=origin,size=interface['text'][str(identifier)]['size']) for origin,identifier in zip(selector['origins'],selector['text'])]
    selector_samples=[]
    selector_cases=[]
    equipped_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);equipped_cpu.mem_map(0,0x200000);equipped_cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);equipped_cpu.mem_write(0x1c5000,store);equipped_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));equipped_cpu.mem_write(0x100450,struct.pack('<I',0x80110000))
    members=[0,2,10];slots={0:[1,0,2],2:[4,4,5],10:[0,0,0]};equipped_inputs=[];equipped_calls=[];equipped_prompts=[]
    for character in members:
        equipped_cpu.mem_write(0x10030c+character,b'\1');equipped_cpu.mem_write(0x6d634+0x26c+character*0xa4+XenogearsDisc.CHARACTER_STATS['weapon_id'][0],b'\7')
        for slot,item in enumerate(slots[character]):equipped_cpu.mem_write(0x6d634+0x26c+character*0xa4+XenogearsDisc.CHARACTER_STATS[f'accessory_{slot}'][0],bytes((item,)))
    equipped_cpu.mem_write(0x1146a5,bytes((len(members),)))
    equipped_cpu.mem_write(0x10033c,struct.pack('<I',0x80120000));equipped_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    equipped_cpu.emu_start(0x801c6b78,0x801c6d88,count=100000);assert equipped_cpu.reg_read(UC_MIPS_REG_PC)==0x801c6d88
    for index,x in enumerate(selector['portrait_x']):
        for buffer in range(2):
            top=bytes(equipped_cpu.mem_read(0x113890+(index*2+buffer)*24,24));bottom=bytes(equipped_cpu.mem_read(0x113a40+(index*2+buffer)*24,24))
            assert top[4:7]==bottom[4:7]==bytes((255,0,0))
            assert struct.unpack_from('<6h',top,8)==(x,166,x+24,166,x+24,188)
            assert struct.unpack_from('<6h',bottom,8)==(x,166,x,188,x+24,188)
    portrait_calls=[];portrait_frames=[]
    portrait_font=equipped_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(portrait_calls.append(dict(glyph=machine.reg_read(UC_MIPS_REG_A1),origin=list(struct.unpack('<ii',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,8))))),machine.reg_write(UC_MIPS_REG_V0,1),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8002675c,end=0x8002675c)
    portrait_wait=equipped_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(portrait_frames.append(portrait_calls.copy()),portrait_calls.clear(),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cb014,end=0x801cb014)
    for available in ([0],[0,2,10],[]):
        for character in range(11):equipped_cpu.mem_write(0x10030c+character,bytes((int(character in available),)))
        portrait_frames.clear();portrait_calls.clear();equipped_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);equipped_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        equipped_cpu.emu_start(0x801cd5d0,0x801ff000,count=100000);assert equipped_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and len(portrait_frames)==11
        assert portrait_frames[-1]==[dict(glyph=334+character,origin=[72+26*index,166]) for index,character in enumerate(available)]
        for selected in range(max(1,len(available))):
            selector_samples.append(dict(members=available,cursor=selected,glyphs=copy.deepcopy(portrait_frames[-1]),rasters=[dict(texture=interface['text'][str(identifier)]['texture'],origin=origin,size=interface['text'][str(identifier)]['size']) for identifier,origin in zip(selector['text'],selector['origins'])],outline=[] if not available else [dict(origin=[72+26*selected,166],size=[24,1]),dict(origin=[96+26*selected,166],size=[1,22]),dict(origin=[72+26*selected,188],size=[24,1]),dict(origin=[72+26*selected,166],size=[1,22])]))
    equipped_cpu.hook_del(portrait_font);equipped_cpu.hook_del(portrait_wait)
    for character in range(11):equipped_cpu.mem_write(0x10030c+character,bytes((int(character in members),)))
    equipped_cpu.mem_write(0x1146a5,bytes((len(members),)))
    for address in (0x801cd5d0,0x801cb7f4,0x801cac7c):equipped_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA)),begin=address,end=address)
    equipped_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(equipped_prompts.append(machine.reg_read(UC_MIPS_REG_A0)),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cb384,end=0x801cb384)
    equipped_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(machine.mem_write(0x100325,bytes((equipped_inputs.pop(0),))),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801cb014,end=0x801cb014)
    equipped_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(equipped_calls.append(dict(capacity=machine.reg_read(UC_MIPS_REG_A0),ids=list(machine.mem_read(machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff,8)),quantities=list(machine.mem_read(machine.reg_read(UC_MIPS_REG_A2)&0x1fffffff,8)),category=machine.reg_read(UC_MIPS_REG_A3),mode=struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,4))[0],owner=struct.unpack('<I',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+24)&0x1fffffff,4))[0])),machine.reg_write(UC_MIPS_REG_V0,1),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x801d0e68,end=0x801d0e68)
    for sequence,owner in (([4],0),([0,4],2),([2,4],10),([0,0,0,4],0),([0,2,4],0),([5],None)):
        equipped_inputs[:]=sequence;equipped_calls.clear();equipped_prompts.clear();equipped_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);equipped_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
        equipped_cpu.emu_start(0x801d1658,0x801ff000,count=10000);assert equipped_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and not equipped_inputs and equipped_prompts==[152]
        expected=[] if owner is None else [dict(capacity=8,ids=[item for item in slots[owner] if item]+[0]*(8-sum(bool(item) for item in slots[owner])),quantities=[1]*8,category=1,mode=0,owner=owner)]
        assert equipped_calls==expected and equipped_cpu.reg_read(UC_MIPS_REG_V0)==int(owner is not None)
        for character in members:
            assert equipped_cpu.mem_read(0x6d634+0x26c+character*0xa4+0x74,3)==bytes(slots[character])
        world=copy.deepcopy(package['world']);world.update(gold=100,available_party=[10,0,2],party_frame_mask=65535,actors={str(character):dict(weapon_id=7,**{f'accessory_{slot}':item for slot,item in enumerate(slots[character])}) for character in members},inventory={'516':9},inventory_slots={'2':[516]+[-1]*199});world['shop'].update(open=True,page='sell',sell_category=0)
        entries=[] if owner is None else [dict(slot=index,item=512+item,count=1,price=compiler.equipment_sale_records[2][str(512+item)]['price']) for index,item in enumerate(item for item in slots[owner] if item)]
        expected_native=[dict(path=['shop','page'],value='sell' if owner is None else 'sell_items'),dict(path=['shop','equipped_members'],value=members),dict(path=['shop','busy'],value=False)]+[dict(path=[key],value=world[key]) for key in ('actors','gold','inventory','inventory_slots')]
        if owner is not None:expected_native += [dict(path=['shop','equipped_owner'],value=owner),dict(path=['shop','sell_entries'],value=entries),dict(path=['shop','sell_view'],value=[dict(entry,pending=0,remaining=1) for entry in entries])]
        selector_cases.append(dict(name='equipped_selector_'+str(sequence),catalog_id='shop',actions=package['actions'],world=world,action='shop.sell_category_input',facts=dict(button=4),dispatches=[dict(action='shop.equipped_input',facts=dict(button=button)) for button in sequence],expected=expected_native))
    cases.extend(selector_cases)
    for name,sequence,confirmed in (('sell_first',[0,4,2,4],True),('sell_duplicate_second',[1,0,4,2,4],True),('cancel_default_no',[0,4,4],False),('discard',[0,5,2,4],False)):
        case=copy.deepcopy(selector_cases[1]);case['name']='equipped_ui_'+name
        prompt=False
        for button in sequence:
            case['dispatches'].append(dict(action='shop.confirm_input' if prompt else 'shop.sell_input',facts=dict(button=button)))
            if button in (4,5):prompt=True
        before=case['world'];actors=copy.deepcopy(before['actors']);gold=100
        if confirmed:
            actors['2']['accessory_0']=0;gold+=compiler.equipment_sale_records[2]['516']['price']
        case['expected']=[dict(path=['actors'],value=actors),dict(path=['gold'],value=gold),dict(path=['inventory'],value=before['inventory']),dict(path=['inventory_slots'],value=before['inventory_slots']),dict(path=['shop','busy'],value=False),dict(path=['shop','page'],value='sell' if confirmed or name=='discard' else 'sell_items')]
        selector_cases.append(case);cases.append(case)
    for name,available,mask,sequence,members_expected,page in (
        ('empty_roster',[],65535,[4],[],'sell_equipped'),
        ('masked_roster',[10,0,2],0,[4],[],'sell_equipped'),
        ('partial_mask',[10,0,2],5,[2,4],[0,2],'sell_items'),
        ('navigation_only',[10,0,2],65535,[0],[0,2,10],'sell_equipped'),
    ):
        case=copy.deepcopy(selector_cases[0]);case['name']='equipped_selector_'+name;case['world'].update(available_party=available,party_frame_mask=mask)
        case['dispatches']=[dict(action='shop.equipped_input',facts=dict(button=button)) for button in sequence]
        case['expected']=[dict(path=['shop','equipped_members'],value=members_expected),dict(path=['shop','page'],value=page),dict(path=['shop','busy'],value=False)]+[dict(path=[key],value=case['world'][key]) for key in ('actors','gold','inventory','inventory_slots')]
        if name=='partial_mask':case['expected'].append(dict(path=['shop','equipped_owner'],value=2))
        selector_cases.append(case);cases.append(case)
    case=copy.deepcopy(selector_cases[1]);case['name']='equipped_then_inventory_accessories'
    case['dispatches'] += [dict(action=action,facts=dict(button=button)) for action,button in (('shop.sell_input',5),('shop.sell_category_input',3),('shop.sell_category_input',4))]
    entry=dict(slot=0,item=516,count=9,price=compiler.equipment_sale_records[2]['516']['price'])
    case['expected']=[dict(path=['shop','equipped_mode'],value=False),dict(path=['shop','sell_entries'],value=[entry]),dict(path=['shop','sell_view'],value=[dict(entry,pending=0,remaining=9)]),dict(path=['shop','busy'],value=False)]+[dict(path=[key],value=case['world'][key]) for key in ('actors','gold','inventory','inventory_slots')]
    selector_cases.append(case);cases.append(case)
    equipped_sale_cases=[]
    for name,owner,original,sold,gold in (
        ('first',0,[1,0,2],[1,0],100),('after_hole',2,[0,4,5],[0,1],100),
        ('duplicate_second',2,[4,4,5],[0,1,0],100),('duplicate_both',2,[4,4,5],[1,1,0],100),
        ('all',10,[1,4,5],[1,1,1],100),('last_slot',10,[0,0,5],[1],100),
        ('cap',0,[1,0,2],[1,1],9999998),
    ):
        compact=[item for item in original if item];ids=compact+[0]*(8-len(compact));sold=sold+[0]*(8-len(sold))
        revenue=sum(compiler.equipment_sale_records[2][str(512+item)]['price']*quantity for item,quantity in zip(compact,sold))
        cpu.mem_write(0x140000,bytes(ids));cpu.mem_write(0x140100,bytes(sold));cpu.mem_write(0x140200,bytes([1]*8));cpu.mem_write(0x6d634+0x26c+owner*0xa4+0x74,bytes(original));cpu.mem_write(0x6d634+0x26c+owner*0xa4+0x6a,b'\7')
        for register,value in ((UC_MIPS_REG_A0,gold+revenue),(UC_MIPS_REG_A1,0x80140000),(UC_MIPS_REG_A2,0x80140100),(UC_MIPS_REG_A3,8),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
        cpu.mem_write(0x1fe010,struct.pack('<IIIII',0,0,0x80140200,0,owner));cpu.emu_start(0x801d0c18,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        cleared=list(cpu.mem_read(0x6d634+0x26c+owner*0xa4+0x74,3));expected_slots=original.copy()
        for item,quantity in zip(compact,sold):
            if quantity:expected_slots[expected_slots.index(item)]=0
        assert cleared==expected_slots and cpu.mem_read(0x6d634+0x26c+owner*0xa4+0x6a,1)==b'\7'
        source_gold=struct.unpack('<I',cpu.mem_read(0x6ef58,4))[0];assert source_gold==min(9999999,gold+revenue)
        world=copy.deepcopy(package['world']);world.update(gold=gold,available_party=[owner],party_frame_mask=65535,inventory={'516':9},inventory_slots={'2':[516]+[-1]*199},actors={str(owner):dict(weapon_id=7,hp=25,**{f'accessory_{slot}':item for slot,item in enumerate(original)}),'9':dict(hp=99)})
        world['shop']['open']=True;expected_actor=copy.deepcopy(world['actors'][str(owner)]);expected_actor.update({f'accessory_{slot}':item for slot,item in enumerate(cleared)})
        equipped_sale_cases.append(dict(name='equipped_sale_'+name,catalog_id='shop',actions=package['actions'],world=world,action='shop.sale_equipped',facts=dict(owner=owner,quantities=sold),expected=[dict(path=['actors',str(owner)],value=expected_actor),dict(path=['actors','9'],value={'hp':99}),dict(path=['gold'],value=source_gold),dict(path=['inventory'],value=world['inventory']),dict(path=['inventory_slots'],value=world['inventory_slots']),dict(path=['shop','result'],value='ok'),dict(path=['shop','busy'],value=False),dict(path=['shop','equipped_draft'],value={})]))
    for name,changes in (('unavailable_owner',dict(available_party=[])),('masked_owner',dict(party_frame_mask=0)),('nonexistent_row',{})):
        case=copy.deepcopy(equipped_sale_cases[0]);case['name']='equipped_sale_'+name;case['world'].update(changes)
        if name=='nonexistent_row':case['facts']['quantities'][-1]=1
        case['expected']=[dict(path=[key],value=case['world'][key]) for key in ('actors','gold','inventory','inventory_slots')]+[dict(path=['shop','result'],value='unavailable'),dict(path=['shop','busy'],value=False)]
        equipped_sale_cases.append(case)
    cases.extend(equipped_sale_cases)
    for sample in selector_samples:
        buy_samples.append(dict(shop=dict(page='sell_equipped',equipped_members=sample['members'],equipped_cursor=sample['cursor']),source_tick=0,rasters=[dict(label,brightness=1,blend='mix') for label in sample['rasters']],glyphs=sample['glyphs'],outline=sample['outline']))
    money_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);money_cpu.mem_map(0,0x200000);money_cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);money_cpu.mem_write(0x1c5000,store);money_cpu.mem_write(0x625a0,struct.pack('<I',0x80100000));money_cpu.mem_write(0x100450,struct.pack('<I',0x80110000));money_cpu.mem_write(0x10033c,struct.pack('<I',0x80120000))
    money_calls=[];money_cases=[];money_sources=0
    money_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:(money_calls.append(dict(glyph=machine.reg_read(UC_MIPS_REG_A1),origin=list(struct.unpack('<ii',machine.mem_read((machine.reg_read(UC_MIPS_REG_SP)+16)&0x1fffffff,8))))),machine.reg_write(UC_MIPS_REG_V0,1),machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))),begin=0x8002675c,end=0x8002675c)
    for values in ((0,0,0),(100,20,80),(20000,10140,9860),(9999999,2000,10001999),(100,0,100),(9999999,0,9999999)):
        money_calls.clear()
        for register,value in ((UC_MIPS_REG_A0,values[0]),(UC_MIPS_REG_A1,values[1]),(UC_MIPS_REG_A2,values[2]),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):money_cpu.reg_write(register,value)
        money_cpu.emu_start(0x801cd8d0,0x801ff000,count=100000);assert money_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert money_calls==[dict(glyph=int(digit),origin=[232+(9-len(str(value))+index)*8,y]) for value,y in zip(values,(78,88,100)) for index,digit in enumerate(str(value))]
        money_sources+=1
    for page,address,glyph in (('buy',0x801cd6f8,229),('sell_items',0x801cd7e4,227)):
        money_calls.clear();money_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);money_cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);money_cpu.emu_start(address,0x801ff000,count=100000);assert money_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        assert money_calls[-1]==dict(glyph=glyph,origin=[224,88]) and interface['money']['operators'][page]==glyph
    for page,action,amount,result in (('buy','shop.buy_input',20,80),('sell_items','shop.sell_input',10,110)):
        world=copy.deepcopy(package['world']);world.update(gold=100,inventory={'1':2},inventory_slots={'0':[1]+[-1]*149});world['shop'].update(open=True,page=page,sell_entries=[dict(slot=0,item=1,count=2,price=10)],sell_count=1)
        for name,buttons,expected in (('increase',[0],[100,amount,result]),('decrease',[0,2],[100,0,100])):
            money_cases.append(dict(name='money_'+page+'_'+name,catalog_id='shop',actions=package['actions'],world=copy.deepcopy(world),action=action,facts=dict(button=buttons[0]),dispatches=[dict(action=action,facts=dict(button=button)) for button in buttons[1:]],expected=[dict(path=['shop',field],value=value) for field,value in zip(('money_owned','money_transaction','money_result'),expected)]+[dict(path=['gold'],value=100),dict(path=['inventory'],value={'1':2})]))
    case=copy.deepcopy(money_cases[0]);case['name']='money_refresh_after_purchase';case['dispatches']=[dict(action=action,facts=dict(button=button)) for action,button in (('shop.buy_input',4),('shop.confirm_input',2),('shop.confirm_input',4),('shop.main_input',4))];case['expected']=[dict(path=['shop',field],value=value) for field,value in zip(('money_owned','money_transaction','money_result'),(80,0,80))]+[dict(path=['gold'],value=80),dict(path=['inventory','1'],value=3)];money_cases.append(case)
    case=copy.deepcopy(money_cases[2]);case['name']='money_sale_preview_before_gold_cap';case['world']['gold']=9999999;case['expected']=[dict(path=['shop',field],value=value) for field,value in zip(('money_owned','money_transaction','money_result'),(9999999,10,10000009))]+[dict(path=['gold'],value=9999999)];money_cases.append(case)
    cases.extend(money_cases)
    for sample in buy_samples:
        shop=sample['shop'];page=shop['page']
        if page not in ('buy','sell_items'):continue
        transaction=sum(row['price']*pending for row,pending in zip(compiler.stock,shop['basket'])) if page=='buy' else sum(entry['price']*entry['pending'] for entry in shop['sell_view'])
        values=(20000,transaction,20000+(-transaction if page=='buy' else transaction));shop.update(zip(('money_owned','money_transaction','money_result'),values));money_calls.clear()
        for register,value in ((UC_MIPS_REG_A0,values[0]),(UC_MIPS_REG_A1,values[1]),(UC_MIPS_REG_A2,values[2]),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):money_cpu.reg_write(register,value)
        money_cpu.emu_start(0x801cd8d0,0x801ff000,count=100000);assert money_cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
        sample['glyphs']+=copy.deepcopy(money_calls)+[dict(glyph=interface['money']['operators'][page],origin=[224,88])]
    preview=next((argument.split('=',1)[1] for argument in sys.argv[2:] if argument.startswith('--shop-preview=')),None)
    if preview:
        preview=Path(preview).resolve();preview.mkdir(parents=True,exist_ok=True)
        from asset_pipeline.field_assets import FieldAssetImporter
        with XenogearsDisc(sys.argv[1]) as owned:
            preview_assets=ShopAssetImporter(owned).install(preview)
            preview_assets.update(FieldAssetImporter.install_fields(owned,preview,(6,)))
            preview_program=compile_disc_field(owned,6,initial_progress=None,party=[0],reachable_only=True)
            assert not preview_program['errors'],preview_program['errors']
            preview_program['world']['test_purchase_observed']=False
            preview_program['catalog'].append(dict(id='test.purchase_observer',auto_start=True,when=dict(path=['inventory','1'],op='gt',value=preview_program['world']['inventory']['1']),entry='observe',nodes=dict(observe=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['test_purchase_observed'],value=True)],end='observed')]))))
        field_file='field-6-events.json';(preview/field_file).write_text(json.dumps(preview_program))
        preview_assets['field.6.events']=dict(file=field_file)
        (preview/'presentation-cases.json').write_text(json.dumps(dict(assets=preview_assets,samples=main_samples,buy_samples=buy_samples,selector_samples=selector_samples)))
    for case in cases:case['configuration']=package['configuration']
    with tempfile.TemporaryDirectory(prefix='xeno-shop-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(Path(__file__).resolve().parents[1]),'res://tests/validate_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=60)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_SHOP_SOURCE_PASS dispatch={dispatch_cases} real_operand_reader=1 merchant_byte=1 menu=4 awaited_flag=1 pc_wrap=1 stock_records=40 lahan_stock=4 prices=4 price_boundaries=8 original_compaction=1 original_buy_and_sell_price=1')
    print(f'XENO_SHOP_SALE_SOURCE_PASS eligibility={sale_list_cases} baskets={sale_baskets} item_flag_0x10=1 zero_price_allowed=1 ordered_holes=1 gold_cap=9999999 sound_stub=1')
    print(f'XENO_SHOP_MONEY_PASS source_number_sets={money_sources} source_operators=2 native_cases={len(money_cases)} original_digit_conversion=1 owned_transaction_projected=1 preview_before_gold_cap=1 font_layout_stub=1')
    print(f'XENO_SHOP_EQUIPPED_SELECTOR_LAYOUT_PASS states={len(selector_samples)} source_reveal_frames=11 original_portrait_calls=1 original_outline_primitives=18 original_prompt_geometry=1 font_layout_and_frame_wait_stub=1')
    print(f'XENO_SHOP_EQUIPPED_SELECTOR_NATIVE_PASS cases={len(selector_cases)} source_sequences=6 canonical_roster=1 compact_slots=1 shared_input_confirmation=1 ui_unverified=1')
    print(f'XENO_SHOP_EQUIPPED_SALE_PASS source_baskets=7 native_cases={len(equipped_sale_cases)} first_matching_slot=1 duplicate_ids=1 original_owner=1 canonical_actor=1 inventory_unchanged=1 atomic_failure=1 ui_unverified=1')
    print(f'XENO_SHOP_PURCHASE_NATIVE_PASS source_baskets={purchases} native_cases={len(cases)-len(sale_cases)-len(menu_cases)-len(buy_cases)-len(availability_cases)-len(sell_list_cases)-len(sell_input_cases)-len(category_cases)-len(equipment_cases)-len(details_cases)-len(confirmation_cases)-len(sell_view_cases)-len(equipped_sale_cases)-len(selector_cases)-len(money_cases)-7} canonical_inventory=1 ordered_slots=1 atomic_failure=1 sound_stub=1 ui_unverified=1')
    print(f'XENO_SHOP_SALE_NATIVE_PASS source_baskets={sale_baskets-1} native_cases={len(sale_cases)} canonical_inventory=1 ordered_slots=1 atomic_failure=1 ui_unverified=1')
    print('XENO_SHOP_FIELD_NATIVE_PASS field=6 source_pc=0xb2 translation_errors=0 cases=7 original_merchant_routine=1 first_and_repeat_greetings=1 awaited_session=1 purchase_while_open=1 source_continuation_on_close=1 ui_unverified=1')
    print(f'XENO_SHOP_INTERFACE_ASSETS_PASS glyphs=385 textures={interface_images} independent_title_pixel_comparisons=6 shop_labels=3 max_polygons=18 installed_hashes=1 presentation_unverified=1')
    print(f'XENO_SHOP_MENU_SOURCE_PASS draw_calls={len(draw_calls)} origin=160,150 scale=4096 navigation={navigation_cases} initial_selection=2 initial_action=buy dispatch=3 wrapping=1 cancel_without_transaction=1 presentation_stub=1')
    print(f'XENO_SHOP_MENU_NATIVE_PASS source_sequences={len(navigation)} cases={len(menu_cases)} initial_action=buy canonical_inventory_unchanged=1 presentation_unverified=1')
    print(f'XENO_SHOP_BUY_INPUT_NATIVE_PASS source_handler_cases={len(buy_source)} source_checkout_cases={len(checkout_source)} native_cases={len(buy_cases)} eight_row_cursor=1 pending_only=1 availability_flag_supplied=1 native_checkout=1 presentation_unverified=1')
    print(f'XENO_SHOP_BUY_AVAILABILITY_NATIVE_PASS source_row_compares={len(availability_source)*4} native_cases={len(availability_cases)} budget_price_only=1 stack_cap_separate=1 refresh_after_edit=1 full_renderer_unverified=1')
    print(f'XENO_SHOP_SELL_LIST_NATIVE_PASS source_banks={len(sell_list_source)} native_cases={len(sell_list_cases)} ordered_slots=1 excluded_flags=1 zero_price_allowed=1 canonical_inventory_unchanged=1 equipped_sales_unverified=1')
    print(f'XENO_SHOP_SELL_INPUT_NATIVE_PASS source_handler_cases={len(sell_input_source)} source_checkout_cases={len(sell_checkout_source)} native_cases={len(sell_input_cases)} scroll=1 canonical_slot_mapping=1 pending_only=1 native_checkout=1 presentation_unverified=1')
    print(f'XENO_SHOP_SELL_CATEGORY_NATIVE_PASS source_sequences={len(category_source)} source_dispatches=4 native_cases={len(category_cases)} initial_items=1 inventory_bank_mapping=1 category_draw_stub=1 equipped_transfers_unverified=1')
    print('XENO_SHOP_RESOURCE_LOADER_PASS original_loader=1 pointer_relocation=1 original_decompression=1 tables=6 full_container_decompression=1 weapon_member=1 accessory_member=2 declared_bytes=1 allocator_and_disc_io_stubs=1')
    print(f'XENO_SHOP_EQUIPMENT_SALE_NATIVE_PASS source_prices={equipment_prices} source_lists={equipment_lists} source_baskets={equipment_baskets} native_cases={len(equipment_cases)} canonical_bank_mapping=1 full_checkouts=2 equipped_items_unverified=1 presentation_unverified=1')
    print('XENO_SHOP_MAIN_DRAW_SOURCE_PASS selections=3 original_highlight=1 selected_orb_offset=13 cursor_tables=1 complete_font_call_sequence=1')
    print('XENO_SHOP_SELL_MENU_DRAW_SOURCE_PASS selections=4 selected_orb_offset=13 cursor_table_offset=3 original_font_call_sequence=1 original_cursor_submissions=1 unused_backdrop_not_submitted=1')
    print(f'XENO_SHOP_NAME_ASSETS_PASS original_name_pointers={source_name_pointers} original_name_pixel_comparisons={source_name_pixels} original_digit_pixel_comparisons={source_digit_pixels} ink_outline_advance=1 raw_assets_private=1')
    print('XENO_SHOP_BUY_ROWS_SOURCE_PASS rectangles=8 raster_pixel_comparisons=8 pending_glyphs=10 quantity_states=3 availability=1 dim_tint=0.25 dim_blend=add gpu_upload_stub=1')
    print('XENO_SHOP_ROW_CURSOR_SOURCE_PASS ticks=60 rows=8 frames=5 frame_ticks=6 advance_before_draw=1 font_geometry_stub=1 gpu_emission_stub=1')
    print(f'XENO_SHOP_WINDOWS_SOURCE_PASS windows=4 textured_parts={window_parts} palette_alpha_checks={window_texture_checks} original_font_and_layout=1 fill_rgb=104 semi_transparency=1 final_gpu_blending_unverified=1')
    print(f'XENO_SHOP_DESCRIPTION_SOURCE_PASS original_text_pixel_comparisons={source_shop_text_pixels} selected_descriptions=4 source_geometry=1 equipment_mask_stub=1')
    print(f'XENO_SHOP_STORED_COUNT_PASS source_counts={stored_source} original_lookup_and_font=1 native_cases={len(details_cases)} canonical_inventory=1 empty_rows=1 refresh_after_purchase=1 source_geometry=1')
    print(f'XENO_SHOP_CONFIRMATION_INPUT_PASS source_sequences={len(confirmation_sequences)} native_cases={len(confirmation_cases)} initial_no=1 left_yes=1 right_no=1 cancel_without_commit=1 shared_transaction_graphs=1 presentation_unverified=1')
    print('XENO_SHOP_CONFIRMATION_LAYOUT_PASS pages=4 choices=2 original_font_and_layout=1 original_total_glyphs=1 original_half_size_cursor=1 animation_wait_stub=1 gpu_upload_stub=1')
    print(f'XENO_SHOP_SELL_VIEW_PASS native_cases={len(sell_view_cases)} source_row_pixels={sell_row_pixels} source_headers={sell_header_checks} banks=3 scroll=1 canonical_pending_slots=1 original_row_routine=1 original_header_geometry=1')
    print('XENO_SHOP_EQUIPPED_SELECTOR_SOURCE_PASS sequences=6 original_slot_offsets=1 accessories_only=1 duplicate_ids=1 empty_slots=1 sorted_available_characters=1 no_mutation_before_checkout=1 portraits_and_list_presenter_stub=1')


if __name__=='__main__':main()
