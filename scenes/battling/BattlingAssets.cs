// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno;

/// <summary>One arena colour record of table 8009178c (80082a70 applies the selected record every frame): the sky
/// quad's top and bottom vertex colours, the latter also the clear colour below the horizon, and the colour word of
/// every terrain triangle (0x80 leaves a texel unscaled).</summary>
public readonly record struct BattlingArenaPalette(Color SkyTop, Color SkyBottom, byte TerrainRed, byte TerrainGreen, byte TerrainBlue);

/// <summary>What the scene needs of one Gear.</summary>
public sealed class BattlingGearAsset
{
    public required int Id;
    public required string Name;
    public required BattlingGearFile File;
}

/// <summary>
/// The Battling program's presentation data bound to engine resources, read from the disc copy: the simulation's
/// content (<see cref="BattlingContent"/>), the arena terrain, its colour records and horizon, and per Gear the rig
/// (the Gear file's model pack through the one model decoder, its texture uploads and skeleton) and HUD images.
/// </summary>
public sealed class BattlingInstallation
{
    /// <summary>The program's screen 8008976c(0x140, 0xda) at 800853a4.</summary>
    public const int ScreenWidth=0x140, ScreenHeight=0xda;
    public readonly BattlingProgram Program;
    public readonly BattlingContent Content;
    public readonly BattlingPictures Pictures;
    public readonly BattlingGearAsset[] Gears;
    public readonly BattlingArenaPalette[] Palettes;
    /// <summary>The screen line where the sky quad ends and the clear colour starts (80081e08).</summary>
    public readonly int Horizon;
    public readonly BattlingTerrain Terrain;
    public BattlingArctangent Arctangent=>Content.Arctangent;
    readonly (int Rule, int Gear, int Index) _palette;

    static BattlingInstallation? _cached;

    /// <summary>The program of a disc, decoded once per disc.</summary>
    public static BattlingInstallation For(XenoDisc disc)
    {
        if (_cached?.Program.Disc==disc) return _cached;
        return _cached=new BattlingInstallation(new BattlingProgram(disc));
    }

    public BattlingInstallation(BattlingProgram program)
    {
        Program=program;
        Content=new BattlingContent(program);
        Pictures=new BattlingPictures(program);
        Terrain=program.Terrain();
        Gears=new BattlingGearAsset[Content.Gears.Length];
        for (int gear=0;gear<Gears.Length;gear++) Gears[gear]=new BattlingGearAsset { Id=gear,Name=Content.Gears[gear].Name,File=new BattlingGearFile(gear,program.GearFile(gear)) };
        Horizon=program.Horizon();
        if (Horizon<=0 || Horizon>=ScreenHeight) throw new ArgumentException("The Battling horizon lies outside the screen.");
        var colours=program.ArenaColours(); Palettes=new BattlingArenaPalette[colours.Length];
        for (int index=0;index<colours.Length;index++)
        {
            var c=colours[index];
            Palettes[index]=new(Color.Color8(c.TopRed,c.TopGreen,c.TopBlue),Color.Color8(c.BottomRed,c.BottomGreen,c.BottomBlue),c.TerrainRed,c.TerrainGreen,c.TerrainBlue);
        }
        _palette=program.ArenaColourByOpponent();
    }

    /// <summary>The arena colour record of a bout launched from the field (byte 800928b4): 0 from program start
    /// (80085664); a launch with the program's rule byte whose opponent is the program's Gear stores the program's
    /// index (8008570c..80085770). The program's own menu cycles the index by its bout count (80079c7c..80079cf0);
    /// field launches clear the launch byte first (800856ac) and never reach that.</summary>
    public int ArenaPalette(int rule, int opponentGear)=>rule==_palette.Rule && opponentGear==_palette.Gear?_palette.Index:0;

    /// <summary>
    /// Environment mapping of a Gear's mesh type 0x10 groups at fight time. The kernel drawer 80030750 rotates each
    /// vertex normal by the composed screen matrix and writes texel = offset + (MAC >> shift); the program sets shift 1
    /// and offset 0x40 on both axes with 80030988(1, 1, 0x40, 0x40) at 800853b4. The screen matrix 80096fe0 that
    /// 80089210(width, height) fills scales x by ((width &lt;&lt; 12) / 320) * height / width and y by ((height &lt;&lt; 12)
    /// / 240) * height / width (truncating). Returns the texels per unit of the view-space normal and the zero
    /// texel; the bone, root and view rotations and the root scale are the node transforms.
    /// </summary>
    public static (Vector2 Texels, Vector2 Offset) EnvironmentMapping()
    {
        int x=(ScreenWidth<<12)/320*ScreenHeight/ScreenWidth, y=(ScreenHeight<<12)/240*ScreenHeight/ScreenWidth;
        return (new Vector2(x/2f,y/2f),new Vector2(0x40,0x40));
    }

    /// <summary>A Gear's rig through the one rig builder: the model pack decoded by the one model decoder with the
    /// Gear's own texture uploads at their authored rectangles (record kinds 0x1100 / 0x1101; the fight relocates a
    /// Gear onto its player's page, 8002dde4 from 80084cd0, which names the same texels), one node per bone in its
    /// rest pose and the root "Gear" scaled by the parameter block's +0x20 (80078f48, 800731f8). Returns the root
    /// and the decoded geometry (environment groups are bound by the view).</summary>
    public (Node3D Root, MeshModel Geometry, VramPictureSet Textures) Rig(BattlingGearAsset gear, FieldScene scene)
    {
        var file=gear.File; var vram=new PsxVram();
        ModelTextures.Upload(vram,file.TextureData,false);
        var textures=new VramPictureSet(vram);
        var geometry=FieldModelMeshes.Build(FieldModelDecoder.Decode(file.ModelPackData),textures);
        if (geometry.Blocks.Count!=file.ModelBlocks) throw new ArgumentException($"Battling Gear {gear.Id}: the model pack lost a block.");
        var links=new (int Model, int Parent)[file.Bones.Length];
        for (int bone=0;bone<links.Length;bone++) links[bone]=(file.BoneModels[bone],file.Bones[bone].Parent);
        var data=Content.Gears[gear.Id];
        var root=GearRigScene.Build(geometry,textures,links,bone =>
        {
            ref readonly var rest=ref file.Bones[bone];
            return (BattlingView.Rotation(rest.RotationX,rest.RotationY,rest.RotationZ),new Vector3(rest.TranslationX/64f,-rest.TranslationY/64f,rest.TranslationZ/64f));
        },data.ModelScale/4096f,Quaternion.Identity,scene,$"Battling Gear {gear.Id}");
        return (root,geometry,textures);
    }

    public static ImageTexture Texture(RgbaImage picture)=>FieldDiscDocument.Texture(picture);
}
