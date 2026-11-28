// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Text.Json;
using Xeno.Disc;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

public partial class XenogearsAssets
{
    private readonly WorldMapProgram?[] _worldMapPrograms = new WorldMapProgram?[XenoDiscSet.DiscCount];

    /// <summary>The installed Disc 1 and Disc 2, opened once and shared by every decoder (each read checks its file's size).</summary>
    public XenoDiscSet Discs => DiscFieldView.Discs(TitleLoop.DiscRoot);   // the one disc set (the copy install at TitleLoop.DiscRoot)

    /// <summary>The world-map program of an installed disc, read once.</summary>
    public WorldMapProgram WorldMapProgram(int disc) => _worldMapPrograms[disc - 1] ??= Xeno.WorldMapProgram.Load(Discs.Disc(disc));

    /// <summary>A world-map configuration decoded from the installed disc.</summary>
    public WorldMapPackage WorldMap(int disc, int configuration) => WorldMapPackage.Load(Discs, disc, configuration, WorldMapProgram(disc));

    /// <summary>The world-map program's data directory (0x24): file n + 2 is party member n's map sprite bank and file Gear +
    /// 0x13 a party Gear's (80071d6c..80071d80; the bank of the live record's character or its Gear +0xa0). Party ids 0..11 have
    /// a bank (<see cref="WorldMapProgram.PartySpriteFile"/>).</summary>
    public const int WorldMapSpriteDirectory = Xeno.WorldMapProgram.PartySpriteDirectory, WorldMapCharacters = Xeno.WorldMapProgram.PartySprites, WorldMapGearFiles = 0x11, WorldMapGears = 17;
    public static int WorldMapCharacterFile(int identity) => Xeno.WorldMapProgram.PartySpriteFile(identity);
    /// <summary>The prefix of a sprite bank read straight from an installed disc's directory file: "disc:DISC:DIRECTORY:NUMBER".</summary>
    public const string DiscBankPrefix = "disc:";
    public static string DiscBank(int disc, int directory, int number) => FormattableString.Invariant($"{DiscBankPrefix}{disc}:{directory}:{number}");

    /// <summary>
    /// The drawable world map decoded from the installed disc (<see cref="WorldMapScene"/>) in the field load format, with the
    /// party's sprite objects (actors 1..3: the leader and party slots 1 and 2, tasks 1..3 and, riding, 4..6; actors 4..6: the
    /// party Gears' tasks 4..6 while parked). Their sprite banks are the map's own (directory 0x24,
    /// <see cref="WorldMapSpriteDirectory"/>), which <see cref="WorldMapView"/> binds.
    /// </summary>
    public GDictionary WorldMapContent(int disc, int configuration)
    {
        var scene = WorldMapScene.Load(Discs.Disc(disc), WorldMap(disc, configuration));
        var (built, pictures) = WorldMapSceneDocument.Build(scene);
        using var parsed = Json.ParseString(JsonSerializer.Serialize(built));
        if (parsed.VariantType != Variant.Type.Dictionary) throw new InvalidOperationException("The decoded world-map document did not round-trip.");
        var document = parsed.AsGodotDictionary();
        var objects = document["objects"].AsGodotArray();
        // Actors 1..3 the party (tasks 1..3; a riding member draws its Gear), 4..6 the parked Gears (tasks 4..6).
        for (int actor = 1; actor <= 6; actor++) objects.Add(new GDictionary { ["id"] = actor, ["model"] = -1, ["position"] = new GArray { 0, 0, 0 }, ["sprite"] = true });
        var textures = new GDictionary();
        foreach (var (name, picture) in pictures)
        {
            using var image = Image.CreateFromData(picture.Width, picture.Height, false, Image.Format.Rgba8, picture.Pixels);
            if (image.GenerateMipmaps() != Error.Ok) throw new InvalidOperationException("Cannot prepare world-map picture " + name);
            textures[name] = ImageTexture.CreateFromImage(image);
        }
        return new() { ["document"] = document, ["textures"] = textures };
    }

    /// <summary>A sprite bank named by <see cref="DiscBank"/>: the one sprite-bank decoder over the directory file, animations
    /// 0 and 1 (stand and walk) and a Gear's 3 (parked) on the field sprite VM.</summary>
    private GDictionary DiscBankContent(string id)
    {
        var parts = id[DiscBankPrefix.Length..].Split(':');
        if (parts.Length != 3) throw new ArgumentException("A disc sprite bank is disc:DISC:DIRECTORY:NUMBER, not " + id);
        int disc = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), directory = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), number = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
        // Stand and walk; a party Gear's bank (directory file Gear + 0x11) also its parked pose 3 (8008cca4 / 8008c28c start
        // animation 3 through 800245d8). The other animations are not started by the map's tasks (some use sprite opcodes the
        // field VM does not decode, e.g. 0xba).
        var bank = new SpriteBank(Discs.Disc(disc).DirectoryFile(directory, number));
        int[] animations = directory == WorldMapSpriteDirectory && number >= WorldMapGearFiles && bank.AnimationCount > 3 ? [0, 1, 3] : [0, 1];
        return CharacterContent(bank, SpriteHost.Field, animations);
    }
}
