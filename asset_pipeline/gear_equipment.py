"""Install typed Gear parts and their original kernel equipment assignments."""
import struct
from .name_entry import NameEntryImporter
from .rig_assets import RigAssetImporter
from .xenogears_disc import unpack
from .text import messages


class GearEquipmentImporter:
    # Gear-shop overlay 801c6a54 loads these five original equipment tables.
    TABLES=(('Frames',16,24),('Engines',18,16),('Armour',17,20),('Accessories',19,28),('Weapons',42,20))

    def __init__(self,disc):
        parts=RigAssetImporter.parts(disc.file(disc.dirs[16]));self.catalog=dict(Schema=1)
        system=RigAssetImporter.parts(unpack(disc.file(disc.dirs[1]+5)))
        for name,member,stride in self.TABLES:
            name_member,description_member={'Frames':(45,48),'Engines':(46,49),'Armour':(44,47),'Accessories':(50,51),'Weapons':(51,50)}[name]
            names=messages(system[name_member] if name in ('Accessories','Weapons') else unpack(parts[name_member]));descriptions=messages(unpack(parts[description_member]))
            raw=unpack(parts[member]);rows=[]
            for at in range(0,len(raw)-stride+1,stride):
                def u16(offset):return struct.unpack_from('<H',raw,at+offset)[0]
                def u32(offset):return struct.unpack_from('<I',raw,at+offset)[0]
                def byte(offset):return raw[at+offset]
                index=at//stride
                row=dict(Flags=u32(0),Name=names[index]['text'].strip() if index<len(names) else '',Description=descriptions[index]['text'].strip() if index<len(descriptions) else '')
                if name=='Frames':row.update(Price=u16(10),MaxHp=u32(4),Weight=u16(8),Agility=byte(20),Attribute9e=byte(21),Attribute9d=byte(22),Attribute9f=byte(23))
                elif name=='Engines':row.update(Price=u16(10),MaxFuel=u16(6),Output=byte(12),Scale=byte(13),Response=byte(14))
                elif name=='Armour':row.update(Price=u16(4),Defence=u16(8),EtherDefence=u16(10))
                elif name=='Accessories':row.update(Price=u16(4),Weight=u16(6),Defence=byte(13),EtherDefence=byte(14),Fire=byte(16),Water=byte(17),Wind=byte(18),Earth=byte(19),Power=byte(20),Effect=byte(21),EffectValue=u16(22),Accuracy=byte(24),Duration=byte(26),EtherAmp=byte(27),Group=u16(8))
                else:row.update(Price=u16(8),Compatibility=u32(4),PowerTrait=byte(14),Accuracy=byte(16),StatusChance=byte(17),StatusMask=u16(18),Class=byte(15))
                rows.append(row)
            self.catalog[name]=rows
        kernel=disc.file(disc.dirs[16]+1)
        self.catalog['PilotNames']=self.pilot_names(kernel)
        self.catalog['Defaults']=[dict(Frame=kernel[at+2],Engine=kernel[at+3],PrimaryWeapon=kernel[at+4],SecondaryWeapon=kernel[at+5],TertiaryWeapon=kernel[at+7],Armour=kernel[at+8],Accessories=list(kernel[at+9:at+12]),Weapon=kernel[at+12],WeightCapacity=kernel[at+0x75],SecondGun=kernel[at+0xf],Attribute74=kernel[at+0x74]) for at in range(0x978,0x978+20*0xa4,0xa4)]

    @staticmethod
    def pilot_names(kernel):
        """The eleven character names of the kernel's twenty-byte name slots.

        They are menu glyphs, one per halfword (digits 10..19, hyphen 1a), not the one-byte dialogue set
        (digits 16..1f, hyphen 13) the part-name banks use: slot 7 is 22 44 51 1a 22 44 51 = Chu-Chu, which
        the dialogue set reads as Chu4Chu.
        """
        return [NameEntryImporter.decode(kernel[slot*20:slot*20+20]) for slot in range(11)]

    def export_catalog(self):return self.catalog


class GearMerchantImporter:
    def __init__(self,disc,merchant):
        if isinstance(merchant,bool) or not isinstance(merchant,int) or not 0<=merchant<30:raise ValueError('Invalid original Gear merchant selector.')
        raw=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]-1))[7]);row=raw[merchant*100:merchant*100+100]
        if len(row)!=100:raise ValueError('Truncated original Gear merchant stock.')
        self.catalog=dict(Merchant=merchant,Stock=[dict(Kind=kind,Item=item) for kind,offset in ((0,20),(1,0),(2,40),(3,80),(4,60)) for item in row[offset:offset+20] if item])
    def export_catalog(self):return self.catalog
