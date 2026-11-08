"""Install the original menu glyphs used by the Xenogears shop interface."""
import hashlib
import json
from pathlib import Path
import struct
from .rig_assets import RigAssetImporter
from .xenogears_disc import unpack
from .text import DialogueFontImporter


class ShopAssetImporter(RigAssetImporter):
    def __init__(self,disc):
        self.disc=disc;self.relocate=False;self.vram=[0]*(1024*512);self.textures={}
        bundle=self.parts(disc.file(disc.dirs[16]-1))
        self.palette,self.images,self.font=[unpack(bundle[index]) for index in range(3)]
        self.overlay=disc.file(disc.dirs[16]+7)
        system=self.parts(unpack(disc.file(disc.dirs[1]+5)));equipment=self.parts(disc.file(disc.dirs[16]))
        items=unpack(self.parts(disc.file(disc.dirs[12]+1))[2])
        stock=unpack(bundle[6]);self.stock=[]
        for bank,offset,records,price_offset in ((1,0,unpack(equipment[1]),4),(2,30,unpack(equipment[2]),2),(0,60,items,2)):
            identifiers=sorted({item for merchant in range(40) for item in stock[merchant*92+offset:merchant*92+offset+30] if item})
            self.stock.extend(dict(item=bank*256+item,price=struct.unpack_from('<H',records,item*16+price_offset)[0]) for item in identifiers)
        self.character_codes=system[27]
        self.menu_text=unpack(bundle[3]);self.descriptions=unpack(equipment[41])
        self.description_tables={0:self.descriptions,1:unpack(equipment[39]),2:unpack(equipment[40])}
        self.names={bank:system[member] for bank,member in ((0,22),(1,23),(2,17))}
        self.name_limits={bank:min(256,len(records)//16,struct.unpack_from('<I',self.names[bank])[0]+1) for bank,records in ((0,items),(1,unpack(equipment[1])),(2,unpack(equipment[2])))}
        self.sale_prices={0:0}
        for bank,records,price_offset in ((0,items,2),(1,unpack(equipment[1]),4),(2,unpack(equipment[2]),2)):
            self.sale_prices.update({bank*256+item:struct.unpack_from('<H',records,item*16+price_offset)[0]>>1 for item in range(1,min(256,len(records)//16))})
        uploads=self.parts(self.images)+[self.palette]
        offsets=[];cursor=4+4*len(uploads)
        for upload in uploads:offsets.append(cursor);cursor+=len(upload)
        self.load_textures(struct.pack('<I',len(uploads))+struct.pack(f'<{len(uploads)}I',*offsets)+b''.join(uploads))

    def install(self,destination):
        destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
        font=self.font;count=struct.unpack_from('<I',font)[0]
        if count!=385 or len(font)<4+count*2:raise ValueError('Unverified original menu glyph table.')
        glyphs={}
        for identifier in range(count):
            offset=struct.unpack_from('<H',font,4+identifier*2)[0]
            if offset<4+count*2 or offset+4>len(font):raise ValueError('Invalid menu glyph offset.')
            polygons,reserved=struct.unpack_from('<HH',font,offset)
            if not 1<=polygons<=1024 or offset+4+28*polygons>len(font):raise ValueError('Truncated menu glyph polygons.')
            quads=[]
            for polygon in range(polygons):
                u,v,width,height,x,y,flags,padding,depth,cx,cy,tx,ty,flip_x,flip_y=struct.unpack_from('<6h7H2B',font,offset+4+28*polygon)
                if depth not in (0,1,2) or cx%16 or flip_x not in (0,1) or flip_y not in (0,1) or width<0 or height<0:raise ValueError('Unsupported menu glyph polygon.')
                quad=dict(offset=[x,y],size=[width,height],uv=[u,v],depth=depth,clut=[cx,cy],tpage=[tx,ty],flip_x=bool(flip_x),flip_y=bool(flip_y),flags=flags,reserved=padding)
                if width and height:
                    texture=self.texture((tx//64&15)|((ty//256&1)<<4)|(depth<<7),(cy<<6)|(cx//16),(u,v,width,height))
                    quad['texture']='graphics/shop.ui.'+texture
                quads.append(quad)
            glyphs[str(identifier)]=dict(quads=quads,reserved=reserved)
        windows={'buy':[],'confirmation':[]}
        for page,identifier,x,y,width,height,ornament in (('buy',2,12,42,196,116,True),('buy',3,32,14,252,20,False),('buy',5,224,122,64,36,False),('confirmation',4,66,70,188,64,False)):
            # Retail window 875C: four corners and two pieces per edge.
            half_width=(width-16)//2;half_height=(height-16)//2
            patches=[(253,x-8,y-8,16,16),(255,x+width-8,y-8,16,16),(258,x-8,y+height-8,16,16),(260,x+width-8,y+height-8,16,16)]
            patches += [(254,x+8+part*half_width,y-8,half_width,16) for part in range(2)]
            patches += [(259,x+8+part*half_width,y+height-8,half_width,16) for part in range(2)]
            patches += [(256,x-8,y+8+part*half_height,16,half_height) for part in range(2)]
            patches += [(257,x+width-8,y+8+part*half_height,16,half_height) for part in range(2)]
            quads=[]
            for glyph,px,py,pw,ph in patches:
                polygon=glyphs[str(glyph)]['quads'][0];base=polygon['texture'].removeprefix('graphics/shop.ui.');key=base+'-average'
                if key not in self.textures:
                    image=self.textures[base];palette=self.vram[polygon['clut'][1]*1024+polygon['clut'][0]:polygon['clut'][1]*1024+polygon['clut'][0]+16]
                    average=image.copy();average.info['transparency']=bytes(0 if color==0 else 128 if color&0x8000 else 255 for color in palette);self.textures[key]=average
                quads.append(dict(texture='graphics/shop.ui.'+key,offset=[px,py],size=[pw,ph],flip_x=polygon['flip_x'],flip_y=polygon['flip_y'],glyph=glyph))
            if ornament:
                for glyph,px,py,pw,ph,flip_y in ((261,x,y,8,8,False),(261,x,y+height-8,8,8,True),(262,x,y+8,8,height-8,False)):
                    polygon=glyphs[str(glyph)]['quads'][0]
                    quads.append(dict(texture=polygon['texture'],offset=[px,py],size=[pw,ph],flip_x=False,flip_y=flip_y,glyph=glyph))
            windows[page].append(dict(id=identifier,origin=[x,y],size=[width,height],ornament=ornament,quads=quads))
        assets={}
        for key,image in self.textures.items():
            filename='shop-ui-'+key+'.png';image.convert('RGBA').save(destination/filename)
            assets['graphics/shop.ui.'+key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
        pairs=struct.unpack_from('<8i',self.overlay,0x801d1f54-0x801c5000)
        if pairs!=(265,309,266,310,267,311,65535,65535):raise ValueError('Unverified original shop main menu.')
        cursor_x=struct.unpack_from('<3i',self.overlay,0x801d2194-0x801c5000);cursor_y=struct.unpack_from('<3i',self.overlay,0x801d21b0-0x801c5000)
        main_menu=dict(entries=[dict(orb=pairs[index*2],label=pairs[index*2+1]) for index in range(3)],origin=[160,150],scale=4096,initial_selection=2,selection_actions=['exit','sell','buy'],selected_orb_offset=13,cursor_glyph=264,cursors=[list(point) for point in zip(cursor_x,cursor_y)])
        document=dict(schema=1,screen_size=[320,224],glyphs=glyphs,main_menu=main_menu,source=dict(directory=16,file=1,font_member=2,images_member=1,palette_member=0,font_sha256=hashlib.sha256(font).hexdigest(),images_sha256=hashlib.sha256(self.images).hexdigest(),palette_sha256=hashlib.sha256(self.palette).hexdigest(),layout_overlay_sha256=hashlib.sha256(self.overlay).hexdigest(),main_menu_table=0x801d1f54,main_menu_draw=0x801cc024,main_menu_control=0x801ccad8))
        sell_pairs=struct.unpack_from('<8i',self.overlay,0x801d1f8c-0x801c5000)
        if sell_pairs!=(272,315,273,314,274,313,275,312):raise ValueError('Unverified original sell categories.')
        sell_x=struct.unpack_from('<4i',self.overlay,0x801d2194-0x801c5000+12);sell_y=struct.unpack_from('<4i',self.overlay,0x801d21b0-0x801c5000+12)
        document['sell_menu']=dict(entries=[dict(orb=sell_pairs[index*2],label=sell_pairs[index*2+1]) for index in range(4)],origin=[160,150],scale=4096,initial_selection=3,selection_actions=['equipped','accessories','weapons','items'],selected_orb_offset=13,cursor_glyph=264,cursors=[list(point) for point in zip(sell_x,sell_y)],source_table=0x801d1f8c,source_draw=0x801cc720)
        document['windows']=dict(**windows,fill_color=[104/255,104/255,104/255,.5],source_init=0x801c7370,source_layout=0x801c875c)
        labels={}
        for bank,table in self.names.items():
            count=struct.unpack_from('<I',table)[0]+1
            if count<self.name_limits[bank] or len(table)<4+count*2:raise ValueError('Truncated shop name table.')
            for item in range(1,self.name_limits[bank]):
                offset=struct.unpack_from('<H',table,4+item*2)[0];end=table.find(b'\0',offset)
                if offset<4+count*2 or end<offset:raise ValueError('Invalid shop name offset or terminator.')
                encoded=table[offset:end]
                if encoded not in (b'',b'\x01'):labels[str(bank*256+item)]=encoded
        labels.update({f'digit.{digit}':bytes((22+digit,)) for digit in range(10)})
        for prefix,values,width in (('price',[(row['item'],row['price']) for row in self.stock],5),('count',[(quantity,quantity) for quantity in range(100)],2),('row_count',[(quantity,quantity) for quantity in range(100)],5),('sale_price',list(self.sale_prices.items()),5)):
            for identifier,value in values:labels[f'{prefix}.{identifier}']=b''.join(self.character_codes[code*2:code*2+2].lstrip(b'\0') for code in (195 if character==' ' else 16+int(character) for character in str(value).rjust(width)))
        empty_descriptions=[]
        text_groups=[(table,[(row['item'],row['item']&255) for row in self.stock if row['item']//256==bank],'description') for bank,table in self.description_tables.items()]
        text_groups.append((self.menu_text,[(identifier,identifier) for identifier in [124]+list(range(140,155))],'menu'))
        for table,identifiers,prefix in text_groups:
            count=struct.unpack_from('<I',table)[0]+1
            for encoded,identifier in identifiers:
                if identifier>=count:raise ValueError('Missing original shop label.')
                offset=struct.unpack_from('<H',table,4+identifier*2)[0];end=table.find(b'\0',offset)
                if offset<4+count*2 or end<offset:raise ValueError('Invalid shop text offset or terminator.')
                label=table[offset:end]
                if prefix=='description' and label in (b'',b'\x01'):empty_descriptions.append(encoded)
                else:labels[f'{prefix}.{encoded}']=label
        raster=DialogueFontImporter.export(self.disc,destination/'names',labels=labels)
        document['names']={};document['digits']={};document['prices']={};document['descriptions']={};document['text']={};document['counts']={};document['row_counts']={};document['sale_prices']={}
        document['descriptions'].update({str(identifier):dict(empty=True) for identifier in empty_descriptions})
        for identifier,label in raster['labels'].items():
            filename='names/'+label['file'];key='graphics/shop.names.'+identifier
            assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
            target=document[{'digit':'digits','price':'prices','description':'descriptions','menu':'text','count':'counts','row_count':'row_counts','sale_price':'sale_prices'}.get(identifier.split('.')[0],'names')];target[identifier.split('.')[-1]]=dict(texture=key,size=[label['width'],label['height']])
        document['buy_rows']=dict(name_origin=[36,50],price_origin=[140,50],row_height=13,quantity_y=54,quantity_marker=241,quantity_x=[180,188,196],unavailable_tint=.25,unavailable_blend='add')
        document['buy_rows']['cursor']=dict(origin=[28,50],glyphs=[351,350,349,348,347],frame_ticks=6,advance_before_draw=True)
        document['buy_rows']['stored_count_origin']=[248,142];document['buy_rows']['description_origin']=[44,18];document['buy_rows']['stored_label']=dict(id=124,origin=[236,126])
        document['sell_rows']=dict(name_origin=[36,50],count_origin=[140,50],row_height=13,quantity_y=54,quantity_marker=229,quantity_x=[180,188,196],header_name_origin=[44,18],header_price_origin=[152,18],cursor=document['buy_rows']['cursor'],source_rows=0x801d05bc,source_header=0x801cff58)
        document['windows']['sell_items']=windows['buy'][:2]
        money_points=list(struct.unpack_from('<6i',self.overlay,0x801d2248-0x801c5000))
        if money_points!=[232,78,232,88,232,100]:raise ValueError('Unverified original shop money positions.')
        document['money']=dict(fields=['money_owned','money_transaction','money_result'],origins=[money_points[index:index+2] for index in range(0,6,2)],digits=9,spacing=8,operators={'buy':229,'sell_items':227},operator_origin=[224,88],source_values=0x801cd8d0,source_buy_operator=0x801cd6f8,source_sell_operator=0x801cd7e4)
        portrait_x=list(struct.unpack_from('<9i',self.overlay,0x801d21cc-0x801c5000))
        if portrait_x!=list(range(72,281,26)):raise ValueError('Unverified original shop portrait positions.')
        document['equipped_selector']=dict(portrait_glyph_base=334,portrait_x=portrait_x,portrait_y=166,selected_size=[24,22],selected_color=[1,0,0,1],text=[152,153,154],origins=[[80,80],[80,96],[80,112]],source_portraits=0x801cd5d0,source_outline_init=0x801c6b78,source_outline_draw=0x801cd030)
        document['windows']['sell_equipped']=windows['confirmation']
        document['confirmation']=dict(text={'buy_confirm':[143,144,145],'buy_cancel':[140,141,142],'sell_confirm':[149,150,151],'sell_cancel':[146,147,148]},origins=[[80,80],[80,96],[80,112]],cursor_glyph=264,cursor_scale=.5,cursors={'yes':[132,120],'no':[228,120]},total_origin=[107,84],total_digits=9,total_spacing=8,source_text=0x801cb384,source_input=0x801cb894,source_total=0x801cf678)
        document['source']['descriptions_sha256']=hashlib.sha256(self.descriptions).hexdigest();document['source']['menu_text_sha256']=hashlib.sha256(self.menu_text).hexdigest()
        document['source']['description_tables_sha256']={str(bank):hashlib.sha256(table).hexdigest() for bank,table in self.description_tables.items()}
        document['source']['name_tables_sha256']={str(bank):hashlib.sha256(table).hexdigest() for bank,table in self.names.items()}
        document['source']['character_codes_sha256']=hashlib.sha256(self.character_codes).hexdigest()
        document['source']['name_font_sha256']=raster['source_sha256']
        if 'fallback_font_sha256' in raster:document['source']['fallback_font_sha256']=raster['fallback_font_sha256']
        raw=(json.dumps(document,separators=(',',':'))+'\n').encode();filename='shop-interface.json';(destination/filename).write_bytes(raw)
        assets['shop.interface']=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=document['source'])
        return assets
