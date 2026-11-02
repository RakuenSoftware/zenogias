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
            length = {1:20,5:8,7:6,8:10}.get(kind)
            if length is None:raise ValueError(f'Untranslated timed Gear event type {kind}.')
            if offset+length>len(data):raise ValueError('Truncated timed Gear event.')
            if frame<0 or frame<previous:raise ValueError('Gear event frames are not ordered.')
            previous = frame
            raw = data[offset:offset+length]
            event = dict(frame=frame,type=kind,source=dict(offset=offset,bytes=raw.hex()))
            if kind==7:event.update(bone=raw[4],visible=bool(raw[5]&1))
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
    def pose_program(cls,rig,index,actor,bank=None,loop=False,*,sound_variant):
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
        if any(record['frame']>=final_frame for record in records):raise ValueError('A Gear event lies outside its pose timeline.')
        name=('pose_'+str(index) if bank is None else f'bank{bank}_pose{index}')+('_loop' if loop else '')
        args=dict(actor=actor,clips=[name],loop=loop)
        motion=RigAssetImporter.root_motion(rig,data,loop)
        if motion is not None:args['root_motion']=motion
        identifier=f'gear.{actor}.pose.{bank}.{index}'
        nodes={}
        requests=set()
        links=rig.data1[2]
        frame=0
        for number,record in enumerate(records):
            key=f'record.{number}'
            following=f'record.{number+1}' if number+1<len(records) else 'finish'
            if record['frame']>frame:
                nodes[key]=dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=(record['frame']-frame)*2),**{'await':True})],to=key+'.waiting')])
                nodes[key+'.waiting']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),to=key+'.emit')])
                key+='.emit'
            frame=record['frame']
            commands=[]
            branches=None
            if record['type']==7:
                bone=record['bone']
                if bone*4>len(links):raise ValueError('Timed Gear visibility references an absent bone.')
                if bone and struct.unpack_from('<h',links,(bone-1)*4)[0]>=0:
                    commands.append(dict(type='rig.part_visible',args=dict(actor=actor,part=f'Part{bone-1}',visible=record['visible'])))
            elif record['type']==5:
                if record['variant'] not in (0,1,2):raise ValueError('Untranslated timed Gear voice variant.')
                excluded=[state for state,bit in enumerate((1,1,8,8,4,2)) if record['filter_flags']&bit]
                # Retail 800b12d0 permits all states for mask zero. A nonzero
                # mask permits only source result types 0..5, excluding each
                # type whose dispatch bit is present in the record.
                allowed={'all':[dict(path=['pose','hit_type'],op='lt',value=6),{'not':dict(path=['pose','hit_type'],op='in',value=excluded)}]} if record['filter_flags'] else {}
                branches=[]
                sounds=[]
                for sound in [record['sound']]+([record['secondary_sound']] if record['secondary_sound'] else []):
                    selector=record['bank_selector']
                    if selector==0:asset,kind,resource=f'resident.{sound}','sound',sound
                    elif selector==1:
                        model={'battle-weltall':0,'battle-enemy0':1,'battle-enemy2':2}.get(rig.resource)
                        if model is None:raise ValueError('Unverified timed Gear base sound source.')
                        asset,kind,resource=f'gear.base.{rig.resource}.{sound}','gear_base_sound',model*256+sound
                    elif selector==2 and bank is not None:asset,kind,resource=f'gear.aux.{bank}.{sound}','gear_sound',bank*256+sound
                    else:raise ValueError('Unresolved timed Gear sound bank.')
                    requests.add((kind,resource,'sound/'+asset))
                    sounds.append(dict(type='sound.play',args=dict(asset=asset,channel=3+len(sounds),pan=0.0),args_from=dict(volume=['pose','volume'])))
                branches.append(dict(automatic=True,when=allowed,commands=sounds,to=following))
                if record['filter_flags']:branches.append(dict(automatic=True,when={'not':allowed},to=following))
            else:raise ValueError(f"Untranslated timed Gear pose effect type {record['type']}.")
            nodes[key]=dict(transitions=branches if branches is not None else [dict(automatic=True,commands=commands,to=following)])
        entry='record.0' if records else 'finish'
        nodes['finish']=dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=(final_frame-frame)*2),**{'await':True})],to='finish.waiting')])
        ending=dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]))
        ending.update(dict(to=entry) if loop else dict(end='complete'))
        nodes['finish.waiting']=dict(transitions=[ending])
        for node in nodes.values():
            node['transitions'].insert(0,dict(automatic=True,when=dict(path=['pose','active'],value=False),cancel_wait=True,end='stopped'))
        flow=dict(id=identifier,start_action='pose.start',repeatable=True,entry=entry,journal_transitions=False,nodes=nodes,enter_commands=[dict(type='rig.animation',args=args)],end_commands=[dict(type='rig.stop',args=dict(actor=actor))])
        return dict(schema=1,catalog=[flow],actions={'pose.start':dict(effects=[dict(op='set',path=['pose','active'],value=True)]),'pose.stop':dict(effects=[dict(op='set',path=['pose','active'],value=False)])},world=dict(pose=dict(active=False,hit_type=0,volume=1.0)),configuration=dict(journal_lifecycle=False),audio_requests=sorted(requests),source=dict(actor=actor,pose=index,bank=bank,loop=loop,sound_variant=sound_variant,pose_sha256=hashlib.sha256(data).hexdigest()))

    def __init__(self,rig,action,actor,bank=None,target=None):
        self.rig,self.action,self.actor,self.bank = rig,action,str(actor),bank
        self.target = None if target is None else str(target)
        self.animation = rig.parts(rig.data2[-2])
        self.poses = rig.parts(self.animation[0])
        self.extra = None if bank is None else rig.parts(rig.parts(rig.auxiliary_data[bank])[0])
        if action<0x50:
            self.code = self.animation[action+1]
        elif self.extra is not None:
            self.code = self.extra[action-0x50+1]
        else:raise ValueError('The action requires an auxiliary animation resource.')
        self.id = f'gear.{actor}.action.{action}'
        self.initial_bank = bank

    def compile(self):
        nodes,contexts,spans,pending = {},{},{},[(0,self.initial_bank,False)]
        def pose(index,hold=False,loop=False):
            if index>=0xfe:
                if getattr(self.rig,'default_pose_dynamic',False):raise ValueError('Untranslated context-dependent Gear idle pose.')
                index=self.rig.default_pose
            if index>=0x40:
                if self.extra is None:raise ValueError('A Gear pose requires its original auxiliary resource.')
                records = self.rig.parts(self.extra[0])
                data = records[index-0x40]
                name = f'bank{self.bank}_'+('frame' if hold else 'pose')+str(index)
            else:
                data = self.poses[index]
                name = ('frame_' if hold else 'pose_')+str(index)
            if loop and not hold:name+='_loop'
            if len(data)<24:raise ValueError('The Gear action references an absent pose.')
            return name,data
        while pending:
            pc,bank,wait_looping=pending.pop()
            if pc in contexts:
                if contexts[pc][0]!=bank or (contexts[pc][1]!=wait_looping and self.code[pc] not in (0,2,3)):raise ValueError('Incompatible Gear action branch state.')
                continue
            if pc<0 or pc+2>len(self.code):raise ValueError('Invalid Gear action branch.')
            if any(start<pc<end for start,end in spans.items()):raise ValueError('Gear branch overlaps an instruction.')
            contexts[pc]=(bank,wait_looping)
            self.bank=bank
            self.extra=None if bank is None else self.rig.parts(self.rig.parts(self.rig.auxiliary_data[bank])[0])
            word = struct.unpack_from('<H',self.code,pc)[0]
            op,arg = word&255,word>>8
            commands,effects,length,blocking,terminal = [],[],2,False,False
            branches=None
            guard=None
            if op in (0,2,3):terminal=True
            elif op==1:
                length=4
                if pc+length>len(self.code):raise ValueError('Truncated Gear frame wait.')
                # Retail 800ab11c advances when counter >= operand, using the
                # 30 Hz bone-update count, not render-frame delta or > operand.
                ticks=max(1,struct.unpack_from('<H',self.code,pc+2)[0]*2)
                blocking=True
                commands.append(dict(type='wait',args=dict(ticks=ticks),**{'await':True}))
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
            elif op==6:
                effects = [dict(op='set',path=['rig_resources',self.actor,'bank'],value=None),dict(op='set',path=['rig_resources',self.actor,'ready'],value=False)]
            elif op in (8,0x0a):
                if arg:raise ValueError(f'Untranslated selective Gear track release at {pc:#x}')
                commands.append(dict(type='rig.stop',args=dict(actor=self.actor)))
            elif op==0x0c:commands.append(dict(type='actor.motion_reset',args=dict(actor=self.actor)))
            elif op==0x10:
                wait_looping=False
                name,_ = pose(arg,True)
                commands.append(dict(type='rig.animation',args=dict(actor=self.actor,clips=[name],loop=True)))
                effects.append(dict(op='set',path=['rig_resources',self.actor,'wait_mode'],value='blend'))
            elif op==0x11:
                length = 4
                if pc+length>len(self.code):raise ValueError('Truncated Gear pose binding.')
                control = struct.unpack_from('<H',self.code,pc+2)[0]
                if control&~0x100:raise ValueError(f'Untranslated Gear animation track group at {pc:#x}')
                name,data = pose(arg,loop=bool(control&0x100))
                if struct.unpack_from('<h',data,18)[0]:raise ValueError(f'Untranslated timed Gear pose effects at {pc:#x}')
                commands.append(dict(type='rig.animation',args=dict(actor=self.actor,clips=[name],loop=bool(control&0x100))))
                from .rig_assets import RigAssetImporter
                motion=RigAssetImporter.root_motion(self.rig,data,bool(control&0x100))
                if motion is not None:commands[-1]['args']['root_motion']=motion
                wait_looping=bool(control&0x100)
                effects.append(dict(op='set',path=['rig_resources',self.actor,'wait_mode'],value='clip'))
            elif op==0x13:
                length = 6
                if pc+length>len(self.code):raise ValueError('Truncated Gear pose interpolation.')
                frame,mode,repeat,ticks = struct.unpack_from('<4B',self.code,pc+2)
                if arg or mode or repeat:raise ValueError(f'Untranslated Gear interpolation mode at {pc:#x}')
                name,_ = pose(frame,True)
                wait_ticks = ticks*2
                wait_looping=False
                commands.append(dict(type='rig.animation',args=dict(actor=self.actor,clips=[name],loop=True,blend_ticks=wait_ticks)))
                effects.append(dict(op='set',path=['rig_resources',self.actor,'wait_mode'],value='blend'))
            elif op==0x21:
                if arg:raise ValueError(f'Untranslated Gear animation wait group at {pc:#x}')
                if wait_looping:raise ValueError('Untranslated completion wait on a looping Gear pose.')
                blocking = True
                commands.append(dict(type='rig.wait',args=dict(actor=self.actor),args_from=dict(mode=['rig_resources',self.actor,'wait_mode']),**{'await':True}))
            elif op==0x24:commands.append(dict(type='actor.rig_visible',args=dict(actor=self.actor,visible=bool(arg&1))))
            elif op==0x23:
                length=4
                if pc+length>len(self.code):raise ValueError('Truncated Gear part visibility instruction.')
                if arg&~1:raise ValueError('Untranslated recursive Gear part visibility.')
                bone=struct.unpack_from('<H',self.code,pc+2)[0]
                links=self.rig.data1[2]
                if bone*4>len(links):raise ValueError('Gear visibility references an absent bone.')
                if bone and struct.unpack_from('<h',links,(bone-1)*4)[0]>=0:
                    commands.append(dict(type='rig.part_visible',args=dict(actor=self.actor,part=f'Part{bone-1}',visible=bool(arg))))
            elif op==0x58:
                if arg!=0xff or self.target is None:raise ValueError(f'Untranslated Gear target interpolation at {pc:#x}')
                effects.append(dict(op='set',path=['rig_resources',self.actor,'target'],value=self.target))
            elif op==0x43:
                if arg>1 or self.target is None:raise ValueError(f'Untranslated Gear yaw interpolation at {pc:#x}')
                commands.append(dict(type='actor.face_actor',args=dict(actor=self.actor,target=self.target)))
            elif op in (0x4b,0x4d):
                length=8
                if pc+length>len(self.code):raise ValueError('Truncated Gear translation vector.')
                if arg:raise ValueError('Untranslated Gear translation vector options.')
                vector=struct.unpack_from('<3h',self.code,pc+2)
                factor=self.rig.scale/64*(60 if op==0x4b else 3600)
                # Retail yaw faces negative Z; the native rig root includes
                # its 180-degree basis conversion, so local motion needs the
                # same basis while actor headings face their native target.
                value=[vector[0]*factor,-vector[1]*factor,vector[2]*factor]
                commands.append(dict(type='actor.motion',args=dict(actor=self.actor,local=True,heading_offset=math.pi,**{'velocity' if op==0x4b else 'acceleration':value})))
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
                guard=dict(path=['rig_resources',self.target,'busy'],op='ne',value=bool(value&1))
            elif op==0x6d:
                effects.append(dict(op='set',path=['rig_resources',self.actor,'busy'],value=bool(arg&1)))
            else:raise ValueError(f'Gear action {self.action}: unsupported opcode {op:02x} at {pc:#06x}')
            if any(pc<start<pc+length for start in spans):raise ValueError('Gear branch overlaps an instruction.')
            spans[pc]=pc+length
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
                        # bone updates. A taken 70 branch yields one 30 Hz
                        # update, independently of the 60 Hz presentation.
                        branch['commands']=[dict(type='wait',args=dict(ticks=2),**{'await':True})]
                        nodes[waiting]=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),to=f'pc.{destination:04x}')])
                    transitions.append(branch)
                    pending.append((destination,self.bank,wait_looping))
                nodes[key]=dict(transitions=transitions)
                continue
            if terminal:edge['end']='complete'
            elif blocking:
                edge['to']=key+'.waiting'
                nodes[edge['to']] = dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),to=next_key)])
            else:edge['to']=next_key
            nodes[key]=dict(transitions=[edge])
            if not terminal:pending.append((pc+length,self.bank,wait_looping))
        if not nodes or not any(any("end" in edge for edge in node["transitions"]) for node in nodes.values()):raise ValueError('A Gear action has no verified termination.')
        flow = dict(id=self.id,start_action='gear.play',entry='pc.0000',journal_transitions=False,nodes=nodes)
        return dict(schema=1,catalog=[flow],actions={'gear.play':{}},world=dict(rig_resources={self.actor:dict(bank=self.initial_bank,ready=self.initial_bank is not None,target=self.target,target_snapshot=None,busy=False,wait_mode='clip')}),configuration=dict(journal_lifecycle=False),source=dict(action=self.action,actor=self.actor,target=self.target,bank=self.initial_bank,script_sha256=hashlib.sha256(self.code).hexdigest()))
