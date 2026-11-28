// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>
/// The Battling disc decoder (BattlingProgram, BattlingGearFile, BattlingContent, BattlingPictures) against the
/// retail program reading the same tables in tests/validate_battling_tables.py: the fighter setup 80084c88 for every
/// Gear and player (class bits, rule record, hidden-part list, hit-flash colour, the combo class counts and the HUD
/// image uploads), the terrain load, the arena colour routine 80082a70, the launch setup's colour selection, the glyph
/// lookup 8007e8ac and the font and gauge-frame CLUTs as the text and HUD inits upload them.
/// </summary>
public static class BattlingTableContracts
{
    public static void Run(string file, string discRoot)
    {
        using var discs=XenoDiscSet.Open(discRoot);
        var program=new BattlingProgram(discs.Disc(1));
        var content=new BattlingContent(program); var pictures=new BattlingPictures(program); var terrain=program.Terrain();
        using var document=JsonDocument.Parse(File.ReadAllBytes(file)); var root=document.RootElement;
        if (root.GetProperty("schema").GetInt32()!=1) throw new Exception("Unsupported Battling table cases.");
        int checkedValues=0;
        void Same(long expected, long actual, string what) { checkedValues++; if (expected!=actual) throw new Exception($"Battling table mismatch: {what}: retail {expected}, decoder {actual}."); }

        int cell=0;
        foreach (var word in root.GetProperty("terrain").EnumerateArray()) { Same(word.GetUInt32(),terrain.Cell(cell),$"terrain cell {cell}"); cell++; }
        if (cell!=BattlingTerrain.CellCount) throw new Exception("The table cases lack terrain cells.");

        var extra=program.ExtraHiddenPart(); int setups=0, uploads=0;
        foreach (var setup in root.GetProperty("gears").EnumerateArray())
        {
            int gear=setup.GetProperty("gear").GetInt32(), player=setup.GetProperty("player").GetInt32(); var data=content.Gears[gear]; string at=$"Gear {gear} player {player}";
            Same(setup.GetProperty("class_bits").GetInt32(),data.Rules.ClassBits,at+" class bits");
            Same(setup.GetProperty("rule_record").GetInt32(),gear,at+" rule record");
            var hidden=setup.GetProperty("hidden").EnumerateArray().Select(static value => value.GetByte()).ToList();
            // 80074a78 adds the program's extra part after the list at every reset; the setup keeps the list as stored.
            if (gear==extra.Gear) hidden.Add((byte)extra.Bone);
            Same(hidden.Count,data.HiddenParts.Length,at+" hidden parts");
            for (int index=0;index<hidden.Count;index++) Same(hidden[index],data.HiddenParts[index],at+" hidden part "+index);
            var flash=setup.GetProperty("flash");
            for (int channel=0;channel<3;channel++) Same(flash[channel].GetInt32(),data.FlashColour[channel],at+" flash");
            // 80084e48..80084ea4: of the moves 1..14 with damage, +0x911 counts those whose combo class byte is set, +0x912 the others.
            int classed=0, other=0;
            for (int move=0;move<14;move++) if (data.Rules.MoveDamage[move+1]!=0) { if (data.Rules.Combos[move].Class!=0) classed++; else other++; }
            var counted=setup.GetProperty("counted"); Same(counted[0].GetInt32(),classed,at+" +0x911"); Same(counted[1].GetInt32(),other,at+" +0x912");
            var (clut,icon,plate)=new BattlingGearFile(gear,program.GearFile(gear)).HudImages();
            var images=setup.GetProperty("uploads").EnumerateArray().ToArray();
            if (images.Length!=3) throw new Exception(at+": the setup uploads three HUD images.");
            ushort[] Words(JsonElement upload)=>upload.GetProperty("words").EnumerateArray().Select(static value => value.GetUInt16()).ToArray();
            var clutWords=Words(images[0]); Same(clutWords.Length,256,at+" CLUT size");
            for (int index=0;index<256;index++) Same(clutWords[index],clut[index],at+" CLUT word "+index);
            var iconWords=Words(images[1]); Same(iconWords.Length,11*22,at+" icon size");
            // Player 1's rows are stored reversed (80084f10..80084f60); player 2's as the file holds them.
            for (int row=0;row<22;row++) for (int column=0;column<22;column++)
            {
                int expected=iconWords[row*11+column/2]>>(column%2*8)&0xff;
                Same(expected,icon[row*22+(player==0?21-column:column)],$"{at} icon ({column},{row})");
            }
            var plateWords=Words(images[2]); Same(plateWords.Length,16*8,at+" plate size");
            for (int row=0;row<8;row++) for (int column=0;column<64;column++) Same(plateWords[row*16+column/4]>>(column%4*4)&15,plate[row*64+column],$"{at} plate ({column},{row})");
            setups++; uploads+=images.Length;
        }

        var colours=program.ArenaColours();
        foreach (var palette in root.GetProperty("palettes").EnumerateArray())
        {
            var c=colours[palette.GetProperty("index").GetInt32()]; var top=palette.GetProperty("top"); var bottom=palette.GetProperty("bottom"); var tint=palette.GetProperty("terrain"); var far=palette.GetProperty("far");
            Same(top[0].GetInt32(),c.TopRed,"sky top red"); Same(top[1].GetInt32(),c.TopGreen,"sky top green"); Same(top[2].GetInt32(),c.TopBlue,"sky top blue");
            Same(bottom[0].GetInt32(),c.BottomRed,"sky bottom red"); Same(bottom[1].GetInt32(),c.BottomGreen,"sky bottom green"); Same(bottom[2].GetInt32(),c.BottomBlue,"sky bottom blue");
            Same(far[0].GetInt32(),c.BottomRed,"far red"); Same(far[1].GetInt32(),c.BottomGreen,"far green"); Same(far[2].GetInt32(),c.BottomBlue,"far blue");
            Same(tint[0].GetInt32(),c.TerrainRed,"terrain red"); Same(tint[1].GetInt32(),c.TerrainGreen,"terrain green"); Same(tint[2].GetInt32(),c.TerrainBlue,"terrain blue");
        }
        var (paletteRule,paletteGear,paletteIndex)=program.ArenaColourByOpponent(); int launches=0;
        foreach (var launch in root.GetProperty("launches").EnumerateArray())
        {
            int rule=launch.GetProperty("rule").GetInt32(), gear=launch.GetProperty("gear").GetInt32();
            Same(launch.GetProperty("index").GetInt32(),rule==paletteRule && gear==paletteGear?paletteIndex:0,$"arena colour of rule {rule} opponent {gear}");
            launches++;
        }
        var lookup=program.GlyphLookup(); var glyphs=program.Glyphs(); int found=0;
        foreach (var glyph in root.GetProperty("glyphs").EnumerateArray())
        {
            int code=glyph.GetProperty("code").GetInt32(), index=glyph.GetProperty("glyph").GetInt32();
            Same(index,lookup.TryGetValue((char)code,out int decoded)?decoded:-1,$"glyph of {code:#x}");
            if (index<0) continue;
            var entry=glyph.GetProperty("entry"); var g=glyphs[index]; found++;
            Same(entry[0].GetInt32(),g.U,"glyph u"); Same(entry[1].GetInt32(),g.V,"glyph v"); Same(entry[2].GetInt32(),g.Width,"glyph width"); Same(entry[3].GetInt32(),g.Height,"glyph height");
        }
        foreach (var clut in root.GetProperty("cluts").EnumerateArray())
        {
            int x=clut.GetProperty("x").GetInt32(), y=clut.GetProperty("y").GetInt32(), width=clut.GetProperty("width").GetInt32(); int index=0;
            foreach (var word in clut.GetProperty("words").EnumerateArray()) { Same(word.GetUInt16(),pictures.Vram[x+index,y],$"TIM {clut.GetProperty("tim").GetInt32()} CLUT word {index}"); index++; }
            Same(index,width,"CLUT width");
        }
        // The display names the result table hands the text printer (80072a54..80072a74).
        int names=0;
        foreach (var name in root.GetProperty("names").EnumerateArray()) { var gear=name.GetProperty("gear").GetInt32(); string expected=name.GetProperty("name").GetString()!; if (expected!=content.Gears[gear].Name) throw new Exception($"Battling table mismatch: Gear {gear} name: retail {expected}, decoder {content.Gears[gear].Name}."); checkedValues++; names++; }
        if (names!=BattlingProgram.GearCount) throw new Exception("The table cases lack Gear names.");
        // The horizon: the sky quad's bottom vertices (80081ecc) and the fight's clear fill (80081e00) start on it.
        var horizonCase=root.GetProperty("horizon"); int horizon=program.Horizon(), screen=horizonCase.GetProperty("height").GetInt32();
        foreach (var corner in horizonCase.GetProperty("quad").EnumerateArray().Skip(2)) Same(corner[1].GetInt32(),horizon,"sky quad bottom line");
        foreach (var fill in horizonCase.GetProperty("fills").EnumerateArray()) { Same(fill[1].GetInt32(),horizon,"clear fill top line"); Same(fill[3].GetInt32(),screen-horizon,"clear fill height"); }
        // The terrain corners: per cell (rows z, columns x in 0..126) the two triangles (0, 3, 1) and (0, 2, 3) as 80072d18 writes them.
        var cornerTable=program.CornerTable(); int triangle=0;
        foreach (var drawn in root.GetProperty("corners").EnumerateArray())
        {
            int cellIndex=triangle/2, z=cellIndex/(BattlingTerrain.Side-1), x=cellIndex%(BattlingTerrain.Side-1);
            uint word=terrain.Cell(z*BattlingTerrain.Side+x);
            ReadOnlySpan<int> order=triangle%2==0?[0,3,1]:[0,2,3];
            for (int vertex=0;vertex<3;vertex++)
            {
                var (u,v)=BattlingPictures.CornerTexel(word,order[vertex],cornerTable);
                Same(drawn[vertex*2].GetInt32(),u,$"terrain cell ({x},{z}) triangle {triangle%2} corner {order[vertex]} u");
                Same(drawn[vertex*2+1].GetInt32(),v,$"terrain cell ({x},{z}) triangle {triangle%2} corner {order[vertex]} v");
            }
            triangle++;
        }
        if (triangle!=2*(BattlingTerrain.Side-1)*(BattlingTerrain.Side-1)) throw new Exception("The table cases lack terrain triangles.");
        Console.WriteLine($"XENO_BATTLING_TABLES_PASS names={names} horizon={horizon} corner_triangles={triangle}  terrain_cells={cell} setups={setups} hud_uploads={uploads} palettes={colours.Length} launches={launches} glyphs={found} cluts={root.GetProperty("cluts").GetArrayLength()} values={checkedValues}");
    }
}
