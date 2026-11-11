"""Install-time conversion of Gear meshes and bones to native glTF.

Format reference: Noah's MIT mecha loader and model renderer. Original data is
read only from the supplied disc; generated models remain in the installation.
"""
import json
import hashlib
import math
from pathlib import Path
import struct
import tempfile
import numpy as np
from .field_assets import FieldAssetImporter


class RigAssetImporter(FieldAssetImporter):
    # Nominal source bone samples use 30 Hz. A scene can select an effective
    # playback cadence without changing sample values or the renderer's clock.
    ANIMATION_RATE=30
    def install(self,destination):
        destination = Path(destination)
        assets = {}
        with tempfile.TemporaryDirectory(prefix='xeno-rig-') as temporary:
            temporary = Path(temporary)
            self.export(temporary)
            document = json.loads(json.dumps(self.native))
            binary = bytearray(self.binary)
            for image in document['images']:
                filename = image.pop('uri')
                raw = (temporary/filename).read_bytes()
                binary.extend(bytes((-len(binary))%4))
                image['bufferView'] = len(document['bufferViews'])
                image['mimeType'] = 'image/png'
                document['bufferViews'].append(dict(buffer=0,byteOffset=len(binary),byteLength=len(raw)))
                binary.extend(raw)
                installed = f'rig-{self.resource}-{filename}'
                (destination/installed).write_bytes(raw)
                assets[f'graphics/rig.{self.resource}.{Path(filename).stem}'] = dict(file=installed,sha256=hashlib.sha256(raw).hexdigest())
            document['buffers'] = [dict(byteLength=len(binary))]
            encoded = json.dumps(document,separators=(',',':')).encode()
            encoded += b' '*((-len(encoded))%4)
            binary.extend(bytes((-len(binary))%4))
            glb = struct.pack('<5I',0x46546c67,2,28+len(encoded)+len(binary),len(encoded),0x4e4f534a)+encoded+struct.pack('<2I',len(binary),0x004e4942)+binary
            filename = f'rig-{self.resource}.glb'
            (destination/filename).write_bytes(glb)
            assets[f'rig.{self.resource}'] = dict(file=filename,sha256=hashlib.sha256(glb).hexdigest())
            definition = json.loads((temporary/'rig.json').read_text())
            definition['materials'] = {f'rig_texture_{name.replace("-","_")}':f'graphics/rig.{self.resource}.{name}' for name in self.textures}
            filename = f'rig-{self.resource}.json'
            raw = (json.dumps(definition,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(raw)
            assets[f'rig.{self.resource}.definition'] = dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
        return assets

    @staticmethod
    def parts(data):
        count = struct.unpack_from('<I',data)[0]
        if not 0<count<256:raise ValueError('Invalid Gear resource container.')
        offsets = list(struct.unpack_from(f'<{count}I',data,4))
        if any(offset and not 4+count*4<=offset<=len(data) for offset in offsets):raise ValueError('Invalid Gear resource offsets.')
        nonnull = [offset for offset in offsets if offset]
        if nonnull!=sorted(nonnull):raise ValueError('Invalid Gear resource offsets.')
        # Battle tables contain null animation slots. Repeated offsets retain
        # the empty slot preceding the next resource, as in field pose tables.
        return [data[offset:next((end for end in offsets[index+1:] if end),len(data))] if offset else b'' for index,offset in enumerate(offsets)]

    def __init__(self,disc,resource,*,model_data=None,animation_data=None,poses_only=False,auxiliary_data=None,animation_ids=None,animation_rate=30,presentation_rate=30,model_yaw=math.pi):
        self.disc,self.resource = disc,resource
        self.model_yaw = model_yaw
        if animation_rate not in (15,30):raise ValueError('Unsupported imported Gear playback cadence.')
        self.ANIMATION_RATE=animation_rate
        if presentation_rate not in (30,60):raise ValueError('Unsupported native presentation clock.')
        self.PRESENTATION_RATE=presentation_rate
        if (model_data is None)!=(animation_data is None):raise ValueError('Both native rig source resources are required.')
        self.data1 = self.parts(disc.file(disc.dirs[4]+0x6bb+resource*2-2) if model_data is None else model_data)
        self.data2 = self.parts(disc.file(disc.dirs[4]+0x6ba+resource*2-2) if animation_data is None else animation_data)
        self.poses_only = poses_only
        self.animation_ids = tuple(animation_ids) if animation_ids is not None else ((0,2) if resource==29 else (0,2,3))
        # The default set is a convenience, not a source request: rigs 51 and 68 carry only animations 0..2,
        # so a default the rig lacks is left out. Requested animations stay strict.
        self.optional_animation_ids = frozenset() if animation_ids is not None else frozenset(self.animation_ids)-{0}
        if any(not isinstance(identifier,int) or identifier<0 for identifier in self.animation_ids):raise ValueError('Invalid requested field Gear animation.')
        if poses_only and animation_ids is not None:raise ValueError('Field animation selection cannot be applied to pose-only battle rigs.')
        self.auxiliary_data = auxiliary_data or {}
        config = self.parts(self.data1[3])[0]
        self.default_pose = config[10]&127
        self.default_pose_dynamic = bool(config[10]&128)
        self.scale = struct.unpack_from('<h',config,8)[0]/4096
        self.relocate = not bool(struct.unpack_from('<H',config,12)[0]&4)
        self.vram = [0]*(512*1024)
        self.textures = {}
        self.native = dict(asset=dict(version='2.0'),scene=0,scenes=[dict(nodes=[0])],nodes=[],meshes=[],materials=[],textures=[],images=[],samplers=[dict(magFilter=9728,minFilter=9987,wrapS=33071,wrapT=33071)],buffers=[],bufferViews=[],accessors=[])
        self.binary = bytearray()

    def load_textures(self, data=None):
        data = self.data1[0] if data is None else data
        if len(data)>=2 and struct.unpack_from('<H',data)[0] in (0x1200,0x1201):
            return super().load_textures(data)
        count = struct.unpack_from('<I',data)[0]
        first=struct.unpack_from('<I',data,4)[0] if count and len(data)>=8 else len(data)
        tims=first+8<=len(data) and struct.unpack_from('<I',data,first)[0]==16
        if tims:
            if self.relocate:raise ValueError('TIM archives require their authored VRAM coordinates.')
            for blob in self.parts(data):
                magic,flags=struct.unpack_from('<2I',blob)
                if magic!=16 or flags&~15:raise ValueError('Invalid TIM texture upload.')
                offset=8
                for block in range(2 if flags&8 else 1):
                    size,x,y,width,height=struct.unpack_from('<I4H',blob,offset)
                    if size!=12+width*height*2 or offset+size>len(blob) or x+width>1024 or y+height>512:raise ValueError('TIM texture upload exceeds its bounds.')
                    for row in range(height):self.vram[(y+row)*1024+x:(y+row)*1024+x+width]=struct.unpack_from(f'<{width}H',blob,offset+12+row*width*2)
                    offset+=size
        else:
            offset = 4+count*4
            for _ in range(count):
                kind,x,y,dx,dy,width,height = struct.unpack_from('<I6H',data,offset)
                if kind not in (0x1100,0x1101):raise ValueError('Invalid Gear texture upload.')
                if self.relocate:x,y = (576,256) if kind==0x1100 else (0,252)
                x,y = x+dx,y+dy
                if x+width>1024 or y+height>512:raise ValueError('Gear texture upload exceeds its atlas.')
                for row in range(height):self.vram[(y+row)*1024+x:(y+row)*1024+x+width] = struct.unpack_from(f'<{width}H',data,offset+16+row*width*2)
                offset += 16+width*height*2
        self.texture_words = np.asarray(self.vram,dtype=np.uint16).reshape(512,1024)

    def texture(self,status,clut,rect=None,*,layout=None):
        if self.relocate:status,clut = (status&~31)|25,(clut&15)|(252*64)
        return super().texture(status,clut,rect,layout=layout)

    def accessor(self,values,kind):
        values = np.asarray(values,dtype='<f4')
        self.binary.extend(bytes((-len(self.binary))%4))
        offset = len(self.binary)
        self.binary.extend(values.tobytes())
        view = len(self.native['bufferViews'])
        self.native['bufferViews'].append(dict(buffer=0,byteOffset=offset,byteLength=values.nbytes))
        index = len(self.native['accessors'])
        minimum,maximum = values.min(axis=0).tolist(),values.max(axis=0).tolist()
        if kind=='SCALAR':minimum,maximum=[minimum],[maximum]
        self.native['accessors'].append(dict(bufferView=view,componentType=5126,count=len(values),type=kind,min=minimum,max=maximum))
        return index

    @staticmethod
    def rotation(angles):
        x,y,z = [-angles[0]*math.tau/8192,angles[1]*math.tau/8192,-angles[2]*math.tau/8192]
        sx,sy,sz,cx,cy,cz = math.sin(x),math.sin(y),math.sin(z),math.cos(x),math.cos(y),math.cos(z)
        return [sx*cy*cz+cx*sy*sz,cx*sy*cz-sx*cy*sz,cx*cy*sz+sx*sy*cz,cx*cy*cz-sx*sy*sz]

    def pose(self,data,rotations,positions):
        rotations,positions = rotations.copy(),positions.copy()
        duration,flags,encoding = struct.unpack_from('<3H',data,2)
        nr,nt = struct.unpack_from('<2H',data,12)
        cursor = 24+(nr+1)*6 if encoding==0 else 24
        for bone in range(len(rotations)):
            if not flags&1 and bone<nr:rotations[bone] = struct.unpack_from('<3h',data,cursor);cursor+=6
            if not flags&2 and bone<nt:positions[bone] = struct.unpack_from('<3h',data,cursor);cursor+=6
        return rotations,positions,cursor

    def keyframes(self,data,rotations,positions,loop):
        duration,flags,encoding = struct.unpack_from('<3H',data,2)
        rotations,positions,payload = self.pose(data,rotations,positions)
        samples = [(np.asarray(rotations,dtype=np.int32).copy(),np.asarray(positions,dtype=np.int32).copy())]
        if encoding!=0:return samples
        nr = struct.unpack_from('<H',data,12)[0]
        tracks = []
        for bone in range(min(len(rotations),nr)):
            roff,toff,rmode,tmode = struct.unpack_from('<hh2B',data,24+(bone+1)*6)
            for kind,offset,mode in [(0,roff,rmode),(1,toff,tmode)]:
                if offset<0:continue
                if mode&15 not in (0,1):raise ValueError('Unconverted Gear animation channel.')
                tracks.append([bone,kind,payload+offset,mode])
        r,p = samples[0][0].copy(),samples[0][1].copy()
        for tick in range(max(1,duration if loop else duration-1)):
            for track in tracks:
                bone,kind,cursor,mode = track
                values = r if kind==0 else p
                for axis in range(3):
                    if mode&(16<<axis):continue
                    # US battle overlay 0x800a08cc..0934 assigns s16 rotations.
                    # Noah currently adds here, which disagrees with the disc.
                    absolute = mode&15==0
                    if mode&15==0:value=struct.unpack_from('<h',data,cursor)[0];cursor+=2
                    else:
                        value=struct.unpack_from('<b',data,cursor)[0];cursor+=1
                        if value==-128:value=struct.unpack_from('<h',data,cursor)[0];cursor+=2;absolute=True
                    values[bone,axis] = value if absolute else int(values[bone,axis])+value
                track[2] = cursor
            samples.append((r.copy(),p.copy()))
        return samples

    def root_motion(self,data,loop=False):
        """Convert the root's local delta stream, separately from bone poses.

        The first descriptor belongs to the movable actor root; subsequent
        descriptors animate bones. Native distances include Gear scale exactly
        once. Its period follows the same playback cadence as the bone clips.
        """
        if len(data)<24:raise ValueError('Truncated Gear root-motion header.')
        duration,flags,encoding=struct.unpack_from('<3H',data,2)
        if encoding!=0:return None
        if len(data)<30:raise ValueError('Truncated Gear root-motion descriptor.')
        rotation,offset,rotation_mode,mode=struct.unpack_from('<hh2B',data,24)
        if rotation>=0:raise ValueError('Untranslated Gear root rotation stream.')
        if offset<0:return None
        if mode&15!=2:raise ValueError('Untranslated Gear root translation stream.')
        nr,nt=struct.unpack_from('<2H',data,12)
        payload=24+(nr+1)*6+(0 if flags&1 else nr*6)+(0 if flags&2 else nt*6)
        cursor=payload+offset
        deltas=[]
        for _ in range(max(1,duration if loop else duration-1)):
            point=[]
            for axis in range(3):
                value=0
                if not mode&(16<<axis):
                    if cursor+2>len(data):raise ValueError('Truncated Gear root translation sample.')
                    value=struct.unpack_from('<h',data,cursor)[0];cursor+=2
                point.append(value*self.scale/64*(-1 if axis==1 else 1))
            deltas.append(point)
        return dict(deltas=deltas,ticks_per_sample=getattr(self,'PRESENTATION_RATE',60)//getattr(self,'ANIMATION_RATE',30),loop=loop,heading_offset=getattr(self,"model_yaw",math.pi))

    def root_rotations(self,root_samples):
        """Root node quaternions: the model yaw, then the source root record's
        rotation in the bones' convention. Heading-only roots keep the exact
        yaw quaternion."""
        values=[]
        for point in root_samples:
            yaw=self.model_yaw+point[1]
            if not (point[2] or point[3]):values.append([0,math.sin(yaw/2),0,math.cos(yaw/2)]);continue
            units=4096/math.tau
            x,y,z,w=self.rotation([point[2]*units,point[1]*units,point[3]*units])
            half=self.model_yaw/2;sy,cy=math.sin(half),math.cos(half)
            # q_yaw(model) * q_root, quaternions as [x,y,z,w].
            values.append([cy*x+sy*z,cy*y+sy*w,cy*z-sy*x,cy*w-sy*y])
        for index in range(1,len(values)):
            if sum(a*b for a,b in zip(values[index-1],values[index]))<0:values[index]=[-value for value in values[index]]
        return values

    def animation(self,name,samples,visibility=None,*,rotation_bones=None,root_samples=None,scale_samples=None,scale_bones=()):
        duration = max(1,len(samples)-1)/self.ANIMATION_RATE
        times = [i/self.ANIMATION_RATE for i in range(len(samples))] if len(samples)>1 else [0.0]
        time_accessor = self.accessor(times,'SCALAR')
        animation = dict(name=name,samplers=[],channels=[])
        scale_bones=set(scale_bones)
        parents=getattr(self,'parents',None)
        if scale_bones:
            if len(scale_samples)!=len(samples):raise ValueError('Gear bone scale samples lost their clip clock.')
            if rotation_bones is not None:raise ValueError('Scaled Gear bones need their children\'s offsets in the clip.')
        def offset(sample,index,bone):
            # 801dc848 (refresh mode 1): CompMatrix(parent world, local) moves a child by the parent's world matrix,
            # whose basis carries the parent's own scale, so a child's offset follows its parent's scale.
            point=[float(value) for value in sample[1][bone]]
            parent=parents[bone] if parents is not None else -1
            if parent>=0 and parent in scale_bones:point=[value*float(factor)/4096 for value,factor in zip(point,scale_samples[index][parent])]
            return [point[0]/64,-point[1]/64,point[2]/64]
        for bone in range(len(samples[0][0])):
            for kind,path in [(0,'rotation'),(1,'translation')]:
                if rotation_bones is not None and (kind!=0 or bone not in rotation_bones):continue
                values = [self.rotation(sample[0][bone]) if kind==0 else offset(sample,index,bone) for index,sample in enumerate(samples)]
                if kind==0:
                    for index in range(1,len(values)):
                        if sum(a*b for a,b in zip(values[index-1],values[index]))<0:values[index]=[-value for value in values[index]]
                animation['samplers'].append(dict(input=time_accessor,output=self.accessor(values,'VEC4' if kind==0 else 'VEC3'),interpolation='LINEAR'))
                animation['channels'].append(dict(sampler=len(animation['samplers'])-1,target=dict(node=bone+1,path=path)))
        # Bone scale (record +4c..+50, 4096 = 1): written by OP62 mode 2 and OP1D scale tracks, drawn only in
        # matrix refresh mode 1 (801dc848). There a child's local matrix is inverse(parent scale) * rotation * own
        # scale, so a scale shapes only the bone's own mesh (its Scale node, between the bone and its Part) and
        # the offsets of its direct children (above); it is not inherited down the chain.
        for bone in sorted(scale_bones):
            if bone+1 not in self.mesh_nodes:continue
            animation['samplers'].append(dict(input=time_accessor,output=self.accessor([[float(value)/4096 for value in sample[bone]] for sample in scale_samples],'VEC3'),interpolation='LINEAR'))
            animation['channels'].append(dict(sampler=len(animation['samplers'])-1,target=dict(node=self.scale_node(bone+1),path='scale')))
        for bone,visible in (visibility or {}).items():
            if bone not in self.mesh_nodes:continue
            animation['samplers'].append(dict(input=time_accessor,output=self.accessor([[1 if visible else 0]*3]*len(samples),'VEC3'),interpolation='STEP'))
            animation['channels'].append(dict(sampler=len(animation['samplers'])-1,target=dict(node=self.mesh_nodes[bone],path='scale')))
        if root_samples is not None:
            for path,values,kind in (
                ('translation',[[0,-point[0]/64,0] for point in root_samples],'VEC3'),
                ('rotation',self.root_rotations(root_samples),'VEC4')):
                animation['samplers'].append(dict(input=time_accessor,output=self.accessor(values,kind),interpolation='LINEAR'))
                animation['channels'].append(dict(sampler=len(animation['samplers'])-1,target=dict(node=0,path=path)))
        self.native.setdefault('animations',[]).append(animation)
        return duration

    def scale_node(self,record):
        """Node index of the Scale node between bone `record` and its Part, made when first needed."""
        nodes=self.native['nodes'];name=f'Scale{record-1}'
        for index,node in enumerate(nodes):
            if node.get('name')==name:return index
        part=self.mesh_nodes[record];bone=nodes[record]
        index=len(nodes);nodes.append(dict(name=name,children=[part]))
        bone['children'][bone['children'].index(part)]=index
        return index

    def node_count(self):
        """The model's node table length: the links of data1 part 2 up to the first one naming no model block (the
        same walk that builds Bone0..BoneN-1 in export)."""
        blocks=struct.unpack_from('<I',self.data1[1])[0];count=0
        for offset in range(0,len(self.data1[2])-3,4):
            model,_=struct.unpack_from('<2h',self.data1[2],offset)
            if model!=-1 and not 0<=model<blocks:break
            count+=1
        return count

    def spin_loop(self, code, bones):
        """Node tracks for a program that only turns bones at a constant rate, or None.

        Rig 10 animations 1..3 (fields 232 269 271 279 311): after 0a/0c/08, one relative bone track per bone
        (1d, selector 60h, one tick, each in its own group), a wait on one of those groups (21), and a jump back
        to the first track (32, 801e4db8: pc = instruction + s16). A track issued in a frame makes the wait
        yield in that frame (801e45cc sets the issued flag that 801e46d4 tests); the next frame's track update
        completes every one-tick track, the wait passes and the jump reissues them. Each bone therefore turns by
        its offset once per update, for ever: a constant-velocity node track that continues.
        """
        pc=0
        while pc+2<=len(code) and code[pc] in (0x0a,0x0c,0x08) and code[pc+1]==0:pc+=2
        start=pc;offsets={};groups=set()
        while pc+20<=len(code) and code[pc]==0x1d:
            bone=code[pc+1];selector,mode,group,repeat=code[pc+2:pc+6]
            first=struct.unpack_from('<3h',code,pc+6);target=struct.unpack_from('<3h',code,pc+12);ticks=struct.unpack_from('<H',code,pc+18)[0]
            if selector!=0x60 or mode or repeat or any(first) or ticks!=1 or not 1<=bone<=bones or bone in offsets or group in groups:return None
            offsets[bone]=target;groups.add(group);pc+=20
        if not offsets or pc+8>len(code) or code[pc]!=0x21 or code[pc+1] not in groups or code[pc+2:pc+4]!=bytes((0x32,0)):return None
        if pc+2+struct.unpack_from('<h',code,pc+4)[0]!=start:return None
        clock=getattr(self,'PRESENTATION_RATE',60)//self.ANIMATION_RATE;factors=(-math.tau/4096,math.tau/4096,-math.tau/4096)
        return [dict(node=f'Bone{bone-1}',channel='rotation',curve='accelerate',start=[value*factor for value,factor in zip(target,factors)],end=[0.0,0.0,0.0],
                     steps=1,period=clock,**{'continue':True},rotation_order='xyz',quantum=math.tau/4096) for bone,target in offsets.items()]

    def spin_up(self, code, bones, base):
        """Node tracks for a program that accelerates bones and then turns them at the reached rate, or None.

        Rig 10 animation 4 (field 269): after 0a/0c/08, one kind-2 track per bone (1d mode 2, its own group, no
        repeat, start 0, an acceleration per update for `ticks` updates), a wait on one of their groups (21), then
        the spin_loop body whose per-update offsets are what the accelerations reach (ticks * acceleration).
        801e6974 stores start (+4) and acceleration (+a) for mode 2 with the live pose added when selector bits
        20h/40h are set; the kind 5 update (801de978) adds +a to +4 and +4 to the pose each update. The wait
        passes in the frame of the last update, because 801e36bc updates tracks (801ddbf8) before running the
        program (801e39f0), and the reissued one-tick body turns by the same rate from the next update on: one
        accelerating node track that keeps its final rate. That equivalence holds for a live pose of zero, the
        converted pose for these bones (`base`).
        """
        pc=0
        while pc+2<=len(code) and code[pc] in (0x0a,0x0c,0x08) and code[pc+1]==0:pc+=2
        tracks={};groups=set();length=None
        while pc+20<=len(code) and code[pc]==0x1d and code[pc+3]==2:
            bone=code[pc+1];selector,mode,group,repeat=code[pc+2:pc+6]
            start=struct.unpack_from('<3h',code,pc+6);change=struct.unpack_from('<3h',code,pc+12);ticks=struct.unpack_from('<H',code,pc+18)[0]
            if selector&~0x60 or repeat or any(start) or not ticks or length not in (None,ticks) or not 1<=bone<=bones or bone in tracks or group in groups:return None
            tracks[bone]=(selector,change);groups.add(group);length=ticks;pc+=20
        if not tracks or pc+2>len(code) or code[pc]!=0x21 or code[pc+1] not in groups:return None
        body=self.spin_loop(code[pc+2:],bones)
        if body is None or [track['node'] for track in body]!=[f'Bone{bone-1}' for bone in tracks]:return None
        factors=(-math.tau/4096,math.tau/4096,-math.tau/4096);result=[]
        for track,(bone,(selector,change)) in zip(body,tracks.items()):
            if any(int(value) for value in base[bone-1]):return None
            if any(abs(value*length*factor-rate)>1e-9 for value,factor,rate in zip(change,factors,track['start'])):return None
            result.append(dict(node=track['node'],channel='rotation',curve='accelerate',start=[0.0,0.0,0.0],end=[value*factor for value,factor in zip(change,factors)],
                steps=length,period=track['period'],relative_start=bool(selector&0x20),relative_end=bool(selector&0x40),**{'continue':True},rotation_order='xyz',quantum=math.tau/4096))
        return result

    def export(self,destination):
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        self.load_textures()
        geometry = self.model(self.data1[1])
        texture_ids = {}
        for name,image in self.textures.items():
            image.save(destination/(name+'.png'))
            texture_ids[name] = len(self.native['textures'])
            self.native['images'].append(dict(uri=name+'.png'))
            self.native['textures'].append(dict(sampler=0,source=len(self.native['images'])-1))
        for block in geometry['blocks']:
            primitives = []
            for group in block['groups']:
                material = dict(pbrMetallicRoughness=dict(metallicFactor=0,roughnessFactor=1),doubleSided=True)
                if group['texture']:
                    material['pbrMetallicRoughness']['baseColorTexture'] = dict(index=texture_ids[group['texture']])
                    material.update(alphaMode='MASK',alphaCutoff=0.5)
                    material['name'] = 'rig_texture_'+group['texture'].replace('-','_')
                self.native['materials'].append(material)
                primitives.append(dict(attributes=dict(POSITION=self.accessor(group['vertices'],'VEC3'),NORMAL=self.accessor(group['normals'],'VEC3'),TEXCOORD_0=self.accessor(group['uv'],'VEC2'),COLOR_0=self.accessor(group['colors'],'VEC4')),material=len(self.native['materials'])-1,mode=4))
            self.native['meshes'].append(dict(primitives=primitives))
        animation = self.parts(self.data2[-2])
        poses = self.parts(animation[0])
        pose = poses[0]
        _,_,flags,encoding = struct.unpack_from('<4H',pose)
        rotations,translations = struct.unpack_from('<2H',pose,12)
        if encoding!=1 or flags&3:raise ValueError('Gear base pose requires a complete uncompressed pose.')
        self.native['nodes'] = [dict(name='Gear',scale=[self.scale]*3,rotation=[0,math.sin(self.model_yaw/2),0,math.cos(self.model_yaw/2)],children=[])]
        cursor = 24
        links = []
        for offset in range(0,len(self.data1[2]),4):
            model,parent = struct.unpack_from('<2h',self.data1[2],offset)
            if model!=-1 and not 0<=model<len(geometry['blocks']):break
            links.append((model,parent))
        for index,(model,parent) in enumerate(links):
            angles = struct.unpack_from('<3h',pose,cursor) if index<rotations else (0,0,0)
            if index<rotations:cursor+=6
            position = struct.unpack_from('<3h',pose,cursor) if index<translations else (0,0,0)
            if index<translations:cursor+=6
            node = dict(name=f'Bone{index}',rotation=self.rotation(angles),translation=[position[0]/64,-position[1]/64,position[2]/64],children=[])
            self.native['nodes'].append(node)
        self.parents=[parent for _,parent in links]
        for index,(_,parent) in enumerate(links):
            if parent>=len(links) or parent==index:raise ValueError('Invalid Gear bone hierarchy.')
            self.native['nodes'][parent+1 if parent>=0 else 0]['children'].append(index+1)
        self.mesh_nodes = {}
        for index,(model,_) in enumerate(links):
            if model<0:continue
            child = len(self.native['nodes'])
            self.native['nodes'].append(dict(name=f'Part{index}',mesh=model))
            self.native['nodes'][index+1]['children'].append(child)
            self.mesh_nodes[index+1] = child
        base_r,base_p,_ = self.pose(pose,np.zeros((len(links),3),dtype=np.int32),np.zeros((len(links),3),dtype=np.int32))
        plans = {}
        # Import the programs requested by translated field events. The default
        # preserves the opening's roster; later scenes supply their own set.
        for identifier in ([] if self.poses_only else self.animation_ids):
            if identifier+1>=len(animation) or not animation[identifier+1]:
                if identifier in getattr(self,'optional_animation_ids',()):continue
                raise ValueError(f'Missing field Gear animation {identifier}.')
            code = animation[identifier+1]
            spin=self.spin_loop(code,len(base_r))
            if spin is None:spin=self.spin_up(code,len(base_r),base_r)
            if spin is not None:
                name=f'{identifier}_0';self.animation(name,[(np.asarray(base_r),np.asarray(base_p))],{})
                plans[str(identifier)]=dict(clips=[name],loop=False,node_tracks=spin);continue
            pc,visibility,r,p = 0,{},np.asarray(base_r),np.asarray(base_p)
            clips,loop = [],False
            pending=None;pending_loop=False;dirty=True;procedural=None;pose_goal=None;pose_steps=[];pose_targets=[];has_live_pose=False
            root_y=0;root_angle=0;root_height=False;root_velocity=np.zeros(3,dtype=np.int32);root_acceleration=np.zeros(3,dtype=np.int32);root_turn=None;ground_branch=None;root_authored=False
            # Root X/Z rotation (radians) and its timed track; Y stays root_angle.
            root_tilt=[0.0,0.0];root_tilt_turn=None;root_group=None
            # Bone scales and their OP1D scale tracks (selector 2): bone -> [start, target, ticks, elapsed, group, repeat].
            scale=np.full((len(r),3),4096,dtype=np.float64);scale_tracks={};scaled_bones=set();node_tracks=[]
            # Linear bone tracks baked into the clips: (record index, kind) -> [start, delta, ticks, elapsed, group].
            # Node tracks the plan starts with: group -> ticks. Matrix refresh mode (OP1E): unknown until set.
            bone_tracks={};node_groups={};refresh=None;deferred=[];marks=[];now=0
            def bone_step(r,p):
                r,p=r.copy(),p.copy()
                for key,track in list(bone_tracks.items()):
                    track[3]+=1;product=track[1]*track[3]
                    # 801de728: start + delta*(elapsed+1)/ticks with MIPS division (toward zero).
                    (r if key[1]==0 else p)[key[0]]=track[0]+np.sign(product)*(np.abs(product)//track[2])
                    if track[3]>=track[2]:del bone_tracks[key]
                return r,p
            def emit(**arguments):deferred.append(arguments)
            def scale_step():
                for bone,track in scale_tracks.items():
                    start,target,ticks,elapsed=track[0],track[1],track[2],track[3]+1
                    if elapsed>ticks and track[5]:elapsed=1
                    track[3]=min(elapsed,ticks)
                    scale[bone]=start+(target-start)*track[3]/ticks
            while pc<len(code):
                instruction = struct.unpack_from('<H',code,pc)[0]
                op,arg = instruction&255,instruction>>8
                pc+=2;advance=None;terminal=False
                if op==0:
                    advance=max(0,len(pending)-1) if pending is not None else 0
                    if root_turn is not None:advance=max(advance,root_turn[2]-root_turn[3])
                    if root_tilt_turn is not None:advance=max(advance,root_tilt_turn[2]-root_tilt_turn[3])
                    # Baked tracks keep updating after the program ends; the last clip runs them to their targets.
                    advance=max([advance]+[track[2]-track[3] for track in bone_tracks.values()])
                    terminal=True;loop=pending_loop
                    repeating={track[2] for track in scale_tracks.values() if track[5]}
                    if repeating:
                        if len(repeating)>1 or pending is not None or any(track[3] for track in scale_tracks.values() if track[5]):raise ValueError('Looping Gear scale tracks need one shared period.')
                        advance=max(advance,repeating.pop());loop=True
                elif op==1:
                    # Field mechaOverlay case 1 uses counter > operand. The
                    # battle variant uses >=; these are distinct source clocks.
                    advance=struct.unpack_from('<H',code,pc)[0]+1;pc+=2
                elif op==0x32:
                    # 801e4db8: pc = instruction + s16. A backward jump repeats the program from there; once the
                    # converted state on reaching the jump equals the state on the previous arrival, the clips in
                    # between are one period: they become one looping clip after the clips that led into it.
                    target=pc-2+struct.unpack_from('<h',code,pc)[0];pc+=2
                    if not 0<=target<pc-4:raise ValueError(f'Unconverted field Gear jump: resource={self.resource} animation={identifier} pc={pc-4:#x}.')
                    if pending is not None and len(pending)>1 or pending_loop or procedural is not None or pose_goal is not None or root_turn is not None or root_tilt_turn is not None or root_velocity.any() or root_acceleration.any() or root_height or any(track[5] for track in scale_tracks.values()) or None in node_groups.values() or has_live_pose:
                        raise ValueError(f'A field Gear jump loop with running live-pose, root or repeating tracks is unconverted: resource={self.resource} animation={identifier}.')
                    pending=None
                    signature=(r.astype(np.int64).tobytes(),p.astype(np.int64).tobytes(),scale.tobytes(),repr(sorted(visibility.items())),repr(sorted((key,track[0].tolist(),track[1].tolist(),track[2:]) for key,track in bone_tracks.items())),
                        repr(sorted((key,np.asarray(track[0]).tolist(),np.asarray(track[1]).tolist(),track[2:]) for key,track in scale_tracks.items() if track[3]<track[2])),root_angle,tuple(root_tilt),root_y)
                    if marks and marks[-1][1]==signature:
                        first=marks[-1][0];names=clips[first:]
                        if not names:raise ValueError('A field Gear jump loop that takes no time never yields.')
                        parts=[next(item for item in deferred if item['name']==name) for name in names]
                        if any((item['root_samples'] is None)!=(parts[0]['root_samples'] is None) or item['rotation_bones'] is not None or item['visibility']!=parts[0]['visibility'] for item in parts):raise ValueError('A field Gear jump loop needs one clip shape.')
                        merged=dict(parts[0],samples=list(parts[0]['samples']),scale_samples=list(parts[0]['scale_samples']),scale_bones=set().union(*(item['scale_bones'] for item in parts)))
                        if merged['root_samples'] is not None:merged['root_samples']=list(merged['root_samples'])
                        for item in parts[1:]:
                            merged['samples']+=item['samples'][1:];merged['scale_samples']+=item['scale_samples'][1:]
                            if merged['root_samples'] is not None:merged['root_samples']+=item['root_samples'][1:]
                        deferred=[item for item in deferred if item['name'] not in names]+[merged];clips=clips[:first+1]
                        del pose_steps[first+1:];del pose_targets[first+1:];loop=True;terminal=True;break
                    if len(marks)>=8:raise ValueError(f'A field Gear jump loop does not return to its state: resource={self.resource} animation={identifier}.')
                    marks.append((len(clips),signature));pc=target;continue
                elif op==0x08:
                    # Releasing tracks freezes their current sampled pose.
                    pending=None;pending_loop=False;pose_goal=None
                elif op==0x09:
                    # Field mecha table entry 9 is the common continuation 801e5974 itself: no operand, no effect.
                    continue
                elif op in (0x0a,0x0c,0x19):
                    # Track-mask/render flags and the separate timed-event
                    # cursor do not alter the baked bone coordinates.
                    continue
                elif op==0x48:
                    root_height=arg!=0;root_authored=True
                    if not root_height:root_y=0
                elif op==0x37:
                    offset=struct.unpack_from('<h',code,pc)[0];pc+=2
                    ground_branch=pc-4+offset if arg else None
                    if ground_branch is not None and not 0<=ground_branch<len(code):raise ValueError('Invalid field Gear landing branch.')
                elif op==0x41:
                    angles=struct.unpack_from('<3h',code,pc);pc+=6
                    if angles[0] or angles[2]:raise ValueError('Unconverted field Gear root tilt.')
                    delta=angles[1]*math.tau/4096
                    root_authored=True
                    if arg<2:root_angle+=delta
                    else:root_turn=[root_angle,root_angle+delta,arg,0]
                elif op==0x23:
                    bone = struct.unpack_from('<H',code,pc)[0];pc+=2
                    visibility[bone] = bool(arg&1);dirty=True
                elif op==0x10:
                    r,p,_ = self.pose(poses[arg],r,p)
                    r,p=np.asarray(r),np.asarray(p);pending=[(r,p)];pending_loop=False;dirty=True;pose_goal=None
                elif op==0x13:
                    frame,options,repeat,ticks = struct.unpack_from('<4B',code,pc);pc+=4
                    if arg==0 and options==0 and repeat==1 and code[pc]==0x21 and code[pc+2:pc+4]==b'\0\0' and not (root_height or root_turn or root_tilt_turn or root_velocity.any() or root_acceleration.any() or scale_tracks or procedural or node_tracks or pose_goal):
                        # 801e3fd4 passes the repeat byte to 801df0b4, which stores it in each bone track (+1);
                        # a repeating track restarts at elapsed 1 when it passes its ticks, so after the first pass
                        # the pose cycles start+delta*1/ticks .. target, and the wait on it (21) never ends.
                        # Rig 35 animation 7 (field 505): `13 00 04 00 01 02 21 00 00 00`.
                        target_r,target_p,_ = self.pose(poses[frame],r,p);ticks=max(1,ticks)
                        delta_r=(np.asarray(target_r)-r+2048)%4096-2048;delta_p=np.asarray(target_p)-p
                        step=lambda t:(r+delta_r*t/ticks,p+delta_p*t/ticks)
                        for samples in ([step(t) for t in range(ticks+1)],[step(t) for t in range(1,ticks+1)]+[step(1)]):
                            name=f'{identifier}_{len(clips)}'
                            self.animation(name,samples,visibility,root_samples=[(root_y,root_angle,*root_tilt)]*len(samples) if root_authored else None);clips.append(name)
                        pose_steps.extend([{},{}]);pose_targets.extend([None,None]);loop=True;break
                    if arg!=0 or options!=0 or repeat!=0:raise ValueError(f'Unconverted Gear transition mode: resource={self.resource} animation={identifier} pc={pc-6:#x} arg={arg} options={options} repeat={repeat}.')
                    target_r,target_p,_ = self.pose(poses[frame],r,p)
                    delta_r = (np.asarray(target_r)-r+2048)%4096-2048
                    pending = [(r+delta_r*t/max(1,ticks),p+(np.asarray(target_p)-p)*t/max(1,ticks)) for t in range(max(1,ticks)+1)]
                    pending_loop=False;pose_goal=dict(r=np.asarray(target_r).copy(),p=np.asarray(target_p).copy(),ticks=max(1,ticks))
                elif op==0x1d:
                    # Retail field mecha overlay 801e45a8/801e6974: the
                    # authored linear rotation starts at the live bone pose
                    # (selector 20), or offsets that live pose (selector 60).
                    selector,mode,group,repeat=struct.unpack_from('<4B',code,pc)
                    start=struct.unpack_from('<3h',code,pc+4)
                    target=struct.unpack_from('<3h',code,pc+10)
                    ticks=struct.unpack_from('<H',code,pc+16)[0];pc+=18
                    kind=min(selector&7,2)
                    if mode==0 and arg!=0 and selector in (0,1):
                        # Absolute linear track (801e6974 without bits 20h/40h): the start is written to the bone at
                        # once (mode < 2), then 801de728 moves it to start + delta*elapsed/ticks each update; without
                        # repeat 801df7a8 releases it at the end and the bone holds the target. Independent of the
                        # live pose, so it is baked; rig 15 animation 6 (field 184) staggers these in a jump loop.
                        if repeat or not ticks or not 1<=arg<=len(r) or procedural is not None:raise ValueError(f'Unconverted absolute Gear bone track: resource={self.resource} animation={identifier} pc={pc-20:#x}.')
                        if pending is not None:
                            if len(pending)>1:raise ValueError('An absolute Gear bone track during a running pose transition needs per-bone ownership.')
                            pending=None;pose_goal=None
                        values=r if kind==0 else p;values[arg-1]=start
                        delta=(np.asarray(target,dtype=np.int64)-np.asarray(start,dtype=np.int64)+32768)%65536-32768
                        bone_tracks[(arg-1,kind)]=[np.asarray(start,dtype=np.int64),delta,ticks,0,group];dirty=True
                        continue
                    if mode==0 and arg!=0 and selector&0x60 and not selector&~0x67 and kind==selector&7 and not (kind==0 and selector&0x60 in (0x20,0x60)):
                        # Linear track on the live pose (801e6974): bit 20h adds the live value to the start, bit 40h
                        # adds it to the target (read before the start is written to the bone). Rig 30 animation 7
                        # (40h, rotation), rig 19 animation 6 (61h, translation), rig 44 animation 9 (22h, scale). The
                        # live pose is the previous program's, so the plan starts these as engine node tracks, whose
                        # relative flags read the node when the plan starts: before any time passes in the program.
                        if clips or deferred or pending is not None or procedural is not None or now or not ticks or repeat not in (0,1) or not 1<=arg<=len(r):
                            raise ValueError(f'Unconverted procedural Gear bone track: resource={self.resource} animation={identifier} pc={pc-20:#x} selector={selector:#x} mode={mode} repeat={repeat} start={start} ticks={ticks} bone={arg} pending={pending is not None} clips={len(clips)}.')
                        clock=getattr(self,'PRESENTATION_RATE',60)//self.ANIMATION_RATE
                        common=dict(curve='linear',steps=ticks,period=clock,relative_start=bool(selector&0x20),relative_end=bool(selector&0x40),**{'continue':bool(repeat)},rotation_order='xyz')
                        if kind==2:
                            if refresh!=1:raise ValueError('A Gear bone scale outside matrix refresh mode 1 is not drawn (801dc5c0).')
                            if arg in self.mesh_nodes:
                                node_tracks.append(dict(node=self.native['nodes'][self.scale_node(arg)]['name'],channel='scale',start=[value/4096 for value in start],end=[value/4096 for value in target],quantum=1/4096,**common))
                            for child,parent in enumerate(self.parents):
                                if parent!=arg-1:continue
                                # The child's offset is its translation times this scale (801dc848); linear in the scale.
                                offset=[float(value)/64 for value in p[child]];offset[1]=-offset[1]
                                node_tracks.append(dict(node=f'Bone{child}',channel='position',start=[o*value/4096 for o,value in zip(offset,start)],end=[o*value/4096 for o,value in zip(offset,target)],quantum=0,**common))
                        else:
                            factors,quantum=((1/64,-1/64,1/64),1/64) if kind==1 else ((-math.tau/4096,math.tau/4096,-math.tau/4096),math.tau/4096)
                            node_tracks.append(dict(node=f'Bone{arg-1}',channel='position' if kind==1 else 'rotation',start=[value*factor for value,factor in zip(start,factors)],end=[value*factor for value,factor in zip(target,factors)],quantum=quantum,**common))
                        node_groups[group]=None if repeat or node_groups.get(group,0) is None else max(node_groups.get(group,0),ticks)
                        continue
                    if mode==2 and arg!=0 and selector&7 in (0,1):
                        # Kind 2 (as in the battle Gear OP1D, 800af678/800a0d2c): the start is a velocity per bone update
                        # and the target an acceleration added each update for `ticks` updates; with repeat the bone keeps
                        # its last velocity until the tracks are released (OP08, which every later program opens with).
                        # The plan starts it as an engine node track when the program starts, so it must come before any
                        # time passes in the program.
                        if selector&~7 or repeat not in (0,1) or not ticks or not 1<=arg<=len(r) or clips or procedural is not None:
                            raise ValueError(f'Unconverted field Gear accelerating track: resource={self.resource} animation={identifier} pc={pc-20:#x}.')
                        if selector&7:factors,quantum=(1/64,-1/64,1/64),1/64
                        else:factors,quantum=(-math.tau/4096,math.tau/4096,-math.tau/4096),math.tau/4096
                        clock=getattr(self,'PRESENTATION_RATE',60)//self.ANIMATION_RATE
                        node_tracks.append(dict(node=f'Bone{arg-1}',channel='position' if selector&7 else 'rotation',curve='accelerate',
                            start=[value*factor for value,factor in zip(start,factors)],end=[value*factor for value,factor in zip(target,factors)],steps=ticks,period=clock,
                            **{'continue':bool(repeat)},rotation_order='xyz',quantum=quantum))
                        continue
                    if selector&7==2 and arg!=0:
                        # A scale track (selector 2, absolute start): linear from start to target over its ticks;
                        # repeat restarts it until the tracks are released.
                        if selector!=2 or mode or repeat not in (0,1) or not ticks or not 1<=arg<=len(r) or pending is not None or procedural is not None:
                            raise ValueError(f'Unconverted field Gear scale track: resource={self.resource} animation={identifier} pc={pc-20:#x}.')
                        if refresh!=1:raise ValueError('A Gear bone scale outside matrix refresh mode 1 is not drawn (801dc5c0).')
                        scale_tracks[arg-1]=[np.asarray(start,dtype=np.float64),np.asarray(target,dtype=np.float64),ticks,0,group,repeat]
                        scale[arg-1]=start;scaled_bones.add(arg-1);dirty=True
                        continue
                    if arg==0:
                        # Record 0 is the model root that OP41 (801e4fe4) turns
                        # through its +0x54 rotation, so a root track is a timed
                        # root turn from the live root angle (selector 20) or
                        # by an offset from it (selector 60).
                        if selector not in (0x20,0x60) or mode or repeat or any(start) or not ticks:raise ValueError(f'Unconverted procedural Gear root track: resource={self.resource} animation={identifier} pc={pc-20:#x}.')
                        relative=selector==0x60
                        root_turn=[root_angle,target[1]*math.tau/4096+(root_angle if relative else 0),ticks,0]
                        tilt=[target[0]*math.tau/4096+(root_tilt[0] if relative else 0),target[2]*math.tau/4096+(root_tilt[1] if relative else 0)]
                        root_tilt_turn=[list(root_tilt),tilt,ticks,0];root_group=group;root_authored=True
                        continue
                    if selector not in (0x20,0x60) or mode or repeat or any(start) or not ticks or not 1<=arg<=len(r) or pending is not None:raise ValueError(f'Unconverted procedural Gear bone track: resource={self.resource} animation={identifier} pc={pc-20:#x} selector={selector:#x} mode={mode} repeat={repeat} start={start} ticks={ticks} bone={arg} pending={pending is not None} clips={len(clips)}.')
                    if selector==0x60 and (sum(value!=0 for value in target)>1 or any(abs(value)>2048 for value in target)):raise ValueError('Relative Gear tracks need preserved multi-axis source offsets.')
                    if procedural is None:procedural=dict(ticks=ticks,bones=set(),group=group,relative=selector==0x60)
                    if procedural['relative']!=(selector==0x60):raise ValueError('Mixed absolute and relative Gear tracks need per-bone ownership.')
                    if procedural['ticks']!=ticks:raise ValueError('Procedural Gear tracks need their independent clocks.')
                    procedural['bones'].add(arg-1);procedural['group']=group;has_live_pose=True
                    r[arg-1]=np.asarray(target,dtype=np.int32);dirty=True
                elif op==0x21 and (arg in node_groups or any(track[4]==arg for track in bone_tracks.values())):
                    # 21 passes in the frame whose update completes the group's track (801e36bc updates, then runs).
                    if procedural is not None or node_groups.get(arg,0) is None or any(track[4]==arg and track[5] for track in scale_tracks.values()):raise ValueError('A wait on a repeating or procedural Gear track never ends.')
                    advance=max(([node_groups[arg]-now] if arg in node_groups else [])+[track[2]-track[3] for track in bone_tracks.values() if track[4]==arg]+[track[2]-track[3] for track in scale_tracks.values() if track[4]==arg]+[0])
                    if pending is not None:advance=max(advance,len(pending)-1)
                elif op==0x21 and any(track[4]==arg for track in scale_tracks.values()):
                    if procedural is not None or any(track[4]==arg and track[5] for track in scale_tracks.values()):raise ValueError('A wait on a repeating Gear scale track never ends.')
                    advance=max(track[2]-track[3] for track in scale_tracks.values() if track[4]==arg)
                    if pending is not None:advance=max(advance,len(pending)-1)
                elif op==0x21:
                    if procedural is not None:
                        if arg!=procedural['group']:raise ValueError('Unconverted procedural Gear wait group.')
                        advance=1
                    else:
                        advance=max(0,len(pending)-1) if pending is not None else 0
                        # A wait on the root track's group holds until that turn ends.
                        if root_group is not None and arg==root_group:
                            for turn in (root_turn,root_tilt_turn):
                                if turn is not None:advance=max(advance,turn[2]-turn[3])
                    # An unconditional completion wait on a looping track
                    # remains there until another authored program replaces it.
                    if pending_loop and arg==0:terminal=True;loop=True
                elif op==0x11:
                    control = struct.unpack_from('<H',code,pc)[0];pc+=2
                    if control&~0x100:raise ValueError('Unconverted Gear animation track group.')
                    pending_loop=bool(control&0x100)
                    pending=self.keyframes(poses[arg],r,p,pending_loop)
                elif op in (0x4b,0x4c,0x4d):
                    # Field rendering rebinds root XZ to the field actor every
                    # frame. Root locomotion belongs to the translated field
                    # movement command, rather than the bone animation.
                    vector=np.asarray(struct.unpack_from('<3h',code,pc),dtype=np.int32);pc+=6
                    if arg:raise ValueError('Unconverted field Gear motion options.')
                    if op==0x4b:root_velocity=vector
                    elif op==0x4c:root_velocity=(root_velocity+vector+32768)%65536-32768
                    else:root_acceleration=vector
                    root_authored=True
                elif op==0x1e:
                    # Field mecha 801e4668 stores the byte at +37h (0 at entity setup, 801e3578); 801e3714/801e4b94 then
                    # build the bone matrices with 801dc848 (nonzero) or 801dc5c0 (zero). Both compose rotation and
                    # translation through the parents; 801dc848 also applies each bone's own scale (+4c..50) and the
                    # inverse of its parent's, 801dc5c0 ignores bone scale. With every bone at 4096 the two draw the
                    # same pose, so mode 0 is converted there (rig 48 animation 6 ends with it, field 247).
                    if arg==0:
                        scaling=any(track['channel']=='scale' for track in node_tracks) and (None in node_groups.values() or max(node_groups.values(),default=0)>now)
                        if (scale!=4096).any() or any(track[3]<track[2] or track[5] for track in scale_tracks.values()) or scaling:
                            raise ValueError('Matrix refresh mode 0 with a Gear bone scale other than 4096 hides that scale.')
                        refresh=0
                    elif arg==1:refresh=1
                    else:raise ValueError('Unconverted field Gear matrix refresh mode.')
                elif op==0x62:
                    # 801e57e0 -> 801e7094: mode bits 0..2 select rotation (0, +54..58), translation (1, +5c..64) or,
                    # for any other value, scale (+4c..50); bit 20h adds instead of setting; bit 80h repeats the write on
                    # every record whose parent is this one, recursively (801e71e4..801e7260). Bit 40h is never tested.
                    bone=struct.unpack_from('<H',code,pc)[0];vector=np.asarray(struct.unpack_from('<3h',code,pc+2),dtype=np.int32);pc+=8
                    if bone==0:
                        # Record 0 is the model root (as for OP41 and root OP1D tracks): its rotation is the root
                        # tilt (x, z) and turn (y). Root translation and scale are not established.
                        if arg&7 or arg&0x80:raise ValueError(f'Unconverted field Gear root write mode {arg:#x}.')
                        angles=[float(value)*math.tau/4096 for value in vector]
                        if arg&0x20:root_tilt=[root_tilt[0]+angles[0],root_tilt[1]+angles[2]];root_angle+=angles[1]
                        else:root_tilt=[angles[0],angles[2]];root_angle=angles[1]
                        root_turn=None;root_tilt_turn=None;root_authored=True;dirty=True
                        continue
                    if not 1<=bone<=len(r):raise ValueError(f'Field Gear bone write outside the rig: {bone}.')
                    relative=bool(arg&0x20);targets=[bone-1]
                    if arg&0x80:
                        for record in targets:targets.extend(child for child,(_,parent) in enumerate(links) if parent==record)
                    for record in targets:
                        if arg&7==0:r[record]=(r[record]+vector if relative else vector)
                        elif arg&7==1:p[record]=(p[record]+vector if relative else vector)
                        else:
                            if refresh!=1:raise ValueError('A Gear bone scale outside matrix refresh mode 1 is not drawn (801dc5c0).')
                            scale[record]=(scale[record]+vector if relative else vector);scaled_bones.add(record);scale_tracks.pop(record,None)
                    dirty=True
                # The handler table (801dc040) has no default: a command outside the chain above is not converted
                # (this guard was lost in 92639f6, after which unknown commands were skipped as two bytes).
                else:raise ValueError(f'Unconverted Gear animation command {op:#x}.')
                if advance is not None:
                    if advance or dirty or not clips:
                        if bone_tracks:
                            if pending is not None or ground_branch is not None:raise ValueError('Baked Gear bone tracks during a pose transition or a landing branch need per-bone ownership.')
                            samples=[(r,p)]
                            for tick in range(advance):samples.append(bone_step(*samples[-1]))
                        elif pending is None:samples=[(r,p)]*(advance+1)
                        else:
                            period=max(1,len(pending)-1)
                            samples=[pending[t%period] if pending_loop and t>=len(pending) else pending[min(t,len(pending)-1)] for t in range(advance+1)]
                        root_samples=[(root_y,root_angle,*root_tilt)]
                        scale_samples=[scale.copy()]
                        for tick in range(1,advance+1):
                            scale_step();scale_samples.append(scale.copy())
                            root_velocity=(root_velocity+root_acceleration+32768)%65536-32768
                            if root_height:root_y+=math.floor(int(root_velocity[1])*self.scale)
                            if root_turn is not None:
                                root_turn[3]+=1;root_angle=root_turn[0]+(root_turn[1]-root_turn[0])*min(1,root_turn[3]/root_turn[2])
                            if root_tilt_turn is not None:
                                root_tilt_turn[3]+=1;progress=min(1,root_tilt_turn[3]/root_tilt_turn[2])
                                root_tilt=[a+(b-a)*progress for a,b in zip(root_tilt_turn[0],root_tilt_turn[1])]
                            root_samples.append((root_y,root_angle,*root_tilt))
                            if root_height and root_y>0 and ground_branch is not None:
                                pc=ground_branch;ground_branch=None;terminal=False;advance=tick;samples=samples[:tick+1];scale_samples=scale_samples[:tick+1];break
                        name=f'{identifier}_{len(clips)}'
                        emit(name=name,samples=[(np.array(a),np.array(b)) for a,b in samples],visibility=dict(visibility),rotation_bones=set(procedural['bones']) if procedural is not None else None,root_samples=root_samples if root_authored else None,scale_samples=[np.array(item) for item in scale_samples],scale_bones=set(scaled_bones));clips.append(name);now+=advance
                        clock=getattr(self,'PRESENTATION_RATE',60)/self.ANIMATION_RATE
                        if procedural is not None:
                            if op!=0x21:raise ValueError('An interrupted procedural Gear track needs its retained target clock.')
                            pose_steps.append(dict(target=name,ticks=procedural['ticks']*clock,limit=procedural['ticks']*clock,relative=procedural['relative'],rotation_order='xyz'));pose_targets.append(None);procedural=None
                        elif pose_goal is not None and advance>0:
                            target_name=name+'_target';pose_steps.append(dict(target=target_name,ticks=pose_goal['ticks']*clock,limit=advance*clock,rotation_order='xyz'));pose_targets.append((target_name,pose_goal['r'],pose_goal['p'],dict(visibility)))
                            pose_goal['ticks']-=advance
                            if pose_goal['ticks']<=0:pose_goal=None
                        else:pose_steps.append({});pose_targets.append(None)
                        r,p=np.asarray(samples[-1][0]),np.asarray(samples[-1][1]);dirty=False
                        if pending is not None:
                            if pending_loop:
                                period=max(1,len(pending)-1);offset=advance%period
                                pending=[pending[(offset+t)%period] for t in range(period+1)]
                            else:pending=pending[min(advance,len(pending)-1):]
                    if terminal:break
            for item in deferred:self.animation(item.pop('name'),item.pop('samples'),item.pop('visibility'),**item)
            if not clips:
                name = str(identifier)
                self.animation(name,[(r,p)],visibility)
                clips.append(name)
            plans[str(identifier)] = dict(clips=clips,loop=loop)
            if node_tracks:plans[str(identifier)]['node_tracks']=node_tracks
            if has_live_pose:
                if procedural is not None:raise ValueError('An unawaited procedural Gear track needs an independent renderer clock.')
                if len(pose_steps)!=len(clips):raise ValueError('Gear pose steps lost their source clip boundaries.')
                for target in pose_targets:
                    if target is not None:self.animation(target[0],[(target[1],target[2])],target[3])
                plans[str(identifier)]['pose_steps']=pose_steps
        if self.poses_only:
            for index,data in enumerate(poses):
                if not data:continue
                for loop in (False,True):
                    samples = self.keyframes(data,base_r,base_p,loop)
                    name = 'pose_'+str(index)+('_loop' if loop else '')
                    self.animation(name,samples)
                    plans[name] = dict(clips=[name],loop=loop)
                    motion=self.root_motion(data,loop)
                    if motion is not None:plans[name]['root_motion']=motion
                hold = 'frame_'+str(index)
                self.animation(hold,[samples[0],samples[0]])
                plans[hold] = dict(clips=[hold],loop=True)
            plans['0'] = dict(clips=['pose_'+str(self.default_pose)+'_loop'],loop=True)
            for bank,resource in self.auxiliary_data.items():
                extra = self.parts(self.parts(self.parts(resource)[0])[0])
                for index,data in enumerate(extra):
                    if not data:continue
                    for loop in (False,True):
                        name = f'bank{bank}_pose{64+index}'+('_loop' if loop else '')
                        self.animation(name,self.keyframes(data,base_r,base_p,loop))
                        plans[name] = dict(clips=[name],loop=loop)
                        motion=self.root_motion(data,loop)
                        if motion is not None:plans[name]['root_motion']=motion
                    hold = f'bank{bank}_frame{64+index}'
                    first = self.keyframes(data,base_r,base_p,False)[0]
                    self.animation(hold,[first,first])
                    plans[hold] = dict(clips=[hold],loop=True)
        self.native['extras'] = dict(animation_plans=plans,source_resource=self.resource,gear_playback_rate=self.ANIMATION_RATE)
        self.native['buffers'] = [dict(uri='rig.bin',byteLength=len(self.binary))]
        (destination/'rig.bin').write_bytes(self.binary)
        (destination/'rig.gltf').write_text(json.dumps(self.native,separators=(',',':'))+'\n')
        (destination/'rig.json').write_text(json.dumps(dict(schema=1,plans=plans),separators=(',',':'))+'\n')
        return dict(bones=len(links),meshes=len(geometry['blocks']),textures=len(self.textures),animations=len(plans))
