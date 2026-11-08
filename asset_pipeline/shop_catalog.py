"""Disc-owned merchant stock and price resources for the native shop owner."""
import struct
from .rig_assets import RigAssetImporter
from .text import messages
from .xenogears_disc import XenogearsDisc,unpack


class ShopCatalogImporter:
    def __init__(self,disc,merchant=1):
        if isinstance(merchant,bool) or not isinstance(merchant,int) or not 0<=merchant<40:raise ValueError('Invalid original merchant stock selector.')
        stock=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]-1))[6])
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        system=RigAssetImporter.parts(unpack(disc.file(disc.dirs[1]+5)))
        equipment=RigAssetImporter.parts(disc.file(disc.dirs[16]))
        record=stock[merchant*92:merchant*92+90]
        if len(record)!=90:raise ValueError('Truncated original merchant stock record.')
        self.merchant=merchant
        self.stock=[]
        for category,offset,records,price_offset,names_member in ((1,0,unpack(equipment[1]),4,23),(2,30,unpack(equipment[2]),2,17),(0,60,items,2,22)):
            names=messages(system[names_member])
            for item in record[offset:offset+30]:
                if not item:continue
                if item*16+16>len(records) or item>=len(names):raise ValueError('Merchant stock exceeds its original item table.')
                self.stock.append(dict(item=category*256+item,price=struct.unpack_from('<H',records,item*16+price_offset)[0],name=names[item]['text']))
        if len({row['item'] for row in self.stock})!=len(self.stock):raise ValueError('A merchant repeats a stock item.')
        self.capacity=next(capacity for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS if category==0)
        self.sale_records={str(item):dict(price=struct.unpack_from('<H',items,item*16+2)[0]>>1,allowed=not bool(items[item*16+6]&0x10)) for item in range(1,min(256,len(items)//16))}
        self.equipment_sale_records={}
        for bank,member,price_offset in ((1,1,4),(2,2,2)):
            records=unpack(equipment[member])
            self.equipment_sale_records[bank]={str(bank*256+item):dict(price=struct.unpack_from('<H',records,item*16+price_offset)[0]>>1,allowed=True) for item in range(1,min(256,len(records)//16))}

    def export_catalog(self):
        """Price and stock resources for the native menu; campaign state stays in its owner."""
        sales=[dict(item=int(item),**record) for item,record in self.sale_records.items()]
        sales += [dict(item=int(item),**record) for records in self.equipment_sale_records.values() for item,record in records.items()]
        return dict(schema=1,merchant=self.merchant,stock=[dict(item=row['item'],price=row['price']) for row in self.stock],sales=sales)

