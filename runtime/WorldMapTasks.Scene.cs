using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// The playable world map as the world-map program runs it. The program (directory 0 file 15) has no script
/// interpreter: the map is the mode table 0x8009a058 (modes 0..7 share init 0x80071cdc and update 0x80072238) driving
/// the fixed task list 0x80099e8c (fader, player, party members, Gears, Yggdrasil, camera, minimap, exit prompt 0x80092be4
/// / 0x80092c70, ...) and the map loop 0x80071774. <see cref="WorldMapProgram"/> verifies both tables. This owner runs
/// that loop once per 30 Hz map frame over the typed rules (<see cref="WorldMapEncounters"/>, <see cref="WorldMapShip"/>,
/// <see cref="WorldMapYggdrasil"/>) and makes its engine calls through the scene's one binder per call path. It reads
/// and changes the one campaign state; the party it draws is the campaign's live party.
/// </summary>
public sealed partial class WorldMapTasks
{
    /// <summary>
    /// The map's own music files, played through the one sound service: 800725d8..80072628 an arrival plays the map piece
    /// b+5 with its bank b+4 from the start at full volume (travel mode 7, Yggdrasil types 3/4, would take b+7: not in the
    /// routed configurations); 800711b0..80071258 a battle keeps the piece (8004f2fc) and plays b+8 (on the resident
    /// bank 38); 800723a4..800726bc the return stops it and resumes the kept piece over 0xf0.
    /// </summary>
    public sealed record Music(Xeno.Sound.XenoSound Sound, byte[] Sequence, byte[] Bank, byte[] BattleSequence, Func<int, byte[]> MapFile)
    {
        public static Music Load(Xeno.Sound.XenoSound sound, Xeno.Disc.XenoDisc disc, WorldMapProgram program, int configuration) =>
            new(sound, disc.File(program.FileIndex(disc, configuration, 5)), disc.File(program.FileIndex(disc, configuration, 4)), disc.File(program.FileIndex(disc, configuration, 8)),
                number => disc.File(program.FileIndex(disc, configuration, number)));
    }
    /// <summary>Exit prompt task (0x80092c70): circle (pad bit 0x20) enters a confirm exit.</summary>
    public const int ConfirmButton = 0x20;

    private readonly XenoFieldState _field;
    private readonly FieldScene _scene;
    private readonly WorldMapEncounters _owner;
    private readonly WorldMapPackage _map;
    /// <summary>The travel mode 8009be10 the arrival set (80073300), which the camera's init reads.</summary>
    private int _travelMode;
    private readonly Music _music;
    /// <summary>The exits the map can leave by (its exit groups, the Yggdrasil's departures, the sea objects and a cutscene
    /// mode's free routine), named before the map runs.</summary>
    private readonly HashSet<(int Field, int Entry)> _changes = new();
    private (int Group, int Record) _inside = (-1, -1);
    private bool _prompted, _leaving, _mounted, _battle;
    private (uint Handle, int Identifier)? _soundSet;
    private long _sequence;
    /// <summary>The cutscene mode's own program state (modes 8..18), or null on the playable map.</summary>
    private readonly WorldMapCutscene? _cutscene;
    private WorldMapTrees? _trees;
    private readonly List<WorldMapQuad> _treeQuads = new();
    public WorldMapCutscene? Cutscene => _cutscene;
    /// <summary>Whether a running draw task draws the minimap: the playable map's, or a cutscene's 80071a50 / 80071a58 task
    /// (<see cref="WorldMapCutsceneRoutines.Draw.Map"/>); the flight draw 80078948 / 80078950 has none.</summary>
    public bool MinimapDrawn => _cutscene == null || _cutscene.MinimapBuilt && Array.Exists(_cutscene.Tasks, slot => slot.Update != 0 && slot.Task == WorldMapCutsceneRoutines.Draw.Map);

    internal WorldMapTasks(XenoFieldState field, FieldScene scene, WorldMapEncounters owner, WorldMapBanks banks, Music music, WorldMapArrival? arrival = null, int arrivalPosition = 0)
    {
        _music = music;
        _field = field; _scene = scene; _owner = owner; _map = owner.Package;
        var program = _map.Program;
        for (int group = 0; group < 3; group++) foreach (var exit in _map.ExitGroups[group]) if (exit.Kind is WorldMapExitKind.Confirm or WorldMapExitKind.Contact) _changes.Add((exit.Field | exit.FieldFlags, exit.Entry));
        if (_map.Yggdrasil is { } ygg) foreach (var departure in ygg.Departures.Values) _changes.Add((departure.Field, departure.Entry));
        foreach (var exit in WorldMapSeaObjectSet.Exits(program)) _changes.Add((exit.Field | exit.FieldFlags, exit.Entry));
        // A cutscene mode (8..18: its own set-up routine in the mode table) runs its own program state; the field its free
        // routine returns to is one of the map's exits.
        int arrivalMode = (arrival?.Mode ?? 1) & 0x7fff;
        if (arrivalMode >= 8 && arrivalMode < program.Modes.Length && program.Modes[arrivalMode].Update != program.Modes[1].Update)
        {
            _cutscene = WorldMapCutscene.Start(program, arrivalMode, _map, arrivalPosition);   // 8009d3d4: the arrival's +0x231e
            _changes.Add(WorldMapCutsceneRoutines.Destination(_cutscene));
        }
        // The party's sprite banks (party members 0..2: actors 1..3; the parked Gears: actors 4..6).
        PrepareBanks(banks);
    }

    private PresentationReceipt Receipt() => new(-1, -1, ++_sequence, 0);

    /// <summary>0x80091ba4..0x80091bb8 / 0x80072bd8: the map camera's projection, distance 0x460, pitch 0x260, projection 0x100
    /// (4096 to the turn, 64 units).</summary>
    private void CameraGeometry()
    {
        var program = _map.Program;
        Check(_scene.SetCameraGeometry(program.CameraDistance / 64f, Mathf.RadToDeg(2 * Mathf.Atan(112f / program.Projection)), 0, program.CameraPitch * 360f / 4096, 0), "camera geometry");
    }

    /// <summary>8008c364 -> 8008c28c: the map draws a party member whose in-Gear byte is set with its Gear sprite; no shadow.</summary>
    private readonly System.Collections.Generic.List<WorldMapQuad> _shadowQuads = new();
    /// <summary>The ground-shadow packets of the last drawn frame (800747dc).</summary>
    public System.Collections.Generic.IReadOnlyList<WorldMapQuad> ShadowQuads => _shadowQuads;
    private void PartyGraphics() { _field.GearGraphics = true; _field.GearShadowScale = 0; }

    /// <summary>Mode init 0x80071cdc: graphics, the leader's sprite (the campaign's party slot 0), the arrival place
    /// (<see cref="WorldMapArrivalRoutine"/>: entry 80070cfc, first loop pass 800723d4), camera, fade, music.</summary>
    public void Start(XenoWorld world, int position, WorldMapArrival? arrival)
    {
        PartyGraphics();
        Character(world, "1", 0);
        foreach (int slot in _gearSlots) MapGear(world, slot);
        var start = arrival ?? new WorldMapArrival(0, 1); int mode = start.Mode & 0x7fff;
        if (_cutscene != null)
        {
            if (mode != _cutscene.Mode) throw new InvalidOperationException($"The map was bound for cutscene mode {_cutscene.Mode}, not {mode}.");
            StartCutscene(world); return;
        }
        // 80070cfc: mode 0 installs the program's debug default (80070d50..80070ef4); modes 8..18 run their own set-up routine
        // on the map record of their own (mode table 0x8009a058, records 0x8009b58c + mode * 8), see WorldMapCutscene.
        var routines = _map.Program.Modes[Math.Min(mode, _map.Program.Modes.Length - 1)];
        if (mode == 0 || mode >= _map.Program.Modes.Length || routines.Update != _map.Program.Modes[1].Update)
            throw new NotSupportedException($"World-map mode {mode} (+0x2320 {start.Mode:x4}, update {routines.Update:x8}) is not the playable map (update {_map.Program.Modes[1].Update:x8}); its routine is not converted.");
        Arrive(world, position, start);
        // 80072488: the clouds (800863e0) before the effects (80072928), from the campaign's generator.
        _owner.StartClouds(world.NextRandom);
        _owner.StartEffects(mode);
        // 80072508: the set-up's 80097bc0 starts the chunk window at the arrival place 8009c5ac.
        _trees = new WorldMapTrees(_map); var place = _owner.Arrival!.Value; _trees.Keep(place.X, place.Z);
        // Slots 9 and 10 (80091430, 80091b54) are the map's camera: the scene draws from the view they build each frame
        // (WorldMapCamera), so the engine's follow camera and orbit control are not used.
        _owner.StartCamera(_travelMode, _owner.Arrival!.Value.Heading);
        CameraGeometry(); _scene.SetCameraScriptMode(true); PresentCamera(); PresentFader(_owner.FadeLevel, _map.Program.FadeBlend);   // 0x800923dc: the fader opens the map at 0xf8
    }

    /// <summary>The arrival (80070f5c 80073300 travel mode with the program's bss still zero; 800723d4 the place) and the
    /// player task's init (8008a3e0..8008a410: the place, the ground height 80093978, the heading 8009c584; then
    /// 8008a4e0..8008a514 stores the saved place +0x1820/22/24).</summary>
    private void Arrive(XenoWorld world, int position, WorldMapArrival arrival)
    {
        bool mounted = false;
        for (int slot = 0; slot < 3; slot++) mounted |= world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { Mounted: true };
        _travelMode = world.WorldMap.EntryTravelMode(mounted);
        var place = WorldMapArrivalRoutine.Resolve(world.WorldMap, _map, position, arrival.CameraYaw, (arrival.Mode & 0x8000) != 0, _travelMode);
        // A map battle returns to the retained map (TitleLoop keeps it suspended under the battle), as retail restores its
        // saved block (8007565c); a fresh load with the bit has no block to restore.
        if (place.Source == WorldMapArrivalSource.BattleReturn) throw new InvalidOperationException($"World-map arrival mode {arrival.Mode:x4} returns from a battle, but no map block was kept.");
        if (!_scene.Actors.TryGetValue(_scene.PlayerId, out var leader)) throw new InvalidOperationException("The map has no party leader actor.");
        // An unplaced arrival (travel mode 0, 3 or 6) keeps the program's cleared place: the origin.
        var at = new Vector3(place.X / 4096f / 64f, 0, -place.Z / 4096f / 64f); var ground = _scene.SurfacePosition(at);
        if (ground.Ok) at.Y = ground.Position.Y;
        leader.Position = at;
        _scene.UpdateCharacterDirection(_scene.PlayerId, false, (place.Heading & 0xfff) * Mathf.Tau / 4096);
        _owner.Arrival = place;
        world.WorldMap.Saved[0] = (ushort)(place.X >> 12); world.WorldMap.Saved[1] = (ushort)(place.Z >> 12); world.WorldMap.Saved[2] = (ushort)place.Heading;
    }

    /// <summary>A cutscene mode's start: no party is drawn and the pad drives the mode's tasks, not the party (the set-up
    /// registers no party task); the camera is the mode's camera record each frame (script mode), at the program's
    /// projection 0x100; the map music is not started (the set-ups do not call 800725d8).</summary>
    private void StartCutscene(XenoWorld world)
    {
        // 800721e4 / 80038428: the record's sound-effect set (map file b+6), registered for the tasks' sound calls.
        // 8003fa38: the routines draw from the campaign's one generator.
        _cutscene!.Random = world.NextRandom;
        _cutscene.StartClouds(world.NextRandom);
        // 1f8000aa: the cutscene routines' scratch writes are not tracked, so the next module sees it unknown.
        world.ScratchPlaceY = null;
        if (_cutscene.SoundSetRegistered) _soundSet = _music.Sound.RegisterSet(_music.MapFile(_cutscene.SoundSetFile));
        // 80037fd8 / 80039850 / 80039a80: a set-up that loads the record's bank (b+4) and opens its music (b+5) plays it at
        // its volume; the others keep the field's music playing.
        if (_cutscene.MusicFile >= 0)
        {
            if (_cutscene.MusicBankFile != 4 || _cutscene.MusicFile != 5) throw new InvalidOperationException($"Cutscene mode {_cutscene.Mode} plays map files b+{_cutscene.MusicBankFile} / b+{_cutscene.MusicFile}, not the record's music.");
            _music.Sound.PlayMusic(_music.Sequence, _music.Bank); _music.Sound.FadeMusic(_cutscene.MusicVolume, 0);
        }
        foreach (string actor in new[] { "1", "2", "3" }) if (_scene.Actors.TryGetValue(actor, out var hidden)) hidden.Visible = false;
        _scene.SetControlEnabled(false);
        CameraGeometry();
        _scene.SetCameraScriptMode(true);
        PresentCutscene();
    }

    /// <summary>One frame of a cutscene mode: the frame loop 800712d0 with the pad, then the camera and fader it drew; when
    /// the loop ends (8009d554 = 0) with exit code 0 the free routine names the field (80071108).</summary>
    private void CutsceneFrame(XenoWorld world, WorldMapCutscene cutscene)
    {
        if (_leaving) return;
        if (!cutscene.Ended) { cutscene.Advance(_field.Input.Buttons, _field.Input.Pressed); Sounds(cutscene); PresentCutscene(); }
        if (!cutscene.Ended) return;
        // The free routine stops every sound and releases the set (80039ff8, 8003852c).
        if (_soundSet is { } set) { _music.Sound.StopAllSounds(); _music.Sound.UnregisterSet(set.Handle); _soundSet = null; }
        if (cutscene.ExitCode != 0) throw new InvalidOperationException($"Cutscene mode {cutscene.Mode} ended with exit code {cutscene.ExitCode}; only 0 (to a field) is converted.");
        var exit = cutscene.Leave();
        Leave(world, exit.Field, exit.Entry);
    }

    /// <summary>The sound calls the cutscene's routines made this frame, through the one sound service on the record's set:
    /// start 80039e60 (identifier &lt;&lt; 16 | sound), level 8003a2e4, volume over ticks 8003a3b8. The effect emitter's start
    /// (80089160) has no drawn effect yet (map effect groups, metadata +0x18, are not decoded).</summary>
    private void Sounds(WorldMapCutscene cutscene)
    {
        foreach (var call in cutscene.Calls)
        {
            // The map's effect emitters (80089160 start, 800894c8 stop, 80089514 release) have no drawn effect yet.
            if (call.Routine is WorldMapCutsceneRoutines.EmitterStart or WorldMapCutsceneRoutines.EmitterStop or WorldMapCutsceneRoutines.EmitterRelease) continue;
            // 8003a89c: the music's volume over frames.
            if (call.Routine == WorldMapCutsceneRoutines.MusicVolume) { _music.Sound.FadeMusic(call.Arguments[0], call.Arguments[1]); continue; }
            var set = _soundSet ?? throw new InvalidOperationException($"Cutscene mode {cutscene.Mode} calls sound routine {call.Routine:x8} without a registered set.");
            var a = call.Arguments;
            switch (call.Routine)
            {
                case WorldMapCutsceneRoutines.SoundStart: _music.Sound.PlaySetSound(set.Identifier, a[0]); break;
                case WorldMapCutsceneRoutines.SoundStartFixed: _music.Sound.PlayFixedSetSound(set.Identifier, a[0]); break;
                case WorldMapCutsceneRoutines.SoundVolume: _music.Sound.SetSetSoundLevel(set.Identifier, a[0], a[1]); break;
                case WorldMapCutsceneRoutines.SoundFade: _music.Sound.SetSetSoundVolume(set.Identifier, a[0], a[1], a[2]); break;
                default: throw new NotSupportedException($"Cutscene mode {cutscene.Mode}: call {call.Routine:x8} has no presentation.");
            }
        }
    }

    /// <summary>The view the draw task's terrain draw takes from the camera record (x and z relative to the target, y absolute;
    /// 64 map units to a scene unit, y and z negated): draw form 0 (80097440, 8009d144 = 0) stands at the record's eye and
    /// turns by the angles (RotMatrixX/Y/Z of -pitch, -yaw, -roll, 8004ae4c / 8004afec / 8004b18c), so it looks along
    /// (sin yaw cos pitch, -sin pitch, cos yaw cos pitch); form 1 (80097244) aims from the eye at the record's second point.
    /// The fader tile: abr 1 adds the level, abr 2 subtracts it.</summary>
    private const string CloudsKey = "worldmap.clouds";

    private void PresentCutscene()
    {
        // The draws subtract the camera target 8009be28 (800848f4 reads it as the origin), so the record's x and z are relative
        // to the target (the focus while the overlook view holds it there; the flight moves it).
        var cutscene = _cutscene!;
        ShowView(cutscene.Target, cutscene.Camera, cutscene.Pitch, cutscene.Yaw, cutscene.DrawForm);
        ShowCentre(cutscene.CentreY);
        PresentTerrain(cutscene.Target[0] >> 12, cutscene.Target[2] >> 12);
        PresentInstances(cutscene.Instances, null, cutscene.DrawBuffer, index => WorldMapLandmarkCull.Drawn(_map, cutscene.Instances, index, cutscene.View, cutscene.Target[0] >> 12, cutscene.Target[2] >> 12, _map.Program.Projection, cutscene.CentreY));
        // The packets the cutscene's draw task linked (80089748, 80089c78 with retail's view 8009c808, the view the scene's
        // camera stands at), so they stand at their depth in that frame.
        if (cutscene.Effects != null) PresentParticles(cutscene.Packets, cutscene.CentreY);
        PresentQuads("worldmap.trees", WorldMapQuad.InDrawOrder(cutscene.TreeQuads), cutscene.CentreY);
        PresentQuads(CloudsKey, cutscene.CloudQuads, cutscene.CentreY);
        if (cutscene.SkyDrawn) PresentSky(cutscene.View, cutscene.Yaw, cutscene.CentreY); else _scene.HideScreenPolygons(SkyKey);
        PresentFader(cutscene.FadeLevel, cutscene.FadeBlend);
    }

    /// <summary>The fader tile 800923a8 / 800925a0 (POLY_G4 over the 320 x 216 frame, every corner the level): with draw mode
    /// abr 8009cca4 1 it adds the level to the frame, with 2 it subtracts it.</summary>
    private void PresentFader(int level, int abr)
    {
        var blend = abr switch
        {
            1 => CanvasItemMaterial.BlendModeEnum.Add, 2 => CanvasItemMaterial.BlendModeEnum.Sub,
            var other => throw new InvalidOperationException($"Fader draw mode abr {other} (8009cca4) is not converted."),
        };
        float shown = level / 255f;
        var error = _scene.SetScreenColorEffect(new Color(shown, shown, shown, 1), 1, blend, releaseWhenZero: true);
        if (error != Error.Ok) throw new InvalidOperationException("The map fader was refused: " + error);
        // The GPU draws the tile at the level linked this frame: the picture shown now carries it, with no easing toward it.
        if (level != 0) _scene.ScreenEffect.Color = new Color(shown, shown, shown, 1);
    }

    /// <summary>The landmark instances as the draw 800848f4 places them: an instance whose +0 is set is skipped; its rotation
    /// with the translation (x, y, -z) is composed with the instance it hangs from (CompMatrix of the parent's rotation and
    /// place). The scene's axes are the retail draw's with y negated (64 units to one): basis S.R.S with S = diag(1, -1, 1),
    /// origin (x, -y, z) / 64, the convention the map document places the landmarks in; their packets as the draw buffer
    /// <paramref name="drawBuffer"/> holds them (<see cref="PresentPackets"/>). <paramref name="only"/> limits the
    /// pass to the instances the playable map's object tasks own (the Yggdrasil's own instances follow its hull).</summary>
    /// <para><paramref name="drawn"/> is 800848f4's test of the instance's projected origin (<see cref="WorldMapLandmarkCull"/>).</para>
    private readonly HashSet<int> _shownChunks = new();
    /// <summary>The terrain chunks the draw 800983a0 draws this frame (<see cref="WorldMapScene.TerrainWindow"/>) shown, every
    /// other chunk hidden; a window cell past the record's edge shows the wrapped chunk a map width / depth over.</summary>
    private void PresentTerrain(int targetX, int targetZ)
    {
        var record = _map.Program.MapRecords[_map.Configuration];
        if (record.ChunksX != 16 || record.ChunksZ != 16) throw new NotSupportedException($"World-map record {_map.Configuration} is {record.ChunksX} x {record.ChunksZ} chunks; the terrain is laid out 16 x 16 (WorldMapScene.BuildTerrain).");
        var shown = new HashSet<int>();
        foreach (var (chunk, shiftX, shiftZ) in WorldMapScene.TerrainWindow(targetX, targetZ, record.ChunksX, record.ChunksZ))
        {
            if (!_scene.Actors.TryGetValue(WorldMapScene.TerrainObject(chunk).ToString(CultureInfo.InvariantCulture), out var node)) throw new InvalidOperationException($"Terrain chunk {chunk} has no scene object.");
            node.Visible = true; node.Position = new Vector3(shiftX * record.ChunksX * 2048, 0, -shiftZ * record.ChunksZ * 2048) / 64f; shown.Add(chunk);
        }
        foreach (int chunk in _shownChunks) if (!shown.Contains(chunk) && _scene.Actors.TryGetValue(WorldMapScene.TerrainObject(chunk).ToString(CultureInfo.InvariantCulture), out var node)) node.Visible = false;
        if (_shownChunks.Count == 0)
            for (int chunk = 0; chunk < 256; chunk++)
                if (!shown.Contains(chunk) && _scene.Actors.TryGetValue(WorldMapScene.TerrainObject(chunk).ToString(CultureInfo.InvariantCulture), out var node)) node.Visible = false;
        _shownChunks.Clear(); _shownChunks.UnionWith(shown);
    }

    private void PresentInstances(WorldMapLandmarkInstance[] instances, IReadOnlyList<int>? only, int drawBuffer, Func<int, bool> drawn)
    {
        static (Basis Basis, Vector3 Origin) Local(WorldMapLandmarkInstance instance)
        {
            var r = instance.Rotation;
            var basis = new Basis(new Vector3(r.M00, r.M10, r.M20) / 4096f, new Vector3(r.M01, r.M11, r.M21) / 4096f, new Vector3(r.M02, r.M12, r.M22) / 4096f);
            return (basis, new Vector3(instance.X, instance.Y, -instance.Z));
        }
        var flip = new Basis(new Vector3(1, 0, 0), new Vector3(0, -1, 0), new Vector3(0, 0, 1));
        for (int at = 0; at < (only?.Count ?? instances.Length); at++)
        {
            int index = only?[at] ?? at;
            if (!_scene.Actors.TryGetValue((100 + index).ToString(CultureInfo.InvariantCulture), out var node)) continue;
            var instance = instances[index];
            if (instance.Hidden != 0 || !drawn(index)) { node.Visible = false; continue; }
            var (basis, origin) = Local(instance);
            if (instance.Parent >= 0)
            {
                var (parentBasis, parentOrigin) = Local(instances[instance.Parent]);
                origin = parentBasis * origin + parentOrigin; basis = parentBasis * basis;
            }
            // A model scaled to nothing (the wake's first frames, ScaleMatrix by 0) draws nothing.
            if (Mathf.IsZeroApprox(basis.Determinant())) { node.Visible = false; continue; }
            node.Visible = true;
            PresentPackets(node, index, instance.Packets, drawBuffer);
            node.Basis = flip * basis * flip; node.Position = new Vector3(origin.X, -origin.Y, origin.Z) / 64f;
        }
    }

    /// <summary>80071c7c..80071c84 keep b+6 at 8009d3c8; 80072108..80072144 load it into [8006259c]; 800725a0..800725a4 register it.</summary>
    private static readonly (long Address, uint Code)[] PlayableSoundSet =
        [(0x80071c7c, 0x24420006), (0x80071c84, 0xac22d3c8), (0x80072108, 0x8c84d3c8), (0x80072144, 0xac22259c), (0x800725a0, 0x8c84259c), (0x800725a4, 0x0c00e10a)];

    /// <summary>One map frame (update 0x80072238): the party task, the movers and the map loop's checks.</summary>
    public void Frame(XenoWorld world)
    {
        if (_cutscene is { } cutscene) { CutsceneFrame(world, cutscene); return; }
        if (_paused) { PauseFrame(world); return; }
        if (_leaving || _battle) return;
        UpdateLeader();
        Step(world);
        // The Yggdrasil's music calls (8003a89c on the playing piece; 800767d4 the record's piece b+7 or b+5 from the start at 0x7f).
        if (_owner.Ship is { } yggdrasil)
            foreach (var (routine, a, b) in yggdrasil.MusicCalls)
                if (routine == WorldMapShip.MusicVolume) _music.Sound.FadeMusic(a, b);
                else { _music.Sound.PlayMusic(_music.MapFile(a), _music.Bank); _music.Sound.FadeMusic(0x7f, 0); }
        // Arrival mode 5's sound (80090340: 80039e60 on the record's set, the playable set-up's [8006259c] = map file b+6,
        // 80072104..80072144, registered at 800725a4).
        if (_owner.Departure is { } sequence)
            foreach (var call in sequence.Calls)
                if (call.Routine == WorldMapCutsceneRoutines.SoundStart)
                {
                    foreach (var (address, code) in PlayableSoundSet)
                        if (_map.Program.Code(address) != code) throw new System.IO.InvalidDataException($"Unverified playable sound set: {address:x8} holds {_map.Program.Code(address):x8}, expected {code:x8}.");
                    _soundSet ??= _music.Sound.RegisterSet(_music.MapFile(6));
                    _music.Sound.PlaySetSound(_soundSet.Value.Identifier, call.Arguments[0]);
                }
        // The draw task (slot 14) after the movers, in its order: 80089748 and 80089c78 (80071a98 / 80071aa0, with the scene
        // camera's view), the landmark draw 800848f4 over the object tasks' instances (80071ac0), then the draw clock (80071b44).
        // Slots 9 and 10 after the movers (the held pad turns the heading by L1/R1), then the draw task's view 80097440.
        _owner.CameraFrame(_field.Input.Buttons, _owner.Arrival!.Value.Heading);
        if (_owner.Ship is { } turning) TurnParts(turning); else if (_owner.Departure is { } departing) TurnParts(departing);
        PresentCamera();
        var camera = _owner.Camera!;
        // The draw task projects about the GTE offset the previous pass set (8007199c after the runner).
        int centre = _owner.ScreenOffset?.ProjectedY ?? SceneCentreY;
        _owner.DrawEffects(world.NextRandom, camera.View, camera.Target[0] >> 12, camera.Target[2] >> 12, centre);
        world.ScratchPlaceY = _owner.ScratchPlaceY;
        PresentParticles(_owner.Packets, centre);
        // 8008615c (80071ab0): the trees with the same view; 800980d4 (80071ad0) then keeps their window at the target.
        _treeQuads.Clear();
        _trees!.Draw(camera.View, camera.Roll, camera.Target[0] >> 12, camera.Target[2] >> 12, _map.Program.Projection, centre, WorldMapTrees.Cue(_map), _treeQuads);
        _trees.Keep(camera.Target[0], camera.Target[2]);
        PresentQuads("worldmap.trees", WorldMapQuad.InDrawOrder(_treeQuads), centre);
        // 800747dc (80071ab8): the ground shadows the movers registered this frame (80074794).
        _owner.Shadows.Draw(_map, camera.View, camera.Target[0], camera.Target[2], world.WorldMap.YggdrasilHeading, centre, _shadowQuads);
        PresentQuads("worldmap.shadows", _shadowQuads, centre);
        // 80071b60: the clouds (80086798, its hook the mover 80086700) at the end of the draw task.
        _owner.DrawClouds(centre); PresentQuads(CloudsKey, _owner.CloudQuads, centre);
        // 80071b50 / 80071b58: the sky's horizon (80073b04) and gradient (800737ec).
        PresentSky(camera.View, camera.Yaw, centre);
        // Slot 0's fader 800925a0 links its full-screen tile at the ordering table's nearest slot (80092840..8009289c).
        PresentFader(_owner.FadeLevel, _map.Program.FadeBlend);
        // The playable map does not keep the draw buffer 8009d7f0; the object tasks' writer sets both buffers alike.
        if (_owner.SeaObjects is { } objects) PresentInstances(objects.Instances, objects.Owned, 0, index => WorldMapLandmarkCull.Drawn(_map, objects.Instances, index, camera.View, camera.Target[0] >> 12, camera.Target[2] >> 12, _map.Program.Projection, centre));
        _owner.Surface.Advance();
        // 8008fef8..8008ff38: a scripted departure names its field when it is done.
        if (_owner.DepartureFinished != 0 && _owner.Departure is { } ship) { Leave(world, ship.Departure.Field, ship.Departure.Entry); return; }
        // 80071774..80071858: a chosen formation starts the battle with entry mode 0 (8005954c); the map resumes at the
        // same place afterwards (arrival bit 0x8000).
        if (_owner.Formation >= 0)
        {
            _field.BattleEntry.Selected = BattleEntryMode.Encounter;
            _music.Sound.HoldMusic(); _music.Sound.PlayMusic(_music.BattleSequence, null);
            // 80075e7c copied the region's block to the formation buffer 800658dc; the battle reads its formation there.
            // The battle is named by the map (the block carries the formations).
            // 80071814..80071858: the in-Gear bytes are copied to +0x183c.. as the battle is chosen (the return's 80075d4c
            // compares against them).
            WorldMapEncounters.CopyGearBytes(world);
            var requested = _field.RequestBattle(world, TitleLoop.WorldMapField, _owner.Formation, true, 0, 0, Receipt(), () => Returned(world), _map.Regions[_owner.Region].Block, starterMusic: true);
            if (requested != true) throw new InvalidOperationException($"The map battle {_owner.Source:x}:{_owner.Formation} could not start ({(requested == null ? "invalid" : "busy")}).");
            _battle = true; return;
        }
        Exits(world);
        // 8008f918..8008f980: once the party sits in its Gears every present member is drawn as its Gear (8008c28c).
        // 80075d4c: after L2+R2 the party stands where its Gears were and walks; the leader is drawn on foot again.
        // 8008e7d4: the Gears went aboard; the hull is drawn and the party rides inside it (WorldMapTasks.Step).
        if (_mounted && _owner.Mounted == 0 && _owner.Aboard) _mounted = false;
        if (_mounted && _owner.Mounted == 0)
        {
            _mounted = false;
            // The leader is drawn on foot again first: the party character binding (field OP16) stands a character at the
            // scene's entry, so the owner's place is applied after it (the map draws the leader where task 1 keeps it).
            Character(world, "1", 0);
            var at = new Vector3(_owner.X / 4096f / 64f, 0, -_owner.Z / 4096f / 64f); var ground = _scene.SurfacePosition(at);
            if (ground.Ok) at.Y = ground.Position.Y;
            if (_scene.SetActorPosition(_scene.PlayerId, at) != Error.Ok) throw new InvalidOperationException("The party leader could not stand where its Gear was.");
        }
        if (!_mounted && _owner.Mounted == 1)
        {
            _mounted = true;
            for (int slot = 1; slot < 3; slot++) if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot) Character(world, (slot + 1).ToString(CultureInfo.InvariantCulture), slot);
            Character(world, "1", 0);
        }
        // Party slots 1 and 2 (actors 2 and 3): the party graphics draw a slot whose in-Gear byte is set as its Gear (8008c28c),
        // otherwise its member on foot (task 2 / 3, 8008b2bc); the actor's bank follows each change of the byte.
        if (!_owner.Aboard)
            for (int slot = 1; slot < 3; slot++)
            {
                if (world.PartyIdentity(slot) == XenoWorld.EmptyPartySlot) { _slotRides[slot] = null; continue; }
                bool rides = WorldMapEncounters.InGear(world, slot);
                if (_slotRides[slot] == rides) continue;
                _slotRides[slot] = rides; Character(world, (slot + 1).ToString(CultureInfo.InvariantCulture), slot);
                PlaceParty(world);
            }
        PauseCheck(world);
    }

    /// <summary>The last in-Gear byte each party slot's actor was bound for.</summary>
    private readonly bool?[] _slotRides = new bool?[3];

    /// <summary>The return from a map battle. The set-up runs again, whose terrain window start sets the draw clock to 0
    /// (80072548 -> 80097d38), and registers the fixed slots' resume routines (80072784..80072840, <see cref="WorldMapEncounters.ResumeTasks"/>):
    /// slot 0's is the fader's init 800923a8 (level 0xf8, the fade in, as at the map's start); slot 12's 80092be4 and slot 13's
    /// 80092df8 reopen the name and message windows with 8009bd24 / 8009ce68 = -1, which the party already showed (the battle
    /// starts only outside every exit and message region, 80071774); slot 14's 80071a50 returns 1. Slot 8's 800907c4 hangs
    /// landmark instances 2 and 3 from instance 0 again (800848b4) for the Yggdrasil's spinning parts task 800907f4, whose
    /// spin the map does not draw.</summary>
    private void Returned(XenoWorld world)
    {
        // 80072424..8007242c: 8007565c restores the map's tasks, then 80075d4c regroups any slot the battle seated or unseated
        // against the bytes copied as the battle began (80071814..80071858); the resume routines run after it.
        _owner.Regroup(world);
        _battle = false; _owner.ReturnFromBattle();
        // Slot 0 resumes with the fader's init 800923a8: level 0xf8, then the fade in with the set-up's step 4 and abr 2.
        PresentFader(_owner.FadeLevel, _map.Program.FadeBlend);
        _music.Sound.ResumeHeldMusic();
    }

    private void Leave(XenoWorld world, int target, int entry)
    {
        if (!_changes.Contains((target, entry))) throw new InvalidOperationException($"The map has no exit to {target}:{entry}.");
        Prompt(world, -1);
        // The map's field change serves the field program's entry values (80070868): mode 2 over 0x20 frames. Every leave
        // (80071160..8007118c, the departures 8008ff38 / 80090210 / 800905bc, the cutscenes' free routines) stores the camera
        // yaw 8009bd3a at 8006f950, and the field's start writes variable 8 (8006ef6c) = that half >> 9 (80078064..8007808c);
        // variable 4 (8006ef68) = 8009bd0c + 0x400 (800711a4), the map's own field number. Nothing on the map writes
        // variable 6 (8006ef6a): it keeps the last field's record step's facing.
        int yaw = _cutscene?.Yaw ?? _owner.Camera?.Yaw ?? throw new InvalidOperationException("The map leaves without the camera whose yaw 8009bd3a it stores.");
        if (_field.Transition.Phase != FieldTransitionPhase.Idle || !_field.RequestTransition(world, new(target, entry, 2, 0x20), Receipt(), null, (yaw & 0xffff) >> 9, false)) return;
        _leaving = true;
    }

    private void Prompt(XenoWorld world, int name)
    {
        if (name < 0) { if (_prompted) _scene.SetScreenPrompt("", false); _prompted = false; return; }
        if ((uint)name >= (uint)_map.Names.Length || _map.Names[name] is not { } text) throw new NotSupportedException($"World-map {_map.Configuration} name {name} is not plain text: {_map.LiveNames.GetValueOrDefault(name)}");
        _scene.SetScreenPrompt(text, true); _prompted = true;
    }

    /// <summary>The exit test 80094238 over the active mover's group (0 on foot, 1 Gear, 2 Yggdrasil): the first record
    /// containing the party shows its name (kinds 0, 2 and, for the movers, 4 show; a message region, kind 4, shows its
    /// text and leads nowhere); a contact exit leaves at once, a confirm exit on circle (on foot) or on the mover's
    /// confirm (8008c9b4 / 8008faac); a dock (kind 2) is the ship's own sequence.</summary>
    private void Exits(XenoWorld world)
    {
        // 8008faac after the dock (state 0x22): 8009d7cc = 0 leaves through the record 8009d7d8 the circle was pressed in
        // (80071118..8007118c), wherever the hull now is.
        if (_owner.Ship is { Docked: true, DockExit: { } dock }) { Leave(world, dock.Field | dock.FieldFlags, dock.Entry); return; }
        // States 0x20..0x26 and 0x40 run no exit test (80094238): the shown name stays as it was.
        if (_owner.Ship is { State: >= 0x20 and <= 0x26 or 0x40 }) return;
        if (SeaObjectExit(world)) return;
        int group = _owner.ExitGroup, record = group >= 0 ? _map.ExitAt(group, _owner.X, _owner.Z) : -1;
        if ((group, record) != _inside)
        {
            Prompt(world, -1); _inside = (group, record);
            if (record >= 0)
            {
                var shown = _map.ExitGroups[group][record];
                if (shown.Kind is WorldMapExitKind.Confirm or WorldMapExitKind.Message || group > 0 && shown.Kind == WorldMapExitKind.Dock) Prompt(world, shown.Name);
            }
        }
        if (record < 0) return;
        var exit = _map.ExitGroups[group][record];
        bool enter = exit.Kind switch
        {
            WorldMapExitKind.Contact => true,
            // On foot the player task's pad read (80090a84) returned 1 and holds phase 0x40 (8008a854) until the map leaves.
            WorldMapExitKind.Confirm => group == 0 ? _owner.Leader is { State: 0x40 } : _owner.Confirmed == 1,
            _ => false,
        };
        if (enter) Leave(world, exit.Field | exit.FieldFlags, exit.Entry);
    }

    /// <summary>800758c0, the map loop's menu path (80071890..800718e8) before the kernel menu: +0x1836 = 1 (the next arrival
    /// resumes at the saved place, 800733d8), +0x231c = (camera yaw 8009bd3a + 0x2000) &amp; 0x3fff, the in-Gear bytes copied
    /// to +0x183c.. (800758fc) and the body byte test (80075920..80075954). The saved place +0x1820..+0x1824 is the player
    /// task's, already stored each frame. tests/validate_worldmap_menu.py runs 800758c0..80075958.</summary>
    public void MenuOpening(XenoWorld world)
    {
        if (_cutscene != null) throw new InvalidOperationException("The map menu opened during a cutscene mode.");
        var program = _map.Program;
        program.ExpectMenuWords();
        world.WorldMap.Resume = 1;
        int yaw = (_owner.Camera ?? throw new InvalidOperationException("The map menu opened before the camera tasks started.")).Yaw;
        world.Resume.Camera = (yaw + 0x2000) & 0x3fff;
        WorldMapEncounters.CopyGearBytes(world);
        _keptBodyByte = _owner.MenuBodyByte(world);
    }
    /// <summary>8009d14c: the body byte 80059179 as the menu found it.</summary>
    private int _keptBodyByte;

    /// <summary>80075d0c..80075d2c, the menu's return: +0x1836 = 0 again, the body byte as it was (80075d28), then 80075d4c
    /// against the bytes copied at the opening (<see cref="WorldMapEncounters.Regroup"/>): the menu's Gear option (801e27f0)
    /// boards or leaves one member at a time, and each changed slot is regrouped on its own.</summary>
    public void MenuClosed(XenoWorld world)
    {
        world.WorldMap.Resume = 0; world.GearBodyByte = _keptBodyByte;
        _owner.Regroup(world);
    }
}
