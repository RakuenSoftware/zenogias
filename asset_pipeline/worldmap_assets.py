"""Install the opening world map as native WoL terrain and event flows.

Format reference: Noah's MIT worldmap.cpp, worldmapWorldStreaming.cpp and
worldmapPlayer.cpp. Disc coordinates, tiles, materials and exits stay private.
"""
import hashlib
import json
import math
import struct
from pathlib import Path
import numpy as np
from .field_assets import FieldAssetImporter
from .character_assets import CharacterAssetImporter
from .xenogears_disc import unpack
from .worldmap_package import WorldMapPackage


# The story maps' sequences b+5 and b+8 are byte-identical to field music 40 and 29 (checked by the installer).
MAP_MUSIC,MAP_BATTLE_MUSIC=40,29


class WorldMapAssetImporter(FieldAssetImporter):
    def __init__(self,disc):
        self.disc=disc
        self.vram=[0]*(1024*512)
        self.textures={}

    def install(self,destination,configuration=0,*,audio_cache=None,battles=True):
        if configuration not in (0,1,2):raise ValueError('Only the Lahan, Blackmoon and first Yggdrasil world-map configurations are enabled.')
        destination=Path(destination)
        assets={}
        directory=self.disc.dirs[0x24]
        base=43+configuration*11
        prefix=f'worldmap-{configuration}'
        suffix=f'.{configuration}' if configuration else ''
        package=WorldMapPackage(self.disc,configuration);rules=package.rules
        if package.base!=base:raise ValueError('World-map configuration base changed.')
        music=lambda number:self.disc.file(self.disc.dirs[28]+18+number*2)
        if self.disc.file(directory+base+5-2)!=music(MAP_MUSIC) or self.disc.file(directory+base+8-2)!=music(MAP_BATTLE_MUSIC) or self.disc.file(directory+base+4-2)!=self.disc.file(self.disc.dirs[28]+17+40*2):
            raise ValueError('The world-map music no longer matches its field music and bank.')
        metadata=package.metadata
        for number in (base+3,base+2):
            data=unpack(self.disc.file(directory+number-2))
            count=struct.unpack_from('<I',data)[0]
            for offset in struct.unpack_from(f'<{count}I',data,4):
                magic,flags=struct.unpack_from('<2I',data,offset)
                if magic!=16:raise ValueError('Invalid world map TIM.')
                offset+=8
                for palette in ([True,False] if flags&8 else [False]):
                    size,x,y,width,height=struct.unpack_from('<I4H',data,offset)
                    if size!=12+width*height*2 or x+width>1024 or y+height>512:raise ValueError('Invalid world map texture extent.')
                    for row in range(height):self.vram[(y+row)*1024+x:(y+row)*1024+x+width]=struct.unpack_from(f'<{width}H',data,offset+12+row*width*2)
                    offset+=size
        self.texture_words=np.asarray(self.vram,dtype=np.uint16).reshape(512,1024)
        terrain_sector,terrain_size=self.disc.entries[directory+base+9-2]
        if terrain_size<256*2048:raise ValueError('Truncated world map terrain.')
        vertices=[];triangles=[];groups={};vertex_ids={};edges={}
        # Native half-plane material regions preserve the original collision
        # partition inside each cell, independently of its visual diagonal.
        origins,normals=rules.split_origins,rules.split_normals
        # Retail overlay 0x80094060 indexes the movement table. Its 1 entries
        # permit walking: the outer collision routine returns success when the
        # inner edge test returns 0 (0x800951d8..0x80095218). Row 1 is travel on foot.
        passable={terrain for terrain,allowed in enumerate(rules.passability[1]) if allowed}
        for chunk in range(256):
            data=self.disc.read(terrain_sector+chunk,0x710)
            chunk_x,chunk_z=chunk%16,chunk//16
            for tile in range(4):
                words=struct.unpack_from('<81I',data,tile*0x144)
                tile_x,tile_z=tile%2,tile//2
                for row in range(8):
                    for col in range(8):
                        word=words[row*9+col]
                        page=(word>>8)&7
                        status=128|((512+page*128)//64) if page<4 else 128|16|((384+(page-4)*128)//64)
                        texture=self.texture(status,(480+bool(word&0x800))*64)
                        group=groups.setdefault(texture,dict(texture=texture,vertices=[],uv=[],colors=[],cull='none',unshaded=True))
                        u,v=(word>>12)&240,(word>>16)&240
                        uv=[(u,v),(u+15,v),(u,v+15),(u+15,v+15)]
                        mirror=(word>>13)&3
                        if mirror&1:uv=[uv[1],uv[0],uv[3],uv[2]]
                        if mirror&2:uv=[uv[2],uv[3],uv[0],uv[1]]
                        points=[];ids=[]
                        cell_x=chunk_x*2048+tile_x*1024+col*128
                        cell_z=chunk_z*2048+tile_z*1024+row*128
                        for dx,dz in ((0,0),(1,0),(0,1),(1,1)):
                            height=words[(row+dz)*9+col+dx]&255
                            if height&128:height-=256
                            point=[(cell_x+dx*128)/64,-height/8,-(cell_z+dz*128)/64]
                            points.append(point)
                            key=tuple(point)
                            if key not in vertex_ids:vertex_ids[key]=len(vertices);vertices.append(point)
                            ids.append(vertex_ids[key])
                        material=int(package.materials[chunk_z*16+tile_z*8+row,chunk_x*16+tile_x*8+col])
                        low,high=(material>>4)&7,(material>>7)&7
                        for order in (((0,3,2),(0,1,3)) if word&0x8000 else ((0,1,2),(1,3,2))):
                            for corner in order:
                                group['vertices'].append(points[corner]);group['uv'].append([uv[corner][0]/256,uv[corner][1]/256]);group['colors'].append([1,1,1,1])
                            triangle=dict(vertices=[ids[c] for c in order],neighbours=[-1,-1,-1],walkable=True,source_material=material)
                            if low==high:triangle['blocked_classes']=0 if low in passable else 4
                            else:
                                ox,oz=origins[material&15];nx,nz=normals[material&15]
                                triangle['regions']=[dict(normal=[nx,-nz],origin=[cell_x/64+ox/32768,-cell_z/64-oz/32768],positive_blocked=0 if low in passable else 4,negative_blocked=0 if high in passable else 4)]
                            index=len(triangles);triangles.append(triangle)
                            for side in range(3):
                                edge=tuple(sorted((triangle['vertices'][side],triangle['vertices'][(side+1)%3])))
                                if edge in edges:
                                    other,other_side=edges.pop(edge);triangles[other]['neighbours'][other_side]=index;triangle['neighbours'][side]=other
                                else:edges[edge]=(index,side)
        models=[dict(blocks=[dict(groups=list(groups.values()))])]
        objects=[dict(id=0,model=0,position=[0,0,0],sprite=False),dict(id=1,model=-1,position=[0,0,0],sprite=True)]
        # Configurations with the Yggdrasil under player control also draw the party Gears of slots 1 and 2 (tasks 5 and 6)
        # once the party leaves the ship; their sprites are the members' (file character + 2, 80071d6c's neighbour table)
        # with the Gear banks below.
        followers=configuration>=2
        if followers:objects+=[dict(id=2,model=-1,position=[0,0,0],sprite=True),dict(id=3,model=-1,position=[0,0,0],sprite=True)]
        # Town/mountain landmarks use the original model placements.
        model_offset,model_end=struct.unpack_from('<2I',metadata,8)
        landmarks=self.model(metadata[model_offset:model_end])
        config=struct.unpack_from('<I',metadata,16)[0]
        for index in range(struct.unpack_from('<H',metadata,config)[0]):
            model,flags,x,y,z,rx,ry,rz=struct.unpack_from('<2H6h',metadata,config+2+index*16)
            if index==4:continue  # Original initialization hides this model.
            models.append(dict(blocks=[landmarks['blocks'][model]]))
            for group in models[-1]['blocks'][0]['groups']:group['cull']='none';group['unshaded']=True
            objects.append(dict(id=100+index,model=len(models)-1,position=[x/64,-y/64,z/64],rotation_radians=[-rx*math.tau/4096,ry*math.tau/4096,-rz*math.tau/4096],sprite=False))
        # An id without a record resolves to the map origin (0x80073508).
        entries=[dict(position=[0,0,0],layer=0,camera=0,facing=0)]
        for entry in package.entries:
            while len(entries)<=entry['id']:entries.append(dict(entries[0]))
            entries[entry['id']]=dict(position=[entry['x']/64,0,-entry['z']/64],layer=0,camera=0,facing=0)
        # The field scene carries the party on foot only: exit group 0.
        # Message regions (kind 4, 80094300) show their text while the party is inside and lead nowhere.
        kinds=dict(confirm=0,contact=1,message=4)
        if any(exit['kind'] not in kinds for exit in package.exit_groups[0]):raise ValueError('Untranslated opening world map exit type.')
        exits=[dict(x=exit['x']/64,z=-(exit['z']+exit['depth'])/64,width=exit['width']/64,depth=exit['depth']/64,field=exit['field']|exit['field_flags'],entry=exit['entry'],mode=exit['name'],kind=kinds[exit['kind']]) for exit in package.exit_groups[0]]
        # 80071d6c..80071d80: a party member's map Gear sprite is file Gear + 0x13 of the map directory (record +0xa0). The
        # sprite files are 19..35 (Gears 0..16); file 37, which Gear 18 would name, is code-like, so that Gear gets none.
        gear_ids=sorted(gear for gear in set(self.disc.initial_campaign_state()['assigned_gears'].values()) if 0<=gear<=35-0x13 and self.disc.file(directory+gear+0x13-2))
        document=dict(schema=1,presentation_hz=30,models=models,objects=objects,walkmeshes=[dict(vertices=vertices,triangles=triangles)],entries=entries,textures={},character_assets={'0':'worldmap-fei',**({str(character):f'worldmap-char-{character}' for character in range(1,11) if self.disc.file(directory+character)} if followers else {})},movement_classes=dict(player=4),gear_assets={str(gear):f'worldmap-gear-{gear}' for gear in gear_ids},source=dict(worldmap=configuration,metadata_sha256=hashlib.sha256(metadata).hexdigest()),worldmap_exits=exits)
        # 80073e30/800740b8: the minimap, drawn while campaign word +0x1842 is 0 (select toggles it).
        minimap=dict(rules.minimap);minimap['background']=self.minimap_texture(minimap['texture'])
        document['worldmap_minimap']=minimap
        for name,image in self.textures.items():
            filename=prefix+'-'+name+'.png';image.save(destination/filename);key=f'graphics/worldmap.{configuration}.'+name;raw=(destination/filename).read_bytes();assets[key]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest());document['textures'][name]=key
        assets.update(CharacterAssetImporter(self.disc.file(directory),motion_hz=60).install(destination,'worldmap-fei',(0,1)))
        if followers:
            for character in range(1,11):
                if self.disc.file(directory+character):assets.update(CharacterAssetImporter(self.disc.file(directory+character),motion_hz=60).install(destination,f'worldmap-char-{character}',(0,1)))
        for gear in gear_ids:assets.update(CharacterAssetImporter(self.disc.file(directory+gear+0x13-2),motion_hz=60).install(destination,f'worldmap-gear-{gear}',(0,1)))
        initial=self.disc.initial_campaign_state()
        # 8008c364 -> 8008c28c: the map draws a party member whose in-Gear byte (+0x22b1 + slot) is set with its Gear sprite.
        commands=[dict(type='party.graphics',args=dict(gears=True,shadow_scale=0)),dict(type='actor.character',args=dict(actor='1',asset=0)),dict(type='camera.geometry',args=dict(distance=rules.camera_distance/64,vertical_fov=math.degrees(2*math.atan(112/rules.projection)),azimuth=0,pitch=rules.camera_pitch*360/4096)),dict(type='camera.follow',args=dict(actor='1')),dict(type='screen.fade',args=dict(direction='in',ticks=15))]
        # 800725d8..80072628: an arrival from a field plays the map piece b+5 from its start at full volume; travel
        # mode 7 (Yggdrasil types 3 and 4, never in configurations 0 and 1) takes b+7 instead. b+5 is byte for byte
        # field music 40 with its bank 46 (b+4), in all nine story maps.
        commands.append(dict(type='music.play',args=dict(asset=str(MAP_MUSIC))))
        # 0x8009161c..0x80091648: the shoulder buttons move the camera heading target by 0x200 (45 degrees) at 0x40 per
        # frame, eight frames a step.
        commands.append(dict(type='camera.orbit_control',args=dict(enabled=True,step_radians=math.pi/4,ticks=8)))
        catalog=[dict(id='worldmap.init',auto_start=True,entry='done',enter_commands=commands,nodes={'done':dict(transitions=[dict(automatic=True,end='ready')])})]
        catalog.append(dict(id='worldmap.source_tick',auto_start=True,entry='wait',nodes={
            'wait':dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=1),**{'await':True})],to='update')]),
            'update':dict(transitions=[dict(automatic=True,commands=[dict(type='actor.update',args=dict(actor='1',continuous=True)),dict(type='worldmap.step',args={})],to='wait')])}))
        # 80071774..80071858: the map loop starts the battle the encounter owner chose, with entry mode 0
        # (8005954c), and the map resumes at the same place afterwards (arrival mode bit 0x8000).
        catalog.append(dict(id='worldmap.encounter',auto_start=True,repeatable=True,when=dict(path=['world_map_encounter','formation'],op='gte',value=0),entry='battle',nodes={
            # 800711b0..80071258: the map keeps its piece's handle (8004f2fc) and plays b+8, which is field music 29
            # (sequence and bank 38) in every map, at full volume. 800723a4..800723d0 and 80072644..800726bc on the
            # return stop it and resume the kept piece from its position, rising to full volume over 0xf0.
            'battle':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['battle_entry','selected'],value=0)],commands=[dict(type='music.play',args=dict(asset=str(MAP_BATTLE_MUSIC),suspend=True)),dict(type='battle.play',args=dict(resume=True),args_from=dict(asset=['world_map_encounter','formation'],source=['world_map_encounter','source']),**{'await':True})],to='returned')]),
            'returned':dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','worldmap.encounter']),commands=[dict(type='worldmap.returned',args={}),dict(type='music.resume',args=dict(volume=1,ticks=0xf0))],end='complete')])}))
        for index,exit in enumerate(exits):
            inside={'all':[dict(path=['world_map_control','group'],op='eq',value=0),dict(path=['entities','1','position','x'],op='gte',value=exit['x']),dict(path=['entities','1','position','x'],op='lte',value=exit['x']+exit['width']),dict(path=['entities','1','position','z'],op='gte',value=exit['z']),dict(path=['entities','1','position','z'],op='lte',value=exit['z']+exit['depth'])]}
            title=package.names[exit['mode']]
            leave=[dict(automatic=True,when={'not':inside},commands=[dict(type='screen.prompt',args=dict(visible=False))],end='left')]
            if exit['kind']!=4:leave.append(dict(automatic=True,when=dict(path=['input','buttons'],op='mask',value=32) if exit['kind']==0 else {},commands=[dict(type='field.change',args=dict(field=exit['field'],entry=exit['entry']),**{'await':True})],to='depart'))
            catalog.append(dict(id='worldmap.exit.'+str(index),auto_start=True,repeatable=True,when=inside,entry='prompt',enter_commands=[dict(type='screen.prompt',args=dict(text=title,visible=True))] if exit['kind'] in (0,4) else [],nodes={'prompt':dict(transitions=leave),**({} if exit['kind']==4 else {'depart':dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','worldmap.exit.'+str(index)]),end='departed')])})}))
        # Groups 1 (Gears, 8008cc48) and 2 (Yggdrasil, 8008f16c): the typed mover runs the exit test 80094238 and reports the
        # record it stands in and the circle that confirms it (8008c9b4, 8008faac); a message region (kind 4) shows its
        # text; a dock (kind 2) is the ship's own sequence (the owner refuses it).
        kind_names=dict(confirm=0,contact=1,dock=2,message=4)
        for group in (1,2):
            for index,exit in enumerate(package.exit_groups[group]):
                if exit['kind'] not in kind_names:raise ValueError(f'Untranslated world-map exit kind {exit["kind"]} in group {group}.')
                kind=kind_names[exit['kind']];flow=f'worldmap.exit.{group}.{index}'
                inside={'all':[dict(path=['world_map_control','group'],op='eq',value=group),dict(path=['world_map_control','record' if kind!=4 else 'group'],op='eq',value=index if kind!=4 else group)]}
                if kind==4:
                    # 80094300: the message shows while the mover stands in the region; the typed owner keeps no record for it.
                    inside={'all':[dict(path=['world_map_control','group'],op='eq',value=group)]+[dict(path=['entities','1','position',axis],op=op,value=value) for axis,op,value in (('x','gte',exit['x']/64),('x','lte',(exit['x']+exit['width'])/64),('z','gte',-(exit['z']+exit['depth'])/64),('z','lte',-exit['z']/64))]}
                leave=[dict(automatic=True,when={'not':inside},commands=[dict(type='screen.prompt',args=dict(visible=False))],end='left')]
                if kind in (0,1):leave.append(dict(automatic=True,when=dict(path=['world_map_control','confirmed'],op='eq',value=1) if kind==0 else {},commands=[dict(type='field.change',args=dict(field=exit['field']|exit['field_flags'],entry=exit['entry']),**{'await':True})],to='depart'))
                catalog.append(dict(id=flow,auto_start=True,repeatable=True,when=inside,entry='prompt',enter_commands=[dict(type='screen.prompt',args=dict(text=package.names[exit['name']],visible=True))] if kind in (0,2,4) else [],nodes={'prompt':dict(transitions=leave),**({} if kind not in (0,1) else {'depart':dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',flow]),end='departed')])})}))
        # 8008f918..8008f980: once the party sits in its Gears the leader is drawn as its Gear (8008c28c).
        if followers:
            for slot in (1,2):
                for character in range(11):
                    if character and not self.disc.file(directory+character):continue
                    catalog.append(dict(id=f'worldmap.follower.{slot}.{character}',auto_start=True,when={'all':[dict(path=['world_map_control','mounted'],op='eq',value=1),dict(path=['party',str(slot)],op='eq',value=character)]},entry='mount',nodes={'mount':dict(transitions=[dict(automatic=True,commands=[dict(type='actor.character',args=dict(actor=str(slot+1),asset=character))],end='mounted')])}))
        catalog.append(dict(id='worldmap.mounted',auto_start=True,when=dict(path=['world_map_control','mounted'],op='eq',value=1),entry='mount',nodes={'mount':dict(transitions=[dict(automatic=True,commands=[dict(type='actor.character',args=dict(actor='1',asset=0))],end='mounted')])}))
        # 8008fef8..8008ff38: a scripted Yggdrasil departure names its field when it is done.
        for mode,departure in rules.yggdrasil['departures'].items():
            catalog.append(dict(id='worldmap.departure.'+mode,auto_start=True,when=dict(path=['world_map_departure','finished'],op='eq',value=int(mode)),entry='leave',nodes={
                'leave':dict(transitions=[dict(automatic=True,commands=[dict(type='field.change',args=dict(field=departure['field'],entry=departure['entry']),**{'await':True})],to='depart')]),
                'depart':dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','worldmap.departure.'+mode]),end='departed')])}))
        entity=dict(enabled=True,initialized=True,update_tick=0,flags0=0x4000,flags4=0,destination=dict(x=0,z=0),dialogue_style=dict(x=0,y=0,width=0,height=0,flags=0))
        world=dict(vars={'0':7,'2':1},party=initial['party'],party_frame_mask=initial['party_frame_mask'],available_party=initial['available_party'],character_stats=initial['character_stats'],
            mounted={str(i):False for i in range(11)},assigned_gears=initial['assigned_gears'],inventory=initial['inventory'],inventory_slots=initial['inventory_slots'],gold=initial['gold'],ammunition_counters=initial['ammunition_counters'],random_seed=0,
            entities={'1':entity},initialized_count=1,requests={},input=dict(buttons=0,accumulated=0,pressed=0,serial=0))
        program=dict(schema=1,presentation_hz=30,catalog=catalog,world=world,source=dict(field=1024,worldmap=configuration,variable_signed={'0':True,'2':True}),errors=[])
        installed,missing=([],[]) if not battles else self.install_battles(destination,package,assets,audio_cache)
        # Encounters are armed only when every formation the map can select here is installed; a partial
        # table would either stop the scene or change the retail odds.
        # The party leader's retail walking speed (WorldMapRules.foot_speed, map units per 30 Hz frame).
        program['worldmap_travel']=dict(foot_speed=rules.foot_speed*30/64)
        program['worldmap_encounters']=dict(package=f'worldmap.{configuration}.package',armed=bool(battles and installed and not missing),installed=installed,missing=missing)

        for key,filename,value in [('field.1024'+suffix,prefix+'.json',document),('field.1024.events'+suffix,prefix+'-events.json',program)]:
            raw=(json.dumps(value,separators=(',',':'))+'\n').encode();(destination/filename).write_bytes(raw);assets[key]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=document['source'])
        assets.update(package.install(destination))
        from .audio_assets import AudioAssetImporter
        assets.update(AudioAssetImporter.install(self.disc,destination,{('music',MAP_MUSIC),('music',MAP_BATTLE_MUSIC)},cache=audio_cache))
        return assets

    def minimap_texture(self,texture):
        """The 4-bit minimap page as drawn by its semi-transparent abr 0 polygon: palette entries with the STP bit are
        averaged with the screen (B/2 + F/2, stored as alpha 128), the others replace it, and 0x0000 is not drawn."""
        from PIL import Image
        page,clut=texture['page'],texture['clut'];u,v,width,height=texture['uv']
        if (page>>7)&3:raise ValueError('The minimap page is not 4-bit.')
        tx,ty=(page&15)*64,((page>>4)&1)*256;px,py=(clut&63)*16,clut>>6
        palette=self.texture_words[py,px:px+16].astype(np.uint32)
        x=np.arange(u,u+width)[None,:];y=np.arange(v,v+height)[:,None]
        indices=(self.texture_words[y+ty,tx+x//4]>>((x%4)*4))&15;words=palette[indices]
        pixels=np.empty((height,width,4),dtype=np.uint8)
        for channel,shift in enumerate((0,5,10)):pixels[:,:,channel]=((words>>shift)&31)*255//31
        pixels[:,:,3]=np.where(words==0,0,np.where(words&0x8000,128,255))
        key=f'minimap-{page:04x}-{clut:04x}';self.textures[key]=Image.fromarray(pixels,'RGBA');return key

    @staticmethod
    def selectable_formations(package):
        """(region, formation) pairs a party on foot can meet while this map is the selected one."""
        rules=package.rules;thresholds=rules.progress_thresholds;configuration=package.configuration
        first=thresholds[configuration-1] if configuration else 0;last=(thresholds[configuration] if configuration<8 else 0x7fff)-1
        rows=sorted({rules.encounter_row(progress) for progress in (first,last,*(stage for stage in rules.encounter_stages if first<=stage<=last))})
        return [(region,formation) for region in package.foot_regions() for formation in range(16) if any(package.regions[region]['weights'][row][formation] for row in rows)]

    def install_battles(self,destination,package,assets,audio_cache):
        """Install the map's battles through the normal encounter importer, one source per region."""
        import tempfile
        from .battle_assets import BattleAssetImporter
        from .worldmap_package import WORLD_MAP_ENCOUNTER_SOURCE
        installed=[];missing=[];regions={}
        for region,formation in self.selectable_formations(package):regions.setdefault(region,[]).append(formation)
        for region,formations in sorted(regions.items()):
            source=WORLD_MAP_ENCOUNTER_SOURCE+package.configuration*16+region;usable=[]
            roster=getattr(BattleAssetImporter(self.disc,source,formations[0]),'roster',None)
            if roster is not None and getattr(roster,'mounted',False):
                # A mounted party (configuration 2: the party leaves the Yggdrasil in its Gears) installs one formation
                # at a time, each its own complete battle; a failure leaves that formation out and the map unarmed.
                for formation in formations:
                    try:assets.update(BattleAssetImporter(self.disc,source,formation).install(destination,audio_cache=audio_cache));usable.append(formation)
                    except Exception as error:missing.append(dict(source=source,region=region,formation=formation,error=(type(error).__name__+': '+str(error)).splitlines()[0]))
                installed.extend(dict(source=source,region=region,formation=formation) for formation in usable)
                continue
            with tempfile.TemporaryDirectory(prefix='xeno-worldmap-battle-') as temporary:
                for formation in formations:
                    try:BattleAssetImporter(self.disc,source,formation).install(Path(temporary)/str(formation),audio_cache=audio_cache,encounters=(formation,));usable.append(formation)
                    # Any conversion failure leaves the formation out and the map unarmed; the reason is installed with it.
                    except Exception as error:missing.append(dict(source=source,region=region,formation=formation,error=(type(error).__name__+': '+str(error)).splitlines()[0]))
            if usable:assets.update(BattleAssetImporter(self.disc,source,usable[0]).install(destination,audio_cache=audio_cache,encounters=tuple(usable)))
            installed.extend(dict(source=source,region=region,formation=formation) for formation in usable)
        return installed,missing

    @staticmethod
    def install_packages(disc,destination):
        """Typed tables of all nine story maps; the scene itself is installed per verified configuration."""
        assets={}
        for configuration in range(9):assets.update(WorldMapPackage(disc,configuration).install(destination))
        return assets
