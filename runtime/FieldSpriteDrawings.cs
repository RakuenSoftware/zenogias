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
    private readonly Dictionary<FieldSpritePlacement, CharacterAsset> _decoded = new();

    public FieldSpriteDrawings(FieldArchive archive, XenoVramPictures vram, XenogearsAssets assets)
    {
        _archive = archive; _vram = vram; _assets = assets;
        var banks = archive.SpriteBanks;
        _members = banks.Length == 0 ? [] : FieldArchive.Members(banks);
    }

    /// <summary>The drawing of <paramref name="placement"/>: its palettes go to VRAM first (80076ac0 makes a new sprite
    /// record, so its first draw uploads them, 8001db70), then its frames are decoded from that VRAM.</summary>
    public CharacterAsset Bank(in FieldSpritePlacement placement, double hz)
    {
        int member = placement.Member;
        if ((uint)member >= (uint)_members.Count) throw new InvalidOperationException($"Sprite bank member {member} is outside the field's {_members.Count} banks.");
        var bank = new SpriteBank(_members[member].ToArray());
        placement.UploadPalettes(bank, _vram.Words);
        if (_decoded.TryGetValue(placement, out var asset)) return asset;
        string name = $"sprite-{member}-{placement.Slot}-{placement.Clut.X}-{placement.Clut.Y}";
        using var content = _assets.CharacterContent(bank, SpriteHost.Field, null, placement.Sheet(_vram.Words), placement.Variant, live: _vram, name: name);
        using var definition = content["definition"].AsGodotDictionary(); using var images = content["images"].AsGodotDictionary();
        var loaded = CharacterAsset.Load(definition, images, hz, out asset);
        if (loaded != Error.Ok) { asset.Dispose(); throw new InvalidOperationException($"Sprite bank member {member} did not load into the engine: {loaded}"); }
        _decoded.Add(placement, asset);
        return asset;
    }

    /// <summary>The actor is a sprite object (object-table flag 0x40, actor record +0x58 bit 0x40).</summary>
    public bool IsSprite(int actor) => (uint)actor < (uint)_archive.ObjectsCount && _archive.Object(actor).Sprite;

    /// <summary>Binds the requested drawing to a sprite actor (object-table flag 0x40). A model object keeps its model.</summary>
    public void Bind(FieldScene scene, int actor, in FieldSpriteSetup setup)
    {
        if ((uint)actor >= (uint)_archive.ObjectsCount || !_archive.Object(actor).Sprite) return;
        var error = scene.SetCharacter(actor.ToString(), Bank(FieldSpritePlacement.For(_archive, setup), scene.PresentationHz));
        if (error != Error.Ok) throw new InvalidOperationException($"Actor {actor} cannot take sprite bank member {setup.BankMember}: {error}");
    }

    public void Dispose() { foreach (var asset in _decoded.Values) asset.Dispose(); _decoded.Clear(); }
}
