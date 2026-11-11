"""Who fights a battle: the retail participant selection and the story rosters to install.

Retail derives the fighting party when the battle program loads (US loader, disc file 2615 at 801e4000);
nothing in a formation names a character. The live campaign state is at 8006d634:

* 801e53dc..801e547c: mask = available (8006f364, state+1d30) & party frame (8006f366, state+1d32) & 7ff.
  Each of the three party slot bytes (8006f368.., state+1d34) is tested with 80089c9c (bit table 800c3448;
  an empty slot ff has no bit) and the survivors are packed, in slot order, into 800d2d24; the rest is 7f.
  Field fe 3a / fe 3b (8008ce64) only edit that frame word, so a masked member stays in the party but
  does not fight: the tournament rounds are Fei alone while Bart keeps his party slot.
* 801e54e0..801e55f8: each fighter's 0xa4 character record (8006d8a0 + character*0xa4) is copied into its
  battle slot and the Gear record is chosen by that live record's byte a0 (8006dfac + gear*0xa4, ff -> 0).
  The Gear is the live assignment (field fe a1), not a property of the formation.
* 801e40d4..801e4144: battle slot n is mounted when state+22b1+n is set, the byte field fe 41 / fe 42
  (8009fc48 / 8009fcac) writes for party slot n before a launch. The formation's enemy bytes carry their own
  Gear bit; the formation flags say nothing about the party's bodies.
* 801e41b4..801e4254: an on-foot fighter takes its row from formation byte 4+n; a mounted one stands in
  Gear row n.
* Formation flag 0x10 (801e5384) replaces all of this: only party slot 0 fights (no mask test), slots 1 and
  2 become character 10 in Gear 0x11 (801e5488, 801e5534), 8009b098 gives those two fixed records (HP 100)
  and every slot is mounted (801e4120). These are allied guest Gears: encounter-local copies that no roster
  owns (see `ESCORT_GUEST_*`); the installer links Gear 0x11 for slots 1 and 2 and the runtime builds them.

The runtime does the same: `XenoWorld.BattlePartyMember` packs the party slots that pass the available and
frame words, and each `BattleParticipant` takes the mount byte of the party slot with its own battle slot
index as its encounter body. Boarding during a battle sets that body and writes the byte of the party slot
holding the same character (80082788..80082808).
What the installer has to know is therefore only which bodies can stand in the party slots at that point
of the story. `BattleRoster` states that as data:

* on foot, `members` is a library: every character who can be in the masked party there. Each party slot
  gets every member's drawings and the runtime selects by the live roster, in any order and number.
* mounted, `members` is the party in slot order, because a Gear's action programs are linked against the
  rigs standing in the slots they name. `gears` names a Gear other than the New Game assignment.
* a mounted party the player picks is a `MountedPartyChoice`: one linked battle per ordering it allows.
"""
from collections import namedtuple

# Balthasar's cave below the Aveh desert, in route order from the entrance
# (64) through main power (69) to the exit overlooking Bledavik (73).
# Fei and Bart travel and fight here.
CAVE_FIELDS=(64,67,65,66,68,69,70,73)
# Fatima Castle and the tournament share one formation table (byte-identical in all of these fields).
CASTLE_FIELDS=(101,130,131,*range(133,160))
# Formation flag 0x10: party slot 0 with two guest Gears (801e5384).
ESCORT_FLAG=0x10
# The guests: 801e5490..801e54a0 writes character 10 into fighter bytes 1 and 2 (800d2d25/26), so the loader
# copies that character's live 0xa4 record (801e54f0..801e5518); 801e5534..801e5548 then replaces the copied
# record's Gear byte (+a0) with 0x11 for battle slots 1 and 2, whose Gear record (8006dfac + 0x11*0xa4) is
# copied next (801e554c..801e5590). 8009b098 (called from 801e4ae4 when 800d3294 is set) overwrites, in both
# guest entities: HP and maximum HP (+4c, +4e) = 100, hit (+5e) = 20, evade (+5f) = 15, the enabled commands
# (+7a) = 0x1fbf and the Gear attack-level ceiling (+149) = 0.
ESCORT_GUEST_SLOTS=(1,2)
ESCORT_GUEST_CHARACTER=10
ESCORT_GUEST_GEAR=0x11
ESCORT_GUEST_RECORD=dict(hp=100,max_hp=100,hit=20,evade=15,commands_enabled=0x1fbf,max_attack_level=0)


class BattleRoster(namedtuple('BattleRoster','members mounted both_forms gears scene')):
    """The bodies one battle installs for its party slots.

    `both_forms` lists members who own an on-foot and a Gear body in the same battle (they board during it).
    `scene` marks the two scripted Lahan scenes that are linked as cinematics instead of encounters.
    """
    __slots__=()

    def __new__(cls,members,mounted=False,*,both_forms=(),gears=None,scene=None):
        members=tuple(members);both_forms=tuple(both_forms)
        if not 1<=len(members)<=11 or len(set(members))!=len(members) or any(isinstance(member,bool) or not isinstance(member,int) or not 0<=member<11 for member in members):raise ValueError('Invalid battle roster.')
        if not isinstance(mounted,bool) or mounted and len(members)>3:raise ValueError('A mounted party is at most three ordered slots.')
        if any(member not in members for member in both_forms) or both_forms and mounted:raise ValueError('Only an on-foot party member can board during a battle.')
        gears=dict(gears or {})
        if any(character not in members or isinstance(gear,bool) or not isinstance(gear,int) or not 0<=gear<20 for character,gear in gears.items()):raise ValueError('Invalid battle roster Gear assignment.')
        if scene not in (None,'opening','cinematic'):raise ValueError('Unknown scripted battle scene.')
        return super().__new__(cls,members,mounted,both_forms,gears,scene)

    def gear(self,disc,character):
        """The Gear this install links for a member: the declared one, else the New Game assignment."""
        gear=self.gears[character] if character in self.gears else disc.initial_campaign_state()['assigned_gears'][str(character)]
        if gear<0:raise ValueError('Mounted character has no assigned Gear.')
        return gear


class MountedPartyChoice(namedtuple('MountedPartyChoice','pool locked sizes gears')):
    """A mounted party the player picks: every ordering the launching field can field, installed one by one.

    Retail links nothing between the slots. A Gear action names its participants by battle slot (actor
    selectors FD/FE/FF and literals 0..12, resolved by 800aefd4 through the live entity table 800d3368 at
    the moment the instruction runs), and the loader seats the packed fighters with their live Gear records
    (801e53dc..801e55f8). The converter, however, links each Gear action at install time against the
    model, dimensions and auxiliary banks of the bodies standing in the slots that action names, so an
    installed mounted battle is valid for one slot order only. A choice is therefore installed as one
    linked battle per ordering it allows (`orderings`), and the runtime opens the one the live packed
    party matches at entry; any other order is refused.

    * `pool`: members the field can seat, i.e. recruited (+1d30) and inside the frame mask (+1d32) there.
    * `locked`: {party slot: member} for members the party screen cannot exchange (+2318, 801cab48), who
      therefore stay in the slot they arrive in.
    * `sizes`: fighter counts the field can produce (the party screen exchanges, it never adds or removes).
    * `gears`: Gear assignments other than the New Game one, as in BattleRoster.
    """
    __slots__=()

    def __new__(cls,pool,*,locked=None,sizes=(3,),gears=None):
        pool=tuple(pool);locked=dict(locked or {});sizes=tuple(sizes);gears=dict(gears or {})
        if not pool or len(set(pool))!=len(pool) or any(isinstance(member,bool) or not isinstance(member,int) or not 0<=member<11 for member in pool):raise ValueError('Invalid mounted party pool.')
        if not sizes or any(isinstance(size,bool) or size not in (1,2,3) or size>len(pool) for size in sizes) or len(set(sizes))!=len(sizes):raise ValueError('Invalid mounted party sizes.')
        if any(slot not in (0,1,2) or member not in pool or slot>=min(sizes) for slot,member in locked.items()) or len(set(locked.values()))!=len(locked):raise ValueError('A locked member must hold a slot every party size has.')
        if any(character not in pool for character in gears):raise ValueError('Invalid battle roster Gear assignment.')
        return super().__new__(cls,pool,tuple(sorted(locked.items())),sizes,tuple(sorted(gears.items())))

    def orderings(self):
        """Every slot order of `sizes` members of the pool with the locked members in their slots."""
        from itertools import permutations
        locked=dict(self.locked);free=[member for member in self.pool if member not in locked.values()]
        result=[]
        for size in self.sizes:
            open_slots=[slot for slot in range(size) if slot not in locked]
            for chosen in permutations(free,len(open_slots)):
                order=[None]*size
                for slot,member in locked.items():order[slot]=member
                for slot,member in zip(open_slots,chosen):order[slot]=member
                result.append(tuple(order))
        return tuple(result)

    # A choice is always a mounted party with no scripted scene and no boarding members (BattleRoster fields).
    mounted=property(lambda self:True)
    both_forms=property(lambda self:())
    scene=property(lambda self:None)

    def gear(self,disc,character):
        """The Gear a pool member pilots here: the declared one, else the New Game assignment."""
        gears=dict(self.gears)
        gear=gears[character] if character in gears else disc.initial_campaign_state()['assigned_gears'][str(character)]
        if gear<0:raise ValueError('Mounted character has no assigned Gear.')
        return gear

    def slot_pilots(self,disc):
        """{party slot: ((character, Gear), ...)}: every body a slot can hold over all orderings, in pool order.

        A Gear action links only against the bodies in the slots it names (see BattleCinematicCompiler), so the
        per-slot install compiles each (slot, Gear) once instead of once per ordering. Bodies are keyed by Gear;
        two pilots of one Gear in a slot are refused.
        """
        if len(self.sizes)!=1:raise ValueError('A choice of party sizes is linked per ordering.')
        pilots={}
        for order in self.orderings():
            for slot,character in enumerate(order):
                pilot=(character,self.gear(disc,character))
                if pilot not in pilots.setdefault(slot,[]):pilots[slot].append(pilot)
        for slot,bodies in pilots.items():
            if len({gear for _,gear in bodies})!=len(bodies):raise ValueError('Two pilots of one Gear can stand in one party slot.')
            pilots[slot]=tuple(sorted(bodies,key=lambda pilot:self.pool.index(pilot[0])))
        return pilots

    def rosters(self):
        gears=dict(self.gears)
        return tuple(BattleRoster(order,True,gears={character:gear for character,gear in gears.items() if character in order}) for order in self.orderings())


def party_key(order):
    """The asset key suffix of one installed ordering: '.party.<c0>-<c1>-<c2>' in battle slot order."""
    return '.party.'+'-'.join(str(member) for member in order)


# (fields, formations or None for the whole table, roster). The first matching row wins. The party column
# is what the launching field script has set up: its party instructions (fe 18 / fe 19), the frame mask
# (fe 3a / fe 3b) and the mount instruction (fe 41) in front of each launch.
STORY_ROSTERS=(
    # Lahan nightmare: Fei in Weltall. Formation 1 is the scripted opening, 3 the scripted destruction.
    ((2,),(1,),BattleRoster((0,),True,scene='opening')),
    ((2,),(3,),BattleRoster((0,),True,scene='cinematic')),
    ((2,),None,BattleRoster((0,),True)),
    # World-map regions (source 0x800 + configuration*16 + region, see worldmap_package). The map program
    # launches with the live party like a field does (0x800711b0 copies the three mount bytes). Configuration
    # 0 (progress below 24) is walked between Lahan and the Mountain Path, configuration 1 (24..53) between
    # the Mountain Path, Blackmoon Forest, Dazil and the desert; the parties of the fields on both ends are
    # Fei and Citan on foot (15, 53, 57, 58 below; the earned forest exit and Dazil saves hold exactly them),
    # and Elly only travels inside the forest (22..24).
    (tuple(range(0x800,0x820)),None,BattleRoster((0,2))),
    # Configuration 2 (54..134) from the Yggdrasil launch at progress 60: field 290 hands Fei, Bart and Citan to the map
    # aboard (flags 0x4001), and leaving the ship puts every present slot in its Gear (8008f918..8008f980; 0x800711b0
    # copies those mount bytes to the battle). Citan holds Heimdal since 84 entry 7.
    (tuple(range(0x820,0x830)),None,BattleRoster((0,3,2),True)),
    # Mountain path and desert: Fei and Citan on foot.
    ((15,53,57,58),None,BattleRoster((0,2))),
    # Blackmoon Forest: Fei, Elly and Citan on foot. Formation 15 is the Rankar fight, where Fei boards
    # Weltall during the battle.
    ((24,),(15,),BattleRoster((0,),both_forms=(0,))),
    ((22,23,24),None,BattleRoster((0,1,2))),
    # Desert ambush, Grahf's Wyrm and the sand cruiser: Fei in Weltall.
    ((54,55,62),None,BattleRoster((0,),True)),
    # Balthasar's cave: Fei in Weltall and Bart in Brigandier.
    (CAVE_FIELDS,None,BattleRoster((0,3),True)),
    # Bart's Lair under the Gebler attack. 84 entry 7 removes Fei and Bart and gives Citan Heimdal;
    # 83 removes Fei unless it is entered through entry 0, which mounts all three; 82 removes Citan and Bart.
    ((84,),None,BattleRoster((2,),True)),
    # Entry 0 loads Fei, Bart, then Citan (83 actor 0 script 0, pc 0034..0041: fe 18 00, fe 18 03, fe 18 02).
    ((83,),(4,),BattleRoster((0,3,2),True)),
    ((83,),None,BattleRoster((2,3),True)),
    ((82,),None,BattleRoster((0,),True)),
    # 79:0 carries formation flag 0x10: Bart, from party slot 0, beside the two guest Gears (ESCORT_GUEST_*).
    ((79,),None,BattleRoster((3,),True)),
    # Tournament rounds: the cutaway adds Fei (fe 18 00) and masks Bart (fe 3b 03), so Fei fights alone.
    (CASTLE_FIELDS,(0,1,2,3,4),BattleRoster((0,))),
    # Fatima Castle guards on foot. Bart infiltrates alone and Fei and Citan can be with him later, so every
    # one of them is installed and the live roster decides. The parties of formations 13 to 15 (Ramsus and
    # Miang, Id) are set up in field script that is not converted, so nothing is declared for them.
    (CASTLE_FIELDS,(5,6,7,8,9,11,12),BattleRoster((0,2,3))),
    # Desert sortie against the Gebler squad. 172 removes Elly (fe 19 01) and 175 removes Bart (fe 19 03),
    # every one of these fields mounts all three slots (fe 41), and 174 masks Elly (fe 3b 01) after adding
    # her for the scene, so Fei and Citan fight in Weltall and Heimdal, Vierge included (174:15). That Fei
    # holds slot 0 comes from the party the route arrives with, not from an instruction here.
    ((172,173,174,175),None,BattleRoster((0,2),True)),
    # Border fleet decks: 180 and 181 empty the party, add Fei and mount slot 0. The bridge guns (193:14)
    # and Vanderkaum's Dora (185:15) follow with no party instruction in 182 to 185 or 193.
    ((180,181),None,BattleRoster((0,),True)),
    ((193,),(14,),BattleRoster((0,),True)),
    ((185,),(15,),BattleRoster((0,),True)),
    # Yggdrasil against the fleet: 190 empties the party, adds Bart, assigns Gear 4 (fe a1) and mounts
    # slot 0; 192 changes nothing.
    ((190,),(13,),BattleRoster((3,),True,gears={3:4})),
    ((192,),(12,),BattleRoster((3,),True,gears={3:4})),
    # Battling initiation: 199 masks Rico (fe 3b 05) and nothing mounts after the arrival fields 197, 198
    # and 200 dismount all three slots (fe 42), so Fei fights the five rounds alone on foot.
    ((199,),(3,4,5,6,7),BattleRoster((0,))),
    # Wiseman: 223 masks Citan (fe 3b 02); Fei alone on foot.
    ((223,),(15,),BattleRoster((0,))),
    # Rankar R: 224 masks Citan and Rico (fe 3b 02, fe 3b 05), so Fei fights alone. His body is inferred,
    # not read from an instruction: 223 gives him Weltall back (fe a1 00 00) and no field from 196 to 224
    # writes a mount byte, but the formation is a Gear arena (flag 0x40, set on every on-foot formation of
    # the route, is clear) against a Gear.
    ((224,),(14,),BattleRoster((0,),True)),
    # Sewers: Fei and Citan with Rico, who is added in 221/223/224 and leaves in 239 at progress 114.
    ((239,240,241),(0,1,2,3,4,5,6,7,8,9,10,15),BattleRoster((0,2,5))),
    # Gear dock: 251 dismounts all three slots and 250 to 259 hold no party instruction; Rico has left.
    ((252,256,257,258,259),None,BattleRoster((0,2))),
    # Gebler reactor ship. 245 empties the party and adds Fei, then Rico from entry 3 and Elly from entry
    # 6, and mounts all three slots. Its scene script launches formation 13 at entry 0, 12 at entry 1 and
    # 11 at entry 2 (Fei alone), unmasks Rico (fe 3a 05) for formation 10 at entry 3 and masks him again
    # (fe 3b 05) for Vierge, formation 8, at entry 4. 247 entry 1 builds Fei, Rico and Elly, masks Elly
    # (fe 3b 01) and unmasks Rico before Hecht, so the packed fighters are Fei and Rico.
    ((245,),(8,11,12,13),BattleRoster((0,),True)),
    ((245,),(10,),BattleRoster((0,5),True)),
    ((247,),(15,),BattleRoster((0,5),True)),
    # Goliath: 270 empties the party, adds Fei, Elly and Rico and mounts all three slots. The factory
    # floors below it (260 to 268) are fought mounted by a party no field script of the area forms, so
    # their slot order is not known and nothing is declared for them.
    ((270,),(15,),BattleRoster((0,1,5),True)),
    # Thames deck: 311 entry 3 and 323 empty the party, add Fei, Elly and Bart and mount all three slots.
    ((311,),(9,10),BattleRoster((0,1,3),True,gears={3:4})),
    ((323,),(8,),BattleRoster((0,1,3),True,gears={3:4})),
    # Aquvy on foot: the transport ship, Ethos headquarters and the dig site. The party is the player's pick of
    # the members the route has made available: Fei, Elly, Citan and Bart from the Thames (311 to 323 add them,
    # fe 18) and Rico (346 and 352 add him beside Elly, Citan and Bart). Billy is left out: his gun records
    # (flags 8820h) do not convert yet, so a party holding him is refused at battle entry ("no imported attack
    # records").
    # Id (383:15): the launching script tests the party for Elly, Bart, Billy, Rico and Chu-Chu and never for
    # Fei, who is absent from this fight; the library is the Aquvy one without him.
    ((383,),(15,),BattleRoster((1,2,3,5))),
    ((333,334,336,337,338,339,341,*range(343,351),353,355,363,*range(368,376),377,379,384,385,387),None,BattleRoster((0,1,2,3,5))),
    # Shevat dock simulator: every branch of 423 that launches formations 10 to 13 empties the party (fe 19 on
    # slots 2, 1, 0; 423 pc 0218..021e), adds the one member a variable selects (fe 18 under 726 == member:
    # Fei, Elly, Citan, Bart, Billy or Rico; pc 0221..02ab, and 728.. for the later branches),
    # assigns that member's own Gear (fe a1: 0, 2, 3, 4, 5, 6) and mounts slot 0 (fe 41), so the fighter is one
    # of the six alone in slot 0.
    ((423,),(10,11,12,13),MountedPartyChoice((0,1,2,3,4,5),sizes=(1,),gears={0:0,1:2,2:3,3:4,4:5,5:6})),
)


def story_roster(field,battle):
    """The roster the story fields for this formation, or None when no launching script is known."""
    for fields,formations,roster in STORY_ROSTERS:
        if field in fields and (formations is None or battle in formations):return roster
    return None


def halt_only_event(source):
    """True when a battle event script is nothing but the OP20 halt (801e746c) of its one actor.

    The event header holds the actor count at 0x40 and eight routine offsets per actor. Scripts with further
    actors carry routines that the battle requests later (dialogue, scripted turns); those are not halt-only.
    """
    import struct
    if len(source)<0x54:raise ValueError('Truncated battle-event header.')
    count=struct.unpack_from('<I',source,0x40)[0];code=0x44+count*16
    entry=struct.unpack_from('<H',source,0x44)[0]
    return count==1 and code+entry<len(source) and source[code+entry]==0x20
