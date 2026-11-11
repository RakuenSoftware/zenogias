using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// Draws the sprites field scripts request (80076ac0, <see cref="IFieldHost.ActorSprite"/>) with the one sprite-bank decoder:
/// member <see cref="FieldSpriteSetup.BankMember"/> of the archive's sprite-bank section, placed as 80076ac0 places it
/// (<see cref="FieldSpritePlacement"/>): its palettes are uploaded to its CLUT in the field's VRAM and its frames sample
/// that VRAM, bound to the actor through the scene's existing character binding
/// (<see cref="FieldScene.SetCharacter(string, CharacterAsset, bool)"/>). Every frame picture is a live picture of the
/// field's VRAM owner: a write to the texels or palettes it samples composes it again. Decoded banks are shared by every
/// actor that selects the same bank at the same place.
/// </summary>
public sealed class FieldSpriteDrawings : IDisposable
{
    private readonly FieldArchive _archive;
    private readonly XenoVramPictures _vram;
    private readonly XenogearsAssets _assets;
    private readonly IReadOnlyList<ReadOnlyMemory<byte>> _members;
    private readonly Dictionary<(FieldSpritePlacement, SpriteBank?), CharacterAsset> _decoded = new();
    /// <summary>The alternate set's frames are numbered from here in a drawing.</summary>
    public const int AlternateFrames = 512;
    private readonly Dictionary<int, SpriteBank> _banks = new();

    public FieldSpriteDrawings(FieldArchive archive, XenoVramPictures vram, XenogearsAssets assets)
    {
        _archive = archive; _vram = vram; _assets = assets;
        var banks = archive.SpriteBanks;
        _members = banks.Length == 0 ? [] : FieldArchive.Members(banks);
    }

    /// <summary>The drawing of <paramref name="placement"/>: its palettes go to VRAM first (80076ac0 makes a new sprite
    /// record, so its first draw uploads them, 8001db70), then every frame is decoded from that VRAM as a held clip
    /// ("frame.N", mirrored "frame.N.m"). No animation is decoded ahead of time: the actor's sprite program (run by the one
    /// sprite interpreter, <see cref="XenoFieldHost"/>) chooses the frame each tick, and the children its spawns make are
    /// that interpreter's tasks.</summary>
    /// <param name="alternate">The actor's alternate set (+4c, fe 4a / fe 4b's file): its frames join the drawing as
    /// "alternate.N" clips (numbered from <see cref="AlternateFrames"/>), drawn under the same placement (80022224 keeps the
    /// picture origin when it attaches a set).</param>
    public (CharacterAsset Asset, SpriteBank Bank) Bank(in FieldSpritePlacement placement, double hz, SpriteBank? alternate = null)
    {
        int member = placement.Member;
        if ((uint)member >= (uint)_members.Count) throw new InvalidOperationException($"Sprite bank member {member} is outside the field's {_members.Count} banks.");
        if (!_banks.TryGetValue(member, out var bank)) _banks[member] = bank = new SpriteBank(_members[member].ToArray());
        placement.UploadPalettes(bank, _vram.Words);
        if (_decoded.TryGetValue((placement, alternate), out var asset)) return (asset, bank);
        string name = $"sprite-{member}-{placement.Slot}-{placement.Clut.X}-{placement.Clut.Y}{(alternate == null ? "" : $"-alt{_decoded.Count}")}";
        var sheet = placement.Sheet(_vram.Words); int variant = placement.Variant;
        using var content = _assets.CharacterContent(bank, SpriteHost.Field, [], sheet, placement.Variant, live: _vram, name: name,
            extend: built =>
            {
                SpriteCharacterDefinition.AddFrameClips(built, bank, "frame", 0, sheet, variant);
                if (alternate != null) SpriteCharacterDefinition.AddFrameClips(built, alternate, "alternate", AlternateFrames, alternate.SheetPictures ? sheet : null, variant);
                // The engine binds a drawing at its "idle" clip; the sprite program replaces it with its own frame in the same
                // setup (80076ac0 starts animation 0 and ticks it), so the binding holds frame 1 until then.
                var animations = (Dictionary<string, object?>)built.Definition["animations"]!; var loops = (Dictionary<string, object?>)built.Definition["loops"]!; var completion = (Dictionary<string, object?>)built.Definition["completion"]!;
                for (int direction = 0; direction < SpriteAnimations.Views && bank.FrameCount > 0; direction++)
                { animations[$"idle.{direction}"] = animations[$"frame.1.{direction}"]; loops[$"idle.{direction}"] = false; completion[$"idle.{direction}"] = "hold"; }
            });
        using var definition = content["definition"].AsGodotDictionary(); using var images = content["images"].AsGodotDictionary();
        var loaded = CharacterAsset.Load(definition, images, hz, out asset);
        if (loaded != Error.Ok) { asset.Dispose(); throw new InvalidOperationException($"Sprite bank member {member} did not load into the engine: {loaded}"); }
        _decoded.Add((placement, alternate), asset);
        return (asset, bank);
    }

    /// <summary>The actor is a sprite object (object-table flag 0x40, actor record +0x58 bit 0x40).</summary>
    public bool IsSprite(int actor) => (uint)actor < (uint)_archive.ObjectsCount && _archive.Object(actor).Sprite;

    /// <summary>Binds the requested drawing to a sprite actor (object-table flag 0x40) and hands back its bank and placement
    /// for the actor's sprite task; a model object keeps its model (null).</summary>
    public (SpriteBank Bank, FieldSpritePlacement Placement, CharacterAsset Asset)? Bind(FieldScene scene, int actor, in FieldSpriteSetup setup)
    {
        if ((uint)actor >= (uint)_archive.ObjectsCount || !_archive.Object(actor).Sprite) return null;
        var placement = FieldSpritePlacement.For(_archive, setup);
        var (asset, bank) = Bank(placement, scene.PresentationHz);
        var error = scene.SetCharacter(actor.ToString(), asset);
        if (error != Error.Ok) throw new InvalidOperationException($"Actor {actor} cannot take sprite bank member {setup.BankMember}: {error}");
        return (bank, placement, asset);
    }

    public void Dispose() { foreach (var asset in _decoded.Values) asset.Dispose(); _decoded.Clear(); }
}
