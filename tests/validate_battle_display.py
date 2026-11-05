"""Compare native damage glyph layouts and clocks with owned retail callbacks.

The bounded retail run supplies allocation, glyph-packet emission, total-damage
UI, and deletion callbacks. Original decimal formatting, display setup, motion,
hold, miss and fade handlers execute from the user's build. Rendering and the
separate total-damage display are outside that CPU boundary.
"""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_GP
    root=Path(__file__).resolve().parents[1]
    executable=Path(next(arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--executable='))).read_bytes()
    assert hashlib.sha256(executable).hexdigest()=='dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'
    with tempfile.TemporaryDirectory(prefix='xeno-battle-display-') as temporary:
        folder=Path(temporary)
        with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
            overlay=unpack(disc.file(disc.dirs[1]+14));font=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[0])
            importer=BattleAssetImporter(disc,15,0);document=importer.export(folder);assets=importer.install_interface(folder,include_names=True)
            assets.update(importer.install_interface(folder,result_screen=True))
            result_overlay=disc.file(disc.dirs[16]+2);result_font=unpack(RigAssetImporter.parts(disc.file(disc.dirs[18]))[1]);kernel=disc.file(disc.dirs[16]+1)
            name_database=unpack(disc.file(disc.dirs[1]+5))
            item_descriptions=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[15])
            item_records=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
            item_program=BattleRulesCompiler.from_disc(disc,15,0,party=(0,));item_input=item_program['actions']['input.buttons']
            label_font=unpack(disc.file(disc.dirs[1]+4))
            name_source=disc.file(disc.dirs[13]+importer.configuration[0]*2)
            name_bundle=name_source[struct.unpack_from('<H',name_source,0x30)[0]:]
            assets.update(importer.install_party_sprites(folder,[0],(0,1)))
            assets.update(importer.install_enemy_sprites(folder,(0,1)))
        # Loaded battles switch from the boot origin to the draw context's
        # origin. Capture the original SetGeomOffset call before any GPU work.
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);projection=[]
        cpu.hook_add(UC_HOOK_CODE,lambda machine,address,size,data:(projection.append([machine.reg_read(UC_MIPS_REG_A0),machine.reg_read(UC_MIPS_REG_A1)]),machine.emu_stop()),begin=0x8004a12c,end=0x8004a12c)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x800b8284,0x801ff000,count=128)
        assert projection==[[160,164]],projection
        interface_key=f'battle.interface.{importer.configuration[0]}'
        interface=json.loads((folder/assets[interface_key]['file']).read_text());menus=interface['menus']
        marker=interface['target_marker'];raw_marker=executable[0xcf6c:0xcf6c+368]
        assert marker['source_sha256']==hashlib.sha256(raw_marker).hexdigest()
        assert marker['vertex_count']==6 and marker['triangle_count']==8
        source_vertices=[struct.unpack_from('<3h',raw_marker,216+index*8) for index in range(6)]
        marker_group=marker['model']['blocks'][0]['groups'][0];corner_index=0
        # Fixed packet positions from the owned custom-poly buffer: two F3s
        # followed by six G3s. Check source color channels as well as topology.
        for index,offset in enumerate((40,56,72,96,120,144,168,192)):
            for corner in range(3):
                vertex=struct.unpack_from('<H',raw_marker,offset+(8 if index<2 else 16)+corner*2)[0]
                x,y,z=source_vertices[vertex];color=offset+4+(corner*4 if index>=2 else 0)
                assert marker_group['vertices'][corner_index]==[x/64,-y/64,z/64]
                assert marker_group['colors'][corner_index]==[value/255 for value in raw_marker[color:color+3]]+[1]
                corner_index+=1
        print('XENO_TARGET_MARKER_ASSET_PASS source=boot_executable vertices=6 triangles=8 original_f3_g3=1 vertex_colors=1')
        # Draw routine 800bceac, after matrix composition and ReadGeomScreen.
        # The owned integer divisions run unchanged; setupVector is the
        # emission boundary before applying that scale to the matrix.
        marker_cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);marker_cpu.mem_map(0,0x200000);marker_cpu.mem_write(0x6faf0,overlay)
        marker_cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.emu_stop(),begin=0x80021b14,end=0x80021b14)
        marker_scales=[]
        for marker_projection in (32,64,127,256,513,1024):
            for depth in (65,128,641,1024,8191,16384):
                marker_cpu.mem_write(0x1fe034,struct.pack('<i',depth));marker_cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);marker_cpu.reg_write(UC_MIPS_REG_V0,marker_projection)
                marker_cpu.emu_start(0x800bcef4,0x801ff000,count=1000);assert marker_cpu.reg_read(UC_MIPS_REG_PC)==0x80021b14
                scale=marker_cpu.reg_read(UC_MIPS_REG_A1);assert scale==marker_cpu.reg_read(UC_MIPS_REG_A2)==marker_cpu.reg_read(UC_MIPS_REG_A3)
                marker_scales.append(dict(projection=marker_projection,depth=depth,scale=scale/4096))
        print(f'XENO_RETAIL_TARGET_MARKER_SCALE_PASS cases={len(marker_scales)} original_divisions=1 original_truncation=1')
        # Execute the original glyph rasterizer, not a second Python font
        # renderer, for every installed encounter label and both packed lines.
        from PIL import Image
        name_cases=[];item_labels=0
        name_banks=RigAssetImporter.parts(name_database)
        palette=((0,0,0,0),(238,238,238,255),(49,33,132,255),(238,238,238,255))
        for identifier,label in interface['names'].items():
            if identifier.isdecimal():source=name_bundle;index=int(identifier)
            else:
                _,kind,index=identifier.split('.');index=int(index)
                source={'name':name_banks[22],'description':item_descriptions,'label':name_banks[18]}[kind];item_labels+=1
            offset=struct.unpack_from('<H',source,4+index*2)[0]
            encoded=source[offset:source.index(0,offset)]
            for odd in (0,1):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
                load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x100000,label_font)
                cpu.mem_write(0x59364,struct.pack('<I',16));cpu.mem_write(0x5935c,struct.pack('<I',0x8010000e));cpu.mem_write(0x1fe010,struct.pack('<I',odd));width=0
                for code in encoded:
                    advance=8 if code-16<struct.unpack_from('<H',label_font,8)[0] else 12
                    if width+advance>228:break
                    for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,code),(UC_MIPS_REG_A2,0x80110000+width//4*2),(UC_MIPS_REG_A3,60),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
                    cpu.emu_start(0x80034ffc,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    width+=advance
                visible_width=min(width,96) if identifier.startswith('item.name.') else width
                assert label['size']==[visible_width,13]
                raster=cpu.mem_read(0x110000,60*2*13)
                with Image.open(folder/assets[label['texture']]['file']) as image:
                    for y in range(13):
                        for x in range(visible_width):
                            word=struct.unpack_from('<H',raster,y*120+x//4*2)[0];color=(word>>(x%4*4+odd*2))&3
                            assert image.getpixel((x,y))==palette[color],(identifier,odd,x,y)
            if identifier.isdecimal():name_cases.append(dict(name=int(identifier),size=label['size']))
        print(f'XENO_RETAIL_ENCOUNTER_NAMES_PASS labels={len(name_cases)} packed_lines=2 original_rasterizer=1 original_advances=1 outline=1')
        print(f'XENO_RETAIL_ITEM_LABELS_PASS labels={item_labels} packed_lines=2 original_rasterizer=1 source_description_bank=15 name_clip=96')
        # Execute the original header's descriptor switch. Widths below are
        # identity tags at the text-plane emission boundary, not replacement
        # logic for choosing a target side or multiplicity label.
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
        load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
        cpu.mem_write(0xc3ea4,struct.pack('<I',0x80120000));cpu.mem_write(0x12a230,struct.pack('<I',0x80140000))
        cpu.mem_write(0xd2f68,b''.join(bytes([index+10,0,0,0]) for index in range(22)))
        emitted=[];item_headers={}
        def item_plane(machine,address,size,data):
            stack=machine.reg_read(UC_MIPS_REG_SP)&0x1fffffff
            emitted.append(dict(position=[machine.reg_read(UC_MIPS_REG_A1),machine.reg_read(UC_MIPS_REG_A2)],label=struct.unpack('<I',machine.mem_read(stack+20,4))[0]))
            machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,item_plane,begin=0x80076c78,end=0x80076c78)
        for item in range(1,48):
            emitted.clear();cpu.mem_write(0xd2ce0,bytes([item]));cpu.mem_write(0xd2204+item*16,struct.pack('<H',interface['items']['descriptors'][item]))
            for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x800904a0,0x801ff000,count=10000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            assert len(emitted)==2
            item_headers[item]=[dict(name=f'item.label.{label["label"]}',position=label['position']) for label in emitted]
        print('XENO_RETAIL_ITEM_HEADER_PASS descriptors=47 original_switch=1 original_coordinates=1')
        assert len(menus['states'])==26 and len(menus['layouts'])==19 and len(menus['command_loadouts'])==16
        assert menus['states'][1]==dict(batches=[0,255],layouts=[0,255])
        assert menus['layouts']['0'][0]==dict(glyph=0x4000,position=[128,72],flags=0x2009)
        assert menus['command_loadouts'][0]==[0x1e,0x1c,0x22,0x25,0x2c,0x1c,0x1a,0x2e]
        assert menus['command_loadouts'][2][3]==0x26 and menus['command_loadouts'][9]==menus['command_loadouts'][2]
        assert menus['alternatives']==[[0x1f,0x1d,0x23,0x2b]*2,[0x2d,0x1d,0x1b,0x2f]*2,[0x1f,0x1d,0x22,0x2a,0x1f,0x1d,0x22,0x2b]]
        print('XENO_BATTLE_MENU_ASSETS_PASS states=26 layouts=19 command_loadouts=16 original_glyphs=1 pointer_aliases=1')
        assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
        menu_cases=[]
        for menu_id in range(26):
            for loadout in (0,2,7):
                for disabled in (0,65535):
                    mapping=menus['command_loadouts'][loadout]+menus['alternatives'][2 if loadout==7 else 0][:4]+menus['alternatives'][1][:4]+[0x72+(index%10) for index in range(12)]
                    # The source formatter is an allocation/emission boundary;
                    # all layout selection, mapping, disable tests and shading
                    # execute unchanged in the owned overlay.
                    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
                    load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay)
                    cpu.mem_write(0xc3ea4,struct.pack('<I',0x80120000));cpu.mem_write(0xd2d28,struct.pack('<I',0x80150000));cpu.mem_write(0xc3eac,struct.pack('<I',0x80160000));cpu.mem_write(0x160000,bytes(mapping))
                    cpu.mem_write(0x16001c,struct.pack('<16H',*[disabled&(0x8000>>index) for index in range(16)]));emitted=[]
                    def menu_glyph(machine,address,size,data):
                        emitted.append((machine.reg_read(UC_MIPS_REG_A0),machine.reg_read(UC_MIPS_REG_A2),machine.reg_read(UC_MIPS_REG_A3),machine.reg_read(UC_MIPS_REG_A1)))
                        machine.reg_write(UC_MIPS_REG_V0,1);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
                    cpu.hook_add(UC_HOOK_CODE,menu_glyph,begin=0x80076a10,end=0x80076a10)
                    for register,value in ((UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,menu_id),(UC_MIPS_REG_A2,0)):cpu.reg_write(register,value)
                    cpu.emu_start(0x8008d598,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                    rectangles=[]
                    for glyph,x,y,packet in emitted:
                        color=cpu.mem_read((packet+4)&0x1fffffff,3);assert color[0]==color[1]==color[2]
                        for quad in interface['glyphs'][str(glyph)]['quads']:
                            if 'texture' not in quad:continue
                            rectangles.append(dict(offset=[x+quad['offset'][0],y+quad['offset'][1]],size=quad['size'],brightness=color[0]/128))
                    menu_cases.append(dict(menu=menu_id,mapping=mapping,disabled=disabled,rectangles=list(reversed(rectangles))))
        print('XENO_RETAIL_BATTLE_MENU_LAYOUT_PASS cases=156 original_selector=1 command_masks=1 source_shading=1')
        result_ui=json.loads((folder/assets['battle.result_interface']['file']).read_text());result_cases=[]
        stat_names=('attack','hit','defence','evade','ether','ether_defence','agility')
        for index in range(12):
            before={name:(index*7+row*13)%100 for row,name in enumerate(stat_names)};after={name:max(0,min(99,value+((index+row)%3-1)*7)) for row,(name,value) in enumerate(before.items())}
            before.update(max_hp=(index*83)%1000,max_ep=(index*9)%100);after.update(max_hp=max(0,min(999,before['max_hp']+(300 if index%2 else -125))),max_ep=max(0,min(99,before['max_ep']+(11 if index%2 else -7))))
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x1de000,result_overlay);cpu.mem_write(0x6d634,kernel)
            for address,value in ((0xd2f5c,0x80130000),(0xd334c,0x801a0000),(0xd32f8,0x80140000)):cpu.mem_write(address,struct.pack('<I',value))
            cpu.mem_write(0x130000,result_font);cpu.mem_write(0xd2d24,bytes([0,255,255]));cpu.mem_write(0xc3eb6,b'\0')
            cpu.mem_write(0xcdce8,struct.pack('<2H',before['max_hp'],before['max_ep']));cpu.mem_write(0xcdd10,bytes(before[name] for name in stat_names));cpu.mem_write(0xcdd28,bytes(after[name] for name in stat_names))
            for offset,name in ((0x4e,'max_hp'),(0x52,'max_ep')):cpu.mem_write(0x6d634+0x26c+offset,struct.pack('<H',after[name]))
            emitted=[]
            def result_glyph(machine,address,size,data):
                glyph,destination,x,y=[machine.reg_read(register) for register in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3)]
                count=struct.unpack_from('<H',result_font,struct.unpack_from('<H',result_font,4+glyph*2)[0])[0]
                for quad in range(count):
                    machine.mem_write((destination&0x1fffffff)+quad*80+4,bytes([128]*3));machine.mem_write((destination&0x1fffffff)+quad*80+44,bytes([128]*3))
                emitted.append((glyph,destination,x,y));machine.reg_write(UC_MIPS_REG_V0,count);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
            cpu.hook_add(UC_HOOK_CODE,result_glyph,begin=0x80076a10,end=0x80076a10)
            for address in (0x801dfaa8,0x801e03b8,0x801e03fc):
                cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(address,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            rectangles=[]
            for glyph,destination,x,y in emitted:
                if glyph==252:
                    rectangles.append(dict(texture=result_ui['portraits']['0']['texture'],position=[x-12,y-12],size=[24,24],color=[1,1,1,1],flip_x=False,flip_y=False));continue
                for number,quad in enumerate(result_ui['glyphs'][str(glyph)]['quads']):
                    if 'texture' not in quad:continue
                    rectangles.append(dict(texture=quad['texture'],position=[x+quad['offset'][0],y+quad['offset'][1]],size=quad['size'],color=[value/128 for value in cpu.mem_read((destination&0x1fffffff)+number*80+4,3)]+[1],flip_x=quad['flip_x'],flip_y=quad['flip_y']))
            bars=[]
            for row,name in enumerate(stat_names):
                for offset,kind in ((0x2940,0),(0x2b38,2 if after[name]>=before[name] else 3)):
                    raw=bytes(cpu.mem_read(0x1a0000+offset+row*0x48,36));x,y,right,_,_,bottom=struct.unpack_from('<2h',raw,8)+struct.unpack_from('<2h',raw,16)+struct.unpack_from('<2h',raw,24)
                    if right>x:
                        with Image.open(folder/assets[result_ui['progress_bars'][str(kind)]]['file']) as image:assert image.getpixel((0,0))==tuple(raw[4:7])+(255,),'Result bar palette differs from original initialization.'
                        bars.append(dict(texture=result_ui['progress_bars'][str(kind)],position=[x,y],size=[right-x,bottom-y]))
            result_cases.append(dict(before=before,after=after,rectangles=rectangles,bars=bars))
        print('XENO_RETAIL_RESULT_LAYOUT_PASS cases=12 original_maxima=1 original_stat_segments=1 original_glyphs=1 original_tints=1')
        name_parts=RigAssetImporter.parts(name_database);narrow=struct.unpack_from('<H',label_font,8)[0]
        for character,kind,ability in ((character,kind,ability) for character in (0,2) for kind in (0,1) for ability in (0,1)):
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x1de000,result_overlay);cpu.mem_write(0x6d634,kernel)
            cpu.reg_write(UC_MIPS_REG_GP,0x80059170);cpu.mem_write(0x150000,name_database);count=struct.unpack_from('<I',name_database)[0];cpu.mem_write(0x140000,struct.pack(f'<{count}I',*(0x80150000+offset for offset in struct.unpack_from(f'<{count}I',name_database,4))))
            for address,value in ((0x59360,0x80140000),(0xd2d28,0x80100000),(0xd334c,0x801a0000)):cpu.mem_write(address,struct.pack('<I',value))
            cpu.mem_write(0x1000b1,b'\x01');cpu.mem_write(0xccb34,b'\0');cpu.mem_write(0xd2d24,bytes([character,255,255]));cpu.mem_write(0xc3e0c,bytes(4));cpu.mem_write(0x6d634+0x16c0+character*32,struct.pack('<2H',*((1<<(15-ability)) if word==kind else 0 for word in (0,1))))
            suffix=result_ui['names']['heading.learned'];cpu.mem_write(0xd2fa0,bytes([suffix['size'][0],0,0,13]));bounds=[];rasters=[];portraits=[]
            def notice_capture(machine,address,size,data):
                destination=machine.reg_read(UC_MIPS_REG_A0)&0x1fffffff
                if address==0x8008ac00:machine.reg_write(UC_MIPS_REG_V0,0x80180000)
                elif address==0x80034eac:
                    raw=bytes(machine.mem_read(destination,256)).split(b'\0',1)[0];rasters.append(raw);machine.reg_write(UC_MIPS_REG_V0,sum(8 if value-16<narrow else 12 for value in raw))
                elif address==0x80076d58:
                    for offset in (4,44):machine.mem_write(destination+offset,bytes([128]*3))
                elif address==0x80076c78:
                    stack=machine.reg_read(UC_MIPS_REG_SP)&0x1fffffff;bounds.append(dict(destination=destination,position=[machine.reg_read(UC_MIPS_REG_A1),machine.reg_read(UC_MIPS_REG_A2)],size=[struct.unpack('<I',machine.mem_read(stack+0x14,4))[0],13]))
                elif address==0x80076a10:portraits.append([machine.reg_read(UC_MIPS_REG_A2)-12,machine.reg_read(UC_MIPS_REG_A3)-12]);machine.reg_write(UC_MIPS_REG_V0,1)
                machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
            for address in (0x8008ac00,0x80034eac,0x80076d58,0x80076c78,0x80076a10,0x800769e8,0x801e0a4c):cpu.hook_add(UC_HOOK_CODE,notice_capture,begin=address,end=address)
            cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_SP,0x801ef000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x801e0acc,0x801ff000,count=100000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            member,index=(character,ability) if kind==0 else (20,character*16+ability);bundle=name_parts[member];offset=struct.unpack_from('<H',bundle,4+index*2)[0]
            assert rasters==[bundle[offset:bundle.index(0,offset)]] and len(bounds)==2 and len(portraits)==1
            rectangles=[dict(texture=result_ui['portraits'][str(character)]['texture'],position=portraits[0],size=[24,24],color=[1,1,1,1])]
            for bound,name in zip(bounds,(f'ability.{kind}.{character}.{ability}','heading.learned')):
                rectangles.append(dict(texture=result_ui['names'][name]['texture'],position=bound['position'],size=bound['size'],color=[value/128 for value in cpu.mem_read(bound['destination']+4,3)]+[1]))
            result_cases.append(dict(args=dict(character=character,kind=kind,ability=ability),type='battle.result_notice',rectangles=rectangles,bars=[]))
        print('XENO_RETAIL_RESULT_NOTICES_PASS cases=8 original_name_lookup=1 original_layout=1 original_colors=1')

        document['interface']=interface_key;document['result_interface']='battle.result_interface';document['combatants']=[]
        document['characters']=[dict(id=0,asset='battle-fei',position=document['party_slots'][0]['position'])]+document['enemy_characters']
        # Formation tables omit Y; the original arena collision supplies it.
        mesh=document['walkmeshes'][0]
        for character in document['characters']:
            x,_,z=character['position'];heights=[]
            for triangle in mesh['triangles']:
                a,b,c=(mesh['vertices'][index] for index in triangle['vertices'])
                denominator=(b[2]-c[2])*(a[0]-c[0])+(c[0]-b[0])*(a[2]-c[2])
                if not denominator:continue
                u=((b[2]-c[2])*(x-c[0])+(c[0]-b[0])*(z-c[2]))/denominator
                v=((c[2]-a[2])*(x-c[0])+(a[0]-c[0])*(z-c[2]))/denominator
                if min(u,v,1-u-v)>=-1e-8:heights.append(u*a[1]+v*b[1]+(1-u-v)*c[1])
            assert heights,'Formation must lie on the arena terrain.'
            character['position'][1]=max(heights)
        document['objects'].extend(dict(id=item['id'],model=-1,sprite=True,position=item['position']) for item in document['characters'])
        for filename in document['textures'].values():assets[filename]=dict(file=filename)
        actor_positions={str(item['id']):item['position'] for item in document['characters']};origin=actor_positions['3']
        document_path=folder/'arena.json';document_path.write_text(json.dumps(document));assets['battle.15.0']=dict(file=document_path.name)
        assets_path=folder/'assets.json';assets_path.write_text(json.dumps(assets))
        package=BattleRulesCompiler.damage_displays();cases=[]
        for kind,mirrored in ((kind,mirrored) for kind in range(12) for mirrored in (False,True)):
            amount=(0,1,9,10,123,65534)[kind%6]
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
            load,size=struct.unpack_from('<2I',executable,24);cpu.mem_write(load&0x1fffffff,executable[2048:2048+size]);cpu.mem_write(0x6faf0,overlay);cpu.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',executable,20)[0])
            task,actor=0x80120000,0x80110000;glyphs=[];alive=[True]
            def skip(machine,address,size,data):machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
            def allocate(machine,address,size,data):
                assert machine.reg_read(UC_MIPS_REG_A0)==0x1b0
                machine.mem_write(0x120008,struct.pack('<2I',machine.reg_read(UC_MIPS_REG_A2),0x800bd7a0));machine.reg_write(UC_MIPS_REG_V0,task);skip(machine,address,size,data)
            def glyph(machine,address,size,data):
                number=machine.reg_read(UC_MIPS_REG_A1);sp=machine.reg_read(UC_MIPS_REG_SP);x=machine.reg_read(UC_MIPS_REG_A3);y=struct.unpack('<i',machine.mem_read((sp+16)&0x1fffffff,4))[0]
                glyphs.append((number,x-0x100000000 if x&0x80000000 else x,y));offset=struct.unpack_from('<H',font,4+2*number)[0]
                machine.reg_write(UC_MIPS_REG_V0,struct.unpack_from('<H',font,offset)[0]);skip(machine,address,size,data)
            def delete(machine,address,size,data):alive[0]=False;skip(machine,address,size,data)
            for address,callback in ((0x800bde58,skip),(0x800bdf1c,skip),(0x8001d1d8,allocate),(0x80026dcc,glyph),(0x800bd7a0,delete)):cpu.hook_add(UC_HOOK_CODE,callback,begin=address,end=address)
            cpu.mem_write(0xc3610,struct.pack('<I',1));cpu.mem_write(0x110000,struct.pack('<3i',round(origin[0]*64)*65536,-round(origin[1]*64*65536),round(origin[2]*64)*65536));cpu.mem_write(0x1100ac,struct.pack('<I',int(mirrored)<<2))
            for register,value in ((UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_A0,actor),(UC_MIPS_REG_A1,amount),(UC_MIPS_REG_A2,kind)):cpu.reg_write(register,value)
            cpu.emu_start(0x800bd3ac,0x801ff000,count=20000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            rectangles=[]
            for number,x,y in glyphs:
                offset=struct.unpack_from('<H',font,4+2*number)[0];count=struct.unpack_from('<H',font,offset)[0]
                for index in range(count):
                    u,v,width,height,dx,dy=struct.unpack_from('<6h',font,offset+4+28*index)
                    if width and height:rectangles.append(dict(offset=[x+dx,y+dy],size=[width,height]))
            samples=[]
            for tick in range(66):
                if tick:
                    callback=struct.unpack('<I',cpu.mem_read(0x120008,4))[0]
                    for register,value in ((UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000),(UC_MIPS_REG_A0,task)):cpu.reg_write(register,value)
                    cpu.emu_start(callback,0x801ff000,count=20000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                red,green,blue,code=cpu.mem_read(0x120080,4);position=struct.unpack('<3i',cpu.mem_read(0x120048,12))
                samples.append(dict(color=[red,green,blue],opacity=.5 if code&2 else 1,position=[position[0]/(65536*64),-position[1]/(65536*64),position[2]/(65536*64)],visible=alive[0]))
                if not alive[0]:break
            world=copy.deepcopy(package['initial_world']);world['vars']={'0':0};world['gear_positions']={};world['battle'].update(attack_actor=0,damage={str(i):dict(type=kind if i==3 else -1,amount=amount if i==3 else 0) for i in range(11)})
            world['battle_slots']={str(i):dict(filled=str(i) in actor_positions,source_mirror=mirrored if i==3 else False) for i in range(12)}
            cases.append(dict(name=f'{kind}.{int(mirrored)}',world=world,samples=samples,rectangles=list(reversed(rectangles))))
        repeated=copy.deepcopy(cases[0]);second=next(test for test in cases if test['name']=='5.0')
        repeated.update(name='replacement',restart=dict(tick=5,type=5,amount=second['world']['battle']['damage']['3']['amount']),requests=2)
        repeated['samples']=copy.deepcopy(repeated['samples'][:5]+second['samples'])
        for sample in repeated['samples'][5:]:sample['rectangles']=second['rectangles']
        cases.append(repeated)
        gate_cases=[]
        for name,attacker,entries in (
            ('basic',0,{3:(0,12,True)}),('sentinel',0,{3:(0,65535,True)}),
            ('missing_sprite',0,{3:(0,12,False)}),('untyped',0,{3:(-1,12,True)}),
            ('special_self',3,{0:(0,7,True),3:(7,11,True)}),
            ('late_special',3,{3:(0,9,True),4:(7,11,True)}),
            ('missing_special_precedes_self',3,{0:(7,1,False),3:(0,9,True)}),
            ('special_target',0,{3:(7,11,True)}),
            ('all_slots',0,{slot:(0,slot+1,True) for slot in range(11)}),
        ):
            cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay);emitted=[]
            pointers={0x80110000+slot*256:slot for slot in range(11)}
            def emission(machine,address,size,data):
                emitted.append(pointers[machine.reg_read(UC_MIPS_REG_A0)]);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
            cpu.hook_add(UC_HOOK_CODE,emission,begin=0x800bd3ac,end=0x800bd3ac)
            cpu.mem_write(0xc360c,struct.pack('<I',1));cpu.mem_write(0xc3e1c,struct.pack('<I',0x80110000+attacker*256))
            world=copy.deepcopy(package['initial_world']);world['battle'].update(attack_actor=attacker,damage={});world['battle']['display']['requested']=1;world['battle_slots']={}
            for slot in range(11):
                kind,amount,filled=entries.get(slot,(-1,0,False));cpu.mem_write(0xc4000+slot,bytes([kind&255]));cpu.mem_write(0xc3fe8+2*slot,struct.pack('<H',amount));cpu.mem_write(0xccb3c+4*slot,struct.pack('<I',0x80110000+slot*256 if filled else 0))
                world['battle']['damage'][str(slot)]=dict(type=kind,amount=amount);world['battle_slots'][str(slot)]=dict(filled=filled,source_mirror=False)
            for register,value in ((UC_MIPS_REG_SP,0x801fe000),(UC_MIPS_REG_RA,0x801ff000)):cpu.reg_write(register,value)
            cpu.emu_start(0x800bd2e4,0x801ff000,count=20000);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
            expected=[dict(path=['battle','display','completed'],value=1)]
            for slot in range(11):
                expected.extend([dict(path=['battle','damage',str(slot),'amount'],value=struct.unpack('<H',cpu.mem_read(0xc3fe8+2*slot,2))[0]),dict(path=['battle','display','slots',str(slot),'requested'],value=int(slot in emitted))])
            gate_cases.append(dict(name=name,catalog=package['catalog'],world=world,expected=expected,configuration=dict(transition_budget=4096)))
        gate_path=folder/'gate-cases.json';gate_path.write_text(json.dumps(gate_cases))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(gate_path)],capture_output=True,text=True,timeout=60)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        print('XENO_RETAIL_DAMAGE_DISPLAY_DISPATCH_PASS cases=9 source_consumption=1 missing_sprites=1 special_hit_order=1')
        item_cases=[];order=list(range(1,48))+[0];quantities={str(item):item*17%99+1 for item in range(1,48)}
        for scroll in (0,8,16):
            for cursor in range(16):
                labels=[]
                for cell,item in enumerate(order[2*scroll:2*scroll+16]):
                    if not item:continue
                    x=48+132*(cell%2);y=96+13*(cell//2);quantity=quantities[str(item)]
                    labels.append(dict(name=f'item.name.{item}',position=[x,y]))
                    if quantity>=10:labels.append(dict(name=f'item.label.{quantity//10}',position=[x+104,y]))
                    labels.append(dict(name=f'item.label.{quantity%10}',position=[x+112,y]))
                item=order[2*scroll+cursor]
                if item:
                    quantity=quantities[str(item)];descriptor=interface['items']['descriptors'][item]
                    labels.append(dict(name=f'item.name.{item}',position=[24,51]))
                    if quantity>=10:labels.append(dict(name=f'item.label.{quantity//10}',position=[132,51]))
                    labels.append(dict(name=f'item.label.{quantity%10}',position=[140,51]))
                    description=f'item.description.{item}'
                    if description in interface['names']:labels.append(dict(name=description,position=[48,66]))
                    labels.extend(item_headers[item])
                item_cases.append(dict(args=dict(key='test.items',order=order,quantities=quantities,cursor=cursor,scroll=scroll,pointer=cursor%5),labels=[dict(position=label['position'],**interface['names'][label['name']]) for label in labels]))
        from tests.validate_battle_rules import world as combat_world
        item_flow=BattleRulesCompiler.item_selection(item_records,(0,));item_world=copy.deepcopy(item_flow['initial_world'])
        item_flow['catalog'].append(next(flow for flow in item_program['catalog'] if flow['id']=='battle.player_attack_input'))
        navigation=BattleRulesCompiler.target_navigation();item_flow['catalog']+=navigation['catalog'];item_world['battle'].update(navigation['initial_world']['battle'])
        item_world['battle']['items'].update(BattleRulesCompiler.item_inventory()['initial_world']['battle']['items'])
        item_world['battle']['items']['inventory'].update(requested=1,completed=1,order=order,count=47)
        item_world['battle']['items']['menu']['enabled']=True
        item_world['battle'].update(phase='player',active_slot=0,controls=copy.deepcopy(item_program['initial_world']['battle']['controls']),cycle=copy.deepcopy(item_program['initial_world']['battle']['cycle']))
        item_world['battle']['controls'].update(enabled=True,menu_enabled=True,ready=True,menu=4)
        item_world.update(input=dict(buttons=0,pressed=0,serial=0),inventory=quantities,battle_slots=combat_world()['battle_slots'])
        item_world['battle_slots']['0']['current_target']=3
        item_flow['actions'].update({'input.buttons':item_input,'battle.tick':dict(effects=[dict(op='copy',path=['presentation','actor_tick'],scope='facts',value_path=['actor_tick'])])})
        item_steps=[dict(action='input.buttons',facts=dict(buttons=0x20),stage='list')]
        item_steps += [dict(action='battle.tick',facts=dict(actor_tick=tick),stage='list') for tick in (0,1,2,2,17)]
        item_steps += [dict(action='input.buttons',facts=dict(buttons=button),stage='list') for _ in range(9) for button in (0,0x4000)]
        item_steps += [dict(action='input.buttons',facts=dict(buttons=0),stage='list'),dict(action='input.buttons',facts=dict(buttons=0x20),stage='targeting'),dict(action='battle.tick',facts=dict(actor_tick=100),stage='targeting'),dict(action='input.buttons',facts=dict(buttons=0),stage='targeting'),dict(action='input.buttons',facts=dict(buttons=0x40),stage='list'),dict(action='input.buttons',facts=dict(buttons=0),stage='list'),dict(action='input.buttons',facts=dict(buttons=0x40),stage='idle')]
        fixture=folder/'program.json';fixture.write_text(json.dumps(dict(catalog=package['catalog'],cases=cases,menu_cases=menu_cases,assets=str(assets_path),projection=projection[0],name_cases=name_cases,result_cases=result_cases,item_cases=item_cases,target_marker=marker,marker_scales=marker_scales,item_flow=dict(catalog=item_flow['catalog'],actions=item_flow['actions'],world=item_world,steps=item_steps))))
        command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
        if os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
        command+=['res://tests/validate_battle_display.tscn','--','--program='+str(fixture)]
        if os.environ.get('XENO_CAPTURE'):command.append('--capture='+os.environ['XENO_CAPTURE'])
        try:result=subprocess.run(command,capture_output=True,text=True,timeout=180)
        except subprocess.TimeoutExpired as error:
            for output in (error.stdout,error.stderr):
                if output:print(output.decode(errors='replace') if isinstance(output,bytes) else output,file=sys.stderr)
            raise
        assert result.returncode==0 and 'XENO_BATTLE_DISPLAY_PASS' in result.stdout,f'Godot exit {result.returncode}:\n'+result.stdout+result.stderr
        print(result.stdout.strip())
        print('XENO_RETAIL_BATTLE_DISPLAY_PASS kinds=12 directions=2 original_formatter=1 source_motion=1 hold=1 fade=1 miss=1')


if __name__=='__main__':main()
