using System;
using System.Collections.Generic;
using Xeno.Disc;
using Xeno.Field;
using Xeno.Menu;

namespace Xeno.Battling;

/// <summary>
/// The Battling program's 2-D layer: the GPU packets its routines link into the frame block's order-table entry
/// (80092938, one entry: the GPU draws the last linked first) and the VRAM loads they make, on the program's VRAM
/// (<see cref="BattlingPictures.Vram"/>). Godot-free; the view shows <see cref="Frame"/> through the menu presenter.
/// <list type="bullet">
/// <item>the menu's backdrop, a fire (8008df50 / 8008e120 / 8008e0c8) of 112 x 48 cells uploaded each frame as an 8-bit
/// picture at (0x140, 0x100) and stretched over the screen (8008e3cc);</item>
/// <item>the printer's glyphs (8007e964, the glyph table 80091230 in the font TIM 14) as POLY_FT4;</item>
/// <item>the two help lines (80080f04, 80081100, 800811ac): one 4-bit strip at (0x140, 0x30), plane 0 for line 1 and 1
/// for line 2, drawn through the text CLUTs;</item>
/// <item>the current menu record's box (800812bc's TILE, subtracted) when the backdrop byte 80092758 is set;</item>
/// <item>the kernel text windows' lines (80034888) and the tutorial pointer (80071724).</item>
/// </list>
/// </summary>
public sealed partial class BattlingOverlay : IFieldWindowSink
{
    public readonly BattlingProgram Program;
    public readonly PsxVram Vram;
    /// <summary>The frame's links (order-table entry, packet) in link order; entry -1 is the frame block's own entry 80092938,
    /// others index the scene's table ([scene + 4 + buffer * 4]), which 80089058 links into 80092938 last.</summary>
    public readonly List<(int Entry, MenuPacket Packet)> Links=new();
    /// <summary>The frame's VRAM loads in order.</summary>
    public readonly List<(int X, int Y, int Width, int Height, ushort[] Words)> Uploads=new();
    /// <summary>The entry the next links go to (-1: 80092938).</summary>
    public int Entry=-1;

    /// <summary>AddPrim into the current entry.</summary>
    public void Link(MenuPacket packet) => Links.Add((Entry,packet));
    /// <summary>LoadImage 80044894: the words into the program's VRAM (and the frame's load list).</summary>
    public void Upload(int x, int y, int width, int height, ReadOnlySpan<ushort> words) => Upload(x,y,width,height,words[..(width*height)].ToArray());

    /// <summary>The GPU's order: 80092938's own links made after the splice (8008ae1c), the scene table (its entries from the
    /// highest down, ClearOTagR), then 80092938's links made before the splice; within an entry the last linked first
    /// (AddPrim).</summary>
    public IEnumerable<MenuPacket> Drawn()
    {
        int splice=SpliceIndex;
        for (int index=Links.Count-1;index>=splice;index--) if (Links[index].Entry<0) yield return Links[index].Packet;
        foreach (var packet in Scene()) yield return packet;
        for (int index=splice-1;index>=0;index--) if (Links[index].Entry<0) yield return Links[index].Packet;
    }

    /// <summary>The scene table's 2-D packets (the menu loop's fire and menu), its entries from the highest down.</summary>
    public IEnumerable<MenuPacket> Scene()
    {
        var entries=new SortedSet<int>(Comparer<int>.Create((a,b)=>b.CompareTo(a)));
        foreach (var (entry,_) in Links) if (entry>=0) entries.Add(entry);
        foreach (int entry in entries)
            for (int index=Links.Count-1;index>=0;index--) if (Links[index].Entry==entry) yield return Links[index].Packet;
    }

    /// <summary>80092938's own links made before the splice, in the GPU's order (drawn after the scene).</summary>
    public IEnumerable<MenuPacket> AfterScene()
    {
        for (int index=SpliceIndex-1;index>=0;index--) if (Links[index].Entry<0) yield return Links[index].Packet;
    }

    /// <summary>80092938's own links made after the splice, in the GPU's order (drawn before the scene).</summary>
    public IEnumerable<MenuPacket> BeforeScene()
    {
        for (int index=Links.Count-1;index>=SpliceIndex;index--) if (Links[index].Entry<0) yield return Links[index].Packet;
    }
    readonly BattlingGlyph[] _glyphs;
    readonly Dictionary<char,int> _lookup;
    readonly int _fontClut, _fontPage;

    public BattlingOverlay(BattlingProgram program, PsxVram vram, byte[] executable)
    {
        Program=program??throw new ArgumentNullException(nameof(program));
        Vram=vram??throw new ArgumentNullException(nameof(vram));
        _glyphs=program.Glyphs(); _lookup=program.GlyphLookup();
        var font=program.CommonTextures()[BattlingPictures.FontTim];
        var clut=font.Clut??throw new System.IO.InvalidDataException("The Battling font has no CLUT.");
        // 8007e634: [800926e0] = GetClut of the font TIM's CLUT, [800926e4] = GetTPage(0, 1, its pixels).
        _fontClut=MenuPacket.Clut(clut.X,clut.Y); _fontPage=MenuPacket.Page(0,1,font.Pixels.X,font.Pixels.Y);
        // 800853ec: 80033698(0x140, 0xff), the text colours the strips' CLUTs name.
        var palette=new PsxVram();
        FieldWindowPackets.UploadTextPalette(palette,executable,BattlingScript.TextPaletteX,BattlingScript.TextPaletteY);
        var colours=palette.Read(BattlingScript.TextPaletteX,BattlingScript.TextPaletteY,32,1);
        Upload(BattlingScript.TextPaletteX,BattlingScript.TextPaletteY,32,1,colours);
        // 80071794 (the program start, TIM 23 of the common textures): u = (x & 0x3f) * 4, v = y of its pixels, the CLUT, and
        // the draw mode 800929e4 / 800929ec = SetDrawMode(0, 0, GetTPage(0, 1, x, y)).
        var pointer=program.CommonTextures()[BattlingPictures.PointerTim];
        var pointerClut=pointer.Clut??throw new System.IO.InvalidDataException("The Battling pointer has no CLUT.");
        _pointerTexel=(uint)((pointer.Pixels.X&0x3f)*4|(pointer.Pixels.Y&0xff)<<8|MenuPacket.Clut(pointerClut.X,pointerClut.Y)<<16);
        _pointerPage=MenuPacket.Page(0,1,pointer.Pixels.X,pointer.Pixels.Y);
    }

    readonly uint _pointerTexel; readonly int _pointerPage;

    /// <summary>80071724(ot): the tutorial pointer at the message window's point (800925e0, 800925e4): the frame block's
    /// sprite +0x74 (80088cbc: tag length 3, code 0x7d, a raw 16 x 16 sprite whose colour bytes nothing writes), then its
    /// draw mode 800929e4 + buffer * 8.</summary>
    public void Pointer(int x, int y)
    {
        Link(new([0x7d000000u,(uint)(x&0xffff)|(uint)y<<16,_pointerTexel]));
        Link(SetDrawMode(_pointerPage));
    }

    /// <summary>The frame buffer index 800928a0 (toggled by each swap, 80088f24); retail keeps two copies of each packet.</summary>
    public int Buffer;

    public void BeginFrame() { Links.Clear(); Uploads.Clear(); Entry=-1; _splice=-1; }

    void Upload(int x, int y, int width, int height, ushort[] words)
    {
        Uploads.Add((x,y,width,height,words[..(width*height)]));
        Vram.Write(x,y,width,height,words.AsSpan(0,width*height));
    }

    // ---- the printer 8007e964 -----------------------------------------------------------------------------------

    /// <summary>8007e964's POLY_FT4 for one glyph: colour 800926f0..f8, corners (x, y), (x + ((w | 3) * scale &gt;&gt; 8), y),
    /// (x, y + h), (x + .., y + h); texels (u, v), (u + (w | 3), v), (u, v + h + 1), (u + (w | 3), v + h + 1); CLUT 800926e0,
    /// page 800926e4.</summary>
    public MenuPacket Glyph(in BattlingMenuGlyph glyph)
    {
        if (!_lookup.TryGetValue(glyph.Code,out int index)) throw new ArgumentException($"Character {glyph.Code} has no Battling glyph.");
        var g=_glyphs[index]; int across=g.Width|3, x1=glyph.X+(across*glyph.Scale>>8);
        return MenuPacket.TexturedQuad([(glyph.X,glyph.Y),(x1,glyph.Y),(glyph.X,glyph.Y+g.Height),(x1,glyph.Y+g.Height)],
            [(g.U,g.V),(g.U+across,g.V),(g.U,g.V+g.Height+1),(g.U+across,g.V+g.Height+1)],_fontClut,_fontPage,glyph.Red|glyph.Green<<8|glyph.Blue<<16,false,false);
    }

    /// <summary>80080d20's first loop: every glyph the printer put down this frame, in print order (cap 0x65).</summary>
    public void Glyphs(IReadOnlyList<BattlingMenuGlyph> glyphs)
    {
        int count=Math.Min(glyphs.Count,0x65);
        for (int index=0;index<count;index++) Link(Glyph(glyphs[index]));
    }

    // ---- the help lines 80080f04 / 80081100 / 800811ac ------------------------------------------------------------

    /// <summary>80080f04: one 0x6b4-byte raster (rows of 0x42 words, 13 rows) for both lines.</summary>
    readonly ushort[] _helpRaster=new ushort[0x42*14];
    readonly int[] _helpWidth=new int[2], _helpX=new int[2];
    public const int HelpVramX=0x140, HelpVramY=0x30, HelpWords=0x42;
    static readonly int[] HelpY=[0xb4,0xc3];

    /// <summary>80080d20(ot): the printer's glyphs, the help lines, and, when the backdrop byte 80092758 is set with a current
    /// record or the continue flag 800912f0 is set, the current record's box. The captured backdrop's MoveImage of
    /// (0x140, 0x100, 0x140, 0xda) onto the draw buffer that follows is not drawn: the port has no captured frame.</summary>
    public void MenuDraw(BattlingMenu menu)
    {
        Glyphs(menu.Glyphs);
        HelpLines(menu.FirstHelp,menu.SecondHelp);
        if ((menu.Current>=0 && menu.Backdrop!=0) || menu.Continued!=0)
            if (menu.Current>=0) Box(menu.Menus[menu.Current]);
    }

    /// <summary>80084a64, the program's own menu loop's draw: the fire (8008e3cc(0xc0, 0)) into scene entry 2, the menu
    /// (80080d20) into entry 1; no arena.</summary>
    public void MenuLoop(BattlingMenu menu)
    {
        Entry=2; Fire(0xc0);
        Entry=1; MenuDraw(menu);
        Entry=-1;
        // 8008ae1c splices the scene's table, 80086e24 links the draw mode e1000020, and the main loop the clear TILE, which
        // 80081e6c (the screens without an arena) set black over the whole 320 x 218 screen.
        Splice();
        Link(new([0xe1000020u]));
        Link(new([0x60000000u,0,0x140|0xdau<<16]));
    }

    /// <summary>80081100(message, line) after its change test (the menu's help event): the message renders into the line's plane (80081094: 80034eac(text, raster,
    /// 0x3f, line), the width at +0x2c, x (0x140 - width) / 2 at +0x2e) and the strip is loaded at (0x140, 0x30, 0x42,
    /// 0xd).</summary>
    public void Help(int message, int line, IFieldTextSource source)
    {
        var text=new TextCursor(Program.Messages(),0).Message(message);
        int width=FieldTextWindow.RenderLine(source,text,0x3f,line,_helpRaster);
        _helpWidth[line]=width; _helpX[line]=(0x140-width)/2;
        Upload(HelpVramX,HelpVramY,HelpWords,13,_helpRaster);
    }

    /// <summary>800811ac: each line whose message (8009273c / 80092740) is set: its SPRT (raw, at (x, 0xb4 / 0xc3), texel
    /// (0, 0x30), the even or odd text CLUT, width x 13); then, when either is set, the draw mode GetTPage(0, 0, 0x140,
    /// 0x30).</summary>
    public void HelpLines(int first, int second)
    {
        int[] messages=[first,second];
        for (int line=0;line<2;line++)
            if (messages[line]!=0)
                Link(FieldWindowPackets.Sprite(0,false,true,_helpX[line],HelpY[line],0,HelpVramY,line==0?BattlingScript.TextClutEven:BattlingScript.TextClutOdd,_helpWidth[line],13));
        if (first!=0 || second!=0) Link(SetDrawMode(MenuPacket.Page(0,0,HelpVramX,HelpVramY)));
    }

    /// <summary>800812bc's box of a menu record (+0x1c): TILE, semi-transparent, colour (0x20, 0x20, 0x10), at the record's
    /// rectangle; 80080d20 links it with the draw mode GetTPage(0, 2, 0, 0) (subtract) when the backdrop byte is set.</summary>
    public void Box(BattlingMenuRecord record)
    {
        Link(FieldWindowPackets.Tile(0x102020,true,record.BoxX,record.BoxY,record.BoxWidth,record.BoxHeight));
        Link(SetDrawMode(MenuPacket.Page(0,2,0,0)));
    }

    /// <summary>The program's SetDrawMode 80043e20(p, 0, 0, page, no window): one word, E1h with the page.</summary>
    static MenuPacket SetDrawMode(int page)=>new([0xe1000000u|(uint)page&0x9ff]);
    /// <summary>800454dc(p, 0, 1, page, no window) (8008e5d4): E1h with the page and dithering on (bit 9), and an empty
    /// texture window word.</summary>
    static MenuPacket DitheredMode(int page)=>new([0xe1000200u|(uint)page&0x9ff,0]);

    // ---- the fire 8008df50 / 8008e120 / 8008e0c8 / 8008e3cc ------------------------------------------------------

    const int FireWidth=0x70, FireCells=0x15e0;
    short[]? _fireOld, _fireNew;
    readonly byte[] _fireImage=new byte[0x1500];
    /// <summary>The fire's colours 80091ce0, each with the STP bit set (8008e000), loaded at (0, 0x1fd), 0xff wide.</summary>
    ushort[]? _fireClut;

    /// <summary>8008df50: the cells (two 0x2bc0-byte buffers, cleared) and the picture (0x1500 bytes, cleared); the colours
    /// with their STP bit set loaded at (0, 0x1fd).</summary>
    public void FireStart()
    {
        _fireOld=new short[FireCells]; _fireNew=new short[FireCells]; Array.Clear(_fireImage);
        if (_fireClut==null)
        {
            var bytes=Program.Bytes(0x80091ce0,0x200); _fireClut=new ushort[0x100];
            for (int i=0;i<0x100;i++) _fireClut[i]=(ushort)(bytes[i*2]|bytes[i*2+1]<<8|0x8000);
        }
        Upload(0,0x1fd,0xff,1,_fireClut);
    }

    /// <summary>8008e064: the fire's buffers are freed.</summary>
    public void FireEnd() { _fireOld=null; _fireNew=null; }

    public bool FireRunning=>_fireNew!=null;

    /// <summary>
    /// 8008e120: rows 47 and 48 of the new cells take, per column, 0x180 (generator &amp; 3 == 0), 0 (== 1) or the column
    /// before's value (the value carries over); then for rows 47 down to 2, each cell of columns 1..0x6f one row up becomes
    /// the old cells' (up, right, left, down right, down left) sum / 5, less 3 when at least 4; then 8008e0c8: the new
    /// cells become the old ones and the picture takes their low bytes.
    /// </summary>
    public void FireStep(ref BattlingRandom random)
    {
        if (_fireNew==null || _fireOld==null) return;
        short carry=0;
        for (int column=0;column<FireWidth;column++)
        {
            switch (random.Next()&3) { case 0: carry=0x180; break; case 1: carry=0; break; }
            _fireNew[0x1490+column]=carry; _fireNew[0x1490+0x70+column]=carry;
        }
        int at=0x1490;
        for (int row=0x2f;row>=2;row--,at-=0x70)
            for (int column=1;column<FireWidth;column++)
            {
                int i=at+column;
                int sum=_fireOld[i-0x70]+_fireOld[i+1]+_fireOld[i-1]+_fireOld[i+0x71]+_fireOld[i+0x6f];
                int value=sum/5; if (value>=4) value-=3;
                _fireNew[i-0x70]=(short)value;
            }
        for (int i=0;i<0x1500;i++) { _fireOld[i]=_fireNew[i]; _fireImage[i]=(byte)_fireNew[i]; }
    }

    /// <summary>8008e3cc(level, mode 0): the POLY_FT4 over the screen ((0, 0)..(0x140, 0xda), texels (0, 0)..(0x6f, 0x2a),
    /// page GetTPage(1, 1, 0x140, 0x100), CLUT (0, 0x1fd)) in colour level * 2 / 3 (raw at 0x80), semi-transparent; then the
    /// picture's first 0x2b rows loaded at (0x140, 0x100, 0x38, 0x2b) and the draw mode 800454dc(0, 1, GetTPage(0, 2, 0, 0)).</summary>
    public void Fire(int level)
    {
        int colour=level*2/3;
        Link(MenuPacket.TexturedQuad([(0,0),(0x140,0),(0,0xda),(0x140,0xda)],[(0,0),(0x6f,0),(0,0x2a),(0x6f,0x2a)],
            MenuPacket.Clut(0,0x1fd),MenuPacket.Page(1,1,0x140,0x100),colour|colour<<8|colour<<16,true,colour==0x80));
        var words=new ushort[0x38*0x2b];
        for (int i=0;i<words.Length;i++) words[i]=(ushort)(_fireImage[i*2]|_fireImage[i*2+1]<<8);
        Upload(0x140,0x100,0x38,0x2b,words);
        // 8008e598..8008e5f4: the draw mode GetTPage(0, 2, 0, 0) with dithering (mode 0: no brightening tile before it).
        Link(DitheredMode(MenuPacket.Page(0,2,0,0)));
    }

    // ---- the kernel text windows and the tutorial pointer ---------------------------------------------------------

    /// <summary>80034888(window, ot, buffer): the window's frame with its line sprites and strip loads.</summary>
    public void Text(FieldTextWindow window, IFieldTextSource source)
    {
        window.Frame(source,this,Buffer);
    }
}
