"""Synthetic compact battle-model contracts; no original geometry or artwork."""
import struct
import unittest
from asset_pipeline.field_assets import FieldAssetImporter


class Textures:
    def __init__(self):self.requests=[]
    def texture(self,page,palette,region):
        self.requests.append((page,palette,region));return 'fixture'


class TmdAssetsTests(unittest.TestCase):
    def fixture(self):
        data=bytearray(12+28+28+24)
        struct.pack_into('<3I',data,0,0x41,0,1)
        struct.pack_into('<6Ii',data,12,56,3,80,0,28,1,3)
        struct.pack_into('<4B',data,40,7,6,1,0x25)
        struct.pack_into('<2BH2BH2BH4B4H',data,44,2,3,0x7400,6,3,0x9e,2,7,0,128,128,128,0,0,1,2,0)
        for index,point in enumerate(((0,0,0),(64,0,0),(0,64,0))):struct.pack_into('<3h',data,68+index*8,*point)
        return data
    def test_triangle_uses_object_relative_pointers_and_existing_texture_context(self):
        textures=Textures();geometry=FieldAssetImporter.tmd_model(textures,self.fixture(),vertex_scale=1/64)
        group=geometry['blocks'][0]['groups'][0]
        self.assertEqual(group['vertices'],[[0,0,0],[1,0,0],[0,-1,0]])
        self.assertEqual(group['normals'],[[0,0,-1]]*3)
        self.assertEqual(textures.requests,[(0x9e,0x7400,(2,3,5,5))])
        self.assertEqual(group['uv'],[[.1,.1],[.9,.1],[.1,.9]])
        self.assertEqual(group['colors'],[[1,1,1,1]]*3)
        self.assertEqual(geometry['source']['object_scales'],[3])
    def test_unlit_textured_quad_keeps_strip_diagonal_and_all_four_uvs(self):
        data=bytearray(104);struct.pack_into('<3I',data,0,0x41,0,1);struct.pack_into('<6Ii',data,12,60,4,92,0,28,1,0)
        struct.pack_into('<4B',data,40,9,7,1,0x2d)
        struct.pack_into('<2BH2BH2BH2BH4B4H',data,44,2,3,0x7400,6,3,0x9e,2,7,0,6,7,0,128,128,128,0,0,1,2,3)
        for index,point in enumerate(((0,0,0),(64,0,0),(0,64,0),(64,64,0))):struct.pack_into('<3h',data,72+index*8,*point)
        textures=Textures();group=FieldAssetImporter.tmd_model(textures,data,vertex_scale=1/64)['blocks'][0]['groups'][0]
        self.assertEqual(group['vertices'],[[0,0,0],[1,0,0],[0,-1,0],[1,0,0],[1,-1,0],[0,-1,0]])
        self.assertEqual(group['uv'],[[.1,.1],[.9,.1],[.1,.9],[.9,.1],[.9,.9],[.1,.9]])
        self.assertEqual(group['colors'],[[1,1,1,1]]*6)
        self.assertEqual(textures.requests,[(0x9e,0x7400,(2,3,5,5))])
    def test_untextured_gouraud_primitives_keep_each_vertex_colour(self):
        for corners,mode,output_words,input_words in ((3,0x31,6,5),(4,0x39,8,6)):
            vertex_start=44+input_words*4;data=bytearray(vertex_start+corners*8)
            struct.pack_into('<3I',data,0,0x41,0,1);struct.pack_into('<6Ii',data,12,vertex_start-12,corners,len(data)-12,0,28,1,0);struct.pack_into('<4B',data,40,output_words,input_words,1,mode)
            colors=((255,0,0),(0,255,0),(0,0,255),(128,64,32))[:corners]
            for corner,color in enumerate(colors):struct.pack_into('<4B',data,44+corner*4,*color,mode if corner==0 else 0)
            struct.pack_into('<'+str(corners)+'H',data,44+corners*4,*range(corners))
            for corner,point in enumerate(((0,0,0),(64,0,0),(0,64,0),(64,64,0))[:corners]):struct.pack_into('<3h',data,vertex_start+corner*8,*point)
            textures=Textures();group=FieldAssetImporter.tmd_model(textures,data,vertex_scale=1/64)['blocks'][0]['groups'][0];order=(0,1,2,1,3,2) if corners==4 else (0,1,2)
            self.assertEqual(textures.requests,[]);self.assertEqual(group['texture'],'');self.assertEqual(group['colors'],[[channel/255 for channel in colors[corner]]+[1] for corner in order]);self.assertEqual(group['uv'],[[0,0]]*len(order))

    def test_bad_pointers_primitive_layouts_and_indices_reject(self):
        for offset,encoding,value in ((12,'I',0xffffffff),(40,'B',0),(41,'B',5),(42,'B',0),(43,'B',0x20),(60,'H',3)):
            data=self.fixture();struct.pack_into('<'+encoding,data,offset,value)
            with self.subTest(offset=offset):
                with self.assertRaises(ValueError):FieldAssetImporter.tmd_model(Textures(),data,vertex_scale=1/64)
        for cut in (0,11,39,67,91):
            with self.assertRaises(ValueError):FieldAssetImporter.tmd_model(Textures(),self.fixture()[:cut],vertex_scale=1/64)
    def test_abe_and_modulated_colour_use_source_flags(self):
        data=self.fixture();data[43]=0x26
        struct.pack_into('<H',data,50,0xbe)
        data[56:59]=bytes([64,128,192])
        group=FieldAssetImporter.tmd_model(Textures(),data,vertex_scale=1/64)['blocks'][0]['groups'][0]
        self.assertEqual((group['blend'],group['opacity']),('add',1))
        self.assertEqual(group['colors'],[[.5,1,1.5,1]]*3)

if __name__=='__main__':unittest.main()
