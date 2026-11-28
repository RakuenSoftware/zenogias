// SPDX-License-Identifier: AGPL-3.0-only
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
    private readonly Dictionary<(FieldSpritePlacement, SpriteBank?, string, SpriteBank?), CharacterAsset> _decoded = new();
    private readonly List<CharacterAsset> _retired = new();
    private long _drawingGeneration;

    /// <summary>A native write changed a party bank's frame bytes. Existing bindings live until replaced or disposed;
    /// subsequent bindings decode the changed bytes rather than reusing their old pictures.</summary>
    public void Invalidate(SpriteBank bank)
    {
        var keys = new List<(FieldSpritePlacement, SpriteBank?, string, SpriteBank?)>();
        foreach (var pair in _decoded)
            if (ReferenceEquals(pair.Key.Item2, bank) || ReferenceEquals(pair.Key.Item4, bank)) keys.Add(pair.Key);
        foreach (var key in keys) { _retired.Add(_decoded[key]); _decoded.Remove(key); }
    }
    /// <summary>The alternate set's frames are numbered from here in a drawing.</summary>
    public const int AlternateFrames = 512;
    private readonly Dictionary<int, SpriteBank> _banks = new();
    /// <summary>One order-table entry of the field (SZ 16 units) in scene units (64 units each).</summary>
    public const double OriginDepthBias = 16 / 64.0;

    public FieldSpriteDrawings(FieldArchive archive, XenoVramPictures vram, XenogearsAssets assets)
    {
        _archive = archive; _vram = vram; _assets = assets;
        var banks = archive.SpriteBanks;
        _members = banks.Length == 0 ? [] : FieldArchive.Members(banks);
    }

    /// <summary>The section bytes after member <paramref name="member"/> (the next higher member offset is its end): where
    /// the section is loaded they follow the member, so a palette read past its end continues there.</summary>
    private ReadOnlyMemory<byte> Following(int member)
    {
        var section = _archive.SpriteBanks;
        int count = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(section);
        int start = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(section.AsSpan(4 + member * 4)), end = section.Length;
        for (int other = 0; other < count; other++)
        {
            int offset = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(section.AsSpan(4 + other * 4));
            if (offset > start && offset < end) end = offset;
        }
        return section.AsMemory(end);
    }

    /// <summary>The drawing of <paramref name="placement"/>: its palettes go to VRAM first (80076ac0 makes a new sprite
    /// record, so its first draw uploads them, 8001db70), then every frame is decoded from that VRAM as a held clip
    /// ("frame.N", mirrored "frame.N.m"). No animation is decoded ahead of time: the actor's sprite program (run by the one
    /// sprite interpreter, <see cref="XenoFieldHost"/>) chooses the frame each tick, and the children its spawns make are
    /// that interpreter's tasks.</summary>
    /// <param name="alternate">The actor's alternate set (+4c, fe 4a / fe 4b's file): its frames join the drawing as
    /// "alternate.N" clips (numbered from <see cref="AlternateFrames"/>), drawn under the same placement (80022224 keeps the
    /// picture origin when it attaches a set).</param>
    /// <param name="pages">The actor's page table (travel record +0x18, fe a6 / fe a7): entries 1 and up; each piece's page
    /// bits choose its entry, entry 0 being the picture origin (8001d8b8). Null = none.</param>
    /// <param name="party">A party slot's bank (8005a414 + 4*slot) instead of the field's member: 80076ac0 draws from the
    /// bank pointer it is handed.</param>
    public (CharacterAsset Asset, SpriteBank Bank) Bank(in FieldSpritePlacement placement, double hz, SpriteBank? alternate = null, (int X, int Y)[]? pages = null, SpriteBank? party = null)
    {
        int member = placement.Member;
        SpriteBank? bank = party;
        if (bank == null)
        {
            if ((uint)member >= (uint)_members.Count) throw new InvalidOperationException($"Sprite bank member {member} is outside the field's {_members.Count} banks.");
            if (!_banks.TryGetValue(member, out bank)) _banks[member] = bank = new SpriteBank(_members[member].ToArray()) { Following = Following(member) };
        }
        placement.UploadPalettes(bank, _vram.Words);
        string pageKey = pages == null ? "" : string.Concat(System.Linq.Enumerable.Select(pages, page => $"-p{page.X:x}.{page.Y:x}"));
        if (_decoded.TryGetValue((placement, alternate, pageKey, party), out var asset)) return (asset, bank);
        string name = $"sprite-generation{++_drawingGeneration}-{(party == null ? member.ToString() : $"party{_decoded.Count}")}-{placement.Slot}-{placement.Clut.X}-{placement.Clut.Y}{(alternate == null ? "" : $"-alt{_decoded.Count}")}{pageKey}";
        var sheet = placement.Sheet(_vram.Words);
        if (pages != null)
        {
            var table = new Dictionary<int, (int X, int Y)>();
            for (int entry = 0; entry < pages.Length; entry++) table[entry + 1] = pages[entry];
            sheet = sheet with { Pages = table };
        }
        int variant = placement.Variant;
        var timing = LoadTimings.Measure("sprite_content");
        // Prepared frame geometry is the native object's cached parts. Live VRAM callbacks may update texels,
        // but must not reread later raw writes/reloads through the mutable slot bank before its next part build.
        var pictures = party == null ? bank : new SpriteBank((byte[])bank.Data.Clone());
        var content = _assets.CharacterDrawing(pictures, SpriteHost.Field, [], sheet, placement.Variant, live: _vram, name: name,
            extend: built =>
            {
                SpriteCharacterDefinition.AddFrameClips(built, pictures, "frame", 0, sheet, variant);
                if (alternate != null) SpriteCharacterDefinition.AddFrameClips(built, alternate, "alternate", AlternateFrames, alternate.SheetPictures ? sheet : null, variant);
                // The engine binds a drawing at its "idle" clip; the sprite program replaces it with its own frame in the same
                // setup (80076ac0 starts animation 0 and ticks it), so the binding holds frame 1 until then.
                // 8002529c..80025318: a field sprite is filed in the order table as one picture, at the entry of its origin
                // (RotTransPers of the object's place: otz = SZ / 4, shifted by 80050100 = 2, which the field start sets at
                // 80070b90 / 80079eb8, plus the object's bias +0x30), so none of its pixels is hidden by the floor it stands on.
                // The scene draws it at its origin's depth, one entry (16 units, 1/4 scene unit) toward the camera.
                built.Definition["anchor_depth_bias"] = OriginDepthBias;
                var animations = (Dictionary<string, object?>)built.Definition["animations"]!; var loops = (Dictionary<string, object?>)built.Definition["loops"]!; var completion = (Dictionary<string, object?>)built.Definition["completion"]!;
                for (int direction = 0; direction < SpriteAnimations.Views && bank.FrameCount > 0; direction++)
                { animations[$"idle.{direction}"] = animations[$"frame.1.{direction}"]; loops[$"idle.{direction}"] = false; completion[$"idle.{direction}"] = "hold"; }
            });
        timing.Dispose(); timing = LoadTimings.Measure("sprite_asset");
        var loaded = CharacterAsset.Load(content.Definition, content.Images, hz, out asset); timing.Dispose();
        if (loaded != Error.Ok) { asset.Dispose(); throw new InvalidOperationException($"Sprite bank member {member} did not load into the engine: {loaded}"); }
        _decoded.Add((placement, alternate, pageKey, party), asset);
        return (asset, bank);
    }

    /// <summary>The actor is a sprite object (object-table flag 0x40, actor record +0x58 bit 0x40).</summary>
    public bool IsSprite(int actor) => (uint)actor < (uint)_archive.ObjectsCount && _archive.Object(actor).Sprite;

    /// <summary>Binds the requested drawing to a sprite actor (object-table flag 0x40) and hands back its bank and placement
    /// for the actor's sprite task; a model object keeps its model (null).</summary>
    public (SpriteBank Bank, FieldSpritePlacement Placement, CharacterAsset Asset)? Bind(FieldScene scene, int actor, in FieldSpriteSetup setup, SpriteBank? party = null)
    {
        if ((uint)actor >= (uint)_archive.ObjectsCount || !_archive.Object(actor).Sprite) return null;
        var placement = FieldSpritePlacement.For(_archive, setup);
        var (asset, bank) = Bank(placement, scene.PresentationHz, party: party);
        var error = scene.SetCharacter(actor.ToString(), asset);
        if (error != Error.Ok) throw new InvalidOperationException($"Actor {actor} cannot take sprite bank member {setup.BankMember}: {error}");
        return (bank, placement, asset);
    }

    public void Dispose() { foreach (var asset in _decoded.Values) asset.Dispose(); _decoded.Clear(); foreach (var asset in _retired) asset.Dispose(); _retired.Clear(); }
}
