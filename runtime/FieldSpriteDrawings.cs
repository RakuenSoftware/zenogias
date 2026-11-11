using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// Draws the sprites field scripts request (80076ac0, <see cref="IFieldHost.ActorSprite"/>) with the one sprite-bank decoder:
/// member <see cref="FieldSpriteSetup.BankMember"/> of the archive's sprite-bank section, its sheet pictures read from the
/// field's VRAM, bound to the actor through the scene's existing character binding (<see cref="FieldScene.SetCharacter(string, CharacterAsset, bool)"/>).
/// Decoded banks are shared by every actor that selects them.
/// </summary>
public sealed class FieldSpriteDrawings : IDisposable
{
    private readonly FieldArchive _archive;
    private readonly PsxVram _vram;
    private readonly XenogearsAssets _assets;
    private readonly IReadOnlyList<ReadOnlyMemory<byte>> _members;
    private readonly Dictionary<int, CharacterAsset> _decoded = new();

    public FieldSpriteDrawings(FieldArchive archive, PsxVram vram, XenogearsAssets assets)
    {
        _archive = archive; _vram = vram; _assets = assets;
        var banks = archive.SpriteBanks;
        _members = banks.Length == 0 ? [] : FieldArchive.Members(banks);
    }

    /// <summary>
    /// The bank origin in VRAM words: the s16 (x, y) pair at archive offset member*8, as the old converter placed field
    /// sheets (pixel-identical with it for fields 2, 3, 69, 70). The 80076ac0 VRAM-slot argument is not yet traced to it.
    /// </summary>
    private (int X, int Y) Origin(int member) => (BinaryPrimitives.ReadInt16LittleEndian(_archive.Raw[(member * 8)..]), BinaryPrimitives.ReadInt16LittleEndian(_archive.Raw[(member * 8 + 2)..]));

    public CharacterAsset Bank(int member, double hz)
    {
        if (_decoded.TryGetValue(member, out var asset)) return asset;
        if ((uint)member >= (uint)_members.Count) throw new InvalidOperationException($"Sprite bank member {member} is outside the field's {_members.Count} banks.");
        var bank = new SpriteBank(_members[member].ToArray());
        using var content = _assets.CharacterContent(bank, SpriteHost.Field, null, bank.SheetPictures ? new SpriteSheet(_vram, Origin(member)) : null);
        using var definition = content["definition"].AsGodotDictionary(); using var images = content["images"].AsGodotDictionary();
        var loaded = CharacterAsset.Load(definition, images, hz, out asset);
        if (loaded != Error.Ok) { asset.Dispose(); throw new InvalidOperationException($"Sprite bank member {member} did not load into the engine: {loaded}"); }
        _decoded.Add(member, asset);
        return asset;
    }

    /// <summary>Binds the requested drawing to a sprite actor (object-table flag 0x40). A model object keeps its model.</summary>
    /// <summary>The actor is a sprite object (object-table flag 0x40, actor record +0x58 bit 0x40).</summary>
    public bool IsSprite(int actor) => (uint)actor < (uint)_archive.ObjectsCount && _archive.Object(actor).Sprite;

    public void Bind(FieldScene scene, int actor, in FieldSpriteSetup setup)
    {
        if ((uint)actor >= (uint)_archive.ObjectsCount || !_archive.Object(actor).Sprite) return;
        var error = scene.SetCharacter(actor.ToString(), Bank(setup.BankMember, scene.PresentationHz));
        if (error != Error.Ok) throw new InvalidOperationException($"Actor {actor} cannot take sprite bank member {setup.BankMember}: {error}");
    }

    public void Dispose() { foreach (var asset in _decoded.Values) asset.Dispose(); _decoded.Clear(); }
}
