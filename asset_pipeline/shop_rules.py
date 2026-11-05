"""Xeno-owned shop transactions compiled to native wol-engine event graphs."""
import struct
from copy import deepcopy
from .rig_assets import RigAssetImporter
from .text import messages
from .xenogears_disc import XenogearsDisc,unpack


class ShopRulesCompiler:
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

    def compile(self):
        own=['shop'];draft=own+['draft_inventory'];slots=own+['draft_slots'];cost=own+['cost'];quantities=own+['quantities']
        conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(scope='facts',path=['quantities',str(len(self.stock))],op='exists',value=False)]
        conditions += [dict(scope='facts',path=['quantities',str(index)],op='in',value=list(range(100))) for index in range(len(self.stock))]
        conditions.append({'any':[dict(scope='facts',path=['quantities',str(index)],op='gt',value=0) for index in range(len(self.stock))]})
        nodes={}
        for index,row in enumerate(self.stock):
            item=str(row['item']);following=f'row.{index+1}' if index+1<len(self.stock) else 'budget';quantity=quantities+[str(index)]
            nodes[f'row.{index}']=dict(transitions=[dict(automatic=True,when=dict(path=quantity,value=0),to=following),dict(automatic=True,effects=[
                dict(op='set',path=own+['item'],value=row['item']),dict(op='copy',path=own+['count'],value_path=draft,index_path=own+['item'],default=0),dict(op='math',path=own+['count'],operator='add',value_path=quantity,bits=32,signed=False),
                dict(op='copy',path=own+['row_cost'],value_path=quantity),dict(op='math',path=own+['row_cost'],operator='mul',value=row['price'],bits=32,signed=False),dict(op='math',path=cost,operator='add',value_path=own+['row_cost'],bits=32,signed=False),
                dict(op='array_find',path=own+['slot'],value_path=slots,value=row['item']),dict(op='array_find',path=own+['free'],value_path=slots,value=-1)],to=f'place.{index}')])
            nodes[f'place.{index}']=dict(transitions=[
                dict(automatic=True,when=dict(path=own+['count'],op='gt',value=99),to='stack_full'),
                dict(automatic=True,when=dict(path=own+['slot'],op='gte',value=0),effects=[dict(op='copy',path=draft+[item],value_path=own+['count'])],to=following),
                dict(automatic=True,when=dict(path=own+['free'],op='gte',value=0),effects=[dict(op='array_set',path=slots,index_path=own+['free'],value=row['item']),dict(op='copy',path=draft+[item],value_path=own+['count'])],to=following),
                dict(automatic=True,to='inventory_full')])
        nodes['budget']=dict(transitions=[dict(automatic=True,when=dict(path=['gold'],op='gte',value_path=cost),effects=[dict(op='copy',path=['inventory'],value_path=draft),dict(op='copy',path=['inventory_slots','0'],value_path=slots),dict(op='math',path=['gold'],operator='sub',value_path=cost,bits=32,signed=False)],to='ok'),dict(automatic=True,to='insufficient_gold')])
        for status in ('ok','stack_full','inventory_full','insufficient_gold'):
            nodes[status]=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['result'],value=status)],end='complete')])
        flow=dict(id='shop.purchase',start_action='shop.purchase',repeatable=True,entry='row.0',journal_transitions=False,enter=[dict(op='set',path=own+['busy'],value=True),dict(op='set',path=cost,value=0),dict(op='copy',path=quantities,scope='facts',value_path=['quantities']),dict(op='copy',path=draft,value_path=['inventory']),dict(op='copy',path=slots,value_path=['inventory_slots','0'])],nodes=nodes,on_end=[dict(op='set',path=own+['busy'],value=False),dict(op='set',path=draft,value={}),dict(op='set',path=slots,value=[])])
        # Sale quantities are indexed by the canonical ordered bank, including
        # holes. One loop prepares the basket without expanding 150 slot graphs.
        sale_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(scope='facts',path=['quantities',str(self.capacity)],op='exists',value=False)]
        sale_conditions += [dict(scope='facts',path=['quantities',str(index)],op='in',value=list(range(100))) for index in range(self.capacity)]
        sale_conditions.append({'any':[dict(scope='facts',path=['quantities',str(index)],op='gt',value=0) for index in range(self.capacity)]})
        sale_nodes={
            'read':dict(transitions=[dict(automatic=True,when=dict(path=own+['index'],op='gte',value=self.capacity),to='commit'),dict(automatic=True,effects=[dict(op='copy',path=own+['quantity'],value_path=quantities,index_path=own+['index'])],to='select')]),
            'select':dict(transitions=[dict(automatic=True,when=dict(path=own+['quantity'],value=0),to='advance'),dict(automatic=True,effects=[dict(op='copy',path=own+['item'],value_path=slots,index_path=own+['index'],default=-1)],to='item')]),
            'item':dict(transitions=[dict(automatic=True,when=dict(path=own+['item'],op='lte',value=0),to='unavailable'),dict(automatic=True,effects=[dict(op='copy',path=own+['record'],value_path=own+['sale_records'],index_path=own+['item'],default={}),dict(op='copy',path=own+['count'],value_path=draft,index_path=own+['item'],default=0)],to='available')]),
            'available':dict(transitions=[dict(automatic=True,when=dict(path=own+['count'],op='lt',value_path=own+['quantity']),to='unavailable'),dict(automatic=True,when=dict(path=own+['record','allowed'],value=True),effects=[dict(op='math',path=own+['count'],operator='sub',value_path=own+['quantity'],bits=32,signed=False),dict(op='copy',path=draft,target_index_path=own+['item'],value_path=own+['count']),dict(op='copy',path=own+['row_cost'],value_path=own+['record','price']),dict(op='math',path=own+['row_cost'],operator='mul',value_path=own+['quantity'],bits=32,signed=False),dict(op='math',path=own+['sale_total'],operator='add',value_path=own+['row_cost'],bits=32,signed=False)],to='empty'),dict(automatic=True,to='unsellable')]),
            'empty':dict(transitions=[dict(automatic=True,when=dict(path=own+['count'],value=0),effects=[dict(op='array_set',path=slots,index_path=own+['index'],value=-1)],to='advance'),dict(automatic=True,to='advance')]),
            'advance':dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=own+['index'],value=1)],to='read')]),
            'commit':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['inventory'],value_path=draft),dict(op='copy',path=['inventory_slots','0'],value_path=slots),dict(op='math',path=['gold'],operator='add',value_path=own+['sale_total'],bits=32,signed=False)],to='cap')]),
            'cap':dict(transitions=[dict(automatic=True,when=dict(path=['gold'],op='gt',value=9999999),effects=[dict(op='set',path=['gold'],value=9999999)],to='ok'),dict(automatic=True,to='ok')]),
        }
        for status in ('ok','unavailable','unsellable'):
            sale_nodes[status]=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['result'],value=status)],end='complete')])
        sale=dict(id='shop.sale',start_action='shop.sale',repeatable=True,entry='read',journal_transitions=False,enter=[dict(op='set',path=own+['busy'],value=True),dict(op='set',path=own+['index'],value=0),dict(op='set',path=own+['sale_total'],value=0),dict(op='copy',path=quantities,scope='facts',value_path=['quantities']),dict(op='copy',path=draft,value_path=['inventory']),dict(op='copy',path=slots,value_path=['inventory_slots','0'])],nodes=sale_nodes,on_end=[dict(op='set',path=own+['busy'],value=False),dict(op='set',path=draft,value={}),dict(op='set',path=slots,value=[])])
        main_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['page'],value='main'),dict(path=own+['close_requested'],value=False),dict(scope='facts',path=['button'],op='in',value=[1,3,4,5])]
        main_edges=[]
        for button,delta,limit,wrapped in ((1,-1,0,2),(3,1,2,0)):
            main_edges.append(dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=button),dict(path=own+['selection'],value=limit)]},effects=[dict(op='set',path=own+['selection'],value=wrapped)],end='complete'))
            main_edges.append(dict(automatic=True,when=dict(scope='facts',path=['button'],value=button),effects=[dict(op='add',path=own+['selection'],value=delta)],end='complete'))
        for selection,page in ((2,'buy'),(1,'sell')):
            main_edges.append(dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=4),dict(path=own+['selection'],value=selection)]},effects=[dict(op='set',path=own+['page'],value=page)]+([dict(op='set',path=own+['basket'],value=[0]*len(self.stock)),dict(op='set',path=own+['basket_cost'],value=0),dict(op='set',path=own+['cursor'],value=0),dict(op='set',path=own+['details_cursor'],value=-1),dict(op='set',path=own+['result'],value='')] if page=='buy' else [dict(op='set',path=own+['sell_category'],value=3)]),end='complete'))
        main_edges.append(dict(automatic=True,effects=[dict(op='set',path=own+['close_requested'],value=True)],end='complete'))
        main=dict(id='shop.main_input',start_action='shop.main_input',repeatable=True,entry='input',journal_transitions=False,nodes={'input':dict(transitions=main_edges)})
        buy_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['page'],value='buy'),dict(path=own+['close_requested'],value=False),dict(scope='facts',path=['button'],op='in',value=list(range(6)))]
        buy_edges=[dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=1),dict(path=own+['cursor'],op='lt',value=7)]},effects=[dict(op='add',path=own+['cursor'],value=1)],end='complete'),dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=3),dict(path=own+['cursor'],op='gt',value=0)]},effects=[dict(op='add',path=own+['cursor'],value=-1)],end='complete')]
        for index,row in enumerate(self.stock):
            selected={'all':[dict(path=own+['cursor'],value=index),dict(scope='facts',path=['button'],op='in',value=[0,2])]}
            buy_edges.append(dict(automatic=True,when=selected,effects=[dict(op='copy',path=own+['pending'],value_path=own+['basket',str(index)]),dict(op='set',path=own+['item'],value=row['item']),dict(op='copy',path=own+['owned'],value_path=['inventory'],index_path=own+['item'],default=0)],to=f'quantity.{index}'))
        for button,page in ((4,'buy_confirm'),(5,'buy_cancel')):
            buy_edges.append(dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=button),dict(path=own+['basket_cost'],op='gt',value=0)]},effects=[dict(op='set',path=own+['page'],value=page),dict(op='set',path=own+['confirmation'],value=False)],end='complete'))
        buy_edges += [dict(automatic=True,when=dict(scope='facts',path=['button'],value=5),effects=[dict(op='set',path=own+['page'],value='main')],end='complete'),dict(automatic=True,end='complete')]
        buy_nodes={'input':dict(transitions=buy_edges)}
        for index,row in enumerate(self.stock):
            buy_nodes[f'quantity.{index}']=dict(transitions=[dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=2),dict(path=own+['pending'],op='gt',value=0)]},effects=[dict(op='add',path=own+['pending'],value=-1),dict(op='array_set',path=own+['basket'],index_path=own+['cursor'],value_path=own+['pending']),dict(op='add',path=own+['basket_cost'],value=-row['price'])],end='complete'),dict(automatic=True,when=dict(scope='facts',path=['button'],value=0),effects=[dict(op='math',path=own+['owned'],operator='add',value_path=own+['pending'],bits=32,signed=False),dict(op='copy',path=own+['next_cost'],value_path=own+['basket_cost']),dict(op='add',path=own+['next_cost'],value=row['price'])],to=f'add.{index}'),dict(automatic=True,end='complete')])
            buy_nodes[f'add.{index}']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['owned'],op='lt',value=99),dict(path=['gold'],op='gte',value_path=own+['next_cost'])]},effects=[dict(op='add',path=own+['pending'],value=1),dict(op='array_set',path=own+['basket'],index_path=own+['cursor'],value_path=own+['pending']),dict(op='copy',path=own+['basket_cost'],value_path=own+['next_cost'])],end='complete'),dict(automatic=True,end='complete')])
        buy=dict(id='shop.buy_input',start_action='shop.buy_input',repeatable=True,entry='input',journal_transitions=False,enter=[dict(op='set',path=own+['editing'],value=True)],nodes=buy_nodes,on_end=[dict(op='set',path=own+['editing'],value=False)])
        decide_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['close_requested'],value=False),dict(path=own+['page'],op='in',value=['buy_confirm','buy_cancel']),dict(scope='facts',path=['confirm'],op='in',value=[True,False])]
        checkout_enter=[]
        for effect in flow['enter']:
            effect=dict(effect)
            if effect.get('scope')=='facts' and effect.get('value_path')==['quantities']:effect.pop('scope');effect['value_path']=own+['basket']
            checkout_enter.append(effect)
        decision_nodes={**nodes,'answer':dict(transitions=[dict(automatic=True,when=dict(scope='facts',path=['confirm'],value=False),effects=[dict(op='set',path=own+['page'],value='buy')],end='complete'),dict(automatic=True,when=dict(path=own+['page'],value='buy_cancel'),effects=[dict(op='set',path=own+['page'],value='main'),dict(op='set',path=own+['basket'],value=[0]*len(self.stock)),dict(op='set',path=own+['basket_cost'],value=0)],end='complete'),dict(automatic=True,effects=checkout_enter,to='row.0')])}
        for status in ('ok','stack_full','inventory_full','insufficient_gold'):
            decision_nodes[status]=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['result'],value=status),dict(op='set',path=own+['page'],value='main' if status=='ok' else 'buy')],end='complete')])
        decide=dict(id='shop.buy_decide',start_action='shop.buy_decide',repeatable=True,entry='answer',journal_transitions=False,nodes=decision_nodes,on_end=flow['on_end'])
        availability_nodes={}
        for index,row in enumerate(self.stock):
            following=dict(to=f'row.{index+1}') if index+1<len(self.stock) else dict(end='complete')
            availability_nodes[f'row.{index}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['remaining_gold'],op='gte',value=row['price']),effects=[dict(op='set',path=own+['availability_index'],value=index),dict(op='array_set',path=own+['buy_available'],index_path=own+['availability_index'],value=128)],**following),dict(automatic=True,**following)])
        availability=dict(id='shop.buy_availability',auto_start=True,repeatable=True,journal_transitions=False,entry='row.0',when={'all':[dict(path=own+['open'],value=True),dict(path=own+['page'],value='buy'),dict(path=own+['editing'],value=False),dict(path=own+['busy'],value=False),{'any':[{'not':dict(path=own+['availability_gold'],value_path=['gold'])},{'not':dict(path=own+['availability_cost'],value_path=own+['basket_cost'])}]}]},enter=[dict(op='copy',path=own+['availability_gold'],value_path=['gold']),dict(op='copy',path=own+['availability_cost'],value_path=own+['basket_cost']),dict(op='copy',path=own+['remaining_gold'],value_path=['gold']),dict(op='math',path=own+['remaining_gold'],operator='sub',value_path=own+['basket_cost'],bits=32,signed=True),dict(op='set',path=own+['buy_available'],value=[0]*8)],nodes=availability_nodes)
        details=dict(id='shop.buy_details',auto_start=True,repeatable=True,journal_transitions=False,entry='selected',when={'all':[dict(path=own+['open'],value=True),dict(path=own+['page'],value='buy'),dict(path=own+['editing'],value=False),dict(path=own+['busy'],value=False),{'not':dict(path=own+['details_cursor'],value_path=own+['cursor'])}]},enter=[dict(op='copy',path=own+['details_cursor'],value_path=own+['cursor']),dict(op='set',path=own+['stored_count'],value=0),dict(op='set',path=own+['detail_item'],value=0)],nodes={'selected':dict(transitions=[dict(automatic=True,when=dict(path=own+['cursor'],value=index),effects=[dict(op='set',path=own+['detail_item'],value=row['item']),dict(op='copy',path=own+['stored_count'],value_path=['inventory'],index_path=own+['detail_item'],default=0)],end='complete') for index,row in enumerate(self.stock)]+[dict(automatic=True,end='complete')])})
        for transaction in (flow,sale):transaction['on_end'].append(dict(op='set',path=own+['details_cursor'],value=-1))
        sell_list_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['page'],value='sell'),dict(path=own+['close_requested'],value=False)]
        sell_list_nodes={
            'read':dict(transitions=[dict(automatic=True,when=dict(path=own+['index'],op='gte',value=self.capacity),effects=[dict(op='set',path=own+['page'],value='sell_items')],end='complete'),dict(automatic=True,effects=[dict(op='copy',path=own+['sell_entry','item'],value_path=['inventory_slots','0'],index_path=own+['index'],default=-1)],to='item')]),
            'item':dict(transitions=[dict(automatic=True,when=dict(path=own+['sell_entry','item'],op='lte',value=0),to='advance'),dict(automatic=True,effects=[dict(op='copy',path=own+['sell_entry','count'],value_path=['inventory'],index_path=own+['sell_entry','item'],default=0),dict(op='copy',path=own+['record'],value_path=own+['sale_records'],index_path=own+['sell_entry','item'],default={})],to='eligible')]),
            'eligible':dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['sell_entry','count'],op='gt',value=0),dict(path=own+['record','allowed'],value=True)]},effects=[dict(op='copy',path=own+['sell_entry','slot'],value_path=own+['index']),dict(op='copy',path=own+['sell_entry','price'],value_path=own+['record','price']),dict(op='array_add',path=own+['sell_entries'],value_path=own+['sell_entry'],maximum_count=self.capacity),dict(op='add',path=own+['sell_count'],value=1)],to='advance'),dict(automatic=True,to='advance')]),
            'advance':dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=own+['index'],value=1)],to='read')]),
        }
        sell_list=dict(id='shop.sell_items',start_action='shop.sell_items',repeatable=True,journal_transitions=False,entry='read',enter=[dict(op='set',path=own+['busy'],value=True),dict(op='set',path=own+['index'],value=0),dict(op='set',path=own+['sell_entries'],value=[]),dict(op='set',path=own+['sell_count'],value=0),dict(op='set',path=own+['sell_entry'],value=dict(slot=-1,item=0,count=0,price=0)),dict(op='set',path=own+['sell_basket'],value=[0]*self.capacity),dict(op='set',path=own+['sell_cost'],value=0),dict(op='set',path=own+['result'],value=''),dict(op='set',path=own+['cursor'],value=0),dict(op='set',path=own+['scroll'],value=0)],nodes=sell_list_nodes,on_end=[dict(op='set',path=own+['busy'],value=False)])
        sell_input_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['page'],value='sell_items'),dict(path=own+['close_requested'],value=False),dict(scope='facts',path=['button'],op='in',value=list(range(6)))]
        sell_input_nodes={
            'input':dict(transitions=[
                dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=1),dict(path=own+['cursor'],op='lt',value=7)]},effects=[dict(op='add',path=own+['cursor'],value=1)],end='complete'),
                dict(automatic=True,when=dict(scope='facts',path=['button'],value=1),effects=[dict(op='copy',path=own+['next_row'],value_path=own+['scroll'],offset=8)],to='scroll_down'),
                dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=3),dict(path=own+['cursor'],op='gt',value=0)]},effects=[dict(op='add',path=own+['cursor'],value=-1)],end='complete'),
                dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=3),dict(path=own+['scroll'],op='gt',value=0)]},effects=[dict(op='add',path=own+['scroll'],value=-1)],end='complete'),
                dict(automatic=True,when=dict(scope='facts',path=['button'],op='in',value=[0,2]),effects=[dict(op='copy',path=own+['selected_row'],value_path=own+['scroll']),dict(op='math',path=own+['selected_row'],operator='add',value_path=own+['cursor'],bits=32,signed=False),dict(op='copy',path=own+['sell_selected'],value_path=own+['sell_entries'],index_path=own+['selected_row'],default={})],to='selected'),
                *[dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=button),dict(path=own+['sell_cost'],op='gt',value=0)]},effects=[dict(op='set',path=own+['page'],value=page),dict(op='set',path=own+['confirmation'],value=False)],end='complete') for button,page in ((4,'sell_confirm'),(5,'sell_cancel'))],
                dict(automatic=True,when=dict(scope='facts',path=['button'],value=5),effects=[dict(op='set',path=own+['page'],value='sell')],end='complete'),dict(automatic=True,end='complete')]),
            'scroll_down':dict(transitions=[dict(automatic=True,when=dict(path=own+['next_row'],op='lt',value_path=own+['sell_count']),effects=[dict(op='add',path=own+['scroll'],value=1)],end='complete'),dict(automatic=True,end='complete')]),
            'selected':dict(transitions=[dict(automatic=True,when=dict(path=own+['sell_selected','slot'],op='exists',value=True),effects=[dict(op='copy',path=own+['pending'],value_path=own+['sell_basket'],index_path=own+['sell_selected','slot'],default=0)],to='quantity'),dict(automatic=True,end='complete')]),
            'quantity':dict(transitions=[dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=0),dict(path=own+['pending'],op='lt',value_path=own+['sell_selected','count'])]},effects=[dict(op='add',path=own+['pending'],value=1),dict(op='array_set',path=own+['sell_basket'],index_path=own+['sell_selected','slot'],value_path=own+['pending']),dict(op='math',path=own+['sell_cost'],operator='add',value_path=own+['sell_selected','price'],bits=32,signed=False)],end='complete'),dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=2),dict(path=own+['pending'],op='gt',value=0)]},effects=[dict(op='add',path=own+['pending'],value=-1),dict(op='array_set',path=own+['sell_basket'],index_path=own+['sell_selected','slot'],value_path=own+['pending']),dict(op='math',path=own+['sell_cost'],operator='sub',value_path=own+['sell_selected','price'],bits=32,signed=False)],end='complete'),dict(automatic=True,end='complete')]),
        }
        sell_input=dict(id='shop.sell_input',start_action='shop.sell_input',repeatable=True,journal_transitions=False,entry='input',nodes=sell_input_nodes,enter=[dict(op='set',path=own+['editing'],value=True)],on_end=[dict(op='set',path=own+['editing'],value=False),dict(op='set',path=own+['sell_view_dirty'],value=True)])
        sell_list['on_end'].append(dict(op='set',path=own+['sell_view_dirty'],value=True))
        sell_view=dict(id='shop.sell_view',auto_start=True,repeatable=True,journal_transitions=False,entry='read',when={'all':[dict(path=own+['open'],value=True),dict(path=own+['page'],value='sell_items'),dict(path=own+['busy'],value=False),dict(path=own+['editing'],value=False),dict(path=own+['sell_view_dirty'],value=True)]},enter=[dict(op='set',path=own+['busy'],value=True),dict(op='set',path=own+['sell_view'],value=[]),dict(op='set',path=own+['view_index'],value=0),dict(op='copy',path=own+['view_row'],value_path=own+['scroll'])],nodes={
            'read':dict(transitions=[dict(automatic=True,when={'any':[dict(path=own+['view_index'],op='gte',value=8),dict(path=own+['view_row'],op='gte',value_path=own+['sell_count'])]},end='complete'),dict(automatic=True,effects=[dict(op='copy',path=own+['view_entry'],value_path=own+['sell_entries'],index_path=own+['view_row'],default={})],to='quantity')]),
            'quantity':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['view_entry','pending'],value_path=own+['sell_basket'],index_path=own+['view_entry','slot'],default=0),dict(op='copy',path=own+['view_entry','remaining'],value_path=['inventory'],index_path=own+['view_entry','item'],default=0),dict(op='math',path=own+['view_entry','remaining'],operator='sub',value_path=own+['view_entry','pending'],bits=32,signed=False),dict(op='array_add',path=own+['sell_view'],value_path=own+['view_entry'],maximum_count=8),dict(op='add',path=own+['view_index'],value=1),dict(op='add',path=own+['view_row'],value=1)],to='read')]),
        },on_end=[dict(op='set',path=own+['busy'],value=False),dict(op='set',path=own+['sell_view_dirty'],value=False)])
        sell_decide_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['close_requested'],value=False),dict(path=own+['page'],op='in',value=['sell_confirm','sell_cancel']),dict(scope='facts',path=['confirm'],op='in',value=[True,False])]
        sell_checkout_enter=[]
        for effect in sale['enter']:
            effect=dict(effect)
            if effect.get('scope')=='facts' and effect.get('value_path')==['quantities']:effect.pop('scope');effect['value_path']=own+['sell_basket']
            sell_checkout_enter.append(effect)
        sell_decision_nodes={**sale_nodes,'answer':dict(transitions=[dict(automatic=True,when=dict(scope='facts',path=['confirm'],value=False),effects=[dict(op='set',path=own+['page'],value='sell_items')],end='complete'),dict(automatic=True,when=dict(path=own+['page'],value='sell_cancel'),effects=[dict(op='set',path=own+['page'],value='sell'),dict(op='set',path=own+['sell_basket'],value=[0]*self.capacity),dict(op='set',path=own+['sell_cost'],value=0)],end='complete'),dict(automatic=True,effects=sell_checkout_enter,to='read')])}
        for status in ('ok','unavailable','unsellable'):
            sell_decision_nodes[status]=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['result'],value=status),dict(op='set',path=own+['page'],value='sell' if status=='ok' else 'sell_items')],end='complete')])
        sell_decide=dict(id='shop.sell_decide',start_action='shop.sell_decide',repeatable=True,journal_transitions=False,entry='answer',nodes=sell_decision_nodes,on_end=sale['on_end'])
        category_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['page'],value='sell'),dict(path=own+['close_requested'],value=False),dict(scope='facts',path=['button'],op='in',value=[1,3,4,5])]
        category_edges=[]
        for button,delta,limit,wrapped in ((1,-1,0,3),(3,1,3,0)):
            category_edges += [dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=button),dict(path=own+['sell_category'],value=limit)]},effects=[dict(op='set',path=own+['sell_category'],value=wrapped)],end='complete'),dict(automatic=True,when=dict(scope='facts',path=['button'],value=button),effects=[dict(op='add',path=own+['sell_category'],value=delta)],end='complete')]
        category_edges.append(dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=4),dict(path=own+['sell_category'],value=3)]},effects=sell_list['enter'],to='read'))
        for selection,page in ((0,'sell_equipped'),(1,'sell_accessories'),(2,'sell_weapons')):
            category_edges.append(dict(automatic=True,when={'all':[dict(scope='facts',path=['button'],value=4),dict(path=own+['sell_category'],value=selection)]},effects=[dict(op='set',path=own+['page'],value=page)],end='complete'))
        category_edges.append(dict(automatic=True,effects=[dict(op='set',path=own+['page'],value='main')],end='complete'))
        category=dict(id='shop.sell_category_input',start_action='shop.sell_category_input',repeatable=True,journal_transitions=False,entry='input',nodes={**sell_list_nodes,'input':dict(transitions=category_edges)},on_end=sell_list['on_end'])
        sell_list['enter'].append(dict(op='set',path=own+['active_sale_bank'],value=0))
        equipment_catalog=[];equipment_actions={};equipment_world={}
        for bank,capacity,kind in ((1,100,'weapons'),(2,200,'accessories')):
            record_path=own+[f'sale_records_{bank}'];equipment_world[f'sale_records_{bank}']=self.equipment_sale_records[bank]
            bank_sale=deepcopy(sale);bank_sale['id']=bank_sale['start_action']='shop.sale_'+kind
            bank_sale['enter'][-1]['value_path']=['inventory_slots',str(bank)]
            bank_sale['nodes']['read']['transitions'][0]['when']['value']=capacity
            bank_sale['nodes']['item']['transitions'][1]['effects'][0]['value_path']=record_path
            bank_sale['nodes']['commit']['transitions'][0]['effects'][1]['path']=['inventory_slots',str(bank)]
            bank_conditions=deepcopy(sale_conditions[:3])+[dict(scope='facts',path=['quantities',str(capacity)],op='exists',value=False)]
            bank_conditions += [dict(scope='facts',path=['quantities',str(index)],op='in',value=list(range(100))) for index in range(capacity)]
            bank_conditions.append({'any':[dict(scope='facts',path=['quantities',str(index)],op='gt',value=0) for index in range(capacity)]})
            equipment_actions[bank_sale['id']]=dict(when={'all':bank_conditions});equipment_catalog.append(bank_sale)
            bank_list=deepcopy(sell_list);bank_list['id']=bank_list['start_action']='shop.sell_'+kind
            for effect in bank_list['enter']:
                if effect['path']==own+['sell_basket']:effect['value']=[0]*capacity
                elif effect['path']==own+['active_sale_bank']:effect['value']=bank
            bank_list['nodes']['read']['transitions'][0]['when']['value']=capacity
            bank_list['nodes']['read']['transitions'][1]['effects'][0]['value_path']=['inventory_slots',str(bank)]
            bank_list['nodes']['item']['transitions'][1]['effects'][1]['value_path']=record_path
            bank_list['nodes']['eligible']['transitions'][0]['effects'][2]['maximum_count']=capacity
            equipment_actions[bank_list['id']]=dict(when={'all':deepcopy(sell_list_conditions)});equipment_catalog.append(bank_list)
            entry=category_edges[7 if bank==1 else 6];entry.pop('end');entry.update(effects=bank_list['enter'],to=kind+'.read')
            for name,node in bank_list['nodes'].items():
                node=deepcopy(node)
                for edge in node['transitions']:
                    if 'to' in edge:edge['to']=kind+'.'+edge['to']
                category['nodes'][kind+'.'+name]=node
            bank_checkout=[]
            for effect in bank_sale['enter']:
                effect=deepcopy(effect)
                if effect.get('scope')=='facts' and effect.get('value_path')==['quantities']:effect.pop('scope');effect['value_path']=own+['sell_basket']
                bank_checkout.append(effect)
            sell_decision_nodes['answer']['transitions'].insert(-1,dict(automatic=True,when=dict(path=own+['active_sale_bank'],value=bank),effects=bank_checkout,to=kind+'.read'))
            for name,node in bank_sale['nodes'].items():
                node=deepcopy(sell_decision_nodes[name] if name in ('ok','unavailable','unsellable') else node)
                for edge in node['transitions']:
                    if 'to' in edge:edge['to']=kind+'.'+edge['to']
                sell_decision_nodes[kind+'.'+name]=node
        # Equipped sales use the source's compact accessory list, but clear
        # the first matching physical slot. Duplicate IDs remain distinct rows.
        equipped_conditions=deepcopy(sale_conditions[:3])+[
            dict(scope='facts',path=['owner'],op='in',value=list(range(11))),
            dict(scope='facts',path=['quantities','8'],op='exists',value=False),
            {'any':[dict(scope='facts',path=['quantities',str(index)],value=1) for index in range(8)]}]
        equipped_conditions += [dict(scope='facts',path=['quantities',str(index)],op='in',value=[0,1]) for index in range(8)]
        equipped_nodes={'owner':dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['equipped_owner'],value=character),dict(path=['available_party'],op='contains',value=character)]},effects=[dict(op='copy',path=own+['equipped_original'],value_path=['actors',str(character)]),dict(op='copy',path=own+['equipped_draft'],value_path=['actors',str(character)])],to='slot.0') for character in range(11)]+[dict(automatic=True,to='unavailable')])}
        for character,edge in enumerate(equipped_nodes['owner']['transitions'][:-1]):
            edge['effects'] += [dict(op='copy',path=own+['equipped_mask'],value_path=['party_frame_mask']),dict(op='math',path=own+['equipped_mask'],operator='bit_and',value=1<<character,bits=16,signed=False)]
            edge['to']='eligible'
        equipped_nodes['eligible']=dict(transitions=[dict(automatic=True,when=dict(path=own+['equipped_mask'],op='gt',value=0),to='slot.0'),dict(automatic=True,to='unavailable')])
        for slot in range(3):
            following=f'slot.{slot+1}' if slot<2 else 'tail'
            equipped_nodes[f'slot.{slot}']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['equipped_item'],value_path=own+['equipped_original',f'accessory_{slot}'])],to=f'row.{slot}')])
            equipped_nodes[f'row.{slot}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['equipped_item'],value=0),to=following),dict(automatic=True,effects=[dict(op='copy',path=own+['quantity'],value_path=quantities,index_path=own+['equipped_index']),dict(op='add',path=own+['equipped_index'],value=1)],to=f'select.{slot}')])
            equipped_nodes[f'select.{slot}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['quantity'],value=0),to=following),dict(automatic=True,effects=[dict(op='copy',path=own+['item'],value_path=own+['equipped_item']),dict(op='math',path=own+['item'],operator='add',value=512,bits=32,signed=False),dict(op='copy',path=own+['record'],value_path=own+['sale_records_2'],index_path=own+['item'],default={})],to=f'clear.{slot}')])
            equipped_nodes[f'clear.{slot}']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['record','allowed'],value=True),dict(path=own+['equipped_draft',f'accessory_{physical}'],value_path=own+['equipped_item'])]},effects=[dict(op='set',path=own+['equipped_draft',f'accessory_{physical}'],value=0),dict(op='math',path=own+['sale_total'],operator='add',value_path=own+['record','price'],bits=32,signed=False)],to=following) for physical in range(3)]+[dict(automatic=True,to='unavailable')])
        equipped_nodes['tail']=dict(transitions=[dict(automatic=True,when=dict(path=own+['equipped_index'],op='gte',value=8),to='commit'),dict(automatic=True,effects=[dict(op='copy',path=own+['quantity'],value_path=quantities,index_path=own+['equipped_index']),dict(op='add',path=own+['equipped_index'],value=1)],to='tail.check')])
        equipped_nodes['tail.check']=dict(transitions=[dict(automatic=True,when=dict(path=own+['quantity'],value=0),to='tail'),dict(automatic=True,to='unavailable')])
        equipped_nodes['commit']=dict(transitions=[dict(automatic=True,when=dict(path=own+['equipped_owner'],value=character),effects=[dict(op='copy',path=['actors',str(character),f'accessory_{slot}'],value_path=own+['equipped_draft',f'accessory_{slot}']) for slot in range(3)]+[dict(op='math',path=['gold'],operator='add',value_path=own+['sale_total'],bits=32,signed=False)],to='cap') for character in range(11)])
        for status in ('cap','ok','unavailable'):equipped_nodes[status]=deepcopy(sale_nodes[status])
        equipped_sale=dict(id='shop.sale_equipped',start_action='shop.sale_equipped',repeatable=True,journal_transitions=False,entry='owner',enter=[dict(op='set',path=own+['busy'],value=True),dict(op='copy',path=own+['equipped_owner'],scope='facts',value_path=['owner']),dict(op='copy',path=quantities,scope='facts',value_path=['quantities']),dict(op='set',path=own+['equipped_index'],value=0),dict(op='set',path=own+['sale_total'],value=0)],nodes=equipped_nodes,on_end=[dict(op='set',path=own+['busy'],value=False),dict(op='set',path=own+['equipped_original'],value={}),dict(op='set',path=own+['equipped_draft'],value={})])
        equipment_catalog.append(equipped_sale);equipment_actions['shop.sale_equipped']=dict(when={'all':equipped_conditions})
        # Build a presentation list from the canonical roster and frame mask.
        # It is sorted by source character ID, independent of roster insertion.
        selector_enter=[dict(op='set',path=own+['busy'],value=True),dict(op='set',path=own+['equipped_members'],value=[]),dict(op='set',path=own+['equipped_count'],value=0),dict(op='set',path=own+['equipped_cursor'],value=0)]
        selector_nodes={}
        for character in range(11):
            following=f'member.{character+1}' if character<10 else 'ready'
            selector_nodes[f'member.{character}']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['equipped_mask'],value_path=['party_frame_mask']),dict(op='math',path=own+['equipped_mask'],operator='bit_and',value=1<<character,bits=16,signed=False)],to=f'member.{character}.eligible')])
            selector_nodes[f'member.{character}.eligible']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=['available_party'],op='contains',value=character),dict(path=own+['equipped_mask'],op='gt',value=0)]},effects=[dict(op='array_add',path=own+['equipped_members'],value=character,maximum_count=11),dict(op='add',path=own+['equipped_count'],value=1)],to=following),dict(automatic=True,to=following)])
        selector_nodes['ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['page'],value='sell_equipped')],end='complete')])
        category_edges[5].update(effects=selector_enter,to='member.0');category_edges[5].pop('end');category['nodes'].update(selector_nodes)
        list_enter=[dict(op='set',path=own+['busy'],value=True),dict(op='set',path=own+['equipped_mode'],value=True),dict(op='set',path=own+['active_sale_bank'],value=2),dict(op='set',path=own+['sell_entries'],value=[]),dict(op='set',path=own+['sell_count'],value=0),dict(op='set',path=own+['sell_basket'],value=[0]*8),dict(op='set',path=own+['sell_cost'],value=0),dict(op='set',path=own+['cursor'],value=0),dict(op='set',path=own+['scroll'],value=0),dict(op='copy',path=own+['equipped_owner'],value_path=own+['equipped_members'],index_path=own+['equipped_cursor'])]
        selector_input_nodes={
            'input':dict(transitions=[dict(automatic=True,when=dict(scope='facts',path=['button'],value=5),effects=[dict(op='set',path=own+['page'],value='sell')],end='complete'),dict(automatic=True,when=dict(path=own+['equipped_count'],value=0),end='complete'),dict(automatic=True,when=dict(scope='facts',path=['button'],value=4),effects=list_enter,to='actor')]+[dict(automatic=True,when=dict(scope='facts',path=['button'],value=button),effects=[dict(op='add',path=own+['equipped_cursor'],value=delta)],to='wrap') for button,delta in ((0,1),(2,-1))]+[dict(automatic=True,end='complete')]),
            'wrap':dict(transitions=[dict(automatic=True,when=dict(path=own+['equipped_cursor'],op='lt',value=0),effects=[dict(op='copy',path=own+['equipped_cursor'],value_path=own+['equipped_count']),dict(op='add',path=own+['equipped_cursor'],value=-1)],end='complete'),dict(automatic=True,when=dict(path=own+['equipped_cursor'],op='gte',value_path=own+['equipped_count']),effects=[dict(op='set',path=own+['equipped_cursor'],value=0)],end='complete'),dict(automatic=True,end='complete')]),
            'actor':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['equipped_original'],value_path=['actors'],index_path=own+['equipped_owner'])],to='list.0')]),
            'done':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['page'],value='sell_items')],end='complete')]),
        }
        for slot in range(3):
            following=f'list.{slot+1}' if slot<2 else 'done'
            selector_input_nodes[f'list.{slot}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['equipped_original',f'accessory_{slot}'],value=0),to=following),dict(automatic=True,effects=[dict(op='copy',path=own+['item'],value_path=own+['equipped_original',f'accessory_{slot}']),dict(op='math',path=own+['item'],operator='add',value=512,bits=32,signed=False),dict(op='copy',path=own+['record'],value_path=own+['sale_records_2'],index_path=own+['item']),dict(op='set',path=own+['sell_entry'],value=dict(slot=0,item=0,count=1,price=0)),dict(op='copy',path=own+['sell_entry','slot'],value_path=own+['sell_count']),dict(op='copy',path=own+['sell_entry','item'],value_path=own+['item']),dict(op='copy',path=own+['sell_entry','price'],value_path=own+['record','price']),dict(op='array_add',path=own+['sell_entries'],value_path=own+['sell_entry'],maximum_count=8),dict(op='add',path=own+['sell_count'],value=1)],to=following)])
        selector_input=dict(id='shop.equipped_input',start_action='shop.equipped_input',repeatable=True,journal_transitions=False,entry='input',nodes=selector_input_nodes,on_end=[dict(op='set',path=own+['busy'],value=False),dict(op='set',path=own+['sell_view_dirty'],value=True)])
        equipment_catalog.append(selector_input);equipment_actions['shop.equipped_input']=dict(when={'all':[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['page'],value='sell_equipped'),dict(path=own+['close_requested'],value=False),dict(scope='facts',path=['button'],op='in',value=list(range(6)))]})
        # Inventory-bank lists and equipped lists share input and presentation.
        # Only the quantity source differs: equipped rows each contain one item.
        for source in [sell_list]+[flow for flow in equipment_catalog if flow['id'] in ('shop.sell_weapons','shop.sell_accessories')]:source['enter'].append(dict(op='set',path=own+['equipped_mode'],value=False))
        quantity_effects=sell_view['nodes']['quantity']['transitions'][0]['effects']
        sell_view['nodes']['quantity']=dict(transitions=[dict(automatic=True,when=dict(path=own+['equipped_mode'],value=True),effects=[dict(op='copy',path=own+['view_entry','remaining'],value_path=own+['view_entry','count'])],to='quantity.equipped'),dict(automatic=True,effects=quantity_effects,to='read')])
        sell_view['nodes']['quantity.equipped']=dict(transitions=[dict(automatic=True,effects=[quantity_effects[0]]+quantity_effects[2:],to='read')])
        checkout_enter=deepcopy(equipped_sale['enter'])
        checkout_enter=[effect for effect in checkout_enter if effect['path']!=own+['equipped_owner']]
        for effect in checkout_enter:
            if effect.get('scope')=='facts':effect.pop('scope');effect['value_path']=own+['sell_basket']
        sell_decision_nodes['answer']['transitions'].insert(2,dict(automatic=True,when=dict(path=own+['equipped_mode'],value=True),effects=checkout_enter,to='equipped.owner'))
        for name,node in deepcopy(equipped_nodes).items():
            if name in ('ok','unavailable'):node=deepcopy(sell_decision_nodes[name])
            for edge in node['transitions']:
                if 'to' in edge:edge['to']='equipped.'+edge['to']
            sell_decision_nodes['equipped.'+name]=node
        sell_decide['on_end'] += [dict(op='set',path=own+['equipped_original'],value={}),dict(op='set',path=own+['equipped_draft'],value={})]
        confirmation_conditions=[dict(path=own+['open'],value=True),dict(path=own+['merchant'],value=self.merchant),dict(path=own+['busy'],value=False),dict(path=own+['close_requested'],value=False),dict(path=own+['page'],op='in',value=['buy_confirm','buy_cancel','sell_confirm','sell_cancel']),dict(scope='facts',path=['button'],op='in',value=list(range(6)))]
        confirmation_nodes={
            'input':dict(transitions=[dict(automatic=True,when=dict(scope='facts',path=['button'],value=button),effects=[dict(op='set',path=own+['confirmation'],value=value)],end='complete') for button,value in ((0,False),(2,True))]+[dict(automatic=True,when=dict(scope='facts',path=['button'],value=5),effects=[dict(op='set',path=own+['confirmation'],value=False)],to='decide'),dict(automatic=True,when=dict(scope='facts',path=['button'],value=4),to='decide'),dict(automatic=True,end='complete')]),
            'decide':dict(transitions=[dict(automatic=True,when=dict(path=own+['page'],op='in',value=pages),to=kind+'.answer') for kind,pages in (('buy',['buy_confirm','buy_cancel']),('sell',['sell_confirm','sell_cancel']))]),
        }
        for kind,source in (('buy',decision_nodes),('sell',sell_decision_nodes)):
            for name,node in deepcopy(source).items():
                for edge in node['transitions']:
                    if 'to' in edge:edge['to']=kind+'.'+edge['to']
                if name=='answer':node['transitions'][0]['when']={'any':[dict(scope='facts',path=['button'],value=5),dict(path=own+['confirmation'],value=False)]}
                confirmation_nodes[kind+'.'+name]=node
        confirmation=dict(id='shop.confirm_input',start_action='shop.confirm_input',repeatable=True,journal_transitions=False,entry='input',nodes=confirmation_nodes,on_end=flow['on_end']+[dict(op='set',path=own+['equipped_original'],value={}),dict(op='set',path=own+['equipped_draft'],value={})])
        money_changes=[dict(path=own+['money_owned'],op='ne',value_path=['gold']),dict(path=own+['money_page'],op='ne',value_path=own+['page'])]
        money_changes += [{'all':[dict(path=own+['page'],value=page),dict(path=own+['money_transaction'],op='ne',value_path=own+[amount])]} for page,amount in (('buy','basket_cost'),('sell_items','sell_cost'))]
        money_view=dict(id='shop.money_view',auto_start=True,repeatable=True,journal_transitions=False,entry='calculate',when={'all':[dict(path=own+['open'],value=True),dict(path=own+['page'],op='in',value=['buy','sell_items']),dict(path=own+['busy'],value=False),dict(path=own+['editing'],value=False),{'any':money_changes}]},nodes={'calculate':dict(transitions=[dict(automatic=True,when=dict(path=own+['page'],value=page),effects=[dict(op='copy',path=own+['money_owned'],value_path=['gold']),dict(op='copy',path=own+['money_transaction'],value_path=own+[amount]),dict(op='copy',path=own+['money_result'],value_path=['gold']),dict(op='math',path=own+['money_result'],operator=operator,value_path=own+[amount],bits=32,signed=False),dict(op='copy',path=own+['money_page'],value_path=own+['page'])],end='complete') for page,amount,operator in (('buy','basket_cost','sub'),('sell_items','sell_cost','add'))])})
        return dict(catalog=[flow,sale,main,buy,decide,availability,details,sell_list,sell_input,sell_decide,category,confirmation,sell_view,money_view]+equipment_catalog,configuration=dict(transition_budget=2048,journal_lifecycle=False),actions={'shop.confirm_input':dict(when={'all':confirmation_conditions}),'shop.purchase':dict(when={'all':conditions}),'shop.sale':dict(when={'all':sale_conditions}),'shop.main_input':dict(when={'all':main_conditions}),'shop.buy_input':dict(when={'all':buy_conditions}),'shop.buy_decide':dict(when={'all':decide_conditions}),'shop.sell_items':dict(when={'all':sell_list_conditions}),'shop.sell_input':dict(when={'all':sell_input_conditions}),'shop.sell_decide':dict(when={'all':sell_decide_conditions}),'shop.sell_category_input':dict(when={'all':category_conditions}),**equipment_actions},world=dict(shop=dict(open=False,merchant=self.merchant,busy=False,page='main',selection=2,confirmation=False,close_requested=False,sell_category=3,active_sale_bank=0,equipped_mode=False,money_owned=-1,money_transaction=-1,money_result=0,money_page='',cursor=0,scroll=0,sell_count=0,sell_view=[],sell_view_dirty=True,sell_entries=[],sell_entry={},sell_basket=[0]*self.capacity,sell_cost=0,basket=[0]*len(self.stock),basket_cost=0,editing=False,remaining_gold=0,details_cursor=-1,stored_count=0,buy_available=[0]*8,availability_gold=-1,availability_cost=-1,result='',cost=0,sale_total=0,quantities=[],draft_inventory={},draft_slots=[],stock=self.stock,sale_records=self.sale_records,capacity=self.capacity,**equipment_world)),source=dict(merchant=self.merchant,stock_directory=16,stock_file=1,stock_member=6,record_stride=92))
