"""Independent, synthetic expectations for disc-to-native conversion."""
import math
import struct
import json
import unittest
import numpy as np
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.text import messages


class FieldAssetTests(unittest.TestCase):
    def test_primitive_texture_isolates_mips_and_addresses_inclusive_texel_centers(self):
        raw=bytearray(0xc0)
        struct.pack_into('<I',raw,0,1)
        struct.pack_into('<4H4I',raw,0x10,0,4,1,1,0x50,0x50,0x80,0xa0)
        for index,point in enumerate([(0,0,0),(64,0,0),(0,0,64),(64,0,64)]):struct.pack_into('<3h',raw,0x50+index*8,*point)
        struct.pack_into('<BBH4H',raw,0x80,0,0,1,0,1,2,3)
        struct.pack_into('<2I8B',raw,0xa0,0xc4000100,0x2cffffff,16,8,31,8,16,23,31,23)
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.textures={}
        importer.texture_words=np.full((512,1024),31,dtype=np.uint16)
        importer.texture_words[8:24,16:32]=31<<5
        group=importer.model(raw)['blocks'][0]['groups'][0]
        picture=importer.textures[group['texture']]
        self.assertEqual(picture.size,(32,32))
        self.assertEqual(picture.getpixel((8,8)),(0,255,0,255))
        self.assertEqual(picture.getpixel((0,0)),(0,255,0,255))
        self.assertEqual(picture.getpixel((31,31)),(0,255,0,255))
        self.assertEqual(group['uv'],[[8.5/32,8.5/32],[23.5/32,8.5/32],[8.5/32,23.5/32],[23.5/32,23.5/32],[8.5/32,23.5/32],[23.5/32,8.5/32]])

    def test_compass_artwork_is_decoded_with_each_shared_image_own_palette(self):
        import tempfile
        from pathlib import Path
        from PIL import Image
        def tim(bits,words,height,fill):
            colors=1<<bits
            palette=struct.pack(f'<I4H{colors}H',12+2*colors,0,0,colors,1,0,*[0x8000|index for index in range(1,colors)])
            return struct.pack('<2I',16,8|(1 if bits==8 else 0))+palette+struct.pack(f'<I4H{words*height}H',12+2*words*height,0,0,words,height,*[fill]*(words*height))
        # Dial pixels use palette 3, letters 2, the unrelated second image 0 and the shadow 1.
        images=[tim(8,32,64,0x0303),tim(4,8,8,0),tim(4,4,64,0x2222),tim(4,8,32,0x1111)]
        offsets=[4+4*len(images)];[offsets.append(offsets[-1]+len(image)) for image in images[:-1]]
        common=struct.pack(f'<{1+len(images)}I',len(images),*offsets)+b''.join(images)
        class Disc:
            dirs=[0]*5
            def file(self,index):return common
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.disc=Disc()
        with tempfile.TemporaryDirectory() as folder:
            compass=importer.export_compass(Path(folder))
            sizes={};pixels={}
            for name in ('dial','letters','pointer','shadow'):
                with Image.open(Path(folder)/(compass[name]+'.png')) as picture:sizes[name]=picture.size;pixels[name]=picture.getpixel((picture.width-1,picture.height-1))
            dial,letter=pixels['dial'],pixels['letters']
        self.assertEqual(sizes,dict(dial=(64,64),letters=(16,40),pointer=(16,24),shadow=(32,32)))
        self.assertEqual((dial,letter),((24,0,0,255),(16,0,0,255)))
        # 80074108: GTE offset (266,166), H=128, the plane 0x80+0x1000 from the eye; 80073988 turns 0x40 a tick.
        self.assertEqual((compass['center'],compass['projection'],compass['distance'],compass['turn_step'],compass['startup_ticks']),([266,166],128,0x1080,0x40/4096,4))
        self.assertEqual((compass['dial_radius'],compass['letter_radius'],compass['letter_size'],compass['pointer_half_width'],compass['pointer_length'],compass['shadow_radius']),(1024,1280,[16,10],256,768,1536))
        importer.disc.file=lambda index:common[:offsets[2]]+struct.pack('<2I',16,0)+common[offsets[2]+8:]
        with tempfile.TemporaryDirectory() as folder:
            with self.assertRaisesRegex(ValueError,'Invalid shared compass TIM'):importer.export_compass(Path(folder))

    def test_sprite_page_tables_follow_the_actors_that_select_a_bank(self):
        def program(*entries):
            edges=[dict(commands=[dict(type='actor.sprite',args=dict(actor='4',asset=2)),dict(type='actor.sprite',args=dict(actor='5',asset=0))])]
            return dict(catalog=[dict(nodes={'a':dict(transitions=edges)})],source=dict(sprite_pages=list(entries)))
        table={'1':[320,256]}
        self.assertEqual(FieldAssetImporter.page_tables(program(dict(actor=4,pages=table),dict(actor=4,pages=table))),{2:table})
        with self.assertRaisesRegex(ValueError,'differently'):FieldAssetImporter.page_tables(program(dict(actor=4,pages=table),dict(actor=4,pages={'1':[384,256]})))
        with self.assertRaisesRegex(ValueError,'variables'):FieldAssetImporter.page_tables(program(dict(actor=5,pages=None)))

    def test_strip_source_runs_on_across_texture_pages(self):
        # da in fields 187/283/285 scrolls 128 words from x=704: words 704..767 then 768..831, one picture.
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.textures={}
        importer.texture_words=np.zeros((512,1024),dtype=np.uint16)
        importer.texture_words[0,767]=0x1000;importer.texture_words[0,768]=0x0002   # 4-bit index 1 then index 2
        importer.texture_words[480,0:16]=[0,31,31<<5]+[0]*13                          # palette row 480: red, green
        picture=importer.strip_picture(9|(0<<7),480<<6,704,0,128,2).convert('RGBA')
        self.assertEqual(picture.size,(512,2))
        self.assertEqual(picture.getpixel((63*4+3,0)),(255,0,0,255))
        self.assertEqual(picture.getpixel((64*4,0)),(0,255,0,255))
        self.assertEqual(importer.textures,{})

    def test_copy_footprint_names_every_pixel_its_vram_words_feed(self):
        # Overlapping e1 copies (fields 525, 573) are drawn as the whole footprint of each rectangle, in order.
        importer=FieldAssetImporter.__new__(FieldAssetImporter)
        def footprint(texture,rectangle):
            x,y,width,height=rectangle;columns,rows=importer.texel_words(texture)
            return (columns>=x)&(columns<x+width)&(rows>=y)&(rows<y+height)
        # 4-bit page at x=576 (status 9): word 576+n feeds pixels 4n..4n+3.
        mask=footprint('texture-0009-7b80-0-0-64-32',(577,10,2,3))
        self.assertEqual(mask.shape,(32,64))
        self.assertEqual(sorted({int(column) for column in np.nonzero(mask)[1]}),list(range(4,12)))
        self.assertEqual(sorted({int(row) for row in np.nonzero(mask)[0]}),[10,11,12])
        # 8-bit atlas tile from u=4: word 578 feeds u 4..5, the tile edge, so it also feeds the 8-pixel padding.
        importer.texture_layouts={'texture-0089-7b80-atlas-x':(40,40,[(4,0,8,4,0,0)])}
        mask=footprint('texture-0089-7b80-atlas-x',(578,0,1,1))
        rows,columns=np.nonzero(mask)
        self.assertEqual((int(rows.min()),int(rows.max())),(0,8))
        self.assertEqual((int(columns.min()),int(columns.max())),(0,9))

    def test_padded_regions_keep_large_models_batched_below_surface_limit(self):
        count=300;raw=bytearray(0xa0+count*16)
        struct.pack_into('<I',raw,0,1)
        struct.pack_into('<4H4I',raw,0x10,0,3,count,1,0x50,0x50,0x70,0x70+4+count*8)
        for index,point in enumerate([(0,0,0),(64,0,0),(0,0,64)]):struct.pack_into('<3h',raw,0x50+index*8,*point)
        struct.pack_into('<BBH',raw,0x70,0,0,count)
        commands=0x70+4+count*8;struct.pack_into('<I',raw,commands,0xc4000100);commands+=4
        for index in range(count):
            struct.pack_into('<4H',raw,0x74+index*8,0,1,2,0)
            u,v=index%256,index//256
            struct.pack_into('<I4B',raw,commands+index*8,0x24000000|u|(v<<8),u,v,u,v)
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.textures={};importer.texture_words=np.full((512,1024),31,dtype=np.uint16)
        groups=importer.model(raw)['blocks'][0]['groups']
        self.assertEqual(len(groups),1)
        self.assertEqual(len(groups[0]['vertices']),count*3)
        self.assertEqual(len(set(map(tuple,groups[0]['uv']))),count)
        self.assertEqual(set(importer.textures),{groups[0]['texture']})

    def test_cropped_page_preserves_nibble_origin_at_the_vram_edge(self):
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.textures={};importer.texture_words=np.zeros((512,1024),dtype=np.uint16)
        importer.texture_words[52,960]=0x2100;importer.texture_words[498,129:131]=[31,31<<5]
        key=importer.texture(15,(498<<6)|8,(2,52,2,1));image=importer.textures[key].convert('RGBA')
        self.assertEqual(image.size,(2,1));self.assertEqual([image.getpixel((x,0)) for x in range(image.width)],[(255,0,0,255),(0,255,0,255)])
        self.assertEqual(importer.texture(15,(498<<6)|8,(2,52,2,1)),key)
        for rect in ((-1,0,1,1),(0,0,0,1),(255,0,2,1)):
            with self.assertRaisesRegex(ValueError,'texture rectangle'):importer.texture(15,0,rect)

    def test_standalone_model_part_keeps_block_relative_geometry(self):
        raw=bytearray(0x90)
        struct.pack_into('<4H4I',raw,0,0,3,1,1,0x38,0x38,0x58,0x70)
        for index,point in enumerate([(0,0,0),(64,0,0),(0,0,64)]):struct.pack_into('<3h',raw,0x38+index*8,*point)
        struct.pack_into('<BBH4H',raw,0x58,0,0,1,0,1,2,0)
        struct.pack_into('<I',raw,0x70,0x20ffffff)
        model=FieldAssetImporter.__new__(FieldAssetImporter).model(raw,single_part=True)
        vertices=model['blocks'][0]['groups'][0]['vertices']
        self.assertEqual(vertices,[[0,0,0],[1,0,0],[0,0,1]])

    def test_shared_palette_uploads_use_the_retail_transfer_size(self):
        # 800adc44: image 4's palette is stored 16x16 but transferred 16x1 to (256,244). The letter palette
        # image 2 put on row 245 before it, and the rows below, must survive.
        from unittest.mock import Mock
        def tim(rows,first):
            palette=struct.pack(f'<I4H{16*rows}H',12+32*rows,0,0,16,rows,*[first+index for index in range(16*rows)])
            return struct.pack('<2I',16,8)+palette+struct.pack('<I4HH',14,0,0,1,1,0x7777)
        images=[tim(1,0x100*(index+1)) for index in range(8)];images[4]=tim(16,0x4000)
        offsets=[36];[offsets.append(offsets[-1]+len(image)) for image in images[:-1]]
        common=struct.pack('<9I',8,*offsets)+b''.join(images)
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.field=19;importer.vram=[0]*(1024*512)
        importer.disc=Mock();importer.disc.dirs=[0]*5;importer.disc.file.side_effect=[common,bytes(28)]
        importer.load_textures()
        words=importer.texture_words
        self.assertEqual(words[244,256:272].tolist(),[0x4000+index for index in range(16)])
        self.assertEqual(words[245,256:272].tolist(),[0x300+index for index in range(16)])
        self.assertEqual((words[242,256],words[243,256],words[246,256],words[247,256],words[251,0]),(0x400,0x200,0x800,0x600,0x100))
        self.assertFalse(words[248:260,256:272].any())
        self.assertEqual([int(words[y,x]) for x,y in ((672,448),(640,480),(668,448),(640,448),(640,496),(960,320),(664,448),(648,448))],[0x7777]*8)

    def test_narrow_texture_strip_uses_chunk_height_instead_of_nominal_sector_rows(self):
        from unittest.mock import Mock
        common=bytearray(58);struct.pack_into('<I8I',common,0,8,*([36]*8))
        struct.pack_into('<2I',common,36,16,0);struct.pack_into('<I4H',common,44,14,0,0,1,1)
        data=bytearray(4096)
        struct.pack_into('<H2x6H',data,0,0x1200,320,0,469,104,1,1024)
        struct.pack_into('<H',data,18,1);struct.pack_into('<H',data,28,24)
        struct.pack_into('<24H',data,2048,*range(1,25))
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.field=19;importer.vram=[0]*(1024*512)
        importer.disc=Mock();importer.disc.dirs=[0]*5;importer.disc.file.side_effect=[bytes(common),bytes(data)]
        importer.load_textures()
        self.assertEqual(list(importer.texture_words[104:128,789]),list(range(1,25)))
        struct.pack_into('<H',data,28,513)
        importer.disc.file.side_effect=[bytes(common),bytes(data)]
        with self.assertRaisesRegex(ValueError,'VRAM bounds'):importer.load_textures()

    def test_mesh_blending_does_not_merge_transparent_and_opaque_primitives(self):
        for page,blend,opacity,gain in [(0,'mix',0.5,1.0),(0x20,'add',1.0,1.0),(0x40,'subtract',1.0,1.0),(0x60,'add',1.0,0.25)]:
            data=bytearray(0xa0)
            struct.pack_into('<I',data,0,1)
            struct.pack_into('<4H4I',data,0x10,0,3,2,1,0x50,0,0x70,0x90)
            for index,point in enumerate([(0,0,0),(64,0,0),(0,0,64)]):struct.pack_into('<3h',data,0x50+index*8,*point)
            struct.pack_into('<BBH8H',data,0x70,0,0,2,0,1,2,0,0,1,2,0)
            struct.pack_into('<3I',data,0x90,0xc4000000|page,0x20ffffff,0x22ffffff)
            groups=FieldAssetImporter.__new__(FieldAssetImporter).model(data)['blocks'][0]['groups']
            self.assertEqual(len(groups),2)
            self.assertEqual(groups[0]['blend'],'opaque')
            self.assertEqual((groups[1]['blend'],groups[1]['opacity']),(blend,opacity))
            self.assertEqual(groups[1]['colors'][0],[gain,gain,gain,1])

    def test_thin_rails_keep_single_faces_and_cull_coplanar_back_faces(self):
        data=bytearray(0xd0)
        struct.pack_into('<I',data,0,1)
        struct.pack_into('<4H4I',data,0x10,0,4,3,1,0x50,0x50,0x80,0xb0)
        for i,point in enumerate([(0,0,0),(64,0,0),(0,64,0),(64,64,0)]):struct.pack_into('<3h',data,0x50+i*8,*point)
        struct.pack_into('<BBH12H',data,0x80,0,0,3,0,1,2,0,0,2,1,0,1,3,2,0)
        struct.pack_into('<3I',data,0xb0,0x20ffffff,0x200000ff,0x20ffffff)
        importer=FieldAssetImporter.__new__(FieldAssetImporter)
        original=importer.model(data)['blocks'][0]['groups'][0]
        groups=importer.model(data,double_sided=True)['blocks'][0]['groups']
        self.assertEqual({g['cull']:len(g['vertices']) for g in groups},{'none':3,'front':6})
        for key in ('vertices','normals','uv','colors'):
            self.assertCountEqual([tuple(v) for g in groups for v in g[key]],[tuple(v) for v in original[key]])

    def test_flat_and_authored_smooth_normals_survive_model_conversion(self):
        data=bytearray(0xc0)
        struct.pack_into('<I',data,0,1)
        struct.pack_into('<4H4I',data,0x10,0,3,1,1,0x50,0x50,0x88,0xa0)
        for i,point in enumerate([(0,0,0),(64,0,0),(0,0,64)]):struct.pack_into('<3h',data,0x50+i*8,*point)
        struct.pack_into('<BBH4H',data,0x88,0,0,1,0,1,2,0)
        struct.pack_into('<I',data,0xa0,0x20ffffff)
        group=FieldAssetImporter.__new__(FieldAssetImporter).model(data)['blocks'][0]['groups'][0]
        np.testing.assert_allclose(group['normals'],[[0,-1,0]]*3)
        struct.pack_into('<H',data,0x10,0x10)
        struct.pack_into('<I',data,0x1c,0x68)
        for i in range(3):struct.pack_into('<3h',data,0x68+i*8,0,-4096,0)
        group=FieldAssetImporter.__new__(FieldAssetImporter).model(data)['blocks'][0]['groups'][0]
        np.testing.assert_allclose(group['normals'],[[0,1,0]]*3)

    def test_environment_mesh_reads_one_command_word_per_triangle_and_keeps_raw_normals(self):
        # Kernel mesh type 0x10: two triangles, each one ignored command word,
        # then a flat type-0 triangle proving the streams stayed aligned.
        data=bytearray(0x100)
        struct.pack_into('<I',data,0,1)
        struct.pack_into('<4H4I',data,0x10,0x10,4,3,2,0x50,0x70,0x90,0xc0)
        for i,point in enumerate([(0,0,0),(64,0,0),(0,0,64),(64,0,64)]):struct.pack_into('<3h',data,0x50+i*8,*point)
        for i,normal in enumerate([(0,-4096,0),(2048,-2048,0),(0,-3072,1024),(0,0,0)]):struct.pack_into('<3h',data,0x70+i*8,*normal)
        struct.pack_into('<BBH8H',data,0x90,0x10,0x77,2,0,1,2,0x5555,3,2,1,0)
        struct.pack_into('<BBH4H',data,0xa4,0,0x77,1,0,1,2,0)
        struct.pack_into('<3I',data,0xc0,0x24b4b4b4,0x12345678,0x20ff0000)
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.textures={}
        importer.texture_words=np.zeros((512,1024),dtype=np.uint16)
        importer.texture_words[480,0:256]=31
        importer.texture_words[480,7]=31<<10
        importer.texture_words[64,640+32]=7
        raw=importer.model(data,full_texture_pages=True)['blocks'][0]['groups']
        self.assertEqual([('environment' in group,len(group['vertices'])) for group in raw],[(True,6),(False,3)])
        self.assertEqual(raw[1]['colors'][0],[0,0,1,1])
        group=raw[0]
        self.assertEqual((group['texture'],group['blend'],group['opacity']),('texture-008a-7800-0-0-128-128','opaque',1.0))
        self.assertEqual(importer.textures[group['texture']].size,(128,128))
        self.assertEqual(importer.textures[group['texture']].convert('RGBA').getpixel((64,64)),(0,0,255,255))
        self.assertEqual(importer.textures[group['texture']].convert('RGBA').getpixel((65,64)),(255,0,0,255))
        self.assertEqual(group['vertices'],[[0,0,0],[1,0,0],[0,0,1],[1,0,1],[0,0,1],[1,0,0]])
        self.assertEqual(group['environment']['normals'],[[0,1,0],[.5,.5,0],[0,.75,.25],[0,0,0],[0,.75,.25],[.5,.5,0]])
        self.assertEqual(group['environment']['texels'],[128,128])
        np.testing.assert_allclose(group['normals'][1],[2**-.5,2**-.5,0])
        np.testing.assert_allclose(group['normals'][3],[0,-1,0])
        self.assertEqual(group['uv'],[[64.5/128,64.5/128]]*6)
        self.assertEqual(group['colors'],[[1,1,1,1]]*6)
        packed=importer.model(data)['blocks'][0]['groups'][0]
        width,height=importer.textures[packed['texture']].size
        self.assertEqual((packed['environment']['origin'],packed['environment']['size']),([8/width,8/height],[128/width,128/height]))
        self.assertEqual(packed['uv'][0],[(8+64.5)/width,(8+64.5)/height])
        relocated=importer.model(data,full_texture_pages=True,texture_origin=(960,256))['blocks'][0]['groups'][0]
        self.assertEqual(relocated['texture'],'texture-009f-7800-0-0-128-128')
        data[0x90]=0x11
        with self.assertRaisesRegex(ValueError,'mesh type 0x11'):importer.model(data)

    def test_degenerate_flat_face_still_exports_json_normals(self):
        data=bytearray(0xa0)
        struct.pack_into('<I',data,0,1)
        struct.pack_into('<4H4I',data,0x10,0,3,1,1,0x50,0x50,0x70,0x90)
        struct.pack_into('<BBH4H',data,0x70,0,0,1,0,1,2,0)
        struct.pack_into('<I',data,0x90,0x20ffffff)
        converted=FieldAssetImporter.__new__(FieldAssetImporter).model(data)
        self.assertEqual(len(json.loads(json.dumps(converted))['blocks'][0]['groups'][0]['normals']),3)

    def test_indexed_palette_coordinates_and_transparent_black(self):
        importer = object.__new__(FieldAssetImporter)
        importer.textures = {}
        importer.texture_words = np.zeros((512, 1024), dtype=np.uint16)
        importer.texture_words[0, 64] = 0x0001
        # CLUT X is measured in sixteen-word units, independently of texture X.
        importer.texture_words[10, 33] = 0x001f
        key = importer.texture(1, (10 << 6) | 2)
        image = importer.textures[key].convert('RGBA')
        self.assertEqual(image.getpixel((0, 0)), (255, 0, 0, 255))
        self.assertEqual(image.getpixel((1, 0)), (0, 0, 0, 0))

    def test_texel_words_map_page_and_padded_atlas_pixels_to_vram(self):
        # Overlapping e1 rectangles are drawn by the words each texel reads.
        importer=object.__new__(FieldAssetImporter);importer.textures={}
        importer.texture_words=np.zeros((512,1024),dtype=np.uint16)
        columns,rows=importer.texel_words('texture-0001-0000-4-2-8-3')
        # 4-bit page 1 (x 64): four texels share a word.
        self.assertEqual(columns.tolist(),[[65,65,65,65,66,66,66,66]]*3);self.assertEqual(rows[:,0].tolist(),[2,3,4])
        key=importer.texture(0x105,0,layout=(40,40,[(2,0,4,4,0,0)]))
        columns,rows=importer.texel_words(key)
        # 16-bit page (320,0): tile texels 8..11 read words 322..325; the edge copy clamps.
        self.assertEqual(columns[8,:14].tolist(),[322]*9+[323,324,325,325,325])
        self.assertEqual(rows[:14,8].tolist(),[0]*9+[1,2,3,3,3])

    def test_live_composed_pictures_decode_like_installed_textures(self):
        # The runtime composer decodes each pixel from the word and texel its map names; with random
        # words that must match the installed decode of 4-bit, 8-bit atlas and 16-bit atlas pictures.
        importer=object.__new__(FieldAssetImporter);importer.textures={}
        importer.texture_words=np.random.default_rng(7).integers(0,1<<16,(512,1024),dtype=np.uint16)
        importer.texture_words[3,40:44]=0
        keys=['texture-0001-00c2-4-2-24-9',importer.texture(0x88,(491<<6)|0,layout=(64,48,[(5,1,9,7,0,0),(30,40,12,6,30,20)])),importer.texture(0x115,0,layout=(40,40,[(2,0,4,4,0,0)]))]
        importer.texture(1,0xc2,(4,2,24,9))
        for key in keys:
            _,status,clut,*_=key.split('-');status=int(status,16);clut=int(clut,16)
            columns,rows,subs=importer.texel_sources(key);source=np.where(columns>=0,((rows*1024+columns)<<2)|np.maximum(subs,0),-1)
            pixels=FieldAssetImporter.compose_picture(importer.texture_words,source,(status>>7)&3,((clut&63)*16,clut>>6))
            self.assertTrue(np.array_equal(pixels,np.asarray(importer.textures[key].convert('RGBA'))),key)
        # The mode-5 rectangle (320,255,320,255): only a picture reading unwritten words there waits on the old frame.
        importer.texture_words[255:512,320:704]=0
        # A picture with any installed word keeps its words: only a blank picture waits on the old frame.
        partly=importer.texture(0x115,0,(0,250,8,6));importer.texture_words[511,327]=1
        found=importer.old_frame_pictures();self.assertIn(keys[2],found);self.assertNotIn(partly,found);self.assertNotIn(keys[0],found);self.assertNotIn(keys[1],found)
        self.assertTrue(importer.reads(keys[1],[(600,0,1,1),(0,491,8,1)]))
        self.assertFalse(importer.reads(keys[1],[(0,490,256,1)]))

    def test_tim_upload_replaces_pixels_and_its_palette_row(self):
        # fe 77 / US80070340: pixels go to the instruction's (x,y); the palette
        # goes to (0,0xe8+row), or stays at the TIM's rectangle for row 0xff.
        palette=struct.pack('<I4H',12+2*16,32,490,16,1)+struct.pack('<16H',*range(1,17))
        pixels=struct.pack('<I4H',12+2*2*2,640,0,2,2)+struct.pack('<4H',0x3210,0x7654,0xba98,0xfedc)
        class Disc:
            dirs={4:100}
            def file(self,index):
                return {100+0x7fb+12-2:struct.pack('<2I',16,8)+palette+pixels,100+0x7fb+13-2:struct.pack('<2I',16,2)+pixels,100+0x7fb+14-2:struct.pack('<2I',17,2)+pixels,100+0x7fb+15-2:struct.pack('<2I',16,2)+pixels[:-2]}[index]
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.disc=Disc();importer.textures={}
        importer.texture_words=np.zeros((512,1024),dtype=np.uint16)
        self.assertEqual(importer.upload_tim(12,320,256,0xff),((320,256,2,2),(32,490,16,1)))
        self.assertEqual(importer.texture_words[256:258,320:322].tolist(),[[0x3210,0x7654],[0xba98,0xfedc]])
        self.assertEqual(importer.texture_words[490,32:48].tolist(),list(range(1,17)))
        self.assertEqual(int(importer.texture_words.astype(bool).sum()),20)
        self.assertEqual(importer.upload_tim(12,704,0,1),((704,0,2,2),(0,233,16,1)))
        self.assertEqual(importer.texture_words[233,:16].tolist(),list(range(1,17)))
        self.assertEqual(importer.upload_tim(13,1022,510,0),((1022,510,2,2),))
        image=importer.textures[importer.texture(5|0x10,(490<<6)|2,(0,0,8,2))].convert('RGBA')
        self.assertEqual([image.getpixel((x,0)) for x in range(4)],[(8,0,0,255),(16,0,0,255),(24,0,0,255),(32,0,0,255)])
        for file,position,message in ((14,(0,0),'not a TIM'),(15,(0,0),'Invalid field texture upload bounds'),(13,(1023,0),'Invalid field texture upload bounds')):
            with self.assertRaisesRegex(ValueError,message):importer.upload_tim(file,*position,0)

    def test_screen_picture_is_a_whole_opaque_16_bit_frame(self):
        # US800a5774 sets bit 15 of every word of (704,256,320,224), so word
        # zero is drawn black, not skipped.
        words=np.zeros((224,320),dtype='<u2');words[0,:3]=(0x7fff,0x001f,0x7c00|(1<<5));words[223,319]=0x8001
        frame=struct.pack('<2I',16,2)+struct.pack('<I4H',12+2*320*224,640,0,320,224)+words.tobytes()
        short=struct.pack('<2I',16,2)+struct.pack('<I4H',12+2*320*16,640,0,320,16)+words[:16].tobytes()
        class Disc:
            dirs={4:100}
            def file(self,index):return {100+0x7fb+69-2:frame,100+0x7fb+70-2:short,100+0x7fb+71-2:struct.pack('<2I',16,9)+frame[8:]}[index]
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.disc=Disc()
        image=importer.screen_picture(69)
        self.assertEqual((image.mode,image.size),('RGB',(320,224)))
        self.assertEqual([image.getpixel((x,0)) for x in range(4)],[(255,255,255),(255,0,0),(0,8,255),(0,0,0)])
        self.assertEqual(image.getpixel((319,223)),(8,0,0))
        for file,message in ((70,'does not fill the 320x224 picture'),(71,'not a 16-bit TIM')):
            with self.assertRaisesRegex(ValueError,message):importer.screen_picture(file)

    def test_palette_scale_equals_the_decoded_pixel_function(self):
        # fe dd / US80026f44. The runtime rescales decoded pixels; that must
        # equal decoding the texture again from the scaled palette row.
        self.assertEqual(FieldAssetImporter.scale_palette([0,0x7fff,0x8000,0x0421,0x8421,0x7c1f,0x03e0],16).tolist(),[0,0x3def,0x8001,1,0x8001,0x3c0f,0x01e0])
        self.assertEqual(FieldAssetImporter.scale_palette([0x7fff,0x8000,0x0421],0).tolist(),[1,0x8001,1])
        self.assertEqual(FieldAssetImporter.scale_palette([0x7fff,0x1234],33).tolist(),[0x7fff,0x1234])
        self.assertEqual(FieldAssetImporter.scale_palette([0x7fff,0x8000,0],32).tolist(),[0x7fff,0x8001,0])
        random=np.random.default_rng(7)
        importer=FieldAssetImporter.__new__(FieldAssetImporter);importer.textures={}
        importer.texture_words=random.integers(0,0x10000,(512,1024),dtype=np.uint16)
        importer.texture_words[490,:8]=[0,0x8000,0x0001,0x7fff,0xffff,0x0400,0x0020,0x8020]
        original=np.asarray(importer.textures[importer.texture(5|(1<<7)|0x10,490<<6,(0,0,256,64))].convert('RGBA')).copy()
        words=importer.texture_words[490,:256].copy();channels=np.arange(32)
        for first,second in ((0,None),(1,None),(13,None),(31,None),(32,None),(20,7),(0,32),(32,32)):
            lookup=channels*first>>5;scaled=FieldAssetImporter.scale_palette(words,first)
            if second is not None:lookup=lookup*second>>5;scaled=FieldAssetImporter.scale_palette(scaled,second)
            importer.textures={};importer.texture_words[490,:256]=scaled
            expected=np.asarray(importer.textures[importer.texture(5|(1<<7)|0x10,490<<6,(0,0,256,64))].convert('RGBA'))
            # Mirror of XenoPaletteFades.Redraw.
            table=np.array([lookup[(value*31+127)//255]*255//31 for value in range(256)],dtype=np.uint8)
            drawn=original.copy();opaque=original[:,:,3]!=0
            drawn[:,:,:3]=np.where(opaque[:,:,None],table[original[:,:,:3]],original[:,:,:3])
            drawn[:,:,0]=np.where(opaque&(drawn[:,:,:3].max(axis=2)==0),8,drawn[:,:,0])
            self.assertTrue(np.array_equal(drawn,expected),(first,second))

    def test_walkmesh_preserves_authored_neighbours_and_blocked_material(self):
        data = bytearray(128)
        struct.pack_into('<I', data, 0, 1)
        struct.pack_into('<I', data, 4, 14)
        struct.pack_into('<I', data, 20, 100)
        struct.pack_into('<2I', data, 24, 56, 72)
        struct.pack_into('<6h2B', data, 56, 0, 1, 2, -1, 7, -1, 0, 3)
        for i, point in enumerate([(0, 64, 0), (64, 0, 0), (0, 0, 64)]):
            struct.pack_into('<3h', data, 72 + i * 8, *point)
        struct.pack_into('<I', data, 100, 0x800000)
        importer = object.__new__(FieldAssetImporter)
        importer.component = lambda offset: bytes(data)
        layer = importer.walkmesh()[0]
        self.assertEqual(layer['vertices'], [[0, -1, 0], [1, 0, 0], [0, 0, 1]])
        self.assertEqual(layer['triangles'][0]['neighbours'], [-1, 7, -1])
        self.assertFalse(layer['triangles'][0]['walkable'])
        self.assertEqual(layer['triangles'][0]['flags'], 3)
        # 8007c9ec: only layer 0 stops a body at a 0x800000 triangle.
        self.assertTrue(layer['unwalkable_blocks'])
        struct.pack_into('<I', data, 0, 2); struct.pack_into('<I', data, 8, 14); struct.pack_into('<2I', data, 32, 56, 72)
        self.assertEqual([layer['unwalkable_blocks'] for layer in importer.walkmesh()], [True, False])
        struct.pack_into('<I', data, 0, 1)
        struct.pack_into('<I',data,100,0x400038)
        triangle=importer.walkmesh()[0]['triangles'][0]
        self.assertEqual((triangle['blocked_classes'],triangle['jump_blocked_classes'],triangle['jump_uphill']),(1,3,True))
        self.assertNotIn('surface_push',triangle)
        # Retail 800826cc: 0x8000 pushes a grounded body, bits 9..10 pick 4/8/16/32 units per frame
        # (800adfc4) and bits 11..13 one of eight directions starting at 0xc00 (800adfa8).
        struct.pack_into('<I',data,100,0xda00)
        push=importer.walkmesh()[0]['triangles'][0]['surface_push']
        self.assertEqual((push['speed'],push['grounded'],push['airborne']),(8*30/64,True,True))
        self.assertAlmostEqual(push['heading'],0x200*math.tau/4096+math.pi/2)
        struct.pack_into('<I',data,100,0x8600)
        push=importer.walkmesh()[0]['triangles'][0]['surface_push']
        self.assertEqual((push['speed'],push['grounded'],push['airborne']),(32*30/64,True,False))
        self.assertAlmostEqual(push['heading'],0xc00*math.tau/4096+math.pi/2)

    def test_dialogue_header_is_last_index_and_preserves_timing(self):
        # Two messages, whose offsets include both offset and metric tables.
        data = struct.pack('<I2H4x', 1, 12, 19) + bytes([32, 15, 0, 30, 15, 2, 20, 0, 33, 0])
        # First message terminates at byte20; second starts at21.
        data = bytearray(data)
        struct.pack_into('<H', data, 6, 20)
        decoded = messages(bytes(data))
        self.assertEqual(len(decoded), 2)
        self.assertEqual(decoded[0]['text'], 'A')
        self.assertEqual(decoded[0]['auto_close_ticks'], 11)
        self.assertEqual(decoded[0]['tokens'][0], dict(type='pause', offset=1, ticks=15))
        self.assertEqual(decoded[1]['text'], 'B')

    def test_terminal_confirmable_delay_keeps_timeout_and_confirm_clocks(self):
        for operand in range(256):
            data=struct.pack('<IH2B',0,8,24,4)+bytes((32,15,13,operand,15,2,1,0))
            message=messages(data)[0]
            self.assertEqual(message['tokens'][0],dict(type='confirm_window',offset=1,ticks=(operand+2)//2,confirmed_ticks=2,timeout_choice=255))
            self.assertEqual(message['auto_close_ticks'],1)
        with self.assertRaisesRegex(ValueError,'Nonterminal confirmable'):
            messages(struct.pack('<IH2B',0,8,24,4)+bytes((32,15,13,128,33,0)))


class AtomicTextureRunTests(unittest.TestCase):
    @staticmethod
    def program(nodes):
        return dict(catalog=[dict(id='flow',nodes=nodes)])

    def test_consecutive_copies_form_one_script_step(self):
        patch=lambda name,to:dict(transitions=[dict(to=to,commands=[dict(type='textures.patch',args=dict(patch=name))])])
        nodes={'a':patch('05c7','b'),'b':patch('05d5','c'),'c':dict(transitions=[dict(to='d',commands=[dict(type='wait',args=dict(ticks=31))])]),'d':patch('0612','e'),'e':patch('0620','f')}
        runs=FieldAssetImporter.atomic_texture_runs(self.program(nodes))
        self.assertEqual(runs,{'05c7':('05c7','05d5'),'05d5':('05c7','05d5'),'0612':('0612','0620'),'0620':('0612','0620')})

    def test_a_branch_ends_the_step(self):
        nodes={'a':dict(transitions=[dict(to='b',commands=[dict(type='textures.patch',args=dict(patch='1'))]),dict(to='c',when={'path':['x'],'value':1},commands=[])]),
               'b':dict(transitions=[dict(to='c',commands=[dict(type='textures.patch',args=dict(patch='2'))])])}
        runs=FieldAssetImporter.atomic_texture_runs(self.program(nodes))
        self.assertEqual(runs['1'],('1',))


class BoardingFunnelTests(unittest.TestCase):
    def test_field_79_boarding_funnel_admits_the_player_class_only(self):
        # 8007c9b0..8007c9e4: a crossed triangle stops the body when ((flags0 >> 8) & 7) & (material >> 5)
        # is nonzero (mask 800b21cc / flags4 layer bit aside). A party body on foot has flags0 0x400
        # (class 4). Field 79's Yggdrasil hatch (actor 38, opcode cb at 800958c0: inside the polygon with
        # the feet below and the head above the plane) is reached only down the 0x200020 sliver 354/355,
        # which stops class 1 (NPCs) but not the player; the 0xd8 ring around it stops class 2|4.
        import os
        from asset_pipeline.xenogears_disc import XenogearsDisc
        from asset_pipeline.field_events import compile_disc_field
        path=os.environ.get('XENO_DISC1','disc1.bin')
        if not os.path.exists(path):self.skipTest('owned disc not linked')
        with XenogearsDisc(path) as disc:
            layer=FieldAssetImporter(disc,79).walkmesh()[0]
            program=compile_disc_field(disc,79,party=[0,2],reachable_only=True)
        flow=next(flow for flow in program['catalog'] if flow['id']=='field.79.actor.38.script.1')
        condition=next(edge['when'] for node in flow['nodes'].values() for edge in node['transitions'] if edge['when'].get('op')=='inside_polygon')
        triangles=layer['triangles'];player=4
        self.assertEqual([triangles[i]['material'] for i in (354,355,395,396)],[0x200020,0x200020,0xd8,0xd8])
        self.assertEqual([bool(triangles[i]['blocked_classes']&player) for i in (354,355,395,396)],[False,False,True,True])
        self.assertTrue(all(triangles[i]['blocked_classes']&1 for i in (354,355)))
        # Walking from the dock floor (417) over player-passable triangles reaches the sliver.
        seen={417};queue=[417]
        while queue:
            for n in triangles[queue.pop()]['neighbours']:
                if n>=0 and n not in seen and triangles[n]['walkable'] and not triangles[n]['blocked_classes']&player:seen.add(n);queue.append(n)
        self.assertTrue({354,355}<=seen)
        self.assertFalse({395,396}&seen)
        # A point down the sliver lies inside the trigger with its feet below the plane.
        xs=[p[0] for p in condition['value']];zs=[p[1] for p in condition['value']]
        a,b,c=(layer['vertices'][i] for i in triangles[355]['vertices'])
        point=[(a[k]+b[k]+c[k])/3 for k in range(3)]
        self.assertTrue(min(xs)<=point[0]<=max(xs) and min(zs)<=point[2]<=max(zs))
        self.assertLess(point[1],condition['plane_height'])
