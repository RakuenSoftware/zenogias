"""Xenogears combat rules compiled offline into native WoL event graphs.

HP/EP/fuel application follows retail US 80085618 and 800883ac,
with Noah battle.cpp as a structural reference. Damage calculation and audiovisual playback are separate stages.
The game receives predicates and integer mutations, not a source-code VM.
"""


class BattleRulesCompiler:
    @classmethod
    def from_disc(cls,disc,field,battle):
        """Link converted encounter decisions and implemented damage rules.

        The battle host supplies live battle_slots and battle_formations. This
        catalogue remains gated from campaign entry until normal combat's other
        damage calculations and presentation have been converted.
        """
        import hashlib
        from .battle_assets import BattleAssetImporter
        from .rig_assets import RigAssetImporter
        from .xenogears_disc import unpack
        program=BattleAssetImporter(disc,field,battle).enemy_decisions()
        damage=cls.damage_application()
        program['initial_world'].update(damage['initial_world'])
        program['initial_world']['battle'].update(attack_request=0,attack_completed=0,attack_actor=-1,attack_target=-1,attack_id=-1)
        data=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[3])
        if len(data)<11*40:raise ValueError('Truncated common enemy attack records.')
        drains=[];pending=set()
        for flow in list(program['catalog']):
            actor=flow['source']['slot']
            for attack_id in flow['source']['attack_ids']:
                if attack_id>=11:raise ValueError('Unverified common enemy attack index.')
                record=data[attack_id*40:(attack_id+1)*40]
                if record[0x16]!=3:
                    pending.add(record[0x16]);continue
                for target in range(3):program['catalog'].append(cls.drain(record,actor,target,attack_id))
                drains.append(dict(actor=actor,attack=attack_id))
        if drains:
            overlay=unpack(disc.file(disc.dirs[1]+14))
            digest=hashlib.sha256(overlay).hexdigest()
            if digest!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified retail battle-rule implementation.')
            program['source']['handler_sha256']=digest
        program['catalog']+=damage['catalog']
        program['source'].update(attack_data_sha256=hashlib.sha256(data).hexdigest(),drain_attacks=drains,pending_damage_kinds=sorted(pending))
        return program

    @staticmethod
    def damage_application():
        """Apply one source damage-result batch to the eleven live battle slots.

        `battle.damage` holds unsigned 16-bit amounts and source result types.
        Base HP/EP/fuel use unsigned 16-bit storage with the source handlers’
        signed intermediate reads retained;
        Gear HP uses unsigned 32-bit storage. Callers supply live formations.
        """
        own=['battle'];nodes={}
        def set_(path,value):return dict(op='set',path=path,value=value)
        def copy(path,value_path,**options):return dict(op='copy',path=path,value_path=value_path,**options)
        def math(path,operator,value=None,value_path=None,bits=32,signed=False):
            return dict(op='math',path=path,operator=operator,bits=bits,signed=signed,**(dict(value_path=value_path) if value_path is not None else dict(value=value)))
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects))
            if when is not None:result['when']=when
            if to is None:result['end']='complete'
            else:result['to']=to
            return result
        def test(path,value,op='eq'):return dict(path=path,value=value,op=op)
        for slot in range(11):
            prefix=f'slot.{slot}';following=f'slot.{slot+1}' if slot<10 else None
            actor=['battle_slots',str(slot)];damage=own+['damage',str(slot)]
            changed=own+['hp_changed',str(slot)];amount=damage+['amount']
            mask=math(own+['damage_result_mask'],'bit_or',1<<slot)
            nodes[prefix]=dict(transitions=[edge(following,test(actor+['filled'],False)),edge(following,test(actor+['status7c'],0x8000,'mask'),[mask]),edge(prefix+'.type')])
            nodes[prefix+'.type']=dict(transitions=[
                edge(prefix+'.hp.damage',{'any':[test(damage+['type'],value) for value in (0,5,7,8)]}),
                edge(prefix+'.ep.damage',{'any':[test(damage+['type'],value) for value in (1,9)]}),
                edge(prefix+'.hp.heal',test(damage+['type'],2)),
                edge(prefix+'.ep.heal',{'all':[test(damage+['type'],3),{'any':[test(actor+['mounted'],False),test(own+['heal_base_stats'],True)]}]}),
                edge(prefix+'.fuel.damage',test(damage+['type'],10)),
                edge(prefix+'.fuel.heal',test(damage+['type'],11)),edge(following)])
            nodes[prefix+'.hp.damage']=dict(transitions=[edge(prefix+'.gear.damage',test(actor+['mounted'],True)),edge(prefix+'.base.damage')])
            for kind,stat,bits,signed in (('base','hp',16,False),('gear','gear_hp',32,False)):
                path=actor+[stat]
                # Subtract in signed 32-bit space before the lethal clamp;
                # never wrap HP back to a positive value on an overkill.
                scratch=own+['scratch']
                nodes[prefix+f'.{kind}.damage']=dict(transitions=[edge(prefix+f'.{kind}.clamp',effects=[copy(scratch,path,bits=bits,signed=True),copy(own+['signed_amount'],amount,bits=16,signed=kind=='base'),math(scratch,'sub',value_path=own+['signed_amount'],signed=True)])])
                nodes[prefix+f'.{kind}.clamp']=dict(transitions=[edge(prefix+'.death',test(scratch,1,'lt'),[set_(path,0)]+([math(actor+['gear_status7c'],'bit_or',0x8000,bits=16)] if kind=='gear' else [])),edge(following,effects=[copy(path,scratch,bits=bits,signed=signed),set_(changed,1)])])
            nodes[prefix+'.death']=dict(transitions=[edge(prefix+'.formation' if slot>2 else following,effects=[mask,math(actor+['status7c'],'bit_or',0x8000,bits=16),set_(changed,1)])])
            if slot>2:
                # Formation counts and member bits are bytes in the original.
                # The source marks only enemy rows here, not party rows.
                choices=[]
                for mounted in (False,True):
                    for row in range(8):
                        formation=['battle_formations',str(row+8+(16 if mounted else 0))]
                        choices.append(edge(following,{'all':[test(actor+['mounted'],mounted),test(actor+['row'],row)]},[
                            math(formation+['count'],'sub',1,bits=8),
                            math(formation+['member_mask'],'clear_bit',value_path=actor+['member'],bits=8)]))
                nodes[prefix+'.formation']=dict(transitions=choices)
            nodes[prefix+'.hp.heal']=dict(transitions=[edge(prefix+'.base.heal',{'any':[test(actor+['mounted'],False),test(own+['heal_base_stats'],True)]}),edge(prefix+'.gear.heal')])
            for kind,stat,maximum,bits,signed in (('base','hp','max_hp',16,False),('gear','gear_hp','gear_max_hp',32,False),('ep','ep','max_ep',16,False),('fuel','fuel','max_fuel',16,False)):
                path=actor+[stat]
                effects=[math(path,'add',value_path=amount,bits=bits,signed=signed)]
                if kind!='ep':effects.append(set_(changed,1))
                nodes[prefix+f'.{kind}.heal']=dict(transitions=[edge(prefix+f'.{kind}.heal.clamp',effects=effects)])
                nodes[prefix+f'.{kind}.heal.clamp']=dict(transitions=[edge(following,dict(path=path,op='gt',value_path=actor+[maximum]),[copy(path,actor+[maximum])]),edge(following)])
            for kind,stat,bits,signed in (('ep','ep',16,False),('fuel','fuel',16,False)):
                scratch=own+['scratch'];signed_amount=own+['signed_amount'];path=actor+[stat]
                nodes[prefix+f'.{kind}.damage']=dict(transitions=[edge(prefix+f'.{kind}.damage.clamp',effects=[copy(signed_amount,amount,bits=16,signed=kind=='ep'),copy(scratch,path,bits=16,signed=kind=='ep'),math(scratch,'sub',value_path=signed_amount,signed=True)])])
                mark=[set_(changed,1)] if kind=='fuel' else []
                nodes[prefix+f'.{kind}.damage.clamp']=dict(transitions=[edge(following,test(scratch,1,'lt'),[set_(path,0)]+mark),edge(following,effects=[copy(path,scratch,bits=bits,signed=signed)]+mark)])
        flow=dict(id='battle.rules.apply_damage',entry='slot.0',auto_start=True,repeatable=True,journal_transitions=False,
                  when=dict(path=own+['damage_request'],op='gt',value_path=own+['damage_completed']),
                  enter=[set_(own+['damage_result_mask'],0)],
                  on_end=[copy(own+['damage_completed'],own+['damage_request'])],nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(damage_request=0,damage_completed=0,damage_result_mask=0,heal_base_stats=False,scratch=0,signed_amount=0,
                    damage={str(i):dict(type=-1,amount=0) for i in range(11)},hp_changed={str(i):0 for i in range(11)})))

    @staticmethod
    def drain(attack,attacker,target,attack_id):
        """Compile the retail US result-kind3 handler (80095d4c..80096014).

        The original source handler is not implemented by Noah. It consumes
        one full 15-bit RNG roll, checks inclusive accuracy, then drains a
        percentage of the selected maximum stat (or leaves target HP at one).
        Damage application is a separately scheduled native transaction.
        """
        if len(attack)!=40 or attack[0x16]!=3 or not 0<=attacker<11 or not 0<=target<11:
            raise ValueError('Invalid drain record or battle slot.')
        chance_mode,mode=attack[0x18],attack[0x1a]
        if chance_mode not in (0,1) or mode not in (0,1,2,3,5):
            raise ValueError('Unverified drain accuracy/stat selector.')
        own=['battle'];source=['battle_slots',str(attacker)];recipient=['battle_slots',str(target)]
        roll=own+['roll'];quotient=own+['quotient'];amount=own+['drain_amount']
        def effect(op,path,**args):return dict(op=op,path=path,**args)
        def math(path,operator,value=None,value_path=None):
            return effect('math',path,operator=operator,bits=32,signed=False,**(dict(value_path=value_path) if value_path is not None else dict(value=value)))
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects))
            if when is not None:result['when']=when
            if to is None:result['end']='complete'
            else:result['to']=to
            return result
        reset=[effect('set',own+['damage',str(slot)],value=dict(type=-1,amount=0)) for slot in range(11)]
        random=[effect('random',roll,maximum=32767,seed_path=['random_seed']),effect('copy',quotient,value_path=roll),math(quotient,'div',100),math(quotient,'mul',100),math(roll,'sub',value_path=quotient)]
        accuracy=dict(path=roll,op='lte',**(dict(value=attack[0x1c]) if chance_mode else dict(value_path=source+['special_accuracy'])))
        failure=[effect('set',own+['damage',str(target),'type'],value=6)]
        nodes={'start':dict(transitions=[edge('chance',effects=reset+random)]),
               'chance':dict(transitions=[edge('immunity' if mode in (2,3) else 'amount',accuracy),edge(effects=failure)])}
        if mode in (2,3):
            nodes['immunity']=dict(transitions=[edge(when={'any':[dict(path=recipient+[flag],op='mask',value=0x200) for flag in ('status88','status8a')]},effects=failure),edge('amount')])
        if mode==5:
            calculate=[effect('copy',amount,value_path=recipient+['hp']),math(amount,'sub',1)]
        else:
            stat_owner=source if mode in (0,2) else recipient
            calculate=[effect('copy',amount,value_path=stat_owner+['max_ep' if mode in (2,3) else 'max_hp']),math(amount,'mul',attack[0x11]),math(amount,'div',20)]
        calculate.append(math(amount,'bit_and',65535))
        for slot,result in ((attacker,3 if mode in (2,3) else 2),(target,1 if mode in (2,3) else 0)):
            calculate += [effect('set',own+['damage',str(slot),'type'],value=result),effect('copy',own+['damage',str(slot),'amount'],value_path=amount)]
        nodes['amount']=dict(transitions=[edge(effects=calculate)])
        return dict(id=f'battle.rules.drain.{attacker}.{target}.{attack_id}',auto_start=True,repeatable=True,journal_transitions=False,entry='start',
                    when={'all':[dict(path=own+['attack_request'],op='gt',value_path=own+['attack_completed']),dict(path=own+['attack_actor'],value=attacker),dict(path=own+['attack_target'],value=target),dict(path=own+['attack_id'],value=attack_id)]},
                    on_end=[effect('copy',own+['attack_completed'],value_path=own+['attack_request']),effect('add',own+['damage_request'],value=1)],nodes=nodes,
                    source=dict(handler=0x80095d4c,result_kind=3,accuracy_mode=chance_mode,stat_selector=mode))
