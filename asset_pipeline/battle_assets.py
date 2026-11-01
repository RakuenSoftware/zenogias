"""Convert original battle arenas to native geometry and authored placements.

Model/texture format reference: Noah (MIT). The environment side-table layout
is also checked against the owned US loader at 0x801e7338..0x801e73a8.
"""
import hashlib
import json
from pathlib import Path
import struct
from .rig_assets import RigAssetImporter


class BattleAssetImporter(RigAssetImporter):
    def __init__(self,disc,field=2,battle=1):
        self.disc,self.field,self.battle = disc,field,battle
        bundle = disc.field(field)
        from .xenogears_disc import unpack
        encounters = unpack(bundle[struct.unpack_from('<I',bundle,0x148)[0]:])
        if not 0<=battle<16 or len(encounters)<512:raise ValueError('Invalid battle configuration.')
        self.configuration = encounters[battle*32:(battle+1)*32]
        if not self.configuration[1]&32:raise ValueError('This battle is not a scripted event.')
        self.arena = self.configuration[2]
        self.raw_model = disc.file(disc.dirs[15]+4+self.arena*2)
        self.raw_config = disc.file(disc.dirs[15]+5+self.arena*2)
        self.data1 = self.parts(self.raw_model)
        self.config = self.raw_config[4:]
        if len(self.data1)!=5 or len(self.config)<0x514:raise ValueError('Unsupported battle environment resource layout.')
        self.relocate = False
        self.vram = [0]*(512*1024)
        self.textures = {}

    def export(self,destination):
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        self.load_textures()
        geometry = self.model(self.data1[1])
        scale = struct.unpack_from('<h',self.parts(self.data1[3])[0],8)[0]/4096
        models,objects,variants = [],[],{}
        for offset in range(0,len(self.data1[2]),4):
            model,parent = struct.unpack_from('<2h',self.data1[2],offset)
            if model==-2:break
            if parent!=-1 or not 0<=model<len(geometry['blocks']):raise ValueError('Unsupported battle environment bone hierarchy.')
            x,y,z,mode = struct.unpack_from('<3hH',self.data1[4],offset*2)
            if mode not in (0,1,2,4,5,6,7):raise ValueError('Unknown battle environment presentation mode.')
            variant = (model,mode)
            if variant not in variants:
                variants[variant] = len(models)
                block = json.loads(json.dumps(geometry['blocks'][model]))
                for group in block['groups']:
                    group['billboard'] = {1:'y',2:'full'}.get(mode,'none')
                    group['unshaded'] = True
                    group['vertices'] = [[coordinate*scale for coordinate in vertex] for vertex in group['vertices']]
                models.append(dict(blocks=[block]))
            objects.append(dict(id=100+offset//4,model=variants[variant],position=[x/64,-y/64,z/64],rotation_radians=[0,0,0],sprite=False,depth_mode=mode))
        points = struct.unpack_from('<6h',self.config,0x47c)
        document = dict(schema=1,models=models,objects=objects,walkmeshes=[],entries=[],textures={},camera=dict(target=[points[0]/64,-points[1]/64,points[2]/64],eye=[points[3]/64,-points[4]/64,points[5]/64]),source=dict(field=self.field,battle=self.battle,arena=self.arena,event=self.configuration[3],model_sha256=hashlib.sha256(self.raw_model).hexdigest(),configuration_sha256=hashlib.sha256(self.raw_config).hexdigest()))
        for name,picture in self.textures.items():
            picture.save(destination/(name+'.png'))
            document['textures'][name] = name+'.png'
        (destination/'arena.json').write_text(json.dumps(document,separators=(',',':'))+'\n')
        return document
