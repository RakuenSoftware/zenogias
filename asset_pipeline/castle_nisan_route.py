"""Fatima Castle (route segment S04) and the escape to Nisan (S05): installed fields and their parties.

A field program resolves the player selector (actor 0xff) and party-slot selectors (0xfd-0xff) when it is
compiled, so each field is compiled with the party that enters it on this route. The parties follow the
fields' own party instructions:
* castle (132-159): field 149 sets progress 66 and removes Citan and Fei (fe 19 02, fe 19 00), so Bart
  explores alone; 152 removes Fei again in its initializer, 154 adds Margie (identity 11) as a field guest.
* Gebler quarters (162-171): 168 removes Fei, Bart and Margie and adds Fei back (Fei alone after his
  capture); 164 and 165 are the same Fei rooms.
* Yggdrasil cabin 285 adds Fei and Bart and removes everyone else but Fei; Nisan (85-100): 93 and 94 add
  Bart to Fei's party.
134 (Bart's later confrontation, progress 93) and 147 (assault planning) live in this id block but belong
to segment S06 and are not installed here.
"""
CASTLE=(132,133,135,136,137,138,139,140,141,142,143,144,145,146,150,152,153,155,156,157,158,159)
GEBLER_QUARTERS=(162,164,165,166,167,168,169,170,171)
NISAN=(85,86,87,88,89,90,91,92,93,94,95,96,97,98,99,100)
FIELD_PARTIES=(*((field,(3,)) for field in CASTLE),(154,(3,11)),*((field,(0,)) for field in GEBLER_QUARTERS),(285,(0,)),*((field,(0,3)) for field in NISAN))
FIELDS=tuple(field for field,_ in FIELD_PARTIES)
# Castle guard battles by launching field (the castle formation table is shared, the install key is per field):
# 140, 142, 152, 158 and 159 play formation 5, 142 formation 8, 135 formation 6, 133 formations 11 and 12.
# Ramsus and Miang (152: 13, 15) and the Id scene (152: 14) are not installed: their event scripts run beyond
# the halt prelude and 14 has no declared party.
BATTLES=((140,5),(142,5),(142,8),(152,5),(158,5),(159,5),(135,6),(133,11),(133,12))
