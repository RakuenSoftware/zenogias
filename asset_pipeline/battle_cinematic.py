"""Link the opening battle into one native WoL event catalog at installation.

No source instruction dispatch survives this linker. Requests, four-entry Gear
queues, animation timelines and interruptions become ordinary world conditions
and effects consumed by the shared event runtime.
"""
from copy import deepcopy
import struct
from .battle_assets import BattleAssetImporter
from .battle_events import BattleEventCompiler
from .battle_choreography import BattleChoreographyCompiler
from .gear_events import GearEventCompiler


class SlotBodies(dict):
    """The battle geometry one Gear link sees: the bodies in the slots it names, and no other party slot.

    A party slot the player fills (BattleCinematicCompiler.gear_choices) has one body per Gear it can hold. A
    link fixes the Gear of every such slot it names (actor, origin, target, script source); reading the body of
    any other one of them is refused, because nothing in the link says which Gear stands there. Positions do
    not depend on the Gear and stay readable through items().
    """
    def __init__(self,bodies,blocked=()):
        super().__init__(bodies);self.blocked=frozenset(blocked)
    def _check(self,key):
        if key in self.blocked:raise ValueError(f'A Gear link reads party slot {key}, which it does not name; that slot holds a Gear the player picks.')
    def __getitem__(self,key):
        self._check(key);return super().__getitem__(key)
    def get(self,key,default=None):
        self._check(key);return super().get(key,default)
    def __deepcopy__(self,memo):
        return SlotBodies(deepcopy(dict(self),memo),self.blocked)


class BattleCinematicCompiler:
    # Defaults for compilers built without __init__ (unit tests): no player-filled party slot, no Gear fixed.
    gear_choices={};_gears={};effect_rigs={}
    def __init__(self,disc,field=2,battle=1,*,compact_identifiers=True,native_encounter=False,transition=0,actors=None,combat_events=False,arena=None,party=None):
        self.disc=disc
        self._arguments=(field,battle,dict(compact_identifiers=compact_identifiers,native_encounter=native_encounter,transition=transition,actors=actors,combat_events=combat_events,party=party))
        self.compact_identifiers=compact_identifiers
        # The installer passes itself so the linked rigs are those of its declared roster.
        self.arena=arena if arena is not None else BattleAssetImporter(disc,field,battle)
        if (self.arena.field,self.arena.battle)!=(field,battle):raise ValueError('The battle arena belongs to another formation.')
        self.rigs=self.arena.rig_importers()
        self.context=self.arena.event_context(self.rigs)
        if actors is not None:self.context['actors']=deepcopy(actors)
        # The party Gear loader (800a9854) marks its separately loaded mesh.
        # Encounter and cinematic model banks keep the constructor's mode0.
        # A party slot the player fills holds one of several Gears: {slot: {Gear: geometry}} (event_context).
        self.gear_choices=self.context.pop('party_choices',{})
        self._gears={}
        self.effect_rigs={}
        for actor,body in [*self.context['actors'].items(),*((actor,body) for actor,bodies in self.gear_choices.items() for body in bodies.values())]:
            body['model_mode']=int((native_encounter or combat_events) and int(actor)<3)
            if body.get('rig'):body['rig_flags']=struct.unpack_from('<H',self.rigs[body['rig']].parts(self.rigs[body['rig']].data1[3])[0],12)[0]
            if native_encounter or combat_events:
                body.update(height_path=['battle_frames',actor,'frame_height'],extent_path=['battle_frames',actor,'frame_extent'])
        self.context['cinematic_without_damage_display']=not native_encounter
        self.context['transition']=transition
        self.program=BattleEventCompiler.from_disc(disc,field,battle,compact_invocations=True,native_encounter=native_encounter,combat_events=combat_events,party=party)
        bundles={command['args']['asset'] for flow in self.program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='battle.choreography_bind'}
        if len(bundles)>1:raise ValueError('Unconverted choreography bank replacement.')
        self.choreography_bundle=next(iter(bundles),0)
        # Every battle rig is sampled on one clock (rig_importers); the party need not include Weltall.
        rates={rig.ANIMATION_RATE for rig in self.rigs.values()}
        if len(rates)!=1:raise ValueError('Battle Gear rigs do not share one playback rate.')
        self.program['source']['gear_playback_rate']=rates.pop()
        self.program['configuration']['batch_clock_completions']=True
        self.variants={}
        self.pending=[]
        self.audio_requests=set()
        self.effect_requests={}
        world=self.program['world']
        world.update(rig_resources={},gear_instances={},gear_timelines={},callback_instances={},gear_positions={},gear_home={},random_seed=0,gear_ticket=0)
        world['presentation']['effects_active']=0
        self.context['declare_clone']=self.declare_clone
        for actor,geometry in self.context['actors'].items():
            world['gear_positions'][actor]=deepcopy(geometry['position'])
            world['gear_home'][actor]=deepcopy(geometry['position'])
            if geometry.get('rig'):world['gear_timelines'][actor]=dict(key='',serial=0,active=False,hit_type=0,volume=1.0)

    def named_choices(self,*slots):
        """The party slots among `slots` that hold a Gear the player picks, in first-named order."""
        return [slot for slot in dict.fromkeys(str(slot) for slot in slots if slot is not None) if slot in self.gear_choices]

    def body(self,slot,gears=None):
        """The geometry of the body in `slot` under a link's Gear assignment (the current one by default)."""
        slot=str(slot);gears=self._gears if gears is None else gears
        if slot in self.gear_choices:
            if slot not in gears:raise ValueError(f'A Gear link reads party slot {slot}, which it does not name; that slot holds a Gear the player picks.')
            return self.gear_choices[slot][gears[slot]]
        return self.context['actors'][slot]

    def has_rig(self,slot):
        slot=str(slot)
        return all(body.get('rig') for body in self.gear_choices[slot].values()) if slot in self.gear_choices else bool(self.context['actors'][slot].get('rig'))

    def slot_bodies(self,gears):
        """The geometry a link under `gears` reads (SlotBodies)."""
        bodies=dict(self.context['actors'])
        for slot,gear in gears.items():bodies[slot]=self.gear_choices[slot][gear]
        return SlotBodies(bodies,set(self.gear_choices)-set(gears))

    def variant(self,actor,origin,target,action,damage_type=None,bank=None,ability=None,script_actor=None,event=False,gears=None):
        # An event's OP23/OP38 prepare the Gear through setupMechaForEvent,
        # which zeroes the target's damage type and evaluates no attack: such
        # an action and everything it requests has no hit display, also
        # inside an encounter. It is a separate variant of the action.
        actor,origin,target=str(actor),str(origin),str(target)
        # A variant is linked per Gear of every player-filled party slot it names (gear_choices) and of no other.
        named=self.named_choices(actor,origin,target,script_actor)
        gears=dict(gears or {})
        if set(gears)!=set(named) or any(gear not in self.gear_choices[slot] for slot,gear in gears.items()):raise ValueError('A Gear variant must fix the Gear of exactly the player-filled slots it names.')
        selected_bank=bank
        bank=bank if bank is not None else 226 if action==85 else self.rigs[self.body(actor,gears)['rig']].basic_attack_bank if 32<=action<48 else None
        if bank is None and action>=80:
            rig=self.rigs[self.body(actor,gears)['rig']]
            candidates=[]
            for resource,data in rig.auxiliary_data.items():
                actions=rig.parts(rig.parts(data)[0]);index=action-80+1
                if index<len(actions) and actions[index]:candidates.append(resource)
            if len(candidates)!=1:raise ValueError('Gear auxiliary action has no unambiguous installed resource.')
            bank=candidates[0]
        if damage_type is not None and damage_type not in (-1,0,1,2,3,4,5,6,7):raise ValueError('Invalid native Gear damage result.')
        identity=f'gear.{actor}.from.{origin}.to.{target}.action.{action}'+('' if damage_type is None else f'.damage.{damage_type}')+('' if selected_bank is None else f'.bank.{selected_bank}')+('' if ability is None else f'.ability.{ability}')+('' if script_actor is None else f'.source.{script_actor}')+('.event' if event else '')+''.join(f'.gear.{slot}.{gears[slot]}' for slot in sorted(gears,key=int))
        if identity not in self.variants:
            self.variants[identity]=(actor,origin,target,action,bank,damage_type,ability,script_actor,event,tuple(sorted(gears.items())))
            self.pending.append(identity)
        return identity

    def request(self,flow,key,edge,index,args,awaited=False):
        """Replace one invocation with explicit native allocation branches."""
        nodes=flow['nodes']
        actor=str(args['actor'])
        path=['rig_resources',actor]
        event=bool(args.get('event',flow.get('source',{}).get('event_action',False)))
        origin,target=args.get('origin',actor),args.get('attack_target',args['target'])
        # Retail resolves the slots an action names when it runs (800aefd4 through 800d3368). A named
        # player-filled slot whose Gear the requesting link does not fix is resolved here, at the request, by
        # the Gear that slot holds (battle_slots/<slot>/gear_id); each Gear has its own linked variant.
        named=self.named_choices(actor,origin,target,args.get('script_actor'))
        fixed={slot:self._gears[slot] for slot in named if slot in self._gears};free=[slot for slot in named if slot not in self._gears]
        from itertools import product
        assignments=[dict(fixed,**dict(zip(free,combination))) for combination in product(*(sorted(self.gear_choices[slot]) for slot in free))]
        identities=[(gears,self.variant(actor,origin,target,args.get('action',args.get('animation')),None if event else args.get('damage_type',flow.get('source',{}).get('damage_type')),args.get('bank'),args.get('ability'),args.get('script_actor'),event,gears=gears)) for gears in assignments]
        tail=bool(args.get('tail',False))
        prefix=key+f'.invoke.{index}'
        suffix=prefix+'.continue'
        local=['gear_requests',flow['id'],prefix]
        self.program['world'].setdefault('gear_requests',{}).setdefault(flow['id'],{})[prefix]=0
        commands=edge.get('commands',[])
        remaining=deepcopy(edge)
        remaining.pop('when',None)
        remaining.pop('source',None)
        remaining['commands']=commands[index+1:]
        remaining['effects']=[]
        nodes[suffix]=dict(transitions=[remaining])
        edge['commands']=commands[:index]
        edge.pop('end',None)
        edge['to']=prefix
        edge.setdefault('effects',[]).extend([dict(op='add',path=['gear_ticket'],value=1),dict(op='copy',path=local,value_path=['gear_ticket'])])
        ticket=[dict(op='copy',path=path+['ticket'],value_path=local)] if awaited else [dict(op='set',path=path+['ticket'],value=0)]
        if tail:ticket=[] # Original awaited owner follows the recovery tail.
        def allocation(identity):
            activation=[dict(op='set',path=path+['owner'],value=identity),dict(op='add',path=path+['generation'],value=1)]+ticket
            choices=[dict(automatic=True,when={} if tail else dict(path=path+['defer'],value=False),effects=activation,to=prefix+'.initialized')]
            mixed_roots={actor}|({str(args['script_actor'])} if 'script_actor' in args else set())
            absent=[dict(path=['battle_slots',root,'mounted'],value=False) for root in sorted(mixed_roots) if self.context['actors'][root].get('mixed')]
            if absent:
                choices.insert(0,dict(automatic=True,when={'any':absent},effects=[dict(op='copy',path=path+['completed_ticket'],value_path=local)] if awaited else [],to=suffix))
            if not tail:
                for slot in range(4):
                    queue=path+['queue',str(slot)]
                    condition={'all':[dict(path=path+['defer'],value=True)]+([dict(path=queue+['variant'],value='')] if slot<3 else [])}
                    effects=[dict(op='set',path=queue+['variant'],value=identity),dict(op='set',path=queue+['action'],value=args.get('action',args.get('animation'))),dict(op='copy',path=queue+['ticket'],value_path=local) if awaited else dict(op='set',path=queue+['ticket'],value=0)]
                    choices.append(dict(automatic=True,when=condition,effects=effects,to=suffix))
            return choices
        if not free:nodes[prefix]=dict(transitions=allocation(identities[0][1]))
        else:
            dispatch=[]
            for gears,identity in identities:
                branch=prefix+''.join(f'.gear.{slot}.{gears[slot]}' for slot in free)
                nodes[branch]=dict(transitions=allocation(identity))
                dispatch.append(dict(automatic=True,when={'all':[dict(path=['battle_slots',slot,'gear_id'],value=gears[slot]) for slot in free]},to=branch))
            nodes[prefix]=dict(transitions=dispatch)
        nodes[prefix+'.initialized']=dict(transitions=[dict(automatic=True,when=dict(path=path+['initialized'],value_path=path+['generation']),to=suffix)])
        if awaited:
            waiting=remaining.get('to')
            if waiting not in nodes:raise ValueError('Missing awaited Gear continuation.')
            for completion in nodes[waiting]['transitions']:
                if completion.get('action')=='event.complete':
                    completion.pop('action')
                    completion['automatic']=True
                    completion['when']=dict(path=path+['completed_ticket'],op='gte',value_path=local)
        if tail:
            # OP14's caller has already transferred its owner. Ending that old
            # graph must not publish a second completion for the new action.
            remaining['tail_transfer']=True

    def declare_clone(self,parent,bone):
        """Install one hidden actor for a Gear body part that a source action detaches."""
        for actor,body in self.context['actors'].items():
            if body.get('clone_of')==(parent,bone):return actor
        if not 0<bone<50 or not 0<=int(parent)<11:raise ValueError('Unverified detached Gear part.')
        if str(parent) in self.gear_choices:raise ValueError('A detached part of a Gear the player picks for its slot is not linked per Gear.')
        # Runtime Gear tables index actors below 256; slots end at 10.
        actor=str(32+sum('clone_of' in body for body in self.context['actors'].values()));source=self.context['actors'][parent]
        if not source.get('rig') or source.get('mixed') or actor in self.context['actors']:raise ValueError('A detached Gear part needs its own installed model.')
        self.context['actors'][actor]=dict(deepcopy(source),clone_of=(parent,bone))
        world=self.program['world']
        for resource in ('gear_positions','gear_home'):world[resource][actor]=deepcopy(world['gear_home'][parent])
        world['gear_timelines'][actor]=dict(key='',serial=0,active=False,hit_type=0,volume=1.0)
        return actor

    def compile_variants(self):
        """Compile every requested Gear action and the drawings those actions request in turn."""
        while self.pending:
            identity=self.pending.pop(0)
            actor,origin,target,action,bank,damage_type,ability,script_actor,event,gears=self.variants[identity]
            # Everything this variant links (its flows, timelines, reactions and drawings) sees the Gears it fixes.
            self._gears=dict(gears)
            rig=self.rigs[self.body(actor)['rig']]
            try:
                program=GearEventCompiler(rig,action,actor,bank,target,origin=origin,script_rig=self.rigs[self.body(script_actor)['rig']] if script_actor is not None else None,context=dict(self.context,**(dict(actors=self.slot_bodies(self._gears)) if self.gear_choices else {}),**(dict(ability_resource=ability) if ability is not None else {}),**(dict(damage_type=damage_type) if damage_type is not None else {}),**(dict(cinematic_without_damage_display=True) if event else {})),identity=identity).compile()
            except ValueError as error:
                self._gears={}
                raise ValueError(f'{identity}: {error}') from error
            self.audio_requests.update(program['audio_requests'])
            if event:
                for produced in (*program['catalog'],*(flow for timeline in program['timelines'].values() for flow in timeline['catalog'])):produced.setdefault('source',{})['event_action']=True
            resource=['rig_resources',actor]
            own=['gear_instances',identity]
            self.program['world']['gear_instances'][identity]=program['world']['gear_instances'][identity]
            if actor not in self.program['world']['rig_resources']:
                state=deepcopy(program['world']['rig_resources'][actor])
                state.update(owner='',generation=0,initialized=0,done=0,ticket=0,completed_ticket=0,queue={str(slot):dict(variant='',action=-1,ticket=0) for slot in range(4)})
                self.program['world']['rig_resources'][actor]=state
            self.program['world']['callback_instances'].update(program['world']['callback_instances'])
            main=program['catalog'][-1]
            main.pop('start_action')
            main.update(auto_start=True,repeatable=True,when={'all':[dict(path=resource+['owner'],value=identity),dict(path=resource+['generation'],op='gt',value_path=own+['generation'])]})
            main['enter'].insert(0,dict(op='copy',path=own+['generation'],value_path=resource+['generation']))
            self.link_flow(main)
            for node in main['nodes'].values():
                original=list(node['transitions'])
                for edge in original:
                    if edge.get('end') and not edge.pop('tail_transfer',False):
                        if edge.get('source',{}).get('bytes','')[:2] in ('02','03'):
                            finished={'any':[dict(path=resource+['ticket'],value=0),dict(path=['presentation','effects_active'],value=0)]}
                            edge['when']={'all':[edge['when'],finished]} if edge.get('when') else finished
                        edge.setdefault('effects',[]).extend([dict(op='copy',path=resource+['initialized'],value_path=own+['generation']),dict(op='copy',path=resource+['done'],value_path=own+['generation'])])
                    elif any(command.get('await',False) for command in edge.get('commands',[])):
                        edge.setdefault('effects',[]).append(dict(op='copy',path=resource+['initialized'],value_path=own+['generation']))
                stalled=[edge.get('when',{}) for edge in original if edge.get('automatic')]
                if stalled and all(condition for condition in stalled):
                    node['transitions'].append(dict(automatic=True,when={'all':[{'not':{'any':stalled}},dict(path=resource+['initialized'],op='ne',value_path=own+['generation'])]},effects=[dict(op='copy',path=resource+['initialized'],value_path=own+['generation'])],to=next(key for key,value in main['nodes'].items() if value is node)))
            cancelled={'any':[dict(path=resource+['owner'],op='ne',value=identity),dict(path=resource+['generation'],op='ne',value_path=own+['generation'])]}
            main.setdefault('end_when',[]).append(dict(when=cancelled,reason='replaced'))
            self.program['catalog'].extend(program['catalog'])
            for timeline_id,timeline in program['timelines'].items():self.timeline(actor,timeline_id,timeline)
            self._gears={}

    def event_bank(self,actor,target,action,current):
        """The auxiliary resource one event-issued Gear action starts from and leaves bound.

        Gear opcode 04 binds an auxiliary resource to the Gear until another
        04 replaces it, and opcode 05 works on whatever is bound. An event
        plays its actions one after another (OP23 waits), so an action without
        its own leading 04 runs on the resource the previous action of that
        Gear left. Returns (bank to start from or None, bank left bound). A
        resource that only such a scripted action selects is added to the rig.
        """
        if not hasattr(self,'_probe'):
            field,battle,options=self._arguments
            # The dry run links against the same declared roster (the installer passed as arena).
            self._probe=BattleCinematicCompiler(self.disc,field,battle,arena=self.arena,**options);self._probed={}
        if actor in self.gear_choices:raise ValueError('An event-issued Gear action of a party slot the player fills is not linked per Gear.')
        probe=self._probe;rig=self.rigs[self.context['actors'][actor]['rig']]
        if 32<=action<48 or action>=80:return None,current
        def attempt(bank):
            for _ in range(4):
                probe.context=deepcopy({name:value for name,value in self.context.items() if name!='declare_clone'});probe.context['declare_clone']=probe.declare_clone
                compiler=GearEventCompiler(rig,action,actor,bank,target,origin=actor,context=dict(probe.context,cinematic_without_damage_display=True),identity=f'probe.{actor}.{action}.{bank}')
                try:compiler.compile();return compiler.bank
                except ValueError as error:
                    message=str(error)
                    if not (message.startswith('Gear auxiliary resource ') and message.endswith(' was not converted.')):raise
                    resource=int(message.split()[3]);data=self.disc.file(self.disc.dirs[42]+resource-2)
                    if resource in rig.auxiliary_data or not data:raise
                    rig.auxiliary_data[resource]=data
            raise ValueError('Unresolved Gear auxiliary resource chain.')
        try:return None,attempt(None) or current
        except ValueError as error:
            if current is None or str(error)!='Gear auxiliary setup has no converted resource.':return None,current
        try:return current,attempt(current) or current
        except ValueError:return None,current

    def carry_event_banks(self):
        """Give each event-issued Gear action the auxiliary resource the routine's previous action left bound."""
        for flow in self.program['catalog']:
            sites={}
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    source=edge.get('source',{})
                    if 'pc' in source and 'bytes' in source:sites.setdefault(source['pc'],[]).append(edge)
            carried={};expected=None
            for pc in sorted(sites):
                raw=bytes.fromhex(sites[pc][0]['source']['bytes'])
                # Only a straight run of instructions is known to execute in order.
                if pc!=expected:carried={}
                expected=pc+len(raw)
                if raw[:1] in (b'\x00',b'\x01'):expected=None
                for edge in sites[pc]:
                    for command in edge.get('commands',[]):
                        args=command['args']
                        if command['type']!='battle.rig_action' or 'damage_type' in args or 'bank' in args:continue
                        actor=str(args['actor']);start,left=self.event_bank(actor,str(args['target']),args['action'],carried.get(actor))
                        if start is not None:args['bank']=start
                        if left is not None:carried[actor]=left
                    break

    def ability_needed(self,actor,target,action,damage_types=(0,2,4,5),gears=None):
        """True when an action plays the prepared ability resource (OP73 without its own OP71, see
        GearEventCompiler) and links only once that resource is named; False when it links without one."""
        if self.convertible(actor,target,action,damage_types,gears=gears):return False
        return self._probe_errors.get((str(actor),str(target),action,tuple(damage_types),False,tuple(sorted(dict(gears or {}).items()))),'').endswith('A Gear ability needs its original resource binding.')

    def convertible(self,actor,target,action,damage_types=(0,2,4,5),with_effects=False,gears=None):
        """Dry-run one root action with all requests it makes; installs nothing into this program.

        with_effects also compiles the Gear effect programs the action requests (normally compiled only when the
        whole program links), so an action whose effect does not convert is reported here instead of failing the
        install later.
        """
        if not hasattr(self,'_probe'):
            field,battle,options=self._arguments
            # The dry run links against the same declared roster (the installer passed as arena).
            self._probe=BattleCinematicCompiler(self.disc,field,battle,arena=self.arena,**options);self._probed={}
        self.__dict__.setdefault('_probe_errors',{})
        probe=self._probe;gears=dict(gears or {});key=(str(actor),str(target),action,tuple(damage_types),with_effects,tuple(sorted(gears.items())))
        if key in self._probed:return self._probed[key]
        requested=set(probe.effect_requests)
        probe.context=deepcopy({name:value for name,value in self.context.items() if name!='declare_clone'});probe.context['declare_clone']=probe.declare_clone
        known=set(probe.variants);probe.pending=[]
        try:
            for damage_type in damage_types:probe.variant(key[0],key[0],key[1],action,damage_type,gears=gears)
            probe.compile_variants();result=True
            if with_effects:
                from .battle_effects import BattleEffectCompiler
                scratch=BattleEffectCompiler(self.disc,probe.context['actors'],asset_namespace=f'{self.arena.field}.{self.arena.battle}'+getattr(self.arena,'party_suffix','').replace('.party.','.party')+getattr(self.arena,'party_suffix','').replace('.party.','.party')+'.probe',clock_path=['presentation','actor_tick'])
                for identifier,args in list(probe.effect_requests.items()):
                    if identifier not in requested:scratch.compile(identifier,args,probe.rigs[probe.effect_rigs.get(identifier) or probe.context['actors'][args['actor']]['rig']])
        except ValueError as error:
            self._probe_errors[key]=str(error)
            # A failed closure must not leave half-registered drawings for a later probe to trust.
            for identity in set(probe.variants)-known:del probe.variants[identity]
            for identifier in set(probe.effect_requests)-requested:del probe.effect_requests[identifier]
            probe.pending=[];result=False
        self._probed[key]=result;return result

    def compile(self, ambient_emitters=(), *, effects=None):
        self.program['presentation_hz']=60
        choreography=BattleChoreographyCompiler.from_disc(self.disc,self.choreography_bundle)
        self.program['catalog']=choreography['catalog']+self.program['catalog']
        self.program['world'].update(deepcopy(choreography['world']))
        if not self.context.get('cinematic_without_damage_display',False):self.carry_event_banks()
        for flow in list(self.program['catalog']):
            # A drawing of one Gear of a player-filled slot links under that Gear (source.gears).
            self._gears=dict(flow.get('source',{}).get('gears',{}))
            for key,node in list(flow['nodes'].items()):
                for edge in node['transitions']:
                    for index,command in enumerate(edge.get('commands',[])):
                        if command['type'] in ('battle.rig_action','battle.rig_animation'):
                            scripted='damage_type' not in command['args'] and not self.context.get('cinematic_without_damage_display',False)
                            self.request(flow,key,edge,index,dict(command['args'],event=True) if scripted else command['args'],command.get('await',False))
                            break
            self.link_flow(flow)
            self._gears={}
        for actor in self.context['actors']:
            if self.has_rig(actor) and not any(variant[0]==actor for variant in self.variants.values()):self.variant(actor,actor,'0',10,0,gears={slot:min(self.gear_choices[slot]) for slot in self.named_choices(actor,'0')})
        self.compile_variants()
        for actor in self.program['world']['rig_resources']:self.director(actor)
        # Gear positions bind the actual native actor roots; the clock transports no position table.
        for actor in self.program['world']['rig_resources']:
            resource=['rig_resources',actor]
            choices=[]
            for target in self.context['actors']:
                choices.append(dict(automatic=True,when={'all':[dict(path=resource+['anchor_actor'],value=target),dict(path=resource+['anchor'],op='ne',value_path=['gear_positions',target])]},effects=[dict(op='copy',path=resource+['anchor'],value_path=['gear_positions',target])],to='sample'))
            self.program['catalog'].insert(0,dict(id='gear.anchor.'+actor,auto_start=True,journal_transitions=False,entry='sample',nodes={'sample':dict(transitions=choices)}))
        from .battle_effects import BattleEffectCompiler
        self.effects=effects if effects is not None else BattleEffectCompiler(self.disc,self.context['actors'],asset_namespace=f'{self.arena.field}.{self.arena.battle}'+getattr(self.arena,'party_suffix','').replace('.party.','.party'),clock_path=['presentation','actor_tick'])
        # Node table lengths of the bodies in the slots, for effect records placed on their recipient's bone (800ae41c).
        self.effects.rig_nodes={actor:self.rigs[body['rig']].node_count() for actor,body in self.context['actors'].items() if body.get('rig') and actor not in self.gear_choices}
        effect_paths={}
        for identifier,args in self.effect_requests.items():
            # An effect linked for one Gear assignment of player-filled slots shares actors with the other assignments of
            # the same slots (BattleEffectCompiler.exclusive); only one of them can stand in a battle.
            gears=getattr(self,'effect_gears',{}).get(identifier)
            self.effects.exclusive=(tuple(sorted(gears,key=int)),tuple(sorted(gears.items()))) if gears else None
            effect_paths[identifier]=self.effects.compile(identifier,args,self.rigs[self.effect_rigs.get(identifier) or self.context['actors'][args['actor']]['rig']])
        self.effects.exclusive=None
        self.effects.link_timelines()
        for flow in self.program['catalog']:
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    for command in list(edge.get('commands',[])):
                        if command['type']=='compiler.effect_request':
                            edge.setdefault('effects',[]).append(dict(op='add',path=effect_paths[command['args']['effect']],value=1))
                            edge['commands'].remove(command)
        self.program['catalog'].extend(self.effects.catalog)
        self.program['effect_actors']=self.effects.actors
        lights={command['args']['actor'] for flow in self.program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='light.point'}
        self.effects.actors.extend(dict(id=int(actor),model=-1,sprite=False,position=[0,0,0]) for actor in sorted(lights))
        for flow in self.program['catalog']:
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    if any(command['type'].startswith('compiler.') for command in edge.get('commands',[])):raise ValueError('Unlinked battle conversion operation survived installation.')
        self.audio_requests.update(self.effects.audio_requests)
        self.program['audio_requests']=sorted(self.audio_requests)
        self.program['effect_requests']=self.effect_requests
        self.effects.finalize(self.program,compact_identifiers=self.compact_identifiers)
        if ambient_emitters:
            commands=[]
            cleanup=[]
            for emitter in ambient_emitters:
                actor=emitter['actor']
                commands.extend([
                    dict(type='particles.reset',args=dict(actor=actor,attachment=actor,space='model')),
                    dict(type='particles.bank',args=dict(actor=actor,bank=0,count=emitter['count'],values=[emitter['delay'],emitter['emission_ticks']])),
                    dict(type='particles.parameters',args={key:value for key,value in emitter.items() if key not in ('count','delay','emission_ticks')}),
                    dict(type='particles.start',args=dict(actor=actor)),
                ])
                cleanup.append(dict(type='particles.stop',args=dict(actor=actor,slot=1)))
            self.program['catalog'].append(dict(id='battle.ambient',auto_start=True,journal_transitions=False,entry='active',enter_commands=commands,end_commands=cleanup,
                nodes=dict(active=dict(transitions=[dict(automatic=True,when={'not':{}},end='complete')]))))
        return self.program

    @staticmethod
    def link_on_foot_queue(program,effects,clips,*,movements=None,deaths=None,party_deaths=None):
        """Bind prepared attack entries to installed native sprite roots.

        Each clip key is (actor, target, original animation, result kind).
        Queue preparation already changed logical HP/EP. This boundary copies
        only the result packet for hit displays and acknowledges playback
        after the root and its child/reaction tasks have retired.
        Approach, names, camera and return entries have their own leaves.
        Enemy deaths use their sprite programs; party deaths use imported
        held clips and voice cues on the same source actor clock.
        """
        queue=['battle','action_queue']
        dying_targets={int(key[1]) for key in clips if int(key[0])<3}
        if 'deaths' in program['world']['battle'] and not dying_targets<=set(int(actor) for actor in deaths or {}):raise ValueError('Player playback requires linked enemy death programs for every attack target.')
        dying_party={int(key[1]) for key in clips if int(key[0])>=3 and int(key[1])<3}
        if 'deaths' in program['world']['battle'] and not dying_party<=set(int(actor[0] if isinstance(actor,tuple) else actor) for actor in party_deaths or {}):raise ValueError('Enemy playback requires linked party death programs for every attack target.')
        attack_dispatch={}
        for binding,clip in clips.items():
            actor,target,animation,kind=binding[:4];profile=binding[4] if len(binding)>4 else None
            actor,target=int(actor),int(target)
            if not ((3<=actor<11 and 0<=target<3 and animation in (29,30,31,32) and kind in (0,4,5,6)) or (0<=actor<3 and 3<=target<11 and 0<=animation<7 and kind in (0,4,5))):raise ValueError('Unverified on-foot queue playback variant.')
            if movements is not None and not any(command['type']=='actor.motion' and command.get('args_from',{}).get('destination')==['battle','movement_goal'] for command in clip['enter_commands']):raise ValueError('Queued attacks must preserve their prepared movement destination.')
            root=clip['flow']['id'];request=clip['request'];completed=request[:-1]+['completed']
            identifier=root+'.queue';own=['battle','playback',identifier]
            pending={'all':[
                dict(path=queue+['requested'],op='gt',value_path=queue+['completed']),
                dict(path=queue+['actor'],value=str(actor)),dict(path=queue+['action','kind'],value='attack'),
                dict(path=queue+['action','animation'],value=animation),dict(path=queue+['action','target_mask'],value=1<<target),
                dict(path=queue+['action','damage',str(target),'type'],value=kind),
            ]}
            if profile is not None:pending['all'].append(dict(path=['battle_slots',str(actor),'character'],value=profile))
            if identifier not in attack_dispatch:
                program['world'].setdefault('battle',{}).setdefault('playback',{})[identifier]=dict(running=0)
                dispatcher=dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,entry='target',when={'any':[]},
                    enter=[dict(op='copy',path=own+['running'],value_path=queue+['requested']),dict(op='copy',path=['battle','damage'],value_path=queue+['action','damage']),dict(op='set',path=['battle','attack_actor'],value=actor)],
                    nodes={'target':dict(transitions=[]),'played':dict(transitions=[dict(automatic=True,when={'all':[dict(path=completed,value_path=request),dict(path=['presentation','effects_active'],value=0),dict(path=['battle_effects','_pool','attack','owner'],value='')]},effects=[dict(op='copy',path=queue+['completed'],value_path=own+['running'])],end='complete')])})
                attack_dispatch[identifier]=dispatcher;program['catalog'].append(dispatcher)
            dispatcher=attack_dispatch[identifier];dispatcher['when']['any'].append(pending)
            bindings=[]
            if clip.get('target_bound'):
                reaction_keys={key.split('.')[1]:key for key in program['world']['battle']['reaction_requests'] if key.split('.')[0]==str(target) and key.split('.')[2]==str(actor)}
                bindings=[dict(op='set',path=['battle','attack_target_actor'],value=str(target)),dict(op='copy',path=['battle','attack_target_extent'],value_path=['battle_frames',str(target),'frame_extent']),dict(op='set',path=['battle','attack_camera_actors'],value={str(target):target}),dict(op='set',path=['battle','attack_reaction_keys'],value=reaction_keys)]
            dispatcher['nodes']['target']['transitions'].append(dict(automatic=True,when=dict(path=queue+['action','target_mask'],value=1<<target),
                effects=[dict(op='set',path=['battle','attack_target'],value=target)]+bindings+[dict(op='add',path=request,value=1)],
                commands=[dict(type='actor.face_actor',args=dict(actor=str(actor),target=str(target))),dict(type='actor.face_actor',args=dict(actor=str(target),target=str(actor)))],to='played'))

        # Shared playback roots dispatch several targets. Hoist the common
        # pure guards so a finished request (or another actor/animation) keeps
        # the root dormant independently of unrelated roster mutations.
        for dispatcher in attack_dispatch.values():
            branches=dispatcher['when']['any']
            common=[guard for guard in branches[0]['all'] if all(guard in branch['all'] for branch in branches[1:])]
            alternatives=[dict(all=[guard for guard in branch['all'] if guard not in common]) for branch in branches]
            dispatcher['when']=dict(all=common+([dict(any=alternatives)] if all(branch['all'] for branch in alternatives) else []))

        for actor,clip in (deaths or {}).items():
            actor=int(actor)
            if not 3<=actor<11 or not clip['flow']['id'].endswith('.21.0'):raise ValueError('Unverified enemy death playback binding.')
            own=['battle','deaths','slots',str(actor)];request=clip['request'];group=['battle_effects','_pool','reaction.'+str(actor)]
            program['catalog'].append(dict(id=f'battle.death_playback.{actor}',auto_start=True,repeatable=True,journal_transitions=False,entry='played',when=dict(path=own+['requested'],op='gt',value_path=own+['running']),enter=[dict(op='copy',path=own+['running'],value_path=own+['requested']),dict(op='add',path=group+['generation'],value=1),dict(op='add',path=request,value=1)],nodes={'played':dict(transitions=[dict(automatic=True,when={'all':[dict(path=request[:-1]+['completed'],value_path=request),dict(path=group+['owner'],value=''),dict(path=group+['active'],value=0)]},effects=[dict(op='copy',path=own+['completed'],value_path=own+['running'])],end='complete')])}))

        for binding,descriptor in (party_deaths or {}).items():
            actor,profile=binding if isinstance(binding,tuple) else (binding,None)
            actor=int(actor)
            clip=effects.party_death(profile,actor,descriptor)
            program["catalog"].append(clip["flow"])
            own=['battle','deaths','slots',str(actor)];request=clip['request']
            program['catalog'].append(dict(id=f'battle.party_death_request.{actor}.character.{profile}',auto_start=True,repeatable=True,journal_transitions=False,entry='played',
                when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['running']),dict(path=['battle_slots',str(actor),'character'],value=profile)]},
                enter=[dict(op='copy',path=own+['running'],value_path=own+['requested']),dict(op='add',path=request,value=1)],
                nodes={'played':dict(transitions=[dict(automatic=True,when=dict(path=request[:-1]+['completed'],value_path=request),effects=[dict(op='copy',path=own+['completed'],value_path=own+['running'])],end='complete')])}))

        if movements is None:return
        program['world']['battle_positions']={slot:deepcopy(stats['home']) for slot,stats in program['world']['battle_slots'].items() if stats['filled']}
        program['actions']['battle.tick']['effects'].append(dict(op='copy',path=['battle_positions'],scope='facts',value_path=['positions']))
        program['world']['battle']['movement_goal']=dict(x=0,y=0,z=0)
        for actor,target,profile in sorted({(int(key[0]),int(key[1]),key[3] if len(key)>3 else -1) for key in movements}):
            roots={animation:movements[(actor,target,animation,profile) if profile!=-1 else (actor,target,animation)] for animation in (2,3,4)}
            identifier=f'battle.enemy_approach.{actor}.{target}'+(f'.character.{profile}' if profile!=-1 else '');own=['battle','playback',identifier]
            program['world']['battle']['playback'][identifier]=dict(running=0,has_waypoint=False,actor_position=dict(x=0,z=0),target_position=dict(x=0,z=0))
            nodes={}
            for index in range(7):
                name=f'route.{index}';next_node=f'route.{index+1}' if index<6 else 'final'
                waypoint=queue+['action','route',str(index)]
                nodes[name]=dict(transitions=[dict(automatic=True,when=dict(path=waypoint,op='exists'),effects=[dict(op='copy',path=['battle','movement_goal'],value_path=waypoint+['position']),dict(op='copy',path=own+['actor_position'],value_path=waypoint+['position']),dict(op='set',path=own+['has_waypoint'],value=True)],to=name+'.animation'),dict(automatic=True,to='final')])
                nodes[name+'.animation']=dict(transitions=[dict(automatic=True,when=dict(path=waypoint+['animation'],value=animation),effects=[dict(op='add',path=roots[animation]['request'],value=1)],to=name+f'.wait.{animation}') for animation in (2,3)])
                for animation in (2,3):
                    request=roots[animation]['request']
                    nodes[name+f'.wait.{animation}']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=request[:-1]+['completed'],value_path=request),dict(path=['battle_effects','_pool','movement','owner'],value=''),dict(path=['presentation','effects_active'],value=0)]},to=next_node)])
            sample=[dict(op='set',path=['battle','movement_goal'],value=dict(x=0,y=0,z=0))]
            for role,slot in (('actor',actor),('target',target)):
                for axis in ('x','z'):
                    path=own+[role+'_position',axis]
                    sample += [dict(op='copy',path=path,value_path=['battle_positions',str(slot),axis],scale=64,rounding='floor',bits=16,signed=True),dict(op='copy',path=path,value_path=path,scale=1/64)]
            nodes['final']=dict(transitions=[dict(automatic=True,when=dict(path=own+['has_waypoint'],value=True),effects=[mutation for mutation in sample if mutation['path'][:len(own)+1]!=own+['actor_position']],to='side'),dict(automatic=True,effects=sample,to='side')])
            nodes['side']=dict(transitions=[dict(automatic=True,when=dict(path=own+['actor_position','x'],op='lt',value_path=own+['target_position','x']),effects=[dict(op='copy',path=['battle','movement_goal','x'],value_path=own+['target_position','x'],offset=-1.25)],to='jump'),dict(automatic=True,effects=[dict(op='copy',path=['battle','movement_goal','x'],value_path=own+['target_position','x'],offset=1.25)],to='jump')])
            nodes['jump']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['battle','movement_goal','z'],value_path=own+['target_position','z'])],to='launch')])
            nodes['launch']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['actor_position',axis],value_path=['battle','movement_goal',axis]) for axis in ('x','z')]},to='arrived'),dict(automatic=True,effects=[dict(op='add',path=roots[3]['request'],value=1)],to='arrived')])
            request=roots[3]['request']
            nodes['arrived']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=request[:-1]+['completed'],value_path=request),dict(path=['battle_effects','_pool','movement','owner'],value=''),dict(path=['presentation','effects_active'],value=0)]},effects=[dict(op='copy',path=queue+['completed'],value_path=own+['running'])],end='complete')])
            program['catalog'].append(dict(id=identifier,context_path=own,auto_start=True,repeatable=True,journal_transitions=False,entry='route.0',when={'all':[dict(path=queue+['requested'],op='gt',value_path=queue+['completed']),dict(path=queue+['actor'],value=str(actor)),dict(path=queue+['action','kind'],value='approach'),dict(path=queue+['action','target'],value=target)]+([dict(path=['battle_slots',str(actor),'character'],value=profile)] if profile!=-1 else [])},enter=[dict(op='copy',path=own+['running'],value_path=queue+['requested']),dict(op='set',path=own+['has_waypoint'],value=False)],nodes=nodes))
        for actor,profile in sorted({(int(key[0]),key[3] if len(key)>3 else -1) for key in movements}):
            target=min(int(key[1]) for key in movements if int(key[0])==actor and (key[3] if len(key)>3 else -1)==profile);root=movements[(actor,target,4,profile) if profile!=-1 else (actor,target,4)];request=root['request']
            identifier=f'battle.enemy_return.{actor}'+(f'.character.{profile}' if profile!=-1 else '');own=['battle','playback',identifier]
            program['world']['battle']['playback'][identifier]=dict(running=0)
            at_home={'all':[dict(path=['battle_positions',str(actor),axis],value_path=['battle_slots',str(actor),'home',axis]) for axis in ('x','z')]}
            nodes={'start':dict(transitions=[dict(automatic=True,when=at_home,to='done'),dict(automatic=True,effects=[dict(op='copy',path=['battle','movement_goal'],value_path=['battle_slots',str(actor),'home']),dict(op='add',path=request,value=1)],to='returned')]),'returned':dict(transitions=[dict(automatic=True,when={'all':[dict(path=request[:-1]+['completed'],value_path=request),dict(path=['battle_effects','_pool','movement','owner'],value=''),dict(path=['presentation','effects_active'],value=0)]},to='done')]),'done':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=queue+['completed'],value_path=own+['running'])],end='complete')])}
            if 'deaths' in program['world']['battle']:
                nodes['deaths']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','deaths','completed'],value_path=['battle','deaths','requested']),to='start')])
            program['catalog'].append(dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,entry='deaths' if 'deaths' in program['world']['battle'] else 'start',when={'all':[dict(path=queue+['requested'],op='gt',value_path=queue+['completed']),dict(path=queue+['actor'],value=str(actor)),dict(path=queue+['action','kind'],value='return')]+([dict(path=['battle_slots',str(actor),'character'],value=profile)] if profile!=-1 else [])},enter=[dict(op='copy',path=own+['running'],value_path=queue+['requested'])],nodes=nodes))
            sequence=next(flow for flow in program['catalog'] if flow['id']==f'battle.{"player_action" if actor<3 else "enemy_turn"}.{actor}')
            if 'returned' in sequence['nodes']:continue
            sequence['nodes']['returned']=sequence['nodes']['program_end']
            sequence['nodes']['program_end']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=queue+['action'],value=dict(kind='return')),dict(op='add',path=queue+['requested'],value=1)],to='returning')])
            if actor<3:
                alive={'any':[{'all':[dict(path=['battle','attack_target'],value=target),dict(path=['battle_slots',str(target),'hp'],op='gt',value=0)]} for target in sorted({int(key[1]) for key in movements if int(key[0])==actor})]}
                sequence['nodes']['program_end']['transitions'].insert(0,dict(automatic=True,when={'any':[dict(path=queue+['program'],value='player.approach'),{'all':[dict(path=queue+['program'],value='player.attack'),dict(path=['battle','remaining_ap'],op='gt',value=0),dict(path=['battle_slots',str(actor),'hp'],op='gt',value=0),alive]}]},to='returned'))
            sequence['nodes']['returning']=dict(transitions=[dict(automatic=True,when=dict(path=queue+['completed'],value_path=queue+['requested']),to='returned')])

    def timeline(self,actor,identifier,program):
        self.audio_requests.update(program['audio_requests'])
        path=['gear_timelines',actor]
        own=['gear_timeline_instances',identifier]
        self.program['world'].setdefault('gear_timeline_instances',{})[identifier]=dict(serial=0)
        flow=program['catalog'][0]
        old_id=flow['id']
        flow.update(id=identifier,auto_start=True,repeatable=True,when={'all':[dict(path=path+['key'],value=identifier),dict(path=path+['active'],value=True),dict(path=path+['serial'],op='gt',value_path=own+['serial'])]},enter=[dict(op='copy',path=own+['serial'],value_path=path+['serial'])])
        flow.pop('start_action',None)
        flow.pop('end_commands',None)
        def rebind(value):
            if isinstance(value,dict):
                return {key:rebind(item) for key,item in value.items()}
            if isinstance(value,list):
                if value[:1]==['pose']:return path+value[1:]
                if value==['_event_pending',old_id]:return ['_event_pending',identifier]
                return [rebind(item) for item in value]
            return value
        flow=rebind(flow)
        cancelled={'any':[dict(path=path+['active'],value=False),dict(path=path+['key'],op='ne',value=identifier),dict(path=path+['serial'],op='ne',value_path=own+['serial'])]}
        flow['end_when']=[dict(when=cancelled,reason='replaced')]
        self.program['catalog'].append(flow)

        self.link_flow(flow)

    def link_flow(self,flow):
        pending=list(flow['nodes'])
        while pending:
            key=pending.pop(0)
            node=flow['nodes'][key]
            for edge in list(node['transitions']):
                for index,command in enumerate(list(edge.get('commands',[]))):
                    kind=command['type']
                    args=command.get('args',{})
                    if kind in ('compiler.gear_timeline','compiler.gear_timeline_stop'):
                        path=['gear_timelines',args['actor']]
                        effects=[dict(op='add',path=path+['serial'],value=1),dict(op='set',path=path+['active'],value=kind=='compiler.gear_timeline')]
                        if kind=='compiler.gear_timeline':effects.append(dict(op='set',path=path+['key'],value=args['timeline']))
                        if 'damage_type' in flow.get('source',{}):effects.append(dict(op='set',path=path+['hit_type'],value=flow['source']['damage_type']))
                        edge.setdefault('effects',[]).extend(effects)
                        edge['commands'].remove(command)
                    elif kind in ('compiler.gear_request','compiler.gear_reaction'):
                        if kind=='compiler.gear_reaction':
                            record=args['record']
                            if args['context'].get('damage_type') in (-1,6,7):
                                edge['commands'].remove(command)
                                continue
                            # Retail 800aec2c: a set byte +4 dispatches through 800aa564, which hands
                            # 800aa934 the attacking Gear as the script source; 800aa454 passes the
                            # recipient itself. A recipient with rig flag 2 always takes the plain path.
                            animated=bool(record['animated']);source=str(args['actor']) if animated else None
                            recipient=str(args['context']['target'])
                            rig_id=self.body(recipient).get('rig')
                            damage=args['context'].get('damage_type',0)
                            # Retail800aeb78..800aebfc selects the original reaction
                            # by damage result before dispatching its drawing.
                            choice=4 if damage in (2,3) else 3 if damage==4 else 2 if damage==5 else 0
                            if rig_id:
                                rig=self.rigs[rig_id]
                                flags=struct.unpack_from('<H',rig.parts(rig.data1[3])[0],12)[0]
                                if choice==0 and flags&2:choice=1
                                if flags&2:animated=False
                            animation=record['reactions'][choice]
                            if not rig_id:
                                if animated:raise ValueError('Untranslated animated Gear reaction on a sprite recipient.')
                                translations=self.body(recipient).get('reaction_animations',{})
                                if animation not in translations:raise ValueError(f'A mixed target needs its authored reaction drawing: actor={recipient}, animation={animation}.')
                                animation=translations[animation]
                                if animation<=1:edge['commands'].remove(command)
                                else:command.update(type='actor.animation',args=dict(actor=recipient,animation=animation))
                                continue
                            args=dict(actor=recipient,origin=recipient,target=str(args['context']['origin']),action=animation,**(dict(script_actor=source) if animated else {}))
                        if not self.has_rig(args['actor']) or 'script_actor' in args and not self.has_rig(args['script_actor']):
                            # US800aa934 returns for either null mecha pointer,
                            # regardless of action. On-foot reactions are linked
                            # separately above, using their actual sprite data.
                            edge['commands'].remove(command)
                            continue
                        self.request(flow,key,edge,edge['commands'].index(command),args)
                        pending.extend(name for name in flow['nodes'] if name.startswith(key+'.invoke.') and name not in pending)
                        break
                    elif kind=='compiler.gear_flush_if':
                        path=['rig_resources',args['actor']]
                        condition={'any':[{'all':[dict(path=path+['queue',str(slot),'variant'],op='ne',value=''),dict(path=path+['queue',str(slot),'action'],value=args['action'])]} for slot in range(4)]}
                        # One native conditional flow handles this resource's
                        # explicit flush request; no game callback interprets it.
                        request=['gear_flush',flow['id'],key]
                        self.program['world'].setdefault('gear_flush',{}).setdefault(flow['id'],{})[key]=0
                        edge.setdefault('effects',[]).append(dict(op='add',path=request,value=1))
                        edge['commands'].remove(command)
                        consumed=['gear_flush_consumed',flow['id'],key]
                        self.program['world'].setdefault('gear_flush_consumed',{}).setdefault(flow['id'],{})[key]=0
                        self.program['catalog'].append(dict(id=flow['id']+'.flush.'+key,auto_start=True,repeatable=True,journal_transitions=False,when=dict(path=request,op='gt',value_path=consumed),entry='flush',nodes={'flush':dict(transitions=[dict(automatic=True,when=condition,effects=[dict(op='copy',path=consumed,value_path=request),dict(op='set',path=path+['defer'],value=False)],end='flushed'),dict(automatic=True,effects=[dict(op='copy',path=consumed,value_path=request)],end='absent')])}))
                    elif kind=='compiler.gear_effect':
                        effect_id=flow['id']+'.'+key
                        self.effect_requests[effect_id]=args
                        # The effect draws for the Gear in its actor's slot under this link.
                        if str(args['actor']) in self.gear_choices:self.__dict__.setdefault('effect_rigs',{})[effect_id]=self.body(args['actor'])['rig']
                        if self._gears:self.__dict__.setdefault('effect_gears',{})[effect_id]=dict(self._gears)
                        command['type']='compiler.effect_request'
                        command['args']=dict(effect=effect_id)
                    elif kind=='battle.choreography':
                        edge.setdefault('effects',[]).append(dict(op='add',path=['choreography','requests',str(args['clip'])],value=1))
                        edge['commands'].remove(command)
                    elif kind=='battle.mount':
                        actor=str(args['slot']);bank=self.body(actor).get('rig')
                        if not bank:raise ValueError('The mounted party member has no installed Gear.')
                        args['bank']=bank
                    elif kind=='battle.choreography_bind':
                        if args['asset']!=self.choreography_bundle:raise ValueError('Unconverted battle choreography bundle.')
                        edge['commands'].remove(command)
                    elif kind=='battle.choreography_remove':
                        if args.get('reset_camera',False):command.update(type='camera.restore',args={})
                        else:edge['commands'].remove(command)
                    elif kind in ('battle.combat_result','battle.result_presentation'):
                        edge.setdefault('effects',[]).append(dict(op='set',path=['battle_result' if kind=='battle.combat_result' else 'battle_result_presentation'],value=args))
                        edge['commands'].remove(command)
                    elif kind=='sound.play' and args.get('bank')=='battle_voice':
                        # Event OP48: one clip of a character's voice set.
                        args.pop('bank');self.audio_requests.add(('battle_voice',args.pop('voice_set')*256+args.pop('clip'),'sound/'+args['asset']))
                    elif kind in ('sound.play','sound.volume') and args.get('bank') in ('battle','battle_event'):
                        sound=int(args['asset'])
                        family='battle_sound' if args.pop('bank')=='battle_event' else 'sound'
                        asset=('battle.event.' if family=='battle_sound' else 'resident.')+str(sound)
                        self.audio_requests.add((family,sound,'sound/'+asset))
                        args['asset']=asset
                    elif kind=='battle.character_animation':
                        if args['character']!=2 or args['animation'] not in (11,17,20):raise ValueError('Unverified opening sprite animation target.')
                        command.update(type='actor.animation',args=dict(actor='1',animation=args['animation']))

    def director(self,actor):
        path=['rig_resources',actor]
        transitions=[]
        for slot in range(4):
            queue=path+['queue',str(slot)]
            condition={'all':[dict(path=path+['defer'],value=False),dict(path=queue+['variant'],op='ne',value=''),dict(path=path+['initialized'],value_path=path+['generation'])]}
            effects=[dict(op='copy',path=path+['owner'],value_path=queue+['variant']),dict(op='copy',path=path+['ticket'],value_path=queue+['ticket']),dict(op='set',path=queue+['variant'],value=''),dict(op='add',path=path+['generation'],value=1)]
            transitions.append(dict(automatic=True,when=condition,effects=effects,to='select'))
        condition={'all':[dict(path=path+['owner'],op='ne',value=''),dict(path=path+['done'],value_path=path+['generation']),dict(path=path+['ticket'],op='gt',value=0)]}
        transitions.append(dict(automatic=True,when=condition,effects=[dict(op='copy',path=path+['completed_ticket'],value_path=path+['ticket']),dict(op='set',path=path+['owner'],value='')],to='select'))
        transitions.append(dict(automatic=True,when={'all':[dict(path=path+['owner'],op='ne',value=''),dict(path=path+['done'],value_path=path+['generation'])]},effects=[dict(op='set',path=path+['owner'],value='')],to='select'))
        self.program['catalog'].insert(0,dict(id='gear.director.'+actor,auto_start=True,journal_transitions=False,entry='select',nodes={'select':dict(transitions=transitions)}))
