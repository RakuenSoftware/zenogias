"""Convert battle effect controllers and particles to native presentation flows.

Child creation and bounded source loops are expanded during installation. The
runtime receives ordinary actor, sprite, screen and wait commands, never sprite
bytecode. Common particles use their own original atlas, even when their
controller lives in a Gear auxiliary bundle (Noah creation modes 5 and 6).
"""
import hashlib
import json
import math
from pathlib import Path
import struct
import numpy as np
from PIL import Image
from .rig_assets import RigAssetImporter as Rig
from .character_assets import CharacterAssetImporter


class BattleEffectCompiler:
    def __init__(self,disc,geometry=None,*,clock_path=None):
        self.disc=disc
        self.geometry=geometry or {}
        self.clock_path=list(clock_path) if clock_path is not None else None
        self.sources={}
        self.sprites={}
        self.actors=[]
        self.catalog=[]
        self.world={}
        self.roots=[]
        self.audio_requests=set()
        self.next_actor=1000

    def source(self,bank):
        if bank not in self.sources:
            if bank=='solid':
                sprite=CharacterAssetImporter.__new__(CharacterAssetImporter)
                sprite.images={0:(Image.new('RGBA',(1,1),(255,255,255,255)),dict(size=[1,1],offset=[0,0]))}
                self.sprites[bank]=sprite
                self.sources[bank]=b''
                return b''
            if bank is None:
                data=self.disc.file(self.disc.dirs[44])
                atlas=self.disc.file(self.disc.dirs[44]-1)
            else:
                parts=Rig.parts(Rig.parts(self.disc.file(self.disc.dirs[42]+bank-2))[1])
                data,atlas=parts[0],parts[4]
            textures=Rig.__new__(Rig)
            textures.data1=[atlas]
            textures.relocate=False
            textures.vram=[0]*(512*1024)
            textures.load_textures()
            self.sources[bank]=Rig.parts(data)[0]
            self.sprites[bank]=CharacterAssetImporter(data,textures.texture_words,(896,256),motion_hz=60)
        return self.sources[bank]

    def compile(self,identifier,args,rig):
        record=args['record']
        bank=args['bank'] if record['auxiliary_bundle'] else None
        data=self.source(bank)
        count=struct.unpack_from('<H',data)[0]&63
        animation=record['animation']
        if animation>=count:raise ValueError('Missing original battle effect animation.')
        header=struct.unpack_from('<H',data,2+animation*2)[0]
        scale=int(record['scale']*int(rig.scale*4096))>>8
        root=self.controller(identifier,bank,header,None,dict(color=[128,128,128],scale=2.0,velocity=[0,0,0],gravity=0.0),args,root_scale=scale/4096)
        root['enter_commands'].insert(0,dict(type='actor.attach',args=dict(actor=root['actor'],target=args['actor'],node='Bone'+str(record['bone']-1) if record['bone'] else 'Gear',offset=[record['offset'][0]/64,-record['offset'][1]/64,record['offset'][2]/64],follow=bool(record['flags']&1))))
        if record['placement']==1:root['enter_commands'].insert(1,dict(type='actor.ground',args=dict(actor=root['actor'])))
        elif record['placement']!=0:raise ValueError('Untranslated battle effect placement mode.')
        if record['absolute_yaw']:raise ValueError('Untranslated absolute battle effect heading.')
        flow=root['flow']
        flow['enter_commands']=root['enter_commands']
        self.roots.append(identifier)
        return root['request']

    def controller(self,identifier,bank,header,parent,inherited,context,root_scale=None):
        data=self.source(bank)
        flags,relative=struct.unpack_from('<2H',data,header)
        mode=((flags>>8)&7)+(8 if flags&0x4000 else 0)
        if mode==3 and parent is not None:mode=inherited.get('render_mode')
        if mode not in (0,4,5,9):raise ValueError(f'Untranslated battle effect render mode {mode}.')
        actor=str(self.next_actor)
        self.next_actor+=1
        sprite_bank='solid' if mode==9 else None if mode==5 else bank
        self.source(sprite_bank)
        self.actors.append(dict(id=int(actor),model=-1,sprite=True,position=[0,0,0],effect_asset='battle-effect.'+str(sprite_bank)))
        own=['battle_effects',identifier]
        self.world[identifier]=dict(requested=0,running=0,completed=0,position=dict(x=0,y=0,z=0),heading=0.0,pitch=0.0,radius=0.0,random=0,rotation=dict(x=0,y=0,z=0),scratch=0,move_speed=0,move_operand=0,motion_speed=0.0)
        flow=dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,entry='0',when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),enter=[dict(op='copy',path=own+['running'],value_path=own+['requested']),dict(op='add',path=['presentation','effects_active'],value=1)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running']),dict(op='add',path=['presentation','effects_active'],value=-1)],end_commands=[dict(type='actor.visible',args=dict(actor=actor,visible=False)),dict(type='actor.motion_reset',args=dict(actor=actor)),dict(type='actor.detach',args=dict(actor=actor))],nodes={})
        if parent is None:flow['enter'].insert(1,dict(op='set',path=own+['move_speed'],value=0))
        self.catalog.append(flow)
        enter_commands=[dict(type='actor.visible',args=dict(actor=actor,visible=mode!=9)),dict(type='actor.motion_reset',args=dict(actor=actor))]
        if mode==9:enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,scale=3)))
        if parent is not None:enter_commands.append(dict(type='actor.attach',args=dict(actor=actor,target=parent,offset=[0,0,0],follow=False)))
        state=dict(inherited)
        state['color']=list(inherited['color'])
        state['velocity']=list(inherited['velocity'])
        state['opacity']=1.0
        state['local_allocated']=False
        state.pop('data_window',None)
        state['external_values']={}
        state['render_mode']=mode
        enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,blend='mix',color=[value/(255 if mode==9 else 128) for value in state['color']]+[1.0])))
        if not flags&0x2000:state['scale']=2.0
        if root_scale is not None:state['scale']=root_scale
        gravity=(flags>>2)&63
        if gravity&32:gravity-=64
        state['gravity']=-gravity*2048/(65536*64)*3600
        if mode!=9:enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,scale=state['scale'])))
        if state['gravity']:enter_commands.append(dict(type='actor.motion',args=dict(actor=actor,acceleration=[0,state['gravity'],0],integration='explicit')))
        nodes=flow['nodes']
        step=0
        def emit(commands=None,effects=None,ticks=None):
            nonlocal step
            key=str(step)
            edge=dict(automatic=True,commands=commands or [],effects=effects or [],to=str(step+1))
            if ticks is not None:
                edge['commands'].append(dict(type='wait',args=dict(ticks=max(1,ticks)),**{'await':True}))
                edge['to']=key+'.waiting'
                nodes[edge['to']]=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),to=str(step+1))])
            nodes[key]=dict(transitions=[edge])
            step+=1
        emit(ticks=1)
        pc=header+2+relative
        stack=[]
        calls=[]
        frame=0
        blend='mix'
        for instruction in range(4096):
            if not 0<=pc<len(data):raise ValueError('Battle effect controller exceeds its bundle.')
            op=data[pc]
            start=pc
            pc+=1
            sound_operand=None
            sound_primary=False
            if op in (0xc8,0xe8) and data[pc] == (0xb9 if op==0xc8 else 0x4f):
                sound_primary=op==0xe8
                selector=data[pc+1]
                address=state.get('data_window',-len(data)-128)+(selector&127)
                if not selector&128 or not 0<=address<len(data):raise ValueError('Untranslated indexed battle sprite sound local.')
                sound_operand=state['external_values'].get(address,data[address]);pc+=2;op=0xb9
            if op in (0x8e,0x8f,0x80,0x81):break
            if op<0x80:
                if op<0x10:frame=0 if mode==9 else frame+1
                elif op<0x30:raise ValueError('Untranslated battle effect directional frame table.')
                delay=(op&15)+1 if op<0x40 else 1
                commands=[]
                if mode==9:commands.append(dict(type='actor.visible',args=dict(actor=actor,visible=frame==0)))
                elif frame:
                    self.sprites[sprite_bank].frame(frame)
                    commands.append(dict(type='actor.animation',args=dict(actor=actor,name=f'frame.{frame}')))
                emit(commands,ticks=delay)
            elif op==0xbe:
                packed=struct.unpack_from('<H',data,pc)[0]
                pc+=2
                if packed&0x8600:raise ValueError('Untranslated battle effect frame mapping or flip.')
                frame=packed&511
                if mode==9:commands=[dict(type='actor.visible',args=dict(actor=actor,visible=frame==0))]
                else:
                    self.sprites[sprite_bank].frame(frame)
                    commands=[dict(type='actor.animation',args=dict(actor=actor,name=f'frame.{frame}'))]
                emit(commands,ticks=((packed>>11)&15)+1)
            elif op==0xe0:
                child_header=pc+struct.unpack_from('<h',data,pc)[0]
                pc+=2
                child=self.controller(identifier+'.child.'+str(step),bank,child_header,actor,state,context)
                child['flow']['enter_commands']=child['enter_commands']
                emit(effects=[dict(op='copy',path=child['request'][:-1]+['move_speed'],value_path=own+['move_speed']),dict(op='add',path=child['request'],value=1)])
            elif op==0xb4:stack.append(data[pc]);pc+=1
            elif op in (0xe1,0xe2):
                if op==0xe2:
                    if len(calls)>=32:raise ValueError('Battle sprite call stack overflow.')
                    calls.append((pc+2,state['local_allocated']))
                    state['local_allocated']=False
                pc=start+struct.unpack_from('<h',data,pc)[0]
            elif op==0x85:
                if not calls:raise ValueError('Battle sprite return stack underflow.')
                pc,state['local_allocated']=calls.pop()
            elif op==0xf8:
                damage=context.get('damage_type');kind=data[pc+2]&127
                if not isinstance(damage,int) or kind not in (0,4,5):raise ValueError('Untranslated battle sprite result branch.')
                # Retail800c19f4 groups damage kinds4 and7 in the same branch.
                # The source's high bit inverts the selected predicate.
                selected=damage in (4,7) if kind==4 else damage==kind
                if data[pc+2]&128:selected=not selected
                pc=start+struct.unpack_from('<h',data,pc)[0] if selected else pc+3
            elif op==0xe4:
                if not stack:raise ValueError('Battle effect loop stack underflow.')
                remaining=stack.pop()
                offset=struct.unpack_from('<h',data,pc)[0]
                if remaining:stack.append(remaining-1);pc=start+offset
                else:pc+=2
            elif op==0xa7:
                delay=data[pc];pc+=1
                if delay&128:
                    if self.clock_path is None:raise ValueError('Untranslated battle effect global cadence.')
                    emit([dict(type='presentation.pause',args=dict(domain='actors',ticks=(delay&127)+1))],ticks=1)
                else:emit(ticks=delay+2)
            elif op==0xb8:
                if data[pc]!=1 or calls:raise ValueError(f'Untranslated battle effect local allocation {data[pc]} at {start:#x}.')
                state['local_allocated']=True;pc+=1
            elif op==0xe5:
                if data[pc]!=0 or not state['local_allocated']:raise ValueError('Untranslated battle effect random local.')
                emit(effects=[dict(op='random',path=own+['scratch'],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+['scratch'],operator='bit_and',value=255,bits=32),dict(op='copy',path=own+['scratch'],value_path=own+['scratch'],scale=data[pc+1]/256,rounding='floor')])
                pc+=2
            elif op in (0xa0,0xa5,0xc8):
                indexed=op==0xc8;operation=data[pc] if indexed else op
                if indexed:
                    selector=data[pc+1]
                    if selector&128:
                        address=state.get('data_window',-len(data)-128)+(selector&127)
                        if not 0<=address<len(data):raise ValueError('Missing battle sprite external local window.')
                        operand=state['external_values'].get(address,data[address])
                        effects=[dict(op='set',path=own+['move_operand'],value=operand)]
                    elif selector==0 and state['local_allocated']:
                        effects=[dict(op='copy',path=own+['move_operand'],value_path=own+['scratch'])]
                    else:raise ValueError('Untranslated indexed battle effect operation.')
                    if operation not in (0xa0,0xa5):raise ValueError('Untranslated indexed battle effect operation.')
                    pc+=2
                else:
                    effects=[dict(op='set',path=own+['move_operand'],value=data[pc])];pc+=1
                # Battle's C8 handler (800c1fc8) resolves the selected local and
                # dispatches its generic operation. A0/A5 read that byte signed.
                effects += [dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='math',path=own+['move_operand'],operator='mul',value=8192,bits=32,signed=True),dict(op='copy',path=own+['move_speed'],value_path=own+['move_operand']) if operation==0xa0 else dict(op='math',path=own+['move_speed'],operator='add',value_path=own+['move_operand'],bits=32,signed=True),dict(op='copy',path=own+['motion_speed'],value_path=own+['move_speed'],scale=60/(65536*64))]
                emit([dict(type='actor.motion',args=dict(actor=actor,velocity_z=0,local=True,integration='explicit'),args_from=dict(velocity_x=own+['motion_speed']))],effects)
            elif op==0xcc:
                # CC selects the external local-data window, not a texture or
                # animation bundle. Only high-bit local operands dereference it.
                state['data_window']=start+struct.unpack_from('<h',data,pc)[0]
                pc+=2
            elif op==0xdf:
                selector,value=data[pc:pc+2];pc+=2
                address=state.get('data_window',-len(data)-128)+(selector&127)
                if not selector&128 or not 0<=address<len(data):raise ValueError('Untranslated battle sprite literal local write.')
                state['external_values'][address]=value
            elif op in (0xb0,0xb9):
                if sound_operand is None:sound_operand=data[pc];pc+=1
                sound=dict(kind='sprite_sound') if op==0xb0 else context.get('sound',{})
                kind=sound.get('kind')
                if kind=='character_sound' and sound.get('character') in (0,2):
                    asset=f'character.{sound["character"]}.{sound_operand}';number=sound['character']*256+sound_operand
                elif kind=='sprite_sound':asset=f'battle.sprite.{sound_operand}';number=sound_operand
                else:raise ValueError('Untranslated battle sprite sound bank.')
                self.audio_requests.add((kind,number,'sound/'+asset))
                parameters=dict(asset=asset,channel=7 if sound_primary else -1)
                if not sound_primary:parameters['channels']=list(range(7))
                emit([dict(type='sound.play',args=parameters)])
            elif op==0xbc:
                kind=data[pc];pc+=1
                if kind<128 and parent is not None:
                    # The source reads the parent's subgroup translation, or
                    # zero when its optional transform table is absent. CF and
                    # other subgroup writers remain strict conversion errors.
                    if inherited.get('render_mode') in (0,5):
                        emit([dict(type='actor.attach',args=dict(actor=actor,target=parent,offset=[0,0,0],follow=False))])
                    continue
                if kind!=0x94:raise ValueError(f'Untranslated battle effect target attachment {kind:#x} at {start:#x}.')
                target=context['context']['target']
                if target not in self.geometry:raise ValueError('Battle effect target dimensions were not supplied.')
                half=int(self.geometry[target]['height']*64)//2
                emit([dict(type='actor.attach',args=dict(actor=actor,target=target,offset=[0,(half-half//2)/64,0],follow=False))])
            elif op==0xbf:
                size=data[pc];pc+=1
                if mode!=9:raise ValueError('Untranslated battle effect primitive dimension.')
                emit([dict(type='sprite.style',args=dict(actor=actor,scale=size))])
            elif op==0xa3:
                value=struct.unpack_from('<b',data,pc)[0];pc+=1
                gravity=-value*128/(65536*64)*3600
                state['gravity']=gravity
                emit([dict(type='actor.motion',args=dict(actor=actor,acceleration=[0,gravity,0],integration='explicit'))])
            elif op in (0xbb,0x91):
                # BB only biases PS1 ordering-table depth; 91 clears texture
                # modulation bypass. Native sprites always apply their tint.
                if op==0xbb:pc+=1
            elif op==0xba:
                mode_value=data[pc];pc+=1
                if mode_value not in (0,1,2,3):raise ValueError('Untranslated battle effect transparency.')
                blend={0:'mix',1:'mix',2:'add',3:'subtract'}[mode_value]
                # PS1 ABR0 averages foreground and background. Treating this
                # as an opaque native mix turns smoke into solid grey chunks.
                state['opacity']=0.5 if mode_value==1 else 1.0
                emit([dict(type='sprite.style',args=dict(actor=actor,blend=blend,color=[value/(255 if mode==9 else 128) for value in state['color']]+[state['opacity']]))])
            elif op in (0xb5,0xe7):
                state['scale']=data[pc]/16 if op==0xb5 else state['scale']+struct.unpack_from('<h',data,pc)[0]/4096
                pc+=1 if op==0xb5 else 2
                emit([dict(type='sprite.style',args=dict(actor=actor,scale=state['scale']))])
            elif op in (0xf1,0xf2):
                values=list(data[pc:pc+3]);pc+=3
                if op==0xf2:
                    values=[value-256 if value&128 else value for value in values]
                    values=[max(0,min(255,old+delta)) for old,delta in zip(state['color'],values)]
                state['color']=values
                emit([dict(type='sprite.style',args=dict(actor=actor,color=[value/(255 if mode==9 else 128) for value in values]+[state['opacity']]))])
            elif op==0xaa:
                value=struct.unpack_from('<b',data,pc)[0];pc+=1
                emit([dict(type='actor.offset',args=dict(actor=actor,offset=dict(x=0,y=-int(value*state['scale'])/64,z=0)))])
            elif op in (0xc0,0xc1):
                magnitude=data[pc];pc+=1
                effects=[]
                effects.extend([dict(op='random',path=own+['radius'],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+['radius'],operator='bit_and',value=255,bits=32),dict(op='copy',path=own+['radius'],value_path=own+['radius'],scale=magnitude/256,rounding='floor'),dict(op='copy',path=own+['radius'],value_path=own+['radius'],scale=state['scale'],rounding='floor'),dict(op='copy',path=own+['radius'],value_path=own+['radius'],scale=1/64)])
                for name in (('heading','pitch') if op==0xc1 else ('heading',)):
                    effects.extend([dict(op='random',path=own+[name],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+[name],operator='bit_and',value=4095,bits=32),dict(op='copy',path=own+[name],value_path=own+[name],scale=math.tau/4096)])
                effects.append(dict(op='set',path=own+['position'],value=dict(x=0,y=0,z=0)))
                effects.append(dict(op='orbit',path=own+['position'],origin_path=own+['position'],heading_path=own+['heading'],pitch_path=own+['pitch'],distance_path=own+['radius']))
                emit([dict(type='actor.offset',args=dict(actor=actor),args_from=dict(offset=own+['position']))],effects)
            elif op==0xc4:
                spread=data[pc];pc+=1
                effects=[dict(op='random',path=own+['random'],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+['random'],operator='bit_and',value=255,bits=32),dict(op='copy',path=own+['random'],value_path=own+['random'],scale=spread/256,rounding='floor'),dict(op='copy',path=own+['rotation','z'],value_path=own+['random'],scale=math.tau/256,offset=-(spread//2)*math.tau/256)]
                emit([dict(type='actor.motion',args=dict(actor=actor),args_from=dict(velocity_rotation=own+['rotation']))],effects)
            elif op==0xac:
                spread=data[pc];pc+=1
                effects=[dict(op='random',path=own+['random'],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+['random'],operator='bit_and',value=255,bits=32),dict(op='copy',path=own+['random'],value_path=own+['random'],scale=spread/256,rounding='floor'),dict(op='copy',path=own+['heading'],value_path=own+['random'],scale=math.tau/256,offset=-(spread//2)*math.tau/256)]
                emit([dict(type='actor.turn',args=dict(actor=actor),args_from=dict(radians=own+['heading']))],effects)
            elif op==0x8a:
                emit([dict(type='actor.motion',args=dict(actor=actor,velocity_x=0,velocity_z=0))],
                     [dict(op='set',path=own+['move_speed'],value=0),dict(op='set',path=own+['motion_speed'],value=0)])
            elif op==0xec and data[pc]==0x34:
                value=struct.unpack_from('<b',data,pc+1)[0];pc+=2
                gravity=-int(value*2*2)*32/(65536*64)*3600
                state['gravity']=gravity
                emit([dict(type='actor.motion',args=dict(actor=actor,acceleration=[0,gravity,0],integration='explicit'))])
            elif op==0xc3 and data[pc] in (0x0a,0x1f):
                kind=data[pc];pc+=1
                emit([dict(type='sprite.style',args=dict(actor=actor,align_velocity=True))] if kind==0x0a else [dict(type='actor.physics',args=dict(actor=actor,ground=True,collision=False))])
            elif op==0xca:
                offset=pc+struct.unpack_from('<h',data,pc)[0];pc+=2
                red,green,blue,ticks,mode_value=data[offset:offset+5]
                if mode_value not in (1,2,3,4):raise ValueError('Untranslated battle effect fader.')
                emit([dict(type='screen.color_effect',args=dict(blend={1:'mix',2:'add',3:'subtract',4:'add'}[mode_value],color=[value/255*(0.25 if mode_value==4 else 1) for value in (red,green,blue)],opacity=0.5 if mode_value==1 else 1.0,ticks=max(1,ticks>>1),clock='actors' if self.clock_path is not None else 'presentation'))])
            else:raise ValueError(f'Untranslated battle effect opcode {op:02x} at {start:#x}.')
        else:raise ValueError('Unbounded battle effect program.')
        nodes[str(step)]=dict(transitions=[dict(automatic=True,end='complete')])
        flow['enter_commands']=enter_commands
        return dict(actor=actor,flow=flow,enter_commands=enter_commands,request=own+['requested'])

    def link_timelines(self):
        """Merge each finite effect tree into one native timed program.

        Children retain independent actor physics. Their authored waits and
        spawn times become absolute offsets in their root's timeline, avoiding
        a separate VM-sized flow for every fading particle. Argument snapshots
        preserve the value bound at each original native command boundary.
        """
        from copy import deepcopy
        definitions={flow['id']:flow for flow in self.catalog}
        linked=[]
        for root in self.roots:
            bins={}
            command_serial=0
            def schedule(identifier,clock,main=False):
                nonlocal command_serial
                flow=definitions[identifier]
                key=flow['entry']
                enter_effects=[] if main else [operation for operation in flow['enter'] if operation.get('path')!=['battle_effects',identifier,'running']]
                entries=[(enter_effects,flow.get('enter_commands',[]))]
                visited=set()
                while True:
                    for operations,commands in entries:
                        bucket=bins.setdefault(clock,dict(effects=[],commands=[]))
                        for operation in operations:
                            path=operation['path']
                            if operation['op']=='add' and path[:1]==['battle_effects'] and path[-1]=='requested':
                                schedule(path[1],clock)
                            else:bucket['effects'].append(deepcopy(operation))
                        for original in commands:
                            if original.get('await',False):raise ValueError('A battle effect timeline contains a dynamic presentation barrier.')
                            command=deepcopy(original)
                            bound={}
                            for name,path in command.get('args_from',{}).items():
                                storage=['battle_effects',root,'bound',str(command_serial),name]
                                self.world[root].setdefault('bound',{}).setdefault(str(command_serial),{})[name]=0
                                bucket['effects'].append(dict(op='copy',path=storage,value_path=path))
                                bound[name]=storage
                            if bound:command['args_from']=bound
                            bucket['commands'].append(command)
                            command_serial+=1
                    if key in visited:raise ValueError('An effect tree cannot be flattened across a native graph cycle.')
                    visited.add(key)
                    edges=flow['nodes'][key]['transitions']
                    if len(edges)!=1:raise ValueError('An effect tree has dynamic native branches.')
                    edge=edges[0]
                    commands=[]
                    delay=0
                    for command in edge.get('commands',[]):
                        if command['type']=='wait' and command.get('await',False):delay+=command['args']['ticks']
                        else:commands.append(command)
                    entries=[(edge.get('effects',[]),commands)]
                    if 'end' in edge:
                        ending=[operation for operation in flow.get('on_end',[]) if main or operation.get('path')!=['battle_effects',identifier,'completed']]
                        entries.append((ending,flow.get('end_commands',[])))
                        # Emit the final node and cleanup at this same clock.
                        bucket=bins.setdefault(clock,dict(effects=[],commands=[]))
                        for operations,commands in entries:
                            bucket['effects'].extend(deepcopy(operations))
                            bucket['commands'].extend(deepcopy(commands))
                        return clock
                    key=edge['to']
                    if delay:
                        # Emit everything before the wait before moving the
                        # authored clock; the private receipt node adds no time.
                        bucket=bins.setdefault(clock,dict(effects=[],commands=[]))
                        for operations,commands in entries:
                            bucket['effects'].extend(deepcopy(operations))
                            bucket['commands'].extend(deepcopy(commands))
                        entries=[]
                        clock+=delay
            schedule(root,0,True)
            # A snapshot is necessary only when a later write in this same
            # clock bucket overlaps the argument. Other commands can bind the
            # original field directly without persistent temporary storage.
            for bucket in bins.values():
                captures={tuple(operation['path']):(index,operation) for index,operation in enumerate(bucket['effects']) if operation['op']=='copy' and operation['path'][:3]==['battle_effects',root,'bound']}
                discard=set()
                for command in bucket['commands']:
                    for name,path in command.get('args_from',{}).items():
                        capture=captures.get(tuple(path))
                        if capture is None:continue
                        index,operation=capture
                        source=tuple(operation['value_path'])
                        later=[tuple(write[key]) for write in bucket['effects'][index+1:] for key in ('path','seed_path') if key in write]
                        if any(source[:len(write)]==write or write[:len(source)]==source for write in later):continue
                        command['args_from'][name]=operation['value_path'][:]
                        discard.add(index)
                bucket['effects']=[operation for index,operation in enumerate(bucket['effects']) if index not in discard]
            flow=deepcopy(definitions[root])
            flow['nodes']={}
            flow['entry']='0'
            flow.pop('enter_commands',None)
            # The root counter is retired at its authored end above, while
            # this combined program waits for the last remaining child.
            flow['on_end']=[]
            if self.clock_path is not None:
                self.world[root].update(clock_start=0,deadline=0)
                flow['enter'].append(dict(op='copy',path=['battle_effects',root,'clock_start'],value_path=self.clock_path))
            previous=0
            for index,(clock,bucket) in enumerate(sorted(bins.items())):
                key=str(index)
                emit=key+'.emit' if clock>previous else key
                if clock>previous:
                    if self.clock_path is not None:
                        flow['nodes'][key]=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['battle_effects',root,'deadline'],value_path=['battle_effects',root,'clock_start'],offset=clock)],to=key+'.waiting')])
                        flow['nodes'][key+'.waiting']=dict(transitions=[dict(automatic=True,when=dict(path=self.clock_path,op='gte',value_path=['battle_effects',root,'deadline']),to=emit)])
                    else:
                        flow['nodes'][key]=dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=clock-previous),**{'await':True})],to=key+'.waiting')])
                        flow['nodes'][key+'.waiting']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',root]),to=emit)])
                # Consecutive literal style writes share one source instant;
                # only their final combined state can reach the renderer. Keep
                # motion-derived angles and bound values as ordering barriers.
                commands=[]
                for command in bucket['commands']:
                    plain=command['type']=='sprite.style' and not command.get('args_from') and set(command['args'])<={'actor','blend','color','scale','angle'}
                    if plain and commands:
                        prior=commands[-1]
                        if prior['type']=='sprite.style' and not prior.get('args_from') and set(prior['args'])<={'actor','blend','color','scale','angle'} and prior['args']['actor']==command['args']['actor']:
                            prior['args'].update(command['args'])
                            continue
                    commands.append(command)
                edge=dict(automatic=True,effects=bucket['effects'],commands=commands)
                if index+1<len(bins):edge['to']=str(index+1)
                else:edge['end']='complete'
                flow['nodes'][emit]=dict(transitions=[edge])
                previous=clock
            linked.append(flow)
        self.catalog=linked

    def prune_state(self,catalog):
        """Drop controller storage made unreachable by timeline flattening.

        This pass runs offline. Random writes retain their seed effects, parent
        dictionary reads retain all child values, and unrecognized mutations
        remain intact. Completion receipts and global busy counters are untouched.
        """
        def predicates(condition):
            result=[]
            if 'all' in condition or 'any' in condition:
                for child in condition.get('all',condition.get('any',[])):result.extend(predicates(child))
            elif 'not' in condition:result.extend(predicates(condition['not']))
            else:
                if condition.get('scope','world')=='world' and condition.get('path'):result.append(tuple(condition['path']))
                if condition.get('value_path'):result.append(tuple(condition['value_path']))
            return result
        def related(left,right):return left[:len(right)]==right or right[:len(left)]==left
        groups=[]
        commands=[]
        conditions=[]
        for flow in catalog:
            groups.extend((flow.get('enter',[]),flow.get('on_end',[])))
            commands.extend(flow.get('enter_commands',[])+flow.get('end_commands',[]))
            conditions.extend((flow.get('when',{}),flow.get('pause_when',{}),flow.get('sustain',{})))
            conditions.extend(ending.get('when',{}) for ending in flow.get('end_when',[]))
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    groups.append(edge.get('effects',[]))
                    commands.extend(edge.get('commands',[]))
                    conditions.append(edge.get('when',{}))
        while True:
            reads=set()
            for condition in conditions:reads.update(predicates(condition))
            for command in commands:reads.update(tuple(path) for path in command.get('args_from',{}).values())
            for group in groups:
                for operation in group:
                    for key in ('value_path','seed_path','origin_path','heading_path','pitch_path','distance_path'):
                        if key in operation and not (key=='value_path' and operation.get('scope','world')=='facts'):reads.add(tuple(operation[key]))
            private={path for path in reads if path[:1]==('battle_effects',)}
            removed=0
            for group in groups:
                kept=[]
                for operation in group:
                    path=tuple(operation.get('path',[]))
                    if path[:1]==('battle_effects',) and operation['op'] in ('set','copy','add','math','orbit') and not any(related(path,read) for read in private):removed+=1
                    else:kept.append(operation)
                group[:]=kept
            if not removed:break
        needed=set(private)
        for group in groups:
            for operation in group:
                path=tuple(operation.get('path',[]))
                if path[:1]==('battle_effects',):needed.add(path)
        def retain(value,path):
            if any(path[:len(read)]==read for read in needed):return value
            if isinstance(value,dict):return {key:retain(item,path+(key,)) for key,item in value.items() if any(related(path+(key,),read) for read in needed)}
            return value
        self.world=retain(self.world,('battle_effects',))

    def install(self,destination):
        destination=Path(destination)
        assets={}
        for bank,sprite in self.sprites.items():
            name='battle-effect.'+str(bank)
            if bank!='solid':sprite.frame(0)
            definition=dict(schema=1,pixel_size=1/64,frames={},animations={},loops={},motions={},events={})
            for number,(image,metadata) in sprite.images.items():
                filename=f'{name}-frame-{number}.png'
                image.save(destination/filename)
                key='graphics/character.'+name+'.frame.'+str(number)
                assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
                definition['frames'][str(number)]=dict(asset=key,size=metadata['size'],offset=metadata['offset'])
                for direction in range(5):
                    definition['animations'][f'frame.{number}.{direction}']=[dict(frame=number,ticks=1)]
                    definition['loops'][f'frame.{number}.{direction}']=True
            for direction in range(5):definition['animations'][f'idle.{direction}']=[dict(frame=0,ticks=1)]
            filename='character-'+name+'.json'
            raw=(json.dumps(definition,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(raw)
            assets['character.'+name]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
        return assets
