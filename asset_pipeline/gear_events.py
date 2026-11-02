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
        nodes,pc,wait_looping = {},0,False
        def pose(index,hold=False):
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
            if len(data)<24:raise ValueError('The Gear action references an absent pose.')
            return name,data
        while pc<len(self.code):
            if pc+2>len(self.code):raise ValueError('Truncated Gear instruction.')
            word = struct.unpack_from('<H',self.code,pc)[0]
            op,arg = word&255,word>>8
            commands,effects,length,blocking,terminal = [],[],2,False,False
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
                name,data = pose(arg)
                if struct.unpack_from('<h',data,18)[0]:raise ValueError(f'Untranslated timed Gear pose effects at {pc:#x}')
                commands.append(dict(type='rig.animation',args=dict(actor=self.actor,clips=[name],loop=bool(control&0x100))))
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
            elif op==0x6d:
                effects.append(dict(op='set',path=['rig_resources',self.actor,'busy'],value=bool(arg&1)))
            else:raise ValueError(f'Gear action {self.action}: unsupported opcode {op:02x} at {pc:#06x}')
            edge = dict(automatic=True,effects=effects,commands=commands,source=dict(pc=pc,bytes=self.code[pc:pc+length].hex()))
            key,next_key = f'pc.{pc:04x}',f'pc.{pc+length:04x}'
            if terminal:edge['end']='complete'
            elif blocking:
                edge['to']=key+'.waiting'
                nodes[edge['to']] = dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),to=next_key)])
            else:edge['to']=next_key
            nodes[key]=dict(transitions=[edge])
            if terminal:break
            pc+=length
        if not nodes or not terminal:raise ValueError('A Gear action has no verified termination.')
        flow = dict(id=self.id,start_action='gear.play',entry='pc.0000',journal_transitions=False,nodes=nodes)
        return dict(schema=1,catalog=[flow],actions={'gear.play':{}},world=dict(rig_resources={self.actor:dict(bank=self.initial_bank,ready=self.initial_bank is not None,target=self.target,wait_mode='clip')}),configuration=dict(journal_lifecycle=False),source=dict(action=self.action,actor=self.actor,target=self.target,bank=self.initial_bank,script_sha256=hashlib.sha256(self.code).hexdigest()))
