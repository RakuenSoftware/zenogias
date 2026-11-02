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
    def install(self,destination):
        """Install native arena/rig resources; event playback is a separate layer."""
        if (self.field,self.battle)!=(2,1):raise ValueError('Only the verified opening battle resources are enabled.')
        import tempfile
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        assets = {}
        with tempfile.TemporaryDirectory(prefix='xeno-battle-') as temporary:
            temporary = Path(temporary)
            document = self.export(temporary)
            for name,filename in list(document['textures'].items()):
                raw = (temporary/filename).read_bytes()
                installed = f'battle-{self.field}-{self.battle}-{filename}'
                (destination/installed).write_bytes(raw)
                key = f'graphics/battle.{self.field}.{self.battle}.{name}'
                assets[key] = dict(file=installed,sha256=hashlib.sha256(raw).hexdigest())
                document['textures'][name] = key
            enemy = self.disc.file(self.disc.dirs[13]+self.configuration[0]*2+1)
            definitions = [('battle-weltall',self.disc.file(self.disc.dirs[41]),self.disc.file(self.disc.dirs[41]+1),(2,))]
            for index,auxiliary in ((0,()),(2,(220,226))):
                control,model = struct.unpack_from('<2I',enemy,8+index*12)
                definitions.append((f'battle-enemy{index}',enemy[model:],enemy[control:],auxiliary))
            for identifier,model,control,auxiliary in definitions:
                extra = {index:self.disc.file(self.disc.dirs[42]+index-2) for index in auxiliary}
                assets.update(RigAssetImporter(self.disc,identifier,model_data=model,animation_data=control,poses_only=True,auxiliary_data=extra).install(destination))
            from .battle_choreography import BattleChoreographyCompiler
            choreography=BattleChoreographyCompiler.from_disc(self.disc)
            raw=(json.dumps(choreography,separators=(',',':'))+'\n').encode()
            filename=f'battle-{self.field}-{self.battle}-choreography.json'
            (destination/filename).write_bytes(raw)
            document['choreography']=f'battle.{self.field}.{self.battle}.choreography'
            assets[document['choreography']]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=choreography['source'])
            from .battle_events import BattleEventCompiler
            events=BattleEventCompiler.from_disc(self.disc,self.field,self.battle)
            raw=(json.dumps(events,separators=(',',':'))+'\n').encode()
            filename=f'battle-{self.field}-{self.battle}-events.json'
            (destination/filename).write_bytes(raw)
            document['events']=f'battle.{self.field}.{self.battle}.events'
            assets[document['events']]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=events['source'])
            document['combatants'] = []
            for slot in (0,3,4,5,6,7):
                position_slot = 0 if slot==0 else self.configuration[24+slot-3]&127
                x,z = struct.unpack_from('<2h',self.config,0x100+position_slot*8+(0 if slot==0 else 4))
                rig = 'battle-weltall' if slot==0 else f'battle-enemy{self.configuration[slot+5]&127}'
                document['combatants'].append(dict(id=slot,rig=rig,position=[x/64,0,z/64]))
                document['objects'].append(dict(id=slot,model=-1,position=[x/64,0,z/64],sprite=True))
            filename = f'battle-{self.field}-{self.battle}.json'
            raw = (json.dumps(document,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(raw)
            assets[f'battle.{self.field}.{self.battle}'] = dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=document['source'])
        return assets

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
        walkmeshes=[]
        vertices_offset,triangles_offset=struct.unpack_from('<2I',self.config,0x50c)
        if vertices_offset or triangles_offset:
            if not 0x514<=vertices_offset<triangles_offset<=len(self.config)-4 or (triangles_offset-vertices_offset)%8:raise ValueError('Invalid battle terrain offsets.')
            vertices=[]
            for offset in range(vertices_offset,triangles_offset,8):
                x,y,z=struct.unpack_from('<3h',self.config,offset)
                vertices.append([x/64,-y/64,z/64])
            count=struct.unpack_from('<I',self.config,triangles_offset)[0]
            if not count or triangles_offset+4+count*14>len(self.config):raise ValueError('Invalid battle terrain triangle count.')
            triangles=[]
            for index in range(count):
                a,b,c,n0,n1,n2,flags,_=struct.unpack_from('<6h2B',self.config,triangles_offset+4+index*14)
                if any(vertex<0 or vertex>=len(vertices) for vertex in (a,b,c)) or any(neighbour<-1 or neighbour>=count for neighbour in (n0,n1,n2)):raise ValueError('Invalid battle terrain connectivity.')
                triangles.append(dict(vertices=[a,b,c],neighbours=[n0,n1,n2],flags=flags,walkable=True))
            walkmeshes.append(dict(vertices=vertices,triangles=triangles))
        document = dict(schema=1,models=models,objects=objects,walkmeshes=walkmeshes,entries=[],textures={},camera=dict(target=[points[0]/64,-points[1]/64,points[2]/64],eye=[points[3]/64,-points[4]/64,points[5]/64]),source=dict(field=self.field,battle=self.battle,arena=self.arena,event=self.configuration[3],model_sha256=hashlib.sha256(self.raw_model).hexdigest(),configuration_sha256=hashlib.sha256(self.raw_config).hexdigest()))
        for name,picture in self.textures.items():
            picture.save(destination/(name+'.png'))
            document['textures'][name] = name+'.png'
        (destination/'arena.json').write_text(json.dumps(document,separators=(',',':'))+'\n')
        return document
