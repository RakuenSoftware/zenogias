"""Translate the opening's camera/effect controller bundle to native flows.

The bundle contains invisible controllers, not character images. Camera motion,
completion barriers, flashes and waits belong to wol-engine at runtime. Format
reference: Noah (MIT); fader and camera callbacks are verified in the owned US
Battle overlay (800c1390 and 800bb...), not inferred from opcode labels.
"""
import hashlib
import struct
from .rig_assets import RigAssetImporter
from .xenogears_disc import unpack


class BattleChoreographyCompiler:
    def __init__(self,data,*,animation=None):
        self.data = data
        self.animation = RigAssetImporter.parts(data)[0] if animation is None else animation

    def header(self,offset):
        if not 0<=offset<=len(self.animation)-6:raise ValueError('Invalid choreography animation header.')
        flags,relative = struct.unpack_from('<2H',self.animation,offset)
        return ((flags>>8)&7)+(8 if flags&0x4000 else 0),offset+2+relative

    def controller(self,header,*,linked_effects=False,damage_type=None,combo=None):
        mode,pc = self.header(header)
        if mode not in (4,10,11):raise ValueError('Untranslated choreography controller type.')
        component = 'eye' if mode==10 else 'target'
        commands,goal,speed,moving,timeout,branch,radius = [],None,0,False,0,None,0;loops=[];climb=0;calls=[]
        for instruction in range(512):
            if not 0<=pc<len(self.animation):raise ValueError('Choreography controller exceeds its resource.')
            op = self.animation[pc]
            if linked_effects and op==0x98:
                commands.append(dict(type='compiler.camera_instruction',args=dict(pc=pc)));pc+=1;continue
            if op in (0x8e,0x98):
                if moving:raise ValueError('An unfinished camera controller has no stop condition.')
                if op==0x98 and self.animation[pc+1]!=0x8e:raise ValueError('Untranslated camera parent barrier continuation.')
                return mode,commands
            if moving and branch is not None and (op<0x40 or op==0xa7) and self.animation[pc+(2 if op==0xa7 else 1)]==0xe1:
                # <wait> E1 <back to the wait>, with the FB branch just past it: the motion has no frame limit
                # and ends only when 800b5854 reports arrival or overshoot.
                after=pc+(2 if op==0xa7 else 1)
                if after+struct.unpack_from('<h',self.animation,after+1)[0]!=pc or branch!=after+3:raise ValueError('Untranslated camera motion wait loop.')
                timeout=None;pc=branch;continue
            if op<0x80 or op==0xa7:
                ticks = ((op&15)+1 if op<0x40 else 1) if op<0x80 else self.animation[pc+1]+2
                if op==0xa7 and self.animation[pc+1]&0x80:raise ValueError('Untranslated global sprite cadence change.')
                if moving:
                    if timeout is None:raise ValueError('An unbounded camera motion continues waiting.')
                    timeout+=ticks
                elif climb:commands.append(dict(type='compiler.camera_velocity',args=dict(component=component,velocity=climb,ticks=ticks)))
                else:commands.append(dict(type='wait',args=dict(ticks=ticks),**{'await':True}))
                pc+=2 if op==0xa7 else 1
            elif linked_effects and op==0xb4:
                loops.append([pc+2,self.animation[pc+1]+1]);pc+=2
            elif linked_effects and op==0xe4:
                target=pc+struct.unpack_from('<h',self.animation,pc+1)[0]
                if not loops or loops[-1][0]!=target:raise ValueError('Unbalanced camera controller loop.')
                loops[-1][1]-=1
                if loops[-1][1]:pc=target
                else:loops.pop();pc+=3
            elif linked_effects and op in (0x99,0x9a,0x9b,0x9c,0xcd,0xce,0xe7):
                commands.append(dict(type='compiler.camera_instruction',args=dict(pc=pc)))
                pc+=3 if op in (0xcd,0xce,0xe7) else 1
            elif linked_effects and op==0xf8:
                # Battle 800c1960: branch to op+s16 on the drawing's result kind, as the linked effect controller
                # evaluates it (battle_effects.py op f8): 4 also matches 7, 8 is the Combo flag 800c4928, bit 7 inverts.
                kind=self.animation[pc+3]&127
                if not isinstance(damage_type,int) or kind not in (0,1,2,3,4,5,6,8) or kind==8 and not isinstance(combo,bool):raise ValueError('Untranslated camera controller result branch.')
                selected=combo if kind==8 else damage_type in (4,7) if kind==4 else damage_type==kind
                if self.animation[pc+3]&128:selected=not selected
                pc=pc+struct.unpack_from('<h',self.animation,pc+1)[0] if selected else pc+4
            elif linked_effects and op==0xbc and self.animation[pc+1] in (0xc0,0xc1):
                # Kernel BC (80020638..80020aa0): kind bit 0x40 stores the action target's (c0) or
                # origin's (c1) core position as the goal +a0/+a2/+a4, which the C3 1C motion and the FB
                # distance callback (800b5854 via 800b57e4) read. The goal is captured once, here.
                goal=dict(actor='origin' if self.animation[pc+1]&1 else 'target');pc+=2
            elif linked_effects and op in (0xe1,0xe2,0x85):
                # Kernel e2 pushes a three-byte return address and jumps to op+s16, e1 jumps, 85 returns. The
                # linked effect controller replays each to keep its own local stack; this pass follows the flow.
                commands.append(dict(type='compiler.camera_instruction',args=dict(pc=pc)))
                if op==0x85:
                    if not calls:raise ValueError('Camera controller return stack underflow.')
                    pc=calls.pop()
                else:
                    if op==0xe2:
                        if len(calls)>=32:raise ValueError('Camera controller call stack overflow.')
                        calls.append(pc+3)
                    pc+=struct.unpack_from('<h',self.animation,pc+1)[0]
            elif linked_effects and op in (0xe0,0xbc,0xca,0xcc):
                # cc (kernel 8001fd2c) only stores the local-data window +88h = program base + s16; the linked
                # effect controller owns that window (battle_effects.py, op cc).
                commands.append(dict(type='compiler.camera_instruction',args=dict(pc=pc)))
                pc+=3 if op in (0xe0,0xca,0xcc) else 2
            elif op==0xf9 and self.animation[pc+1] in (0x2d,0x2e):
                offset = pc+2+struct.unpack_from('<h',self.animation,pc+2)[0]
                point = struct.unpack_from('<3h',self.animation,offset)
                value = dict(x=point[0]/64,y=-point[1]/64,z=point[2]/64)
                if self.animation[pc+1]==0x2d:commands.append(dict(type='camera.snap',args=dict(component=component,destination=value)))
                else:goal=value
                pc+=4
            elif op==0x9d:pc+=1 # The preceding native snap publishes the same value.
            elif op in (0xa0,0xa5):
                value = struct.unpack_from('<b',self.animation,pc+1)[0]*60/(8*64)
                speed = value if op==0xa0 else speed+value
                pc+=2
            elif op==0xc3 and self.animation[pc+1]==0x1c:
                if goal is None or speed<=0:raise ValueError('A camera motion has no target or positive speed.')
                moving=True
                timeout=0
                pc+=2
            elif op==0xc3 and self.animation[pc+1] in (0x31,0x32):
                # Retail callbacks select GTE origin (160,112) or (160,164).
                commands.append(dict(type='camera.frustum_offset',args=dict(offset=[0,0 if self.animation[pc+1]==0x31 else 52/224])))
                pc+=2
            elif op==0xfb:
                if not moving:raise ValueError('A camera distance callback has no motion.')
                branch = pc+struct.unpack_from('<h',self.animation,pc+1)[0]
                radius = self.animation[pc+3]*2/64
                pc+=4
            elif op==0x8a:
                if moving:
                    if branch!=pc or timeout is not None and timeout<1:raise ValueError('Untranslated camera motion termination.')
                    # An unbounded source loop is a frame limit no battle reaches (2**31-1 frames).
                    target=dict(destination_actor_role=goal['actor']) if 'actor' in goal else dict(destination=goal)
                    commands.append(dict(type='camera.motion',args=dict(component=component,**target,speed=speed,stop_distance=radius,max_ticks=2**31-1 if timeout is None else timeout),**{'await':True}))
                else:commands.append(dict(type='camera.hold',args=dict(component=component)))
                moving=False
                pc+=1
            elif op==0xa1 and self.animation[pc+1]==0:climb=0;pc+=2
            elif op==0xa1 and linked_effects:
                # Kernel A1 (800219ac) replaces the controller's vertical velocity (signed byte, 1/8 source unit per
                # frame, as the sprite form in battle_effects); the controller's position is the camera component,
                # so each following wait moves that component by velocity*ticks. 8A clears only XZ.
                if moving:raise ValueError('A camera controller combines a goal motion with vertical velocity.')
                climb=struct.unpack_from('<b',self.animation,pc+1)[0];pc+=2
            elif op==0xa6 and linked_effects:
                # Kernel A6 (800218dc) adds the signed byte, in A1's units, to the vertical velocity word +10 that A1
                # replaces; the sum is not wrapped to a byte (Fei's Deathblow row 2 runs a1 60 a6 60: 0xc0 per frame).
                if moving:raise ValueError('A camera controller combines a goal motion with vertical velocity.')
                climb+=struct.unpack_from('<b',self.animation,pc+1)[0];pc+=2
            elif op==0xcb:
                # US800c13e4 ->800b3658 ramps alternating camera amplitude.
                offset=pc+1+struct.unpack_from('<h',self.animation,pc+1)[0]
                x,y,z,duration=self.animation[offset:offset+4]
                commands.append(dict(type='camera.shake',args=dict(amplitude=[x/64,-y/64,z/64],ticks=duration*2,pattern='alternate',period=2,space='world')))
                pc+=3
            elif op==0xca:
                if mode!=4:raise ValueError('A camera controller contains a non-camera fader.')
                offset = pc+1+struct.unpack_from('<h',self.animation,pc+1)[0]
                red,green,blue,duration,blend = self.animation[offset:offset+5]
                if blend not in (1,2,3,4):raise ValueError('Untranslated inherited Battle fader mode.')
                commands.append(dict(type='screen.color_effect',args=dict(blend={1:'mix',2:'add',3:'subtract',4:'add'}[blend],color=[value/255*(0.25 if blend==4 else 1) for value in (red,green,blue)],opacity=0.5 if blend==1 else 1,ticks=max(1,duration>>1))))
                pc+=3
            else:raise ValueError(f'Untranslated choreography opcode {op:02x} at {pc:#x}')
        raise ValueError('Choreography controller instruction limit exceeded.')

    def compile(self):
        catalog,instances = [],{}
        count = struct.unpack_from('<H',self.animation)[0]
        for clip in range(count):
            offset = struct.unpack_from('<H',self.animation,2+clip*2)[0]
            _,pc = self.header(offset)
            child=0
            while self.animation[pc]!=0x81:
                if self.animation[pc]!=0xe0:raise ValueError('Untranslated choreography parent program.')
                header = pc+1+struct.unpack_from('<h',self.animation,pc+1)[0]
                mode,commands = self.controller(header)
                identifier = f'choreography.{clip}.{child}'
                instances[identifier] = dict(running=0,completed=0)
                request = ['choreography','requests',str(clip)]
                own = ['choreography','instances',identifier]
                nodes = {}
                for index,command in enumerate(commands):
                    key,next_key = str(index),str(index+1)
                    edge = dict(automatic=True,commands=[command])
                    if command.get('await',False):
                        edge['to']=key+'.waiting'
                        nodes[edge['to']] = dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),to=next_key)])
                    else:edge['to']=next_key
                    nodes[key] = dict(transitions=[edge])
                nodes[str(len(commands))] = dict(transitions=[dict(automatic=True,end='complete')])
                flow = dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,entry='0',when=dict(path=request,op='gt',value_path=own+['completed']),enter=[dict(op='copy',path=own+['running'],value_path=request)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running'])],nodes=nodes)
                if mode in (10,11):flow['enter_commands']=[dict(type='camera.script',args=dict(enabled=True))]
                catalog.append(flow)
                pc+=3
                child+=1
                if child>8:raise ValueError('Unbounded choreography controller creation.')
        actions = {f'choreography.{clip}':dict(effects=[dict(op='add',path=['choreography','requests',str(clip)],value=1)]) for clip in range(count)}
        return dict(schema=1,catalog=catalog,actions=actions,world=dict(choreography=dict(requests={str(clip):0 for clip in range(count)},instances=instances)),configuration=dict(journal_lifecycle=False),source=dict(bundle_sha256=hashlib.sha256(self.data).hexdigest(),clips=count))

    @classmethod
    def from_disc(cls,disc,bundle=0):
        data = unpack(RigAssetImporter.parts(disc.file(disc.dirs[32]+1))[bundle])
        return cls(data).compile()
