// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using Wol.Engine.Display;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>
/// The world map decoded from the copied disc (<see cref="XenogearsAssets.WorldMapContent"/>: terrain, walk surface, landmarks,
/// pictures, entries, exits, minimap and the party's map sprite banks) on the shared renderer, run by its one owner
/// <see cref="WorldMapTasks"/> every 30 Hz map frame. The map program has no script interpreter: the scene state carries the
/// party leader's body (entity 1) and the pad, transition, battle and menu words; the campaign is the live one. The save record's
/// resume words (position id +0x231e, heading +0x231c, mode +0x2320) decide where the party arrives
/// (<see cref="WorldMapArrivalRoutine"/>).
/// </summary>
public partial class WorldMapView : Node3D
{
    public FieldScene Field = null!;
    public FieldCompass? Compass { get; private set; }
    public WorldMapMinimap? Minimap { get; private set; }
    public XenoFieldState? State { get; private set; }
    public WorldMapTasks? Tasks { get; private set; }
    public XenoWorld? World { get; private set; }
    private readonly Dictionary<string, CharacterAsset> _banks = new();
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    private Wol.Engine.SceneManager _sceneManager = null!;

    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); _sceneManager = GetNode<Wol.Engine.SceneManager>("/root/SceneManager"); Visible = false;
        GDictionary content;
        try { content = _assets.WorldMapContent(TitleLoop.WorldMapDisc, _loop.WorldMapConfiguration); }
        catch (Exception error) when (error is InvalidOperationException or System.IO.IOException or System.IO.InvalidDataException or NotSupportedException or ArgumentException) { _loop.FieldFailed("Cannot decode the world map from the installed discs: " + error.Message); return; }
        using var _content = content;
        using var document = content["document"].AsGodotDictionary(); using var textures = content["textures"].AsGodotDictionary();
        Field = new FieldScene { AdditiveHighlightLimit = 4, MirrorView = XenoHandedness.MirrorView }; AddChild(Field);   // retail's view is a proper rotation of the draw space (x, y, -z): see XenoHandedness
        var result = Field.LoadField(document, textures); if (result != Error.Ok) { _loop.FieldFailed("Cannot construct the world map: " + result); return; }
        // The GPU textures every polygon affinely on the 320 x 224 frame (no perspective correction), sampling each pixel once
        // at its integer point; the scene's 224-line frame spans the picture (the map's 216 lines at its top).
        if (Field.SetAffineTextures(new Vector2I(320, 224)) != Error.Ok) { _loop.FieldFailed("The world map's texture addressing was refused."); return; }
        Field.ControlEnabled = true;
        if (Field.ScreenLayer == null) Field.CreateScreenLayer();
        Compass = FieldCompass.Install(Field, document, textures); Minimap = WorldMapMinimap.Install(Field, document, textures, () => World);
        var disc = _assets.Discs.Disc(TitleLoop.WorldMapDisc);
        Field.DialogueFont = _assets.FontAsset(Xeno.Disc.XenoFont.Load(disc));
        Field.InteractionBoxMargin = 16 / 64f;
        Field.PresentationFailed += _loop.FieldFailed;
        foreach (var material in Field.Materials) material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        GetNode<DisplaySettings>("/root/DisplaySettings").ApplyGraphics(); _loop.WorldMapReady(this);
    }

    /// <summary>The map's sprite bank <paramref name="identifier"/> (a <see cref="XenogearsAssets.DiscBank"/>) compiled once for
    /// <paramref name="actor"/>, the one sprite-bank decoder's output on the shared character asset.</summary>
    private CharacterAsset Bank(string actor, string identifier)
    {
        string key = actor + ":" + identifier;
        if (_banks.TryGetValue(key, out var compiled)) return compiled;
        using var content = _assets.CharacterContent(identifier);
        if (content.Count == 0) throw new ArgumentException("Missing map sprite bank: " + identifier);
        using var definition = content["definition"].AsGodotDictionary();
        definition["anchor_depth_bias"] = .125; definition["ground_origin"] = true; definition["camera_facing"] = true;
        using var images = content["images"].AsGodotDictionary();
        var imported = CharacterAsset.Load(definition, images, Field.PresentationHz, out compiled);
        if (imported != Error.Ok) { compiled.Dispose(); throw new ArgumentException("Cannot compile map sprite bank " + identifier + ": " + imported); }
        Field.CharacterAssets.Add(compiled); _banks.Add(key, compiled);
        return compiled;
    }

    /// <summary>Starts the map over the live campaign: arrival <paramref name="arrival"/> at entry point <paramref name="position"/>
    /// of configuration <paramref name="configuration"/>.</summary>
    public void Load(XenoWorld campaign, int disc, int configuration, int position, WorldMapArrival? arrival)
    {
        if (State != null) throw new InvalidOperationException("The world map is already running.");
        var package = _assets.WorldMap(disc, configuration);
        var state = new XenoFieldState(TitleLoop.WorldMapField, WorldMapTasks.LeaderEntity + 1) { WorldMapArrival = arrival };
        // The leader's body (entity 1): initialised, enabled and controlled (flags0 0x4000), on the scene's installed physics.
        string leader = WorldMapTasks.LeaderEntity.ToString(CultureInfo.InvariantCulture);
        if (!Field.Actors.ContainsKey(leader)) throw new InvalidOperationException("The world map has no party leader actor.");
        var body = state.Entities[WorldMapTasks.LeaderEntity];
        body.Initialized = true; body.Flags0 = 0x4000; body.Enabled = true; body.Flags4 = 0;
        if (Field.ActorPhysics.TryGetValue(leader, out var installed)) { body.Ground = installed.Ground; body.Elevation = installed.Elevation; body.Walkmesh = installed.Walkmesh; body.MovementClass = installed.MovementClass; body.Restitution = installed.Restitution; }
        Field.ActorPhysics[leader] = body;
        // 800b21cd is zero on entry: the follow target keeps its height; the pad reaches the leader through its task.
        Field.CameraFollowHeightHold = true; Field.EventControlledInput = true;
        // Every formation a region names is read from the disc when the battle starts (BattleHandoff.Encounters).
        var owner = new WorldMapEncounters(package, true); state.WorldMap = owner;
        owner.SetUpBodyByte(campaign);   // 80072918..80072938
        // The map party leader walks at the retail speed (map units per 30 Hz frame, 0x8008a384), 64 map units to the metre.
        Field.MovementSpeed = package.Program.FootSpeed * 30f / 64f;
        var source = _assets.Discs.Disc(disc); var characters = new Dictionary<int, string>(); var gears = new Dictionary<int, string>();
        package.Program.ExpectPartySprites();
        for (int character = 0; character < XenogearsAssets.WorldMapCharacters; character++)
            if (source.DirectoryFile(XenogearsAssets.WorldMapSpriteDirectory, XenogearsAssets.WorldMapCharacterFile(character)).Length != 0) characters[character] = XenogearsAssets.DiscBank(disc, XenogearsAssets.WorldMapSpriteDirectory, XenogearsAssets.WorldMapCharacterFile(character));
        for (int gear = 0; gear < XenogearsAssets.WorldMapGears; gear++)
            if (source.DirectoryFile(XenogearsAssets.WorldMapSpriteDirectory, gear + XenogearsAssets.WorldMapGearFiles).Length != 0) gears[gear] = XenogearsAssets.DiscBank(disc, XenogearsAssets.WorldMapSpriteDirectory, gear + XenogearsAssets.WorldMapGearFiles);
        var spawn = Vector3.Zero;
        foreach (var entry in package.Entries) if (entry.Id == position) spawn = new(entry.X / 64f, 0, -entry.Z / 64f);
        var tasks = new WorldMapTasks(state, Field, owner, new WorldMapBanks(characters, gears, Bank, spawn), WorldMapTasks.Music.Load(_assets.Sound(source), source, package.Program, package.Configuration), arrival, position);
        State = state; World = campaign; Tasks = tasks;
        if (Minimap != null) Minimap.Drawn = () => tasks.MinimapDrawn;
        tasks.Start(campaign, position, arrival);
    }

    /// <summary>One 30 Hz map frame with the pad word <paramref name="buttons"/> (the original layout).</summary>
    public void Tick(int buttons)
    {
        var state = State ?? throw new InvalidOperationException("The world map is not running."); var tasks = Tasks!; var world = World!;
        state.Input.SetButtons(buttons); state.Input.Accumulated |= buttons & state.Input.EnabledMask;
        // A d5 mask without both rotation buttons also stops the shared scene's own camera actions.
        var orbit = state.CameraOrbitControl; bool rotate = orbit.Enabled && (state.Input.EnabledMask & 0xc) != 0;
        if (Field.CameraOrbitControlEnabled != rotate && Field.SetCameraOrbitControl(rotate, orbit.Step, orbit.Ticks) != Error.Ok) throw new InvalidOperationException("The camera rotation request is invalid.");
        // 8007634c: the map's pause holds the whole frame; only its start test runs (the press edges are spent).
        if (tasks.Paused) { tasks.PauseFrame(world); state.Input.Pressed = 0; return; }
        _sceneManager.RestorePresentationPoses();
        state.PlayerControlTick = false;
        tasks.Frame(world); Field.AdvancePresentation();
        // 8007186c: the map loop flips the minimap word on select every frame it runs; the menu button asks for the menu.
        world.WorldMap.ToggleMinimap(state.Input.Pressed);
        if (state.WorldMap!.MenuRequested(state.Input.Pressed, state.MainMenuRequested || state.MenuOpen)) state.MainMenuRequested = true;
        state.Input.Pressed = 0;
    }
}
