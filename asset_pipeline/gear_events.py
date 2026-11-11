"""Translate verified Gear action instructions into native shared event graphs.

Pose interpolation uses native animation blending; logical waits remain shared
engine events. Untranslated motion/effect instructions reject the action. This
is deliberately separate from merely extracting meshes or pose animations.
Format reference: Noah's MIT mecha loader; the owned US battle overlay supplies
the Battle-specific instruction semantics.
"""
import hashlib
import math
import struct


class GearEventCompiler:
    @staticmethod
    def timed_events(data,offset,count):
        """Decode verified retail animation records at installation time.

        Record sizes and fields are checked against the owned US Battle
        overlay's dispatch at 0x800ae2a4. These records are conversion input,
        never bytecode for a runtime interpreter. Unknown types reject export.
        """
        if count<0:raise ValueError('Invalid Gear event count.')
        events,previous = [],-1
        for _ in range(count):
            if offset<0 or offset+3>len(data):raise ValueError('Truncated timed Gear event.')
            frame,kind = struct.unpack_from('<hB',data,offset)
            # Types 3 and 4 share handler 800ae824 (table 8007075c): one emitter record whose mode byte
            # (type-3, stored at +2 by 800a32d8) selects screen (0) or world (1) samples.
            length = {1:20,2:18,3:28,4:28,5:8,6:4,7:6,8:10}.get(kind)
            if length is None:raise ValueError(f'Untranslated timed Gear event type {kind}.')
            if kind in (2,3,4):
                if offset+6>len(data):raise ValueError('Truncated timed Gear ribbon event.')
                if not data[offset+4]:length=6
            if offset+length>len(data):raise ValueError('Truncated timed Gear event.')
            if frame<0 or frame<previous:raise ValueError('Gear event frames are not ordered.')
            previous = frame
            raw = data[offset:offset+length]
            event = dict(frame=frame,type=kind,source=dict(offset=offset,bytes=raw.hex()))
            if kind==2:
                event.update(slot=raw[3],enabled=bool(raw[4]))
                if event['enabled']:event.update(detached=bool(raw[5]),bone=raw[6],color=list(raw[7:10]),offset=list(struct.unpack_from('<3h',raw,10)),radius=struct.unpack_from('<H',raw,16)[0])
            elif kind==6:pass # Retail 800aeaa4 publishes hit displays, then advances four bytes.
            elif kind in (3,4):
                event.update(slot=raw[3],enabled=bool(raw[4]))
                if event['enabled']:event.update(bone=raw[5],interval=raw[6],lifetime=raw[7],initial_color=list(raw[8:11]),end_color=list(raw[11:14]),start=list(struct.unpack_from('<3h',raw,14)),end=list(struct.unpack_from('<3h',raw,20)),semitransparent=bool(raw[26]))
            elif kind==7:event.update(bone=raw[4],visible=bool(raw[5]&1))
            elif kind==5:event.update(sound=raw[3],filter_flags=raw[4],bank_selector=raw[5],secondary_sound=raw[6],variant=raw[7])
            elif kind==8:event.update(filter_flags=raw[3],animated=bool(raw[4]),reactions=list(raw[5:10]))
            else:
                event.update(animation=raw[3],filter_flags=raw[4],bone=raw[5],offset=list(struct.unpack_from('<3h',raw,6)),placement=raw[12],absolute_yaw=bool(raw[13]),yaw=struct.unpack_from('<h',raw,14)[0],scale=struct.unpack_from('<h',raw,16)[0],auxiliary_bundle=bool(raw[18]),flags=raw[19])
            events.append(event)
            offset+=length
        return events,offset

    @classmethod
    def pose_events(cls,data):
        if len(data)<24:raise ValueError('Truncated Gear pose header.')
        count = struct.unpack_from('<h',data,18)[0]
        if count<=0:return []
        offset = struct.unpack_from('<I',data,20)[0]
        return cls.timed_events(data,offset,count)[0]

    @classmethod
    def pose_program(cls,rig,index,actor,bank=None,loop=False,*,sound_variant,context=None):
        """Compile pose playback and verified timed records to native flows.

        This is a presentation program, not a replacement for its enclosing
        battle action. Unknown effects/reactions/voice variants remain explicit
        conversion failures until their corresponding native owners exist.
        """
        from .rig_assets import RigAssetImporter
        # Battle overlay 800ae958..800aea64 has alternate step/voice branches.
        # This presentation program binds context zero explicitly; it must not
        # silently reuse that program for one of the unconverted contexts.
        if type(sound_variant) is not int or sound_variant!=0:raise ValueError('Untranslated Gear pose sound context.')
        if type(index) is not int or index<0 or (bank is not None and index<64):raise ValueError('Invalid Gear pose index.')
        actor=str(actor)
        animation=rig.parts(rig.data2[-2])
        poses=rig.parts(animation[0]) if bank is None else rig.parts(rig.parts(rig.parts(rig.auxiliary_data[bank])[0])[0])
        data=poses[index if bank is None else index-64]
        records=cls.pose_events(data)
        duration=struct.unpack_from('<H',data,2)[0]
        final_frame=max(1,duration if loop else duration-1)
        program=cls.timeline_program(rig,records,final_frame,actor,bank,loop=loop,sound_variant=sound_variant,context=context,identifier=f'gear.{actor}.pose.{bank}.{index}')
        name=('pose_'+str(index) if bank is None else f'bank{bank}_pose{index}')+('_loop' if loop else '')
        args=dict(actor=str(actor),clips=[name],loop=loop)
        motion=RigAssetImporter.root_motion(rig,data,loop)
        if motion is not None:args['root_motion']=motion
        program['catalog'][0]['enter_commands']=[dict(type='rig.animation',args=args)]
        program['source']=dict(actor=str(actor),pose=index,bank=bank,loop=loop,sound_variant=sound_variant,pose_sha256=hashlib.sha256(data).hexdigest())
        return program

    @classmethod
    def timeline_program(cls,rig,records,final_frame,actor,bank=None,*,loop=False,sound_variant,context=None,identifier):
        """Translate an authored timed stream, including inline action streams.

        Effect/reaction requests are install-time IR until the battle compiler
        resolves their assets and concrete recipients. They never reach runtime.
        """
        if sound_variant!=0:raise ValueError('Untranslated Gear pose sound context.')
        actor=str(actor)
        sample_ticks=60//getattr(rig,'ANIMATION_RATE',30)
        if any(record['frame']>final_frame or loop and record['frame']==final_frame for record in records):raise ValueError(f'A Gear event lies outside its pose timeline: {identifier} final={final_frame} frames={[record["frame"] for record in records]}.')
        nodes={}
        requests=set()
        links=rig.data1[2]
        frame=0
        for number,record in enumerate(records):
            key=f'record.{number}'
            following=f'record.{number+1}' if number+1<len(records) else 'finish'
            if record['frame']>frame:
                nodes[key]=dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=(record['frame']-frame)*sample_ticks),**{'await':True})],to=key+'.waiting')])
                nodes[key+'.waiting']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),to=key+'.emit')])
                key+='.emit'
            frame=record['frame']
            commands=[]
            branches=None
            if record['type']==2:
                if record['slot']>1:raise ValueError('Invalid original Gear light slot.')
                light=str(99000+record['slot'])
                if record['enabled']:
                    if record['detached']:raise ValueError('Untranslated detached Gear light.')
                    commands.append(dict(type='actor.attach',args=dict(actor=light,target=actor,node='Bone'+str(record['bone']-1) if record['bone'] else 'Gear',offset=[record['offset'][0]/64,-record['offset'][1]/64,record['offset'][2]/64],follow=True)))
                commands.append(dict(type='light.point',args=dict(actor=light,enabled=record['enabled'],color=[v/255 for v in record.get('color',[0,0,0])],radius=record.get('radius',0)/64)))
            elif record['type']==6:
                # An event's action evaluated no attack (see opcode 3f): it has no hit display.
                if context is not None and context.get('cinematic_without_damage_display',False):
                    nodes[key]=dict(transitions=[dict(automatic=True,to=following)])
                    continue
                if context is None or 'damage_type' not in context:raise ValueError('Unresolved timed Gear hit display.')
                nodes[key]=dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=['battle','display','requested'],value=1)],to=following)])
                continue
            elif record['type']==7:
                bone=record['bone']
                if bone*4>len(links):raise ValueError('Timed Gear visibility references an absent bone.')
                if bone and struct.unpack_from('<h',links,(bone-1)*4)[0]>=0:
                    commands.append(dict(type='rig.part_visible',args=dict(actor=actor,part=f'Part{bone-1}',visible=record['visible'])))
            elif record['type'] in (3,4):
                # Retail 800ae824..800ae938 configures the rig's strip emitter.
                # Type 4 (mode 1) samples world-space bone endpoints (800a05a0..800a07e8,
                # MVMVA); type 3 (mode 0) samples their projected screen points instead
                # (800a0368..800a059c, RTPS), and 800a2fd8 draws those pieces (+0e = 0)
                # with the stored screen coordinates in the first ordering-table slot, in
                # front of the scene. Existing strips continue fading after a stop.
                args=dict(actor=actor,slot=record['slot'],enabled=record['enabled'])
                if record['type']==3 and record['enabled']:args['screen_space']=True
                if record['enabled']:
                    if record['lifetime']<1 or max(1,min(record['interval'],7))>record['lifetime']:raise ValueError('Unverified Gear ribbon sampling interval.')
                    if record['bone']*4>len(links):raise ValueError('Gear ribbon references an absent bone.')
                    if not record['semitransparent']:raise ValueError('Untranslated opaque Gear ribbon blending.')
                    args.update(anchor='Bone'+str(record['bone']-1) if record['bone'] else 'Gear',
                        start=[record['start'][0]/64,-record['start'][1]/64,record['start'][2]/64],
                        end=[record['end'][0]/64,-record['end'][1]/64,record['end'][2]/64],
                        initial_color=[v/255 for v in record['initial_color']],end_color=[v/255 for v in record['end_color']],
                        interval=max(1,min(record['interval'],7)),lifetime=record['lifetime'],period=1,fade_period=sample_ticks,color_fraction_bits=6)
                commands.append(dict(type='rig.ribbon',args=args))
            elif record['type']==5:
                if record['variant'] not in (0,1,2):raise ValueError('Untranslated timed Gear voice variant.')
                excluded=[state for state,bit in enumerate((1,1,8,8,4,2)) if record['filter_flags']&bit]
                # Retail 800b12d0 permits all states for mask zero. A nonzero
                # mask permits only source result types 0..5, excluding each
                # type whose dispatch bit is present in the record.
                allowed={'all':[dict(path=['pose','hit_type'],op='gte',value=0),dict(path=['pose','hit_type'],op='lt',value=6),{'not':dict(path=['pose','hit_type'],op='in',value=excluded)}]} if record['filter_flags'] else {}
                branches=[]
                sounds=[]
                for sound in [record['sound']]+([record['secondary_sound']] if record['secondary_sound'] else []):
                    selector=record['bank_selector']
                    if selector==0:asset,kind,resource=f'resident.{sound}','sound',sound
                    elif selector==1:
                        model=getattr(rig,'base_sound_source',{'battle-weltall':0,'battle-enemy0':1,'battle-enemy2':2,'battle-enemy1':3}.get(rig.resource))
                        if model is None:raise ValueError('Unverified timed Gear base sound source.')
                        asset,kind,resource=f'gear.base.{getattr(rig,"base_sound_name",rig.resource)}.{sound}',getattr(rig,'base_sound_kind','gear_base_sound'),model*256+sound
                    elif selector==2 and bank is not None:asset,kind,resource=f'gear.aux.{bank}.{sound}','gear_sound',bank*256+sound
                    else:raise ValueError('Unresolved timed Gear sound bank.')
                    requests.add((kind,resource,'sound/'+asset))
                    sounds.append(dict(type='sound.play',args=dict(asset=asset,channel=3+len(sounds),pan=0.0),args_from=dict(volume=['pose','volume'])))
                branches.append(dict(automatic=True,when=allowed,commands=sounds,to=following))
                if record['filter_flags']:branches.append(dict(automatic=True,when={'not':allowed},to=following))
            elif record['type'] in (1,8) and context is not None:
                excluded=[state for state,bit in enumerate((1,1,8,8,4,2)) if record['filter_flags']&bit]
                allowed={'all':[dict(path=['pose','hit_type'],op='gte',value=0),dict(path=['pose','hit_type'],op='lt',value=6),{'not':dict(path=['pose','hit_type'],op='in',value=excluded)}]} if record['filter_flags'] else {}
                command=dict(type='compiler.gear_effect' if record['type']==1 else 'compiler.gear_reaction',args=dict(actor=actor,bank=bank,record=record,context=context))
                branches=[dict(automatic=True,when=allowed,commands=[command],to=following)]
                if record['filter_flags']:branches.append(dict(automatic=True,when={'not':allowed},to=following))
            else:raise ValueError(f"Untranslated timed Gear pose effect type {record['type']}.")
            nodes[key]=dict(transitions=branches if branches is not None else [dict(automatic=True,commands=commands,to=following)])
        entry='record.0' if records else 'finish'
        if final_frame==frame:
            nodes['finish']=dict(transitions=[dict(automatic=True,**(dict(to=entry) if loop else dict(end='complete')))])
        else:
            nodes['finish']=dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=(final_frame-frame)*sample_ticks),**{'await':True})],to='finish.waiting')])
            ending=dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]))
            ending.update(dict(to=entry) if loop else dict(end='complete'))
            nodes['finish.waiting']=dict(transitions=[ending])
        flow=dict(id=identifier,**(dict(source=dict(damage_type=context['damage_type'])) if context is not None and 'damage_type' in context else {}),start_action='pose.start',repeatable=True,entry=entry,journal_transitions=False,nodes=nodes,
            end_when=[dict(when=dict(path=['pose','active'],value=False),reason='stopped')],end_commands=[dict(type='rig.stop',args=dict(actor=actor))])
        return dict(schema=1,catalog=[flow],actions={'pose.start':dict(effects=[dict(op='set',path=['pose','active'],value=True)]),'pose.stop':dict(effects=[dict(op='set',path=['pose','active'],value=False)])},world=dict(pose=dict(active=False,hit_type=0,volume=1.0)),configuration=dict(journal_lifecycle=False),audio_requests=sorted(requests))

    def __init__(self,rig,action,actor,bank=None,target=None,*,origin=None,context=None,identity=None,script_rig=None):
        self.rig,self.action,self.actor,self.bank = rig,action,str(actor),bank
        self.target = None if target is None else str(target)
        self.origin = self.actor if origin is None else str(origin)
        self.context = context or {}
        self.animation = rig.parts(rig.data2[-2])
        self.poses = rig.parts(self.animation[0])
        self.extra = None if bank is None else rig.parts(rig.parts(rig.auxiliary_data[bank])[0])
        if action<0x50:
            table = script_rig.parts(script_rig.data2[-2]) if script_rig is not None else self.animation
            # Retail 800aa994..800aa9b4 indexes the action pointers behind the
            # pose entry (object +8 = container +8, set at 800a9450) without a
            # bound. The word after the last action is the container's end
            # offset, where the rig's sound section begins; what a Gear does
            # with that as a program is not established. Sword Seraph (set 74
            # type 0) has actions 0..47 and its decision routine casts its
            # prepared ability with animation 48, the cast action that the
            # party Gears and sets 44, 72 and 73 carry in that slot.
            if not 0<=action<len(table)-1:raise ValueError(f'Gear action {action} lies past the {len(table)-1} actions of its rig.')
            self.code = table[action+1]
        elif self.extra is not None:
            self.code = self.extra[action-0x50+1]
        else:raise ValueError('The action requires an auxiliary animation resource.')
        self.id = identity or f'gear.{actor}.action.{action}'
        self.initial_bank = bank

    def subtree(self,bone):
        """Bones whose parent chain reaches `bone`, including it (retail 800af180)."""
        links=self.rig.data1[2]
        if bone*4>len(links):raise ValueError('A Gear part references an absent bone.')
        pending,selected=[bone],[]
        while pending:
            current=pending.pop()
            if current in selected:raise ValueError('Cyclic Gear part hierarchy.')
            selected.append(current)
            for child in range(len(links)//4,0,-1):
                if struct.unpack_from('<h',links,(child-1)*4+2)[0]+1==current:pending.append(child)
        return selected

    def parts(self,bones=None):
        """Installed geometry parts for bones that own a mesh."""
        links=self.rig.data1[2]
        return [f'Part{bone-1}' for bone in (range(1,len(links)//4+1) if bones is None else bones) if bone and struct.unpack_from('<h',links,(bone-1)*4)[0]>=0]

    def compile(self):
        sample_ticks=60//getattr(self.rig,'ANIMATION_RATE',30)
        nodes,contexts,spans,pending = {},{},{},[(0,self.initial_bank,False,self.actor,getattr(self,'context',{}).get('ability_resource'))]
        extra_flows=[]
        loop_indices={}
        extra_world={}
        audio_requests=set()
        timelines={}
        callback_targets={'distance':set(),'timer':set(),'ground':set()}
        # Install-time clock for the two retail waits that poll a periodic
        # flag (looping OP21, OP69): what each instruction does to the camera
        # tracks and the looping pose phase, its successors, and the wait
        # commands whose length is resolved after the whole action is decoded.
        clock_ops,clock_edges,clock_waits,clock_async={},{},{},set()
        bone_tracks,bone_releases,group_waits=[],[],[]
        links=self.rig.data1[2]
        resource=['rig_resources',self.actor]
        context=getattr(self,'context',{})
        origin=getattr(self,'origin',self.actor)
        geometry=context.get('actors',{})
        def literal(value):
            # Retail 800aefd4: FC selects byte +21, the Gear a detached part
            # was copied from; other literals are battle slots.
            if value==0xfc:
                source=geometry.get(self.actor,{}).get('clone_of')
                if source is None:raise ValueError('Gear selector FC outside a detached part.')
                return source[0]
            if value>=13:raise ValueError(f'Unverified Gear actor selector {value:#x}.')
            return str(value)
        def pose(index,hold=False,loop=False):
            if index>=0xfe:
                if getattr(self.rig,'default_pose_dynamic',False):raise ValueError('Untranslated context-dependent Gear idle pose.')
                index=self.rig.default_pose
            if index>=0x40:
                if self.extra is None:raise ValueError('A Gear pose requires its original auxiliary resource.')
                records = self.rig.parts(self.extra[0])
                if not 0<=index-0x40<len(records):raise ValueError('The Gear action references an absent pose.')
                data = records[index-0x40]
                name = f'bank{self.bank}_'+('frame' if hold else 'pose')+str(index)
            else:
                if not 0<=index<len(self.poses):raise ValueError('The Gear action references an absent pose.')
                data = self.poses[index]
                name = ('frame_' if hold else 'pose_')+str(index)
            if loop and not hold:name+='_loop'
            if len(data)<24:raise ValueError('The Gear action references an absent pose.')
            return name,data
        while pending:
            pc,bank,wait_looping,controlled,ability=pending.pop()
            if pc in contexts:
                if contexts[pc][0]!=bank or contexts[pc][2]!=controlled or contexts[pc][3]!=ability:raise ValueError('Incompatible Gear action branch state.')
                continue
            if pc<0 or pc+2>len(self.code):raise ValueError('Invalid Gear action branch.')
            if any(start<pc<end for start,end in spans.items()):raise ValueError('Gear branch overlaps an instruction.')
            contexts[pc]=(bank,wait_looping,controlled,ability)
            self.bank=bank
            self.extra=None if bank is None else self.rig.parts(self.rig.parts(self.rig.auxiliary_data[bank])[0])
            word = struct.unpack_from('<H',self.code,pc)[0]
            op,arg = word&255,word>>8
            # OP4A with a literal slot (800ace70 -> 800acfd8) writes the X/Z of the object OP1F selected (s4), so it
            # also places a foreign Gear; FB and the relative selectors resolve against that object (800af438 with
            # a0=s4) and are not converted there.
            if controlled!=self.actor and op not in (0x1f,0x27,0x40,0x48,0x6d) and not (op==0x4a and arg<13):raise ValueError(f'Unconverted instruction {op:#x} at {pc:#x} on a selected foreign Gear.')
            commands,effects,length,blocking,terminal = [],[],2,False,False
            branches=None
            guard=None
            completion_effects=[]
            clock=None
            if op in (0,2,3):
                terminal=True
                if op==0:guard={'not':{}} # Park until an authored callback or replacement interrupts.
            elif op==1:
                length=4
                if pc+length>len(self.code):raise ValueError('Truncated Gear frame wait.')
                # Retail 800ab11c advances when counter >= operand, using the
                # 30 Hz bone-update count, not render-frame delta or > operand.
                ticks=max(1,struct.unpack_from('<H',self.code,pc+2)[0]*sample_ticks)
                blocking=True
                commands.append(dict(type='wait',args=dict(ticks=ticks),**{'await':True}))
                clock=('elapse',ticks if ticks>=sample_ticks else None)
            elif op==4:
                from .xenogears_disc import unpack
                overlay = unpack(self.rig.disc.file(self.rig.disc.dirs[1]+0x10-2))
                if hashlib.sha256(overlay).hexdigest()!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified Battle auxiliary-resource table.')
                length = 4
                if pc+length>len(self.code):raise ValueError('Truncated Gear resource binding.')
                selector = struct.unpack_from('<H',self.code,pc+2)[0]
                if selector>16:raise ValueError('Unverified Gear auxiliary-resource selector.')
                bank = overlay[0x800c3530-0x8006faf0+selector]+arg
                if bank not in self.rig.auxiliary_data:raise ValueError(f'Gear auxiliary resource {bank} was not converted.')
                self.bank = bank
                self.extra = self.rig.parts(self.rig.parts(self.rig.auxiliary_data[bank])[0])
                effects = [dict(op='set',path=['rig_resources',self.actor,'bank'],value=bank),dict(op='set',path=['rig_resources',self.actor,'ready'],value=True)]
            elif op==5:
                if self.extra is None:raise ValueError('Gear auxiliary setup has no converted resource.')
                # Texture/pose uploads were converted to this native prefab at
                # install time. No source VRAM transfer runs during gameplay.
                effects = [dict(op='set',path=['rig_resources',self.actor,'ready'],value=True)]
            elif op in (7,0x6c,0x72):
                # Retail resets its streaming allocator or waits for CD loading.
                # Installed immutable ability resources are resident before play.
                pass
            elif op==0x71:
                length=4
                if arg:raise ValueError('Unconverted Gear ability-resource channel.')
                ability=struct.unpack_from('<H',self.code,pc+2)[0]
                if ability>=512:raise ValueError('Invalid Gear ability resource.')
            elif op==0x73:
                if ability is None:raise ValueError('A Gear ability needs its original resource binding.')
                commands.append(dict(type='compiler.gear_effect',args=dict(actor=self.actor,ability=ability,context=dict(origin=origin,target=self.target,**(dict(damage_type=context['damage_type']) if 'damage_type' in context else {}),**(dict(cinematic_without_damage_display=True) if context.get('cinematic_without_damage_display',False) else {})))))
            elif op==6:
                effects = [dict(op='set',path=['rig_resources',self.actor,'bank'],value=None),dict(op='set',path=['rig_resources',self.actor,'ready'],value=False)]
            elif op in (8,0x0a):
                if arg:raise ValueError(f'Untranslated selective Gear track release at {pc:#x}')
                commands.append(dict(type='rig.stop',args=dict(actor=self.actor)))
                clock=('pose',None)
                if op==0x0a:bone_releases.append(pc)
            elif op==0x0c:commands.append(dict(type='actor.motion_reset',args=dict(actor=self.actor)))
            elif op==0x0e:commands.append(dict(type='rig.root_stop',args=dict(actor=self.actor)))
            elif op==0x0f:
                commands.append(dict(type='camera.restore',args={}))
                clock=('camera',False)
            elif op==0x10:
                wait_looping=False
                name,_ = pose(arg,True)
                commands.append(dict(type='rig.animation',args=dict(actor=self.actor,clips=[name],loop=True)))
                effects.append(dict(op='set',path=['rig_resources',self.actor,'wait_mode'],value='blend'))
                clock=('pose',None)
            elif op==0x11:
                length = 4
                if pc+length>len(self.code):raise ValueError('Truncated Gear pose binding.')
                control = struct.unpack_from('<H',self.code,pc+2)[0]
                if control&~0x100:raise ValueError(f'Untranslated Gear animation track group at {pc:#x}')
                name,data = pose(arg,loop=bool(control&0x100))
                if struct.unpack_from('<h',data,18)[0] and not geometry:raise ValueError(f'Untranslated timed Gear pose effects at {pc:#x}')
                commands.append(dict(type='rig.animation',args=dict(actor=self.actor,clips=[name],loop=bool(control&0x100))))
                from .rig_assets import RigAssetImporter
                motion=RigAssetImporter.root_motion(self.rig,data,bool(control&0x100))
                if motion is not None:commands[-1]['args']['root_motion']=motion
                wait_looping=bool(control&0x100)
                # Retail 800a24b8..800a24d0: a looping pose keeps header +2 as
                # its track duration (one less when it plays once), so its
                # tracks wrap every `duration` bone updates from this instruction.
                clock=('pose',struct.unpack_from('<H',data,2)[0]*sample_ticks if wait_looping else None)
                effects.append(dict(op='set',path=['rig_resources',self.actor,'wait_mode'],value='clip'))
                if geometry:
                    if struct.unpack_from('<h',data,18)[0]>0:
                        index=self.rig.default_pose if arg>=0xfe else arg
                        timeline_bank=bank if index>=64 else None
                        timeline_id=f'{self.id}.pose.{timeline_bank}.{index}.{int(wait_looping)}'
                        if timeline_id not in timelines:
                            timeline=self.pose_program(self.rig,index,self.actor,timeline_bank,wait_looping,sound_variant=0,context=dict(origin=origin,target=self.target,**(dict(damage_type=context['damage_type']) if 'damage_type' in context else {}),**(dict(cinematic_without_damage_display=True) if context.get('cinematic_without_damage_display',False) else {})))
                            timeline['catalog'][0].pop('enter_commands',None)
                            timelines[timeline_id]=timeline
                        commands.append(dict(type='compiler.gear_timeline',args=dict(actor=self.actor,timeline=timeline_id)))
                    else:
                        # No authored records means the source disables its
                        # timed stream; an empty native timer loop adds work
                        # and can keep stale records alive after recovery.
                        commands.append(dict(type='compiler.gear_timeline_stop',args=dict(actor=self.actor)))
                    effects.append(dict(op='set',path=resource+['step'],value=abs(int(struct.unpack_from('<h',data,16)[0]*self.rig.scale))/64))
            elif op==0x13:
                length = 6
                if pc+length>len(self.code):raise ValueError('Truncated Gear pose interpolation.')
                frame,mode,repeat,ticks = struct.unpack_from('<4B',self.code,pc+2)
                if arg or mode or repeat:raise ValueError(f'Untranslated Gear interpolation mode at {pc:#x}')
                name,_ = pose(frame,True)
                wait_ticks = ticks*sample_ticks
                wait_looping=False
                clock=('pose',None)
                commands.append(dict(type='rig.animation',args=dict(actor=self.actor,clips=[name],loop=True,blend_ticks=wait_ticks,pose_transition=True,rotation_order='xyz')))
                effects.append(dict(op='set',path=['rig_resources',self.actor,'wait_mode'],value='blend'))
                if geometry:commands.append(dict(type='compiler.gear_timeline_stop',args=dict(actor=self.actor)))
            elif op==0x19:
                # Battle 800abbf8 -> 800aeeec stores -1 in the Gear's timed
                # event frame (+0x98); 800ae2b8 then stops reading its stream.
                if not geometry:raise ValueError('A Gear timed-event stop requires its battle geometry.')
                commands.append(dict(type='compiler.gear_timeline_stop',args=dict(actor=self.actor)))
            elif op==0x21:
                if arg not in (0,3,0xfe):raise ValueError(f'Untranslated Gear animation wait group at {pc:#x}')
                group_waits.append((pc,arg))
                if wait_looping and arg==0:
                    # Retail 800ac058 repeats only while the last bone update
                    # reported bit0 (a group-`arg` track still short of its
                    # duration, 800a1004). A looping track that reaches its
                    # duration restarts and reports bit2 instead (800a0fac..
                    # 800a0fdc), so the wait ends on the update where the pose
                    # wraps: `duration` updates after OP11 (which invalidates
                    # the flags, 800ab650) and every `duration` after that.
                    # The VM runs once per bone update at the retail cadence
                    # (800aad90), so the phase is known wherever only frame
                    # waits separate the two instructions; anything else is
                    # rejected when the clock is resolved below.
                    blocking=True
                    commands.append(dict(type='wait',args=dict(ticks=0),**{'await':True}))
                    clock=('cycle_wait',);clock_waits[pc]=commands[-1]
                elif arg==3:
                    # Every accepted OP11/13 track has group0. The original
                    # bone updater reports group3 complete when it has no tracks.
                    pass
                else:
                    blocking = True
                    commands.append(dict(type='actor.turn_wait' if arg==0xfe else 'rig.wait',args=dict(actor=self.actor),args_from={} if arg==0xfe else dict(mode=['rig_resources',self.actor,'wait_mode']),**{'await':True}))
            elif op==0x24:commands.append(dict(type='actor.rig_visible',args=dict(actor=self.actor,visible=bool(arg&1))))
            elif op==0x25:
                length=10
                packed=struct.unpack_from('<H',self.code,pc+2)[0];selector=packed&255;bone=packed>>8
                if arg&~2:raise ValueError('Unconverted relative Gear attachment placement.')
                child=self.target if selector==0xff else origin if selector==0xfe else self.actor if selector==0xfd else literal(selector)
                if child is None or child not in geometry:raise ValueError('Unresolved Gear attachment actor.')
                x,y,z=struct.unpack_from('<3h',self.code,pc+4)
                commands.append(dict(type='actor.attach',args=dict(actor=child,target=self.actor,node='Bone'+str(bone-1) if bone else 'Gear',offset=[x/64,-y/64,z/64],follow=True,inherit_heading=bool(arg&2))))
            elif op==0x26:
                child=self.target if arg==0xff else origin if arg==0xfe else self.actor if arg==0xfd else literal(arg)
                if child not in geometry:raise ValueError('Unresolved Gear detachment actor.')
                commands.append(dict(type='actor.detach',args=dict(actor=child)))
            elif op==0x49:
                length=8;x,y,z=struct.unpack_from('<3h',self.code,pc+2)
                commands.append(dict(type='actor.position',args=dict(actor=self.actor,position=dict(x=x/64,y=-y/64,z=z/64))))
            elif op==0x50:
                length=8;x,y,z=struct.unpack_from('<3h',self.code,pc+2)
                effects.extend([dict(op='set',path=resource+['anchor_actor'],value=''),dict(op='set',path=resource+['anchor'],value=dict(x=x/64,y=-y/64,z=z/64))])
            elif op==0x23:
                length=4
                if pc+length>len(self.code):raise ValueError('Truncated Gear part visibility instruction.')
                if arg&~0x81:raise ValueError('Unverified Gear part visibility flags.')
                bone=struct.unpack_from('<H',self.code,pc+2)[0];links=self.rig.data1[2]
                if bone*4>len(links):raise ValueError('Gear visibility references an absent bone.')
                pending_bones=[bone];visited_bones=set()
                while pending_bones:
                    selected=pending_bones.pop()
                    if selected in visited_bones:raise ValueError('Cyclic Gear part hierarchy.')
                    visited_bones.add(selected)
                    if selected and struct.unpack_from('<h',links,(selected-1)*4)[0]>=0:
                        commands.append(dict(type='rig.part_visible',args=dict(actor=self.actor,part=f'Part{selected-1}',visible=bool(arg&1))))
                    if arg&0x80 and selected:
                        for child in range(len(links)//4,0,-1):
                            parent=struct.unpack_from('<h',links,(child-1)*4+2)[0]
                            if parent>=0 and parent+1==selected:pending_bones.append(child)
            elif op in (0x58,0x51):
                selected=self.target if arg==0xff else origin if arg==0xfe else self.actor if arg in (0xfd,0xf9) else literal(arg)
                if selected is None:raise ValueError('Unresolved Gear target binding.')
                effects.append(dict(op='set',path=resource+['anchor_actor'],value=selected if op==0x58 else ''))
                if geometry:
                    effects.append(dict(op='copy',path=resource+['anchor'],value_path=['gear_positions' if op==0x58 else 'gear_home',selected]))
                elif op==0x58 and arg!=0xff:raise ValueError('A Gear anchor requires its battle geometry.')
                if op==0x58:effects.append(dict(op='set',path=resource+['target'],value=selected))
            elif op==0x43:
                if not geometry:
                    if arg>1 or self.target is None:raise ValueError(f'Untranslated Gear yaw interpolation at {pc:#x}')
                    commands.append(dict(type='actor.face_actor',args=dict(actor=self.actor,target=self.target)))
                else:
                    commands.append(dict(type='actor.face_point',args=dict(actor=self.actor,ticks=arg*sample_ticks if arg>=2 else 0),args_from=dict(position=resource+['anchor'])))
            elif op==0x39:
                length=4
                if pc+length>len(self.code):raise ValueError('Truncated Gear heading track.')
                if not geometry:raise ValueError('A Gear heading track requires its battle geometry.')
                # Original OP39 builds a persistent distance-dependent angular-rate
                # track (US 0x800ae098, update 0x800a0d9c), not a timed lerp.
                # 800ac94c..800ac970 captures the authored m88 destination;
                # the invocation target may instead be a carried actor.
                options=struct.unpack_from('<H',self.code,pc+2)[0]
                rate=math.tau/4096*self.rig.ANIMATION_RATE
                commands.append(dict(type='actor.face_point',args=dict(actor=self.actor,rate=arg*rate,distance_rate=(options&255)*rate,distance_growth=(options>>8)*self.rig.ANIMATION_RATE/64,distance_bias=1/64),args_from=dict(position=resource+['anchor'])))
            elif op==0x41:
                length=8
                angles=struct.unpack_from('<3h',self.code,pc+2)
                if angles[0] or angles[2]:raise ValueError('Untranslated pitched Gear root placement.')
                commands.append(dict(type='actor.turn',args=dict(actor=self.actor,radians=angles[1]*math.tau/4096)))
            elif op==0x1f:
                controlled=self.target if arg==0xff else origin if arg==0xfe else self.actor if arg==0xfd else literal(arg)
                if controlled not in geometry or not geometry[controlled].get('rig'):raise ValueError('A selected Gear has no installed model.')
            elif op==0x40:
                length=8;angles=struct.unpack_from('<3h',self.code,pc+2)
                if arg>=2 or angles[0] or angles[2]:raise ValueError('Unconverted absolute Gear root rotation.')
                commands.append(dict(type='actor.face',args=dict(actor=controlled,radians=angles[1]*math.tau/4096-getattr(self.rig,'model_yaw',math.pi))))
            elif op==0x48:
                # mecha.m36=0 overwrites root altitude from the terrain after
                # animation/motion; nonzero preserves its animated jump height.
                # Retail 800ace34 stores it at +36 of the OP1F-selected object (s4).
                commands.append(dict(type='rig.terrain_follow',args=dict(actor=controlled,enabled=arg==0)))
            elif op==0x4f:
                if not geometry or not arg:raise ValueError('Unresolved Gear destination velocity.')
                commands.append(dict(type='actor.motion',args=dict(actor=self.actor,local=True,heading_offset=getattr(self.rig,"model_yaw",math.pi),ticks=arg*sample_ticks),args_from=dict(destination=resource+['anchor'])))
            elif op==0x4a:
                if arg==0xfb:
                    commands.append(dict(type='actor.position',args=dict(actor=self.actor,epsilon=1/64),args_from=dict(anchor=resource+['anchor'],radius=resource+['step'])))
                else:
                    selected=self.actor if arg==0xfd else origin if arg==0xfe else self.target if arg==0xff else literal(arg)
                    commands.append(dict(type='actor.position',args=dict(actor=controlled),args_from=dict(position=['gear_home',selected])))
            elif op in (0x54,0x57):
                if op==0x54:
                    length=4
                    value=struct.unpack_from('<h',self.code,pc+2)[0]*self.rig.scale/64
                    effects.append(dict(op='set',path=resource+['step'],value=value))
                else:
                    selected=self.target if arg==0xff else origin if arg==0xfe else self.actor if arg in (0xfd,0xf9) else literal(arg)
                    if selected not in geometry:raise ValueError('A Gear radius requires original battle dimensions.')
                    effects.append(dict(op='add',path=resource+['step'],value=geometry[selected]['radius']))
            elif op==0x53:
                commands.append(dict(type='surface.sample',args={},args_from=dict(position=resource+['anchor']),**{'await':True}))
                blocking=True
                completion_effects=[dict(op='copy',path=resource+['anchor'],scope='facts',value_path=['position'])]
            elif op==0x5c:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                condition=dict(path=['gear_positions',self.actor],value_path=resource+['anchor'])
                branches=[(pc+offset,condition,False),(pc+length,{'not':condition},False)]
            elif op==0x60:
                effects.extend([dict(op='set',path=resource+['anchor_actor'],value=''),dict(op='set',path=resource+['anchor'],value=geometry[self.actor]['center'])])
            elif op==0x5a:
                points=context.get('camera_points',[])
                if arg>=len(points):raise ValueError('Unresolved original Gear camera point.')
                effects.extend([dict(op='set',path=resource+['anchor_actor'],value=''),dict(op='set',path=resource+['anchor'],value=points[arg])])
            elif op==0x61:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                destination=pc+offset if geometry[self.actor].get('layout',0) else pc+length
                branches=[(destination,{},False)]
            elif op==0x75:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                # Retail branches only when root yaw already equals its bound
                # target. Native bearing query retains the dynamic condition.
                commands.append(dict(type='actor.facing',args=dict(actor=self.actor),args_from=dict(position=resource+['anchor']),**{'await':True}))
                blocking=True
                completion_effects=[dict(op='copy',path=resource+['facing'],scope='facts',value_path=['facing'])]
                # Conditional dispatch is resolved by native flow after receipt.
                after=f'pc.{pc:04x}.facing'
                nodes[after]=dict(transitions=[dict(automatic=True,when=dict(path=resource+['facing'],value=True),to=f'pc.{pc+offset:04x}'),dict(automatic=True,to=f'pc.{pc+length:04x}')])
                pending.append((pc+offset,self.bank,False,controlled,ability))
                clock_async.add(pc+offset)
            elif op in (0x4b,0x4c,0x4d,0x4e):
                length=8
                if pc+length>len(self.code):raise ValueError('Truncated Gear translation vector.')
                if arg:raise ValueError('Untranslated Gear translation vector options.')
                vector=struct.unpack_from('<3h',self.code,pc+2)
                rate=2*getattr(self.rig,'ANIMATION_RATE',30)
                factor=self.rig.scale/64*(rate if op in (0x4b,0x4c) else rate*rate)
                # Retail yaw faces negative Z; the native rig root includes
                # its 180-degree basis conversion, so local motion needs the
                # same basis while actor headings face their native target.
                value=[vector[0]*factor,-vector[1]*factor,vector[2]*factor]
                commands.append(dict(type='actor.motion',args=dict(actor=self.actor,local=True,heading_offset=getattr(self.rig,"model_yaw",math.pi),**{'velocity' if op==0x4b else 'velocity_delta' if op==0x4c else 'acceleration_delta' if op==0x4e else 'acceleration':value})))
            elif op==0x15:
                # Retail800ab898 copies this Gear into a free object slot
                # (0x13..0x1e) with all bones hidden, then 800af180 moves the
                # operand bone's subtree to the copy, and 800aa934 starts the
                # copy's action `arg` against the same target. The copy keeps
                # the source's live pose and root until its own program moves it.
                length=4
                bone=struct.unpack_from('<H',self.code,pc+2)[0]
                declare=context.get('declare_clone')
                if declare is None or not geometry:raise ValueError('A detached Gear part needs its battle geometry.')
                clone=declare(self.actor,bone)
                detached=set(self.subtree(bone))
                commands.append(dict(type='rig.copy_pose',args=dict(actor=clone,source=self.actor)))
                commands.extend(dict(type='rig.part_visible',args=dict(actor=clone,part=part,visible=part in self.parts(detached))) for part in self.parts())
                commands.append(dict(type='actor.rig_visible',args=dict(actor=clone,visible=True)))
                commands.extend(dict(type='rig.part_visible',args=dict(actor=self.actor,part=part,visible=False)) for part in self.parts(detached))
                if arg!=0xff:commands.append(dict(type='compiler.gear_request',args=dict(actor=clone,origin=origin,target=self.target,attack_target=self.target,action=arg)))
            elif op==0x16:
                # Retail800abb48: 800af270 returns the copy's visible bones to
                # the source, 800a9ff0 frees the copy, and the source runs `arg`.
                source=geometry.get(self.actor,{}).get('clone_of')
                if source is None:raise ValueError('A Gear part reattachment outside a detached part.')
                parent,bone=source
                commands.extend(dict(type='rig.part_visible',args=dict(actor=parent,part=part,visible=True)) for part in self.parts(self.subtree(bone)))
                commands.append(dict(type='actor.rig_visible',args=dict(actor=self.actor,visible=False)))
                if arg!=0xff:commands.append(dict(type='compiler.gear_request',args=dict(actor=parent,origin=origin,target=self.target,attack_target=self.target,action=arg,tail=True)))
                terminal=True
            elif op==0x5f:
                # Retail800ad5e8 replaces the Gear's flag word (+4a). Bit0 only
                # suppresses the ground-shadow quad (8009fb88), which converted
                # battles do not draw; other bits change combat rules.
                length=4
                if struct.unpack_from('<H',self.code,pc+2)[0]!=1 or 'clone_of' not in geometry.get(self.actor,{}):raise ValueError('Unconverted Gear rule flags.')
            elif op==0x14:
                length=4
                packed=struct.unpack_from('<H',self.code,pc+2)[0]
                destination=self.actor if arg==0xfd else self.target if arg==0xff else origin if arg==0xfe else literal(arg)
                selector=packed&255
                # Retail800ab778 resolves the target separately from the
                # recipient. SelectorFF is special here: each requested body
                # receives itself as its new target (800ab808..800ab82c).
                target=destination if selector==0xff else self.actor if selector==0xfd else origin if selector==0xfe else str(selector) if selector<13 else None
                if destination is None or target is None:raise ValueError('Unresolved Gear invocation source.')
                # Animation-only packets carry no recipient bits. Retail's
                # FF loop makes no calls for that empty attack mask.
                if arg!=0xff or context.get('damage_type')!=-1:
                    commands.append(dict(type='compiler.gear_request',args=dict(actor=destination,origin=origin,target=target,attack_target=self.target,script_actor=target,action=packed>>8,tail=arg==0xfd,**(dict(ability=ability) if ability is not None else {}),**(dict(bank=self.bank) if destination==self.actor and packed>>8>=80 and self.bank is not None else {}))))
                terminal=arg==0xfd
            elif op in (0x2e,0x36,0x37):
                kind={0x2e:'distance',0x36:'timer',0x37:'ground'}[op]
                length=6 if op==0x36 else 4
                offset=struct.unpack_from('<h',self.code,pc+4 if op==0x36 else pc+2)[0]
                path=resource+['callbacks',kind]
                effects=[dict(op='add',path=path+['serial'],value=1),dict(op='set',path=path+['active'],value=bool(arg)),dict(op='set',path=path+['ready'],value=0)]
                if arg:
                    destination=pc+offset
                    callback_targets[kind].add(destination)
                    pending.append((destination,self.bank,False,controlled,ability))
                    clock_async.add(destination)
                    effects.append(dict(op='set',path=path+['destination'],value=destination))
                    if kind=='distance':effects.append(dict(op='copy',path=path+['radius'],value_path=resource+['step']))
                    elif kind=='timer':effects.append(dict(op='set',path=path+['ticks'],value=max(1,struct.unpack_from('<H',self.code,pc+2)[0]*sample_ticks)))
            elif op==0x27:
                # Retail 800ac520 rebuilds the cached bone matrices (8009ef3c, or 8009f1c4 when +37 is set) of
                # the object OP1F selected (s4), which may be a foreign Gear (Brigandier Deathblows, records 7
                # and 11, run it on the target). Native Node3D transforms propagate those matrices
                # automatically for any rig, so the selection does not matter here.
                pass
            elif op in (0x28,0x29):
                length=4
                if arg!=1:raise ValueError('Untranslated Gear distance ratio.')
                commands.append(dict(type='actor.distance_wait',args=dict(actor=self.actor,comparison='lt' if op==0x28 else 'gte',sample_period=sample_ticks),args_from=dict(target=resource+['anchor_actor'],position=resource+['anchor'],radius=resource+['step']),**{'await':True}))
                blocking=True
            elif op==0x2f:
                guard=dict(path=['presentation','effects_active'],value=0)
            elif op==0x5b:
                if arg not in (1,2):raise ValueError('Untranslated Gear queue mode.')
                effects.append(dict(op='set',path=resource+['defer'],value=arg==1))
            elif op==0x3b:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                # Retail 800ac9d4 tests this Gear's bit in the prepared death mask.
                if context.get('cinematic_without_damage_display',False):branches=[(pc+length,{},False)]
                elif 'damage_type' in context:
                    condition=dict(path=['battle','action_defeated_mask'],op='mask',value=1<<int(self.actor))
                    branches=[(pc+offset,condition,False),(pc+length,{'not':condition},False)]
                else:raise ValueError('Unresolved Gear defeated-participant branch.')
            elif op==0x3c:
                length=4
                sound,ticks=struct.unpack_from('<2B',self.code,pc+2)
                if arg==0:asset,kind,sound_resource=f'resident.{sound}','sound',sound
                elif arg==1:
                    model=getattr(self.rig,'base_sound_source',{'battle-weltall':0,'battle-enemy0':1,'battle-enemy2':2,'battle-enemy1':3}.get(self.rig.resource))
                    if model is None:raise ValueError('Unverified Gear sound fade owner.')
                    asset,kind,sound_resource=f'gear.base.{getattr(self.rig,"base_sound_name",self.rig.resource)}.{sound}',getattr(self.rig,'base_sound_kind','gear_base_sound'),model*256+sound
                elif arg==2 and self.bank is not None:asset,kind,sound_resource=f'gear.aux.{self.bank}.{sound}','gear_sound',self.bank*256+sound
                elif arg>3:
                    # Handler 800aca04 adds 800ae220(rig, arg) to the sound byte and fades that handle (8003a3b8 fades
                    # every voice whose +4 handle matches). 800ae220 maps 0/1/2/3 to a sound set's identifier (+0x14) in
                    # the high half; any other argument falls through 800ae278..800ae29c and returns the constant 3
                    # unshifted. The handle is then sound+3 with identifier 0, which only the resident set carries
                    # (directory 4 file 0xa8-2, +0x14 = 0; 80038428 registers one set per identifier).
                    asset,kind,sound_resource=f'resident.{sound+3}','sound',sound+3
                else:raise ValueError('Untranslated Gear sound fade bank.')
                audio_requests.add((kind,sound_resource,'sound/'+asset))
                commands.append(dict(type='sound.volume',args=dict(asset=asset,volume=0,ticks=ticks)))
            elif op==0x3d:
                commands.append(dict(type='compiler.gear_flush_if',args=dict(actor=self.actor,action=arg)))
            elif op==0x3f:
                if not context.get('cinematic_without_damage_display',False):
                    if 'damage_type' not in context:raise ValueError('Unresolved Gear damage-display profile.')
                    # Retail 800acbcc -> 800bf6cc publishes this attack's hit displays.
                    effects.append(dict(op='add',path=['battle','display','requested'],value=1))
            elif op==0x3e:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                # setupMechaForEvent explicitly initializes this target's
                # damage type to zero. The introductory scripted battle has
                # no combat damage evaluation that changes it.
                if arg==8:
                    # 800acb50..800acb94: selector 8 ignores the result and requires every
                    # recipient to be a Gear whose rig flag word (+4ah) has bit 2. With or
                    # without a damage display, the result packet does not enter it.
                    recipient=geometry.get(self.target,{})
                    if recipient.get('rig') and 'rig_flags' not in recipient:raise ValueError('Unresolved recipient Gear rig flags.')
                    selected=bool(recipient.get('rig')) and bool(recipient['rig_flags']&2)
                elif context.get('cinematic_without_damage_display',False):
                    # Damage type zero is the HP/EP damage group, branch selector 0.
                    if arg not in (0,4,5):raise ValueError('Unresolved cinematic Gear damage branch.')
                    selected=arg==0
                else:
                    if arg not in (0,4,5,8) or 'damage_type' not in context:raise ValueError('Unresolved Gear damage branch profile.')
                    # Retail 800acaa0 groups HP/EP damage as0, restoration/guard
                    # as5, and misses/unhandled packets as4 for every hit target.
                    result=context['damage_type'];normalized=0 if result in (0,1) else 5 if result in (2,3,5) else 4
                    if arg==8:
                        # 800acb50..800acb94: selector 8 ignores the result and requires every
                        # recipient to be a Gear whose rig flag word (+4ah) has bit 2.
                        recipient=geometry.get(self.target,{})
                        if recipient.get('rig') and 'rig_flags' not in recipient:raise ValueError('Unresolved recipient Gear rig flags.')
                        selected=bool(recipient.get('rig')) and bool(recipient['rig_flags']&2)
                    else:selected=normalized==arg
                branches=[(pc+offset if selected else pc+length,{},False)]
            elif op==0x30:
                length=4
                slot=loop_indices.setdefault(pc,len(loop_indices))
                effects.append(dict(op='set',path=['gear_instances',self.id,'loop_counters',str(slot)],value=0))
            elif op==0x31:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0];start=pc+offset
                if start<0 or start+4>len(self.code) or self.code[start]!=0x30:raise ValueError('Gear counted loop has no original loop header.')
                slot=loop_indices.setdefault(start,len(loop_indices));counter=['gear_instances',self.id,'loop_counters',str(slot)]
                effects.append(dict(op='add',path=counter,value=1))
                condition=dict(path=counter,op='lt',value=self.code[start+1]-1)
                branches=[(start+4,condition,False),(pc+length,{'not':condition},False)]
            elif op==0x33:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                # Retail 800ac818 tests the entry transition supplied to 800b8098.
                if 'transition' not in context:raise ValueError('A Gear transition branch requires its original entry mode.')
                branches=[(pc+offset if context['transition'] else pc+length,{},False)]
            elif op==0x34:
                length=4;offset=struct.unpack_from('<h',self.code,pc+2)[0]
                # 800ac844 reads m22. Party Gear finalization (800a9854)
                # changes the constructor's0 to1 for individually loaded meshes.
                mode=geometry.get(self.actor,{}).get('model_mode')
                if mode not in (0,1):raise ValueError('A Gear model branch requires its original loading mode.')
                branches=[(pc+length if mode else pc+offset,{},False)]
            elif op==0x61:
                length=4;offset=struct.unpack_from('<h',self.code,pc+2)[0]
                # Retail800885d0 returns the enemy Gear count in this row.
                condition={'any':[{'all':[dict(path=['battle_slots',self.actor,'row'],value=row),dict(path=['battle_formations',str(24+row),'count'],op='gt',value=0)]} for row in range(8)]}
                branches=[(pc+offset,condition,False),(pc+length,{'not':condition},False)]
            elif op==0x5a:
                if arg>=len(context.get('camera_points',[])):raise ValueError('Missing Gear authored anchor.')
                effects.extend([dict(op='set',path=resource+['anchor_actor'],value=''),dict(op='set',path=resource+['anchor'],value=context['camera_points'][arg])])
            elif op==0x35:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                effects.append(dict(op='random',path=resource+['random_value'],seed_path=['random_seed'],maximum=32767))
                condition=dict(path=resource+['random_value'],op='lt',value=16384)
                branches=[(pc+offset,condition,False),(pc+length,{'not':condition},False)]
            elif op==0x38:
                raise ValueError('Untranslated Gear formation branch.')
            elif op==0x6a:
                commands.append(dict(type='camera.hold_channels',args={}))
            elif op in (0x68,0x3a):
                commands.append(dict(type='camera.frame' if op==0x68 else 'camera.restore',args={}))
                # Retail 800adbf4 -> 800b00f4 frees all nine camera tracks
                # (800c3bac) and clears the OP69 request byte.
                clock=('camera',op==0x68)
            elif op==0x69:
                # Retail 800adc9c publishes `arg` in 800c3b84 and yields. The
                # camera update 800b026c runs after the Gear updates with the
                # same bone-step count (800a9dec) and sets 800c3b88 bit0 while
                # any of its nine tracks whose tag byte +3 equals the request
                # is short of its duration (800b0944..800b0970). The next VM
                # run repeats while bit0 is set, else restores FF and goes on.
                # The tag is the first operand byte of OP65/66/67 (800b0164
                # a3). So this waits for the tagged tracks issued since OP68,
                # and one camera step when none is left. A linear track is
                # short of its duration for a literal number of steps, but an
                # approach track restarts its counter on every step that still
                # moves (800b0898) and ends only when its truncated step is
                # zero (800b0870), which depends on the live camera and actor
                # positions. The native wait therefore samples the shot's
                # tracks of this tag once per camera step.
                blocking=True
                commands.append(dict(type='camera.wait',args=dict(components=[],frame_group=arg,period=sample_ticks),**{'await':True}))
                clock=('camera_wait',arg);clock_waits[pc]=commands[-1]
            elif op in (0x65,0x66):
                length=8
                mode,selector,flags,duration,height=struct.unpack_from('<4Bh',self.code,pc+2)
                # Handler 800ad724 reads the byte after the selector (s7) only for the camera-point selectors f4/f5
                # (800ad7f0, 800ad824: config +47c/+482 + s7*12); for f9/ff/fd/fe it is never passed to 800b0164, so any
                # value there is the same instruction (495:1 action 32 writes 08 with selector f9).
                if selector not in (0xf9,0xff,0xfd,0xfe):raise ValueError('Untranslated Gear camera anchor mode.')
                if self.target not in geometry or self.actor not in geometry:raise ValueError('A Gear camera anchor requires battle geometry.')
                selected=self.target if selector==0xff else origin if selector==0xfe else self.actor
                # Retail 800a9a50 adds the elapsed vertical blanks (1 + 800ccc5c)
                # to 800c3e88 and takes one step per two of them; it passes
                # that step count to every Gear update (800a9db4) and to the
                # camera update (800a9dec), whose outer loop 800b02b4..800b0a70
                # steps the nine tracks once per count. Camera durations are
                # therefore 30 Hz steps like bone durations: `ticks` is the
                # length on the 60 Hz presentation clock and `period` the
                # ticks per step, which is what an approach divides by.
                args=dict(component='target' if op==0x65 else 'eye',actor=selected,height=geometry[selected]['height']*height/4096,ticks=max(1,duration)*sample_ticks,period=sample_ticks,group=mode,mode='approach' if arg&1 else 'linear')
                if selector==0xf9:args['other_actor']=self.target
                if geometry[selected].get('mixed'):
                    output=['rig_resources',self.actor,'camera_height']
                    effects.append(dict(op='copy',path=output,value_path=['battle_frames',selected,'camera_height'],scale=height/(4096*64)))
                    commands.append(dict(type='camera.bind',args=args,args_from=dict(height=output)))
                else:commands.append(dict(type='camera.bind',args=args))
                clock=('track',op-0x5e,mode,None)
            elif op==0x67:
                length=10
                mode,channel,flags,duration,start,finish=struct.unpack_from('<4B2h',self.code,pc+2)
                if channel>6 or flags&~0x60 or arg&~0x21:raise ValueError('Untranslated Gear camera channel mode.')
                angular=channel<3
                factor=math.tau/4096 if angular else context.get('camera_scale',1)/64
                args=dict(channel=('heading','target_heading','pitch','distance','target_distance','target_height','eye_height')[channel],start=start*factor,end=finish*factor,ticks=max(1,duration)*sample_ticks,period=sample_ticks,group=mode,relative_start=bool(flags&0x20),relative_end=bool(flags&0x40),shortest=angular,mode='approach' if arg&1 else 'linear',quantum=factor)
                if channel<2 and not arg&0x20:args.update(basis_actor=self.actor,basis_offset=math.pi)
                commands.append(dict(type='camera.channel',args=args))
                clock=('track',channel,mode,None if arg&1 else args['ticks'])
            elif op==0x62:
                length=10
                bone,x,y,z=struct.unpack_from('<4h',self.code,pc+2)
                if bone!=0 or arg&7!=1 or arg&0x80:raise ValueError('Untranslated Gear bone transform mode.')
                # Retail 800afd98 writes world root coordinates directly; unlike
                # sampled animation deltas these values are not multiplied by model scale.
                commands.append(dict(type='actor.position',args=dict(actor=self.actor,position=dict(x=x/64,y=-y/64,z=z/64),relative=bool(arg&0x20))))
            elif op==0x63:
                length=4
                offset=struct.unpack_from('<h',self.code,pc+2)[0]
                destination=pc+offset
                records,end=self.timed_events(self.code,pc+4,arg)
                # Handler 800ad6dc stores the stream (pc+4) at +a0 and the count (the argument) at +9e, then jumps to
                # pc+offset; 800ae2a4 reads records only while index +9c < count +9e. Bytes between the last counted
                # record and the destination are never read (491:5 and 494:6 action 32 carry one such record).
                if end>destination or destination<=pc:raise ValueError('Invalid inline Gear timed-stream boundary.')
                timeline_id=f'{self.id}.inline.{pc}'
                timelines[timeline_id]=self.timeline_program(self.rig,records,max([record['frame'] for record in records]+[0])+1,self.actor,bank,sound_variant=0,context=dict(origin=origin,target=self.target,**(dict(damage_type=context['damage_type']) if 'damage_type' in context else {}),**(dict(cinematic_without_damage_display=True) if context.get('cinematic_without_damage_display',False) else {})),identifier=timeline_id)
                commands.append(dict(type='compiler.gear_timeline',args=dict(actor=self.actor,timeline=timeline_id)))
                branches=[(destination,{},False)]
            elif op in (0x32,0x70):
                length=4
                if pc+length>len(self.code):raise ValueError('Truncated Gear branch.')
                destination=pc+struct.unpack_from('<h',self.code,pc+2)[0]
                if destination<0 or destination%2 or destination>=len(self.code):raise ValueError('Invalid Gear action branch.')
                if op==0x32:branches=[(destination,{},False)]
                else:
                    if self.target is None:raise ValueError('A Gear target branch requires a bound target.')
                    condition=dict(path=['rig_resources',self.actor,'target_snapshot'],value=self.target)
                    branches=[(destination,condition,True),(pc+length,{'not':condition},False)]
            elif op==0x6f:
                if arg>1 or (arg and self.target is None):raise ValueError('Unresolved Gear target snapshot.')
                effects.append(dict(op='set',path=['rig_resources',self.actor,'target_snapshot'],value=self.target if arg else None))
            elif op==0x6e:
                length=4
                if pc+length>len(self.code):raise ValueError('Truncated Gear target wait.')
                if arg!=0xff or self.target is None:raise ValueError('Unresolved Gear target wait selector.')
                value=struct.unpack_from('<H',self.code,pc+2)[0]
                # A sprite recipient owns no mecha busy flag (retail null root).
                if geometry.get(self.target,{}).get('rig',True):
                    guard=dict(path=['rig_resources',self.target,'busy'],op='ne',value=bool(value&1))
                elif not value&1:raise ValueError('A sprite cannot satisfy a Gear-busy wait.')
            elif op==0x6d:
                # Retail 800add4c stores bit0 at +38h of the object selected by OP1F (s4), not always the running Gear.
                effects.append(dict(op='set',path=['rig_resources',controlled,'busy'],value=bool(arg&1)))
            elif op==0x1d:
                # Retail 800abf2c -> 800af678 starts a scripted transform track
                # on bone `arg` (record `arg` of the rig, 0 the root): bytes
                # flags, kind, group, repeat, then start xyz, end xyz and a
                # duration in bone updates (20 bytes). Flags &7 picks the
                # channel: 0 rotation (+0x70, shorts +0x54), 1 translation
                # (+0x74, words +0x5c), else scale (+0x78, shorts +0x4c).
                # 0x20/0x40 add the bone's current value to start/end and 0x80
                # gives every descendant bone the same track (800af980). The
                # track takes over the record the pose stream used, so the
                # pose no longer drives that channel; the next pose (800a2548)
                # or OP08 (800a2acc) takes it back unless the group is FF.
                # Updates (800a0838, table 80070514 by kind+3; translation
                # 8007053c) run once per bone step:
                #  kind 0 (800a0af8): start + (end-start)*(n+1)/duration, the
                #    start written at once (800af8e4); with repeat it restarts
                #    from the start one step after the end (800a0fe0);
                #  kind 1 (800a0bfc): adds (end-value)/duration until that is
                #    zero on all axes, then writes the end;
                #  kind 2 (800a0d2c): start is a velocity and end its change:
                #    each step adds the change to the velocity and the velocity
                #    to the bone; at `duration` the track ends, or with repeat
                #    the change is zeroed (800a0fe8) and the bone keeps moving.
                # Kinds 3..5 (hold, aim at a point) do not occur on disc 1.
                length=20
                if pc+length>len(self.code):raise ValueError('Truncated Gear bone transform track.')
                flags,kind,group,repeat=struct.unpack_from('<4B',self.code,pc+2)
                first=struct.unpack_from('<3h',self.code,pc+6);last=struct.unpack_from('<3h',self.code,pc+12);duration=struct.unpack_from('<h',self.code,pc+18)[0]
                if arg==0:raise ValueError(f'Gear action {self.action}: untranslated transform track on the Gear root at {pc:#06x}')
                if flags&0x18:raise ValueError(f'Gear action {self.action}: unverified bone transform track flags {flags:#04x} at {pc:#06x}')
                if flags&7>1:
                    # Bone scales are only applied by the matrix builder that
                    # OP1E selects (8009f1c4); 8009ef3c scales the root alone.
                    raise ValueError(f'Gear action {self.action}: untranslated bone scale track at {pc:#06x}')
                if kind>2:raise ValueError(f'Gear action {self.action}: untranslated bone transform track kind {kind} at {pc:#06x}')
                if group==0xff:raise ValueError(f'Gear action {self.action}: untranslated persistent bone transform track at {pc:#06x}')
                if duration<1 or repeat>1:raise ValueError(f'Gear action {self.action}: invalid bone transform track at {pc:#06x}')
                # The velocity of kind 2 is a 16-bit word: relative operands
                # add an unknown bone value to it, and a translation velocity
                # that leaves the word wraps (a rotation's wrap is whole turns).
                if kind==2 and (flags&0x60 or flags&7 and any(abs(a+b*duration)>0x7fff for a,b in zip(first,last))):raise ValueError(f'Gear action {self.action}: unverified accelerating bone transform track at {pc:#06x}')
                if not geometry:raise ValueError('A Gear bone transform track requires its battle geometry.')
                if flags&7:
                    scale,quantum=(1/64,-1/64,1/64),1/64
                else:
                    # The pose convention of RigAssetImporter.rotation.
                    scale,quantum=(-math.tau/4096,math.tau/4096,-math.tau/4096),math.tau/4096
                for bone in (self.subtree(arg) if flags&0x80 else [arg]):
                    if bone*4>len(links):raise ValueError('A Gear bone transform track references an absent bone.')
                    commands.append(dict(type='rig.track',args=dict(actor=self.actor,node=f'Bone{bone-1}',channel='position' if flags&7 else 'rotation',curve=('linear','approach','accelerate')[kind],
                        start=[value*factor for value,factor in zip(first,scale)],end=[value*factor for value,factor in zip(last,scale)],steps=duration,period=sample_ticks,
                        relative_start=bool(flags&0x20),relative_end=bool(flags&0x40),**{'continue':bool(repeat)},rotation_order='xyz',quantum=quantum)))
                bone_tracks.append((pc,group))
            else:raise ValueError(f'Gear action {self.action}: unsupported opcode {op:02x} at {pc:#06x}')
            if any(pc<start<pc+length for start in spans):raise ValueError('Gear branch overlaps an instruction.')
            spans[pc]=pc+length
            if clock is None and (blocking or guard is not None or any(branch[2] for branch in branches or ())):clock=('elapse',None)
            clock_ops[pc]=clock
            clock_edges[pc]=[branch[0] for branch in branches] if branches is not None else [] if terminal else [pc+length]
            edge = dict(automatic=True,effects=effects,commands=commands,source=dict(pc=pc,bytes=self.code[pc:pc+length].hex()))
            key,next_key = f'pc.{pc:04x}',f'pc.{pc+length:04x}'
            if guard is not None:edge['when']=guard
            if branches is not None:
                transitions=[]
                for index,(destination,condition,yield_update) in enumerate(branches):
                    branch=dict(edge,to=f'pc.{destination:04x}',when=condition)
                    if yield_update:
                        waiting=key+f'.branch.{index}.waiting'
                        branch['to']=waiting
                        # Retail 800aaab0..800aab00 runs the Gear VM only on
                        # bone updates. A taken 70 branch yields one sample at
                        # the rig's cadence, independent of display refresh.
                        branch['commands']=[dict(type='wait',args=dict(ticks=sample_ticks),**{'await':True})]
                        nodes[waiting]=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),to=f'pc.{destination:04x}')])
                    transitions.append(branch)
                    pending.append((destination,self.bank,wait_looping,controlled,ability))
                nodes[key]=dict(transitions=transitions)
                continue
            if terminal:edge['end']='complete'
            elif blocking:
                edge['to']=key+'.waiting'
                nodes[edge['to']] = dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),effects=completion_effects,to=after if op==0x75 else next_key)])
            else:edge['to']=next_key
            nodes[key]=dict(transitions=[edge])
            if not terminal:pending.append((pc+length,self.bank,wait_looping,controlled,ability))
        if not nodes or not any(any("end" in edge for edge in node["transitions"]) for node in nodes.values()):raise ValueError('A Gear action has no verified termination.')
        if bone_tracks:
            # OP0A frees the tracks of bone `arg` alone (800ab49c -> 800a216c)
            # and is lowered as a stop of the whole rig, which also ends the
            # scripted bone tracks. That is only the same where the part is
            # put away by the next instruction. OP21 would also wait for a
            # scripted track of its group (800a1004), which rig.wait ignores.
            for pc in bone_releases:
                if self.code[pc+2:pc+3]!=b'\x16':raise ValueError(f'Gear action {self.action}: untranslated single-bone track release beside a bone transform track at {pc:#06x}')
            for pc,group in group_waits:
                if any(group==track for _,track in bone_tracks):raise ValueError(f'Gear action {self.action}: untranslated animation wait on a bone transform track at {pc:#06x}')
        # Resolve the looping-pose waits and place the camera waits. State is
        # (camera tracks, looping pose): camera is None until OP68 empties
        # it, then (channel, tag, ticks left; None for an approach track, a
        # binding, or once an unmeasured wait has passed); the pose is (ticks
        # to its next wrap, period). Joins that disagree and callback entries
        # are unknown. A camera wait outside a known shot and a pose wait
        # whose phase is unknown reject the action; a camera wait on tracks
        # of unknown length is measured natively and makes the phase unknown.
        def elapse(state,ticks):
            camera,cycle=state
            if ticks is None:return (None if camera is None else tuple((channel,tag,left if left==0 else None) for channel,tag,left in camera)),None
            if camera is not None:camera=tuple((channel,tag,None if left is None else max(0,left-ticks)) for channel,tag,left in camera)
            if cycle is not None and ticks:cycle=((cycle[0]-ticks)%cycle[1],cycle[1])
            return camera,cycle
        def advance(pc,state,resolve=False):
            operation=clock_ops[pc]
            if operation is None:return state
            camera,cycle=state;kind=operation[0]
            if kind=='elapse':return elapse(state,operation[1])
            if kind=='pose':return camera,(operation[1],operation[1]) if operation[1] else None
            if kind=='camera':return (() if operation[1] else None),cycle
            if kind=='track':return (camera if camera is None else tuple(sorted([entry for entry in camera if entry[0]!=operation[1]]+[operation[1:]]))),cycle
            if kind=='camera_wait':
                if camera is None:
                    if resolve:raise ValueError('A Gear camera wait needs the tracks issued since its camera frame began.')
                    return elapse(state,None)
                tagged=[left for channel,tag,left in camera if tag==operation[1]]
                if None in tagged:
                    # The tagged tracks have settled when the wait returns.
                    camera,cycle=elapse(state,None)
                    return tuple((channel,tag,0 if tag==operation[1] else left) for channel,tag,left in camera),cycle
                return elapse(state,max([sample_ticks]+tagged))
            else:
                if cycle is None or not cycle[0]:
                    if resolve:raise ValueError('Untranslated completion wait on a looping Gear pose.')
                    return elapse(state,None)
                ticks=cycle[0]
            if resolve:clock_waits[pc]['args']['ticks']=ticks
            return elapse(state,ticks)
        if clock_waits:
            states={0:(None,None)}
            states.update((destination,(None,None)) for destination in clock_async)
            work=sorted(states)
            while work:
                pc=work.pop();state=advance(pc,states[pc])
                for destination in clock_edges[pc]:
                    merged=tuple(a if a==b else None for a,b in zip(states[destination],state)) if destination in states else state
                    if states.get(destination,0)!=merged:states[destination]=merged;work.append(destination)
            for pc in clock_waits:advance(pc,states[pc],True)
        # The shared runtime owns interruption and cancels its exact native receipts.
        # Bind each source callback once, rather than duplicating receipt guards at every node.
        interrupts=[]
        for kind,targets in callback_targets.items():
            path=resource+['callbacks',kind]
            for destination in sorted(targets):
                condition={'all':[dict(path=path+['ready'],op='gt',value_path=path+['consumed']),dict(path=path+['ready'],value_path=path+['serial']),dict(path=path+['destination'],value=destination)]}
                interrupts.append(dict(when=condition,effects=[dict(op='copy',path=path+['consumed'],value_path=path+['ready'])],to=f'pc.{destination:04x}'))
        callback_instances={}
        for kind,targets in callback_targets.items():
            if not targets:continue
            path=resource+['callbacks',kind]
            identifier=self.id+'.callback.'+kind
            own=['callback_instances',identifier]
            callback_instances[identifier]=dict(running=0,completed=0)
            if kind=='distance':
                command=dict(type='actor.distance_wait',args=dict(actor=self.actor,comparison='lte',sample_period=sample_ticks),args_from=dict(target=resource+['anchor_actor'],position=resource+['anchor'],radius=path+['radius']),**{'await':True})
            elif kind=='ground':command=dict(type='actor.motion_wait',args=dict(actor=self.actor,component='ground_clearance',value=0,comparison='lt',sample_period=sample_ticks),**{'await':True})
            else:command=dict(type='wait',args=dict(ticks=1),args_from=dict(ticks=path+['ticks']),**{'await':True})
            cancelled={'any':[dict(path=path+['active'],value=False),dict(path=path+['serial'],op='ne',value_path=own+['running']),dict(path=resource+['owner'],op='ne',value=self.id)]}
            done=dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),effects=[dict(op='copy',path=path+['ready'],value_path=own+['running'])],end='ready')
            extra_flows.append(dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,entry='waiting',when={'all':[dict(path=resource+['owner'],value=self.id),dict(path=path+['active'],value=True),dict(path=path+['serial'],op='gt',value_path=own+['completed'])]},enter=[dict(op='copy',path=own+['running'],value_path=path+['serial'])],enter_commands=[command],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running'])],end_when=[dict(when=cancelled,reason='cancelled')],nodes={'waiting':dict(transitions=[done])}))
        initial_callbacks={kind:dict(serial=0,active=False,ready=0,consumed=0,destination=0,radius=0.0,ticks=1) for kind in ('distance','timer','ground')}
        position=geometry.get(self.actor,{}).get('position',dict(x=0,y=0,z=0))
        target_position=geometry.get(self.target,{}).get('position',position)
        state=dict(bank=self.initial_bank,ready=self.initial_bank is not None,target=self.target,target_snapshot=None,busy=False,wait_mode='clip',owner=self.id,anchor_actor=self.target or '',anchor=target_position,step=1/64,camera_height=0,defer=False,random_value=0,facing=False,callbacks=initial_callbacks)
        enter=[dict(op='set',path=resource+['owner'],value=self.id)]
        for kind in initial_callbacks:
            enter.extend([dict(op='add',path=resource+['callbacks',kind,'serial'],value=1),dict(op='set',path=resource+['callbacks',kind,'active'],value=False),dict(op='set',path=resource+['callbacks',kind,'ready'],value=0)])
        flow = dict(id=self.id,**(dict(source=dict(damage_type=context['damage_type'])) if 'damage_type' in context else {}),start_action='gear.play',entry='pc.0000',journal_transitions=False,enter=enter,nodes=nodes,interrupts=interrupts)
        world=dict(gear_instances={self.id:dict(generation=0,loop_counters=[0]*len(loop_indices))},rig_resources={self.actor:state},callback_instances=callback_instances,random_seed=0,presentation=dict(effects_active=0),gear_positions={key:value['position'] for key,value in geometry.items()},gear_home={key:value['position'] for key,value in geometry.items()})
        return dict(schema=1,catalog=extra_flows+[flow],timelines=timelines,callback_targets={kind:sorted(targets) for kind,targets in callback_targets.items()},audio_requests=sorted(audio_requests),actions={'gear.play':{}},world=world,configuration=dict(journal_lifecycle=False,transition_budget=16384),source=dict(action=self.action,actor=self.actor,target=self.target,origin=origin,bank=self.initial_bank,script_sha256=hashlib.sha256(self.code).hexdigest()))
