"""Disc-owned merchant stock and price resources for the native shop owner."""
import struct
from .rig_assets import RigAssetImporter
from .text import messages
from .xenogears_disc import XenogearsDisc,unpack


class ShopCatalogImporter:
    def __init__(self,disc,merchant=1):
        if isinstance(merchant,bool) or not isinstance(merchant,int) or merchant!=1:raise ValueError('Only the verified Lahan item-shop stock is enabled.')
        stock=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]-1))[6])
        items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
        names=messages(RigAssetImporter.parts(unpack(disc.file(disc.dirs[1]+5)))[22])
        record=stock[merchant*92:merchant*92+90]
        if len(record)!=90 or any(record[:60]):raise ValueError('Unverified Lahan shop category layout.')
        self.merchant=merchant
        self.stock=[dict(item=item,price=struct.unpack_from('<H',items,item*16+2)[0],name=names[item]['text']) for item in record[60:] if item]
        if len(self.stock)!=4 or len({row['item'] for row in self.stock})!=4:raise ValueError('Unverified Lahan stock record.')
        self.capacity=next(capacity for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS if category==0)
        self.sale_records={str(item):dict(price=struct.unpack_from('<H',items,item*16+2)[0]>>1,allowed=not bool(items[item*16+6]&0x10)) for item in range(1,min(256,len(items)//16))}
        equipment=RigAssetImporter.parts(disc.file(disc.dirs[16]))
        self.equipment_sale_records={}
        for bank,member,price_offset in ((1,1,4),(2,2,2)):
            records=unpack(equipment[member])
            self.equipment_sale_records[bank]={str(bank*256+item):dict(price=struct.unpack_from('<H',records,item*16+price_offset)[0]>>1,allowed=True) for item in range(1,min(256,len(records)//16))}

    def export_catalog(self):
        """Price and stock resources for the native menu; campaign state stays in its owner."""
        sales=[dict(item=int(item),**record) for item,record in self.sale_records.items()]
        sales += [dict(item=int(item),**record) for records in self.equipment_sale_records.values() for item,record in records.items()]
        return dict(schema=1,merchant=self.merchant,stock=[dict(item=row['item'],price=row['price']) for row in self.stock],sales=sales)

