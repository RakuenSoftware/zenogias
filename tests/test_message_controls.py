"""Message import contracts. Retail execution is qualified separately with the owned executable."""
import struct
import unittest
from asset_pipeline.text import messages


class MessageControlTests(unittest.TestCase):
    def test_original_symbol_glyphs_are_text_with_the_imported_font_identity(self):
        source=struct.pack('<IHBB',0,8,24,4)+bytes((32,111,112,127,3,33,0))
        message=messages(source)[0]
        self.assertEqual(message['text'],'A'+''.join(chr(0xe000+code) for code in (111,112,127))+'B')
        self.assertEqual(message['tokens'],[dict(type='confirm_pause',offset=4)])

    def test_confirm_pause_retains_the_same_text_segment(self):
        source = struct.pack('<IHBB', 0, 8, 12, 4) + bytes((32, 33, 3, 34, 0))
        message = messages(source)[0]
        self.assertEqual(message['text'], 'ABC')
        self.assertEqual(message['tokens'], [dict(type='confirm_pause', offset=2)])
        self.assertEqual(message['dimensions'], dict(width=12, height=4))

    def test_character_delay_and_saved_rate_are_preserved(self):
        source = struct.pack('<IHBB', 0, 8, 42, 1) + bytes((15,14,2,32,33,15,1,0,15,2,120,0))
        message = messages(source)[0]
        self.assertEqual(message['text'], 'AB')
        self.assertEqual(message['tokens'], [dict(type='character_delay',offset=0,value=2),dict(type='rate',offset=2,value=0),dict(type='auto_close',offset=2,ticks=61)])
        self.assertEqual(message['auto_close_ticks'], 61)

    def test_item_name_control_keeps_the_following_punctuation_and_controls(self):
        source=struct.pack('<IHBB',0,8,24,4)+bytes((32,15,4,20,15,0,8,33,0))
        message=messages(source)[0]
        self.assertEqual(message['text'],'A.B')
        self.assertEqual(message['tokens'],[dict(type='item_name',offset=1),dict(type='pause',offset=2,ticks=4)])

    def test_number_controls_name_their_window_register_and_glyph_row(self):
        from asset_pipeline.text import format_number
        source=struct.pack('<IHBB',0,8,24,4)+bytes((32,15,10,1,15,12,0,15,9,3,0))
        tokens=messages(source)[0]['tokens']
        self.assertEqual([(t['type'],t['offset'],t['register'],'minus' in t) for t in tokens],[('number',1,1,False),('number',1,0,True),('number',1,3,False)])
        self.assertEqual(tokens[0]['digits'],'0123456789')
        self.assertEqual([format_number(tokens[0],150),format_number(tokens[0],-1),format_number(tokens[1],7),format_number(tokens[1],-7)],['150','4294967295','+7','-7'])
        with self.assertRaises(ValueError):messages(struct.pack('<IHBB',0,8,24,4)+bytes((15,10,4,0)))

    def test_source_pause_and_close_counters_are_normalized(self):
        for value in range(256):
            source = struct.pack('<IHBB', 0, 8, 12, 4) + bytes((15,0,value,32,15,2,value,0))
            message = messages(source)[0]
            self.assertEqual(message['tokens'][0],dict(type='pause',offset=0,ticks=value//2))
            self.assertEqual(message['tokens'][1],dict(type='auto_close',offset=1,ticks=(value+2)//2))
            self.assertEqual(message['auto_close_ticks'],(value+2)//2)
