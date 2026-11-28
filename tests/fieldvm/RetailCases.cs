// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// Runs the states produced by retail_field_cases.py (the original handlers in the MIPS sandbox) through the runtime
/// interpreter's Step and compares PC, variable bank, every slot, stack, flags and the yield / slot-ended globals.
/// </summary>
internal static class RetailCases
{
    private const int ActorCount = 4, Start = 0x200;

    /// <summary>The oracle's stand-ins for the systems the dialogue handlers consult (gates, disc, portraits, GTE point).</summary>
    private sealed class Host : UnboundFieldHost
    {
        public Host(int[] party) : base(party) { }
    }

    /// <summary>ratan2 over the disc's boot executable (set by the caller).</summary>
    public static Xeno.Battling.BattlingArctangent? Arctangent;

    /// <summary>800b2078..800b20b3 into the distortion owner: +0 active, +2 release, +4 frames, +8.. parameters, +0x20.. steps, +0x38/+0x3a phases.</summary>
    /// <summary>800b22e2..800b2339: the distance-light rows (FieldLighting).</summary>
    private static void LoadDistanceLights(FieldLighting light, byte[] block)
    {
        short Half(int address) => BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(address - 0x22e2));
        for (int row = 0; row < 3; row++)
        {
            light.DistanceActor[row] = Half(0x22e2 + 2 * row);
            for (int i = 0; i < 3; i++)
            {
                light.DistanceNear[row * 3 + i] = Half(0x22e8 + 8 * row + 2 * i); light.DistanceFar[row * 3 + i] = Half(0x2300 + 8 * row + 2 * i);
                light.DistanceAnchor[row * 3 + i] = Half(0x2324 + 8 * row + 2 * i);
            }
            light.DistanceRange[row] = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(0x2318 + 4 * row - 0x22e2));
        }
    }

    private static void LoadWarp(FieldScreenWarp warp, byte[] block)
    {
        warp.Active = BinaryPrimitives.ReadInt16LittleEndian(block); warp.Release = BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(2)); warp.Ticks = BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(4));
        for (int index = 0; index < FieldScreenWarp.Parameters; index++) { warp.Values[index] = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(8 + 4 * index)); warp.Steps[index] = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(0x20 + 4 * index)); }
        warp.PhaseX = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(0x38)); warp.PhaseY = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(0x3a));
    }

    private static byte[] _portraitFiles = [], _overlay = [];

    public static int Run(string path, string disc1)
    {
        using (var disc = Xeno.Disc.XenoDisc.OpenImage(disc1))
        {
            _overlay = Xeno.Disc.XenoDisc.Unpack(disc.DirectoryFile(Xeno.Disc.FieldVram.OverlayDirectory, Xeno.Disc.FieldVram.OverlayFile));
            _portraitFiles = _overlay[(int)(0x800ae1e0u - Xeno.Disc.FieldVram.OverlayBase)..];
        }
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int passed = 0, failed = 0;
        var perOpcode = new SortedDictionary<string, (int Pass, int Fail)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var code = Convert.FromHexString(item.GetProperty("code").GetString()!);
            string name = code[0] == 0xfe ? $"fe{code[1]:x2}" : $"{code[0]:x2}";
            string? mismatch;
            try { mismatch = Compare(item, code); }
            catch (Exception error) { mismatch = "threw " + error.Message; }
            var tally = perOpcode.GetValueOrDefault(name);
            if (mismatch is null) { passed++; tally.Pass++; }
            else
            {
                failed++; tally.Fail++;
                if (tally.Fail <= 2) Console.WriteLine($"MISMATCH {name} {Convert.ToHexStringLower(code)}: {mismatch}");
            }
            perOpcode[name] = tally;
        }
        Console.WriteLine($"retail cases: {passed} match, {failed} differ over {perOpcode.Count} opcodes ({string.Join(" ", perOpcode.Select(kv => $"{kv.Key}:{kv.Value.Pass}/{kv.Value.Pass + kv.Value.Fail}"))})");
        return failed == 0 ? 0 : 1;
    }

    private static string? Compare(JsonElement item, byte[] instruction)
    {
        var bitmap = Convert.FromHexString(item.GetProperty("bitmap").GetString()!);
        var file = new byte[FieldScript.EntryTable + ActorCount * 64 + 0x400];
        bitmap.CopyTo(file, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(FieldScript.ActorCountOffset), ActorCount);
        var entries = item.GetProperty("entries");
        for (int actor = 0; actor < ActorCount; actor++)
            for (int slot = 0; slot < 32; slot++)
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(FieldScript.EntryTable + (actor * 32 + slot) * 2), (ushort)entries[actor][slot].GetInt32());
        instruction.CopyTo(file, FieldScript.EntryTable + ActorCount * 64 + Start);
        var script = new FieldScript(file);
        var campaign = new ScriptVariables(0, 0x400); var field = new ScriptVariables(0x400, 0x400);
        var bank = new FieldVariableBank(campaign, field);
        var vars = Convert.FromHexString(item.GetProperty("vars").GetString()!);
        for (int offset = 0; offset < 0x800; offset += 2) bank.Write(offset, BinaryPrimitives.ReadUInt16LittleEndian(vars.AsSpan(offset)));
        var party = item.GetProperty("party").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var host = new Host(party) { Buttons = item.GetProperty("pad").GetInt32(), AccumulatedButtons = item.GetProperty("accumulated").GetInt32() };
        if (Arctangent is { } table) host.Atan2 = table.Atan2;
        var windows = item.GetProperty("windows");
        for (int index = 0; index < 4; index++)
        {
            var record = host.DialogueWindows[index]; var w = windows[index];
            record.Flags = (ushort)w.GetProperty("flags").GetInt32(); record.Closing = (short)w.GetProperty("closing").GetInt32(); record.Age = (ushort)w.GetProperty("age").GetInt32();
            record.State = (short)w.GetProperty("state").GetInt32(); record.Owner = (short)w.GetProperty("owner").GetInt32(); record.Actor = (short)w.GetProperty("actor").GetInt32();
            int Field(string name, int fallback) => w.TryGetProperty(name, out var value) ? value.GetInt32() : fallback;
            var text = record.Text; text.Initialise(0, 0, 0, 0, Field("lines", 0));
            text.Flags = (ushort)Field("text_flags", 0); text.Stop = (byte)Field("stop", 0); text.EndPending = (byte)Field("end", 0); text.Timer = (short)Field("timer", 0);
            record.PortraitShown = (byte)Field("pshown", 0); record.Portrait = (byte)Field("portrait", 0x80);
            record.Choice = (short)Field("choice", -1); record.ChoiceFirst = (short)Field("first", 0); record.ChoiceCount = (short)Field("count", 0); record.ChoiceCursor = (short)Field("cursor", 0);
        }
        host.DialogueWindows.OpenMask = (ushort)item.GetProperty("mask").GetInt32();
        var gates = item.GetProperty("gates").EnumerateArray().Select(e => e.GetInt64()).ToArray();
        host.DialogueSuppressed = gates[0] != 0 || gates[1] != 0 || gates[3] != 0xff;
        host.Movie.Request = (int)gates[4];
        host.DiscBusy = gates[0] != 0 || item.GetProperty("disc").GetInt64() != 0; // 8008a558
        host.PortraitFiles = _portraitFiles;
        host.Overlay = address => BinaryPrimitives.ReadUInt16LittleEndian(_overlay.AsSpan((int)((uint)address - Xeno.Disc.FieldVram.OverlayBase)));
        if (item.TryGetProperty("portraits", out var cache))
        {
            var portraits = host.DialogueWindows.Portraits;
            for (int slot = 0; slot < 3; slot++) { portraits.Ids[slot] = (short)cache.GetProperty("ids")[slot].GetInt32(); portraits.States[slot] = (short)cache.GetProperty("states")[slot].GetInt32(); portraits.Seconds[slot] = (short)cache.GetProperty("seconds")[slot].GetInt32(); }
            portraits.Cursor = cache.GetProperty("cursor").GetInt32();
        }
        host.ScreenPoint = (item.GetProperty("screen_point")[0].GetInt32(), item.GetProperty("screen_point")[1].GetInt32());
        host.DialogueBlock = Convert.FromHexString(item.GetProperty("block").GetString()!);
        if (item.TryGetProperty("directions", out var directions))
            for (int actor = 0; actor < ActorCount; actor++) { host.Actor(actor).Direction = (ushort)directions[actor][0].GetInt32(); host.Actor(actor).Direction106 = (ushort)directions[actor][1].GetInt32(); }
        var characters = item.GetProperty("characters").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        for (int slot = 0; slot < 3; slot++) host.Characters[slot] = characters[slot];
        host.Transition = (item.GetProperty("transition")[0].GetInt32(), item.GetProperty("transition")[1].GetInt32());
        if (item.TryGetProperty("sound", out var sound))
        {
            host.RecordedSound.MusicActive = sound.GetProperty("music_active").GetBoolean();
            host.RecordedSound.RequestedMusic = sound.GetProperty("requested").GetInt32();
            host.RecordedSound.Tracks = sound.GetProperty("tracks").GetInt32();
            host.DiscBusy = sound.GetProperty("busy").GetBoolean();
            if (sound.TryGetProperty("pending", out var pending))
            {
                host.RecordedSound.PendingMusic = pending.GetInt32(); host.RecordedSound.MusicStartVolume = sound.GetProperty("start_volume").GetInt32();
                host.RecordedSound.MusicBankLoading = sound.GetProperty("bank_loading").GetBoolean(); host.FieldRunning = sound.GetProperty("running").GetBoolean();
            }
        }
        bool pictures = item.TryGetProperty("pictures", out var picturesBefore);
        if (pictures) PictureWords.Load(host, picturesBefore);
        if (item.TryGetProperty("movie", out var movieBefore)) { MovieWords.Load(host.Movie, movieBefore); host.FieldRunning = movieBefore.GetProperty("running").GetBoolean(); }
        bool camera = item.TryGetProperty("camera", out var cameraHex);
        bool lifecycle = item.TryGetProperty("lifecycle", out var lifecycleHex);
        if (lifecycle)
        {
            var words = Convert.FromHexString(lifecycleHex.GetString()!);
            host.Control.ModuleExit = BinaryPrimitives.ReadInt32LittleEndian(words); host.Control.Running = BinaryPrimitives.ReadInt32LittleEndian(words.AsSpan(4)); host.Control.Ready = BinaryPrimitives.ReadInt32LittleEndian(words.AsSpan(0xc)); host.Control.Prepared = BinaryPrimitives.ReadInt32LittleEndian(words.AsSpan(8));
            host.Control.PlayerHold = item.GetProperty("hold").GetInt32();
            host.Control.Exit = BinaryPrimitives.ReadInt32LittleEndian(words.AsSpan(0x14));
            host.Control.BattlingExit = BinaryPrimitives.ReadInt32LittleEndian(words.AsSpan(0x10));
            var busy = item.GetProperty("busy");
            host.FieldBusy = gates[0] != 0 || busy[0].GetInt32() == -1 || busy[1].GetInt32() != 0;   // 800adb2c (the gates), 8004f308, 800adb90
            host.MusicStreaming = gates[0] != 0;                                                              // 800adb2c
            if (!item.TryGetProperty("sound", out _)) host.RecordedSound.PendingMusic = busy[0].GetInt32();   // 8004f308 (campaign cases set it again below)
            host.Control.Field = item.GetProperty("field").GetInt32();
            host.Control.TransitionMode = item.GetProperty("style")[0].GetInt32(); host.Control.TransitionTicks = item.GetProperty("style")[1].GetInt32();
            host.ControlledActor = item.GetProperty("controlled").GetInt32();
            for (int actor = 0; actor < ActorCount; actor++)
            {
                var m = item.GetProperty("motion")[actor]; var o = item.GetProperty("object")[actor]; var motion = host.Actor(actor);
                motion.Velocity = new Fixed3(m[0].GetInt32(), m[1].GetInt32(), m[2].GetInt32()); motion.Motion40 = new Fixed3(m[4].GetInt32(), m[5].GetInt32(), m[6].GetInt32());
                motion.ObjectC = o[0].GetInt32(); motion.Object14 = o[2].GetInt32();
            }
            var ambient = item.GetProperty("ambient");
            host.Lighting.AmbientRed = (byte)ambient[0].GetInt32(); host.Lighting.AmbientGreen = (byte)ambient[1].GetInt32(); host.Lighting.AmbientBlue = (byte)ambient[2].GetInt32();
            host.Camera.TrackHeight = item.GetProperty("track_height").GetInt32();
            if (item.TryGetProperty("camera_actor", out var cameraActor)) host.Camera.Actor = cameraActor.GetInt32();
            host.MenuDisabled = item.GetProperty("switches")[0].GetInt32() != 0; host.CompassHidden = item.GetProperty("switches")[1].GetInt32() != 0;
            if (item.TryGetProperty("warp", out var warpHex)) LoadWarp(host.Screen.Warp, Convert.FromHexString(warpHex.GetString()!));
            if (item.TryGetProperty("fade", out var fade)) { host.Screen.Loop = fade[0].GetInt32(); host.Screen.Hold = (short)fade[1].GetInt32(); }
        }
        if (item.TryGetProperty("screen", out var screenHex))
        {
            var screenBlock = Convert.FromHexString(screenHex.GetString()!);
            CameraRegisters.LoadScreen(host.Screen, host.Lighting, screenBlock);
            host.ButtonMask = BinaryPrimitives.ReadUInt16LittleEndian(screenBlock.AsSpan(0x7e));
        }
        if (camera) CameraRegisters.Load(host, Convert.FromHexString(cameraHex.GetString()!), item.GetProperty("release").GetInt32());
        if (item.TryGetProperty("stuck", out var stuck))
            for (int actor = 0; actor < ActorCount; actor++) { var w = host.Actor(actor); w.Previous = new Fixed3(stuck[actor][0].GetInt32(), stuck[actor][1].GetInt32(), stuck[actor][2].GetInt32()); w.StuckFrames = (short)stuck[actor][3].GetInt32(); }
        if (item.TryGetProperty("actor_colours", out var actorColours))   // script entity +fc..+101 (fe 9a)
            for (int actor = 0; actor < ActorCount; actor++) for (int i = 0; i < 6; i++) host.Actor(actor).Colours[i] = (byte)actorColours[actor][i].GetInt32();
        if (item.TryGetProperty("walk_saved", out var walkSaved)) host.Control.WalkKeptFlags = walkSaved.GetUInt32();   // 800b2350 (fe 68)
        if (item.TryGetProperty("rotation", out var rotation))
            for (int actor = 0; actor < ActorCount; actor++) host.Actor(actor).RotationY = (ushort)rotation[actor].GetInt32();
        if (item.TryGetProperty("positions", out var positions))
            for (int actor = 0; actor < ActorCount; actor++)
                host.Positions[actor] = new Fixed3(positions[actor][0].GetInt32(), positions[actor][1].GetInt32(), positions[actor][2].GetInt32());
        if (item.TryGetProperty("campaign", out var campaignWords))
        {
            host.Gold = campaignWords.GetProperty("gold").GetInt32(); host.RecruitedBits = campaignWords.GetProperty("recruited").GetInt32(); host.PartyFrameBits = campaignWords.GetProperty("frame").GetInt32();
            host.RecordedSound.PendingMusic = campaignWords.GetProperty("music_step").GetInt32();
            for (int id = 0; id < 11; id++)
            {
                var record = campaignWords.GetProperty("records")[id];
                host.Hp[id] = record[0].GetInt32(); host.MaxHp[id] = record[1].GetInt32(); host.Ep[id] = record[2].GetInt32(); host.MaxEp[id] = record[3].GetInt32(); host.Gears[id] = record[4].GetInt32(); host.WeightBase[id] = record[5].GetInt32(); host.WeightExtra[id] = record[6].GetInt32();
            }
            for (int gear = 0; gear < 20; gear++)
            {
                var record = campaignWords.GetProperty("gears")[gear];
                host.GearHp[gear] = record[0].GetInt64(); host.GearMaxHp[gear] = record[1].GetInt64(); host.GearFuel[gear] = record[2].GetInt32(); host.GearMaxFuel[gear] = record[3].GetInt32();
            }
            for (int category = 0; category < 5; category++)
                for (int index = 0; index < host.Items[category].Length; index++)
                { var slot = campaignWords.GetProperty("items")[category][index]; host.Items[category][index] = (slot[0].GetInt32(), slot[1].GetInt32()); }
        }
        if (item.TryGetProperty("commands", out var commandWords)) for (int id = 0; id < 11; id++) host.CommandFlags[id] = commandWords[id].GetInt32();
        if (item.TryGetProperty("resume", out var resumeWords))
        {
            var r = host.Menus.Resume; r.Field = resumeWords[0].GetInt32(); r.Camera = resumeWords[1].GetInt32(); r.Position = resumeWords[2].GetInt32(); r.Entry = resumeWords[3].GetInt32(); r.Music = resumeWords[4].GetInt32();
            host.Control.RecordFrozen = item.GetProperty("frozen").GetInt32() != 0;
        }
        if (item.TryGetProperty("distance", out var distanceHex)) LoadDistanceLights(host.Lighting, Convert.FromHexString(distanceHex.GetString()!));
        if (item.TryGetProperty("margins", out var margins)) { host.Control.ScreenMarginX = margins[0].GetInt32(); host.Control.ScreenMarginY = margins[1].GetInt32(); }
        if (item.TryGetProperty("start_frames", out var startFrames)) host.Control.StartFrames = startFrames.GetInt32();
        if (item.TryGetProperty("triggers", out var triggers))
        {
            host.TriggerBlock = Convert.FromHexString(triggers.GetString()!);
            for (int actor = 0; actor < ActorCount; actor++) host.Actor(actor).Height = (ushort)item.GetProperty("heights")[actor].GetInt32();
        }
        if (item.TryGetProperty("battle", out var battle))
            for (int slot = 0; slot < 3; slot++) host.InGear[slot] = battle.GetProperty("mounts")[slot].GetInt32() != 0;
        if (item.TryGetProperty("lights", out var lightsHex))
        {
            var words = Convert.FromHexString(lightsHex.GetString()!); var others = Convert.FromHexString(item.GetProperty("words21a0").GetString()!);
            for (int index = 0; index < host.Lighting.Matrices.Length; index++) host.Lighting.Matrices[index] = BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(2 * index));
            for (int index = 0; index < 6; index++) host.Lighting.Words21a0[index] = BinaryPrimitives.ReadInt16LittleEndian(others.AsSpan(2 * index));
        }
        int requestedBefore = item.TryGetProperty("battle_requested", out var requestedWord) ? requestedWord.GetInt32() : 0;
        host.Control.BattleRequested = requestedBefore != 0;
        if (item.TryGetProperty("seed", out var seed)) host.Random = new(seed.GetUInt32());
        bool particles = item.TryGetProperty("particles", out _);
        if (particles) { ParticleWords.Load(host.Particles, item); host.Pictures.ScriptRerun = item.GetProperty("rerun").GetInt32() != 0; }
        // Menu words (FieldMenus): the request 800adb64 is gates[3]; 8004f350, 80059171, 800b236c, 800b234c, campaign +0x2320.
        host.Menus.Request = (int)gates[3];
        int[] menuWords = item.TryGetProperty("menus", out var menuCase) ? menuCase.EnumerateArray().Select(e => e.GetInt32()).ToArray() : [0, 0, 0, 0xff, 0];
        host.Menus.Pending = menuWords[0]; host.Menus.Parameter = menuWords[1]; host.Menus.Mode = menuWords[2]; host.Menus.Override = menuWords[3]; host.Menus.ResumeEntry = menuWords[4];
        if (item.TryGetProperty("title", out var title))
        {
            host.Control.PauseDisabled = title[0].GetInt32(); host.Menus.ReturnFade = title[1].GetInt32(); host.Control.NextMode = title[2].GetInt32();
            int index = 0; foreach (var word in item.GetProperty("directories").EnumerateArray()) host.Directories[index++] = (short)word.GetInt32();
        }
        var vm = new FieldInterpreter(script, bank, host);
        if (item.TryGetProperty("words", out var stateWords))
        {
            host.Control.Word233C = (short)stateWords.GetProperty("w233c").GetInt32(); host.TravelFlags = stateWords.GetProperty("travel").GetInt32();
            if (stateWords.TryGetProperty("yggdrasil", out var yggdrasil)) for (int word = 0; word < 4; word++) host.Yggdrasil[word] = yggdrasil[word].GetInt32();
            host.PartyLockBits = stateWords.GetProperty("lock").GetInt32(); host.Control.TurnFlags = (byte)stateWords.GetProperty("flags").GetInt32();
            for (int word = 0; word < 3; word++) host.Control.TurnSteps[word] = (short)stateWords.GetProperty("steps")[word].GetInt32();
        }
        if (item.TryGetProperty("draw", out var draw)) { host.Control.DrawBoundary = draw[0].GetInt32(); vm.ObjectTurnX = (short)draw[1].GetInt32(); vm.ObjectTurnY = (short)draw[2].GetInt32(); vm.ObjectTurnZ = (short)draw[3].GetInt32(); }
        vm.Started = item.TryGetProperty("sound", out var soundWords) && soundWords.GetProperty("field_change").GetBoolean() || item.TryGetProperty("started", out var started) && started.GetInt32() != 0;   // 800adb1c (the snapshot's 0 otherwise)
        var entities = item.GetProperty("entities");
        for (int actor = 0; actor < ActorCount; actor++) Load(vm.Entities[actor], entities[actor]);
        MemWords.Load(host, item);
        vm.Select(0);
        vm.SlotEnded = item.GetProperty("ended").GetInt32() != 0;
        vm.Yielded = false;
        vm.Budget = 8;
        vm.DialoguesOpened = (int)gates[2];
        bool soundFrame = false;
        if (item.TryGetProperty("sources", out var sources))
        {
            // Positional sounds: the voice table 800afe88, listener 800b22e0, range 800b21ac, the entities' +0x10a/+0x10c/+0x10d.
            var voices = sources.GetProperty("voices");
            for (int voice = 0; voice < FieldSoundSources.Voices; voice++) { vm.SoundSources.Actor[voice] = (ushort)voices[voice * 2].GetInt32(); vm.SoundSources.Sound[voice] = (ushort)voices[voice * 2 + 1].GetInt32(); }
            vm.SoundSources.ListenerMode = sources.GetProperty("listener").GetInt32(); vm.SoundSources.Range = sources.GetProperty("range").GetInt32();
            host.ControlledActor = sources.GetProperty("controlled").GetInt32();
            var fields = sources.GetProperty("entity_sound");
            for (int actor = 0; actor < ActorCount; actor++) { vm.Entities[actor].SoundId = (ushort)fields[actor][0].GetInt32(); vm.Entities[actor].SoundVolume = (byte)fields[actor][1].GetInt32(); vm.Entities[actor].SoundMode = (byte)fields[actor][2].GetInt32(); }
            var screen = sources.GetProperty("screen_x");
            for (int actor = 0; actor < ActorCount; actor++) host.ScreenX[actor] = screen[actor].GetInt32();
            soundFrame = sources.GetProperty("frame").GetBoolean();
        }
        if (soundFrame) vm.SoundSources.Frame(vm);
        else if (item.TryGetProperty("frame", out var pictureFrame) && pictureFrame.GetBoolean()) host.Pictures.Frame(host);   // 800920d8, 800757f8
        else vm.Step();
        if (item.TryGetProperty("observer_frame", out var observerFrame) && observerFrame.GetBoolean())   // fe b1, then 800a84c0 with the case's counter, blink row and drawn view heading
        {
            var hud = host.Pictures.Observer ?? throw new InvalidOperationException("fe b1 built no observer tiles.");
            var words = picturesBefore.GetProperty("observer"); host.Pictures.ObserverCounter = words.GetProperty("counter").GetInt32(); hud.Blink = words.GetProperty("blink").GetInt32();
            host.Camera.DrawnViewHeading = BinaryPrimitives.ReadInt16LittleEndian(Convert.FromHexString(cameraHex.GetString()!).AsSpan(0x10e));
            hud.Frame(ref host.Pictures.ObserverCounter, host.Camera.DrawnViewHeading, host.Camera.EyeDrawn, host.Camera.TargetDrawn, host.Ratan2);
        }
        if (instruction[0] == 0xc6 && vm.Budget != 8 + 0x20) return $"budget {vm.Budget}";
        var after = item.GetProperty("after");
        if (after.TryGetProperty("budget", out var budget) && budget.GetInt32() != vm.Budget) return $"budget retail {budget.GetInt32()}, runtime {vm.Budget}";
        if (camera)
        {
            string? difference = CameraRegisters.Diff(host, Convert.FromHexString(cameraHex.GetString()!), Convert.FromHexString(after.GetProperty("camera").GetString()!), after.GetProperty("release").GetInt32());
            if (difference is not null) return "camera " + difference;
            if (lifecycle && after.GetProperty("hold").GetInt32() != (short)host.Control.PlayerHold) return $"800b2176 retail {after.GetProperty("hold").GetInt32()}, runtime {host.Control.PlayerHold}";
            if (lifecycle && ((after.GetProperty("switches")[0].GetInt32() != 0) != host.MenuDisabled || (after.GetProperty("switches")[1].GetInt32() != 0) != host.CompassHidden)) return "menu / compass switch";
            if (lifecycle) {
            if (after.GetProperty("switches")[0].GetInt32() > 1 || after.GetProperty("switches")[1].GetInt32() > 1) return "menu / compass byte is not 0/1";
            var lifecycleAfter = Convert.FromHexString(after.GetProperty("lifecycle").GetString()!); var lifecycleBefore = Convert.FromHexString(lifecycleHex.GetString()!);
            // 800adbe8 stays; 800adbd8 (+0), 800adbdc (+4), 800adbe0 (+8) and 800adbe4 (+0xc) are FieldControl's.
            if (BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(0x10)) != host.Control.BattlingExit) return $"800adbe8 retail {BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(0x10))}, runtime {host.Control.BattlingExit}";
            if (BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter) != host.Control.ModuleExit) return $"800adbd8 retail {BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter)}, runtime {host.Control.ModuleExit}";
            if (BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(4)) != host.Control.Running || BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(8)) != host.Control.Prepared || BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(0xc)) != host.Control.Ready)
                return $"800adbdc/800adbe0/800adbe4 retail {BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(4))}/{BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(8))}/{BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(0xc))}, runtime {host.Control.Running}/{host.Control.Prepared}/{host.Control.Ready}";
            if (BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(0x14)) != host.Control.Exit) return $"800adbec retail {BinaryPrimitives.ReadInt32LittleEndian(lifecycleAfter.AsSpan(0x14))}, runtime {host.Control.Exit}";
            if (after.GetProperty("field").GetInt32() != host.Control.Field) return $"8004f34c retail {after.GetProperty("field").GetInt32():x}, runtime {host.Control.Field:x}";
            if (after.GetProperty("style")[0].GetInt32() != host.Control.TransitionMode || after.GetProperty("style")[1].GetInt32() != host.Control.TransitionTicks) return "leaving style 800b0048 / 800afd14";
            var ambientAfter = after.GetProperty("ambient");
            if (ambientAfter[0].GetInt32() != host.Lighting.AmbientRed || ambientAfter[1].GetInt32() != host.Lighting.AmbientGreen || ambientAfter[2].GetInt32() != host.Lighting.AmbientBlue) return "back colour 800b225c";
            if (after.GetProperty("track_height").GetInt32() != host.Camera.TrackHeight) return "follow height 800b21cd";
            if (after.TryGetProperty("camera_actor", out var cameraActorAfter) && cameraActorAfter.GetInt32() != (host.Camera.Actor & 0xffff)) return $"camera actor 800b233e retail {cameraActorAfter.GetInt32()}, runtime {host.Camera.Actor}";
            if (after.TryGetProperty("walk_saved", out var walkSavedAfter) && walkSavedAfter.GetUInt32() != host.Control.WalkKeptFlags) return $"800b2350 retail {walkSavedAfter.GetUInt32():x}, runtime {host.Control.WalkKeptFlags:x}";
            if (item.TryGetProperty("stuck", out _))
                for (int actor = 0; actor < ActorCount; actor++)
                    if (after.GetProperty("stuck")[actor][3].GetInt32() != host.Actor(actor).StuckFrames) return $"actor {actor} +0x6e retail {after.GetProperty("stuck")[actor][3].GetInt32()}, runtime {host.Actor(actor).StuckFrames}";
            if (item.TryGetProperty("warp", out _))
            {
                var expected = new FieldScreenWarp(); LoadWarp(expected, Convert.FromHexString(after.GetProperty("warp").GetString()!)); var actual = host.Screen.Warp;
                if (expected.Active != actual.Active || expected.Release != actual.Release || expected.Ticks != actual.Ticks || !expected.Values.AsSpan().SequenceEqual(actual.Values) || !expected.Steps.AsSpan().SequenceEqual(actual.Steps) || expected.PhaseX != actual.PhaseX || expected.PhaseY != actual.PhaseY)
                    return $"distortion 800b2078: retail {after.GetProperty("warp").GetString()}";
            }
            if (item.TryGetProperty("fade", out var fadeBefore))
            {
                var fadeAfter = after.GetProperty("fade");
                if (fadeAfter[0].GetInt32() != fadeBefore[0].GetInt32()) return "retail changed 800adc04";
                if (fadeAfter[1].GetInt32() != host.Screen.Hold) return $"fader hold 800adc08 retail {fadeAfter[1].GetInt32()}, runtime {host.Screen.Hold}";
            }
            for (int actor = 0; actor < ActorCount; actor++)
            {
                var m = after.GetProperty("motion")[actor]; var o = after.GetProperty("object")[actor]; var w = host.Actor(actor);
                if (w.Velocity != new Fixed3(m[0].GetInt32(), m[1].GetInt32(), m[2].GetInt32()) || w.Motion40 != new Fixed3(m[4].GetInt32(), m[5].GetInt32(), m[6].GetInt32()))
                    return $"actor {actor} motion words +0x30..+0x48";
                if (m[3].GetInt32() != item.GetProperty("motion")[actor][3].GetInt32()) return $"actor {actor} +0x3c changed";
                if (o[0].GetInt32() != w.ObjectC || o[2].GetInt32() != w.Object14 || o[1].GetInt32() != item.GetProperty("object")[actor][1].GetInt32()) return $"actor {actor} drawn object +0x0c / +0x14";
            }
            }
            difference = CameraRegisters.DiffScreen(host.Screen, host.Lighting, Convert.FromHexString(screenHex.GetString()!), Convert.FromHexString(after.GetProperty("screen").GetString()!));
            int maskAfter = BinaryPrimitives.ReadUInt16LittleEndian(Convert.FromHexString(after.GetProperty("screen").GetString()!).AsSpan(0x7e));
            if (difference == null && maskAfter != host.ButtonMask) difference = $"pad mask 800b217a retail {maskAfter:x}, runtime {host.ButtonMask:x}";
            if (difference is not null) return "screen " + difference;
            if (after.GetProperty("projection").ValueKind == JsonValueKind.Number && (uint)after.GetProperty("projection").GetInt64() != (uint)host.Camera.Projection)
                return $"projection retail {after.GetProperty("projection").GetInt64():x}, runtime {host.Camera.Projection:x}";
        }
        var expectedVars = Convert.FromHexString(after.GetProperty("vars").GetString()!);
        for (int offset = 0; offset < 0x800; offset += 2)
        {
            int expected = BinaryPrimitives.ReadUInt16LittleEndian(expectedVars.AsSpan(offset)), actual = bank.Read(offset, true);
            if (expected != actual) return $"variable 0x{offset:x}: retail {expected:x4}, runtime {actual:x4}";
        }
        if (MemWords.Diff(host, item, after) is { } wordDifference) return wordDifference;
        var afterEntities = after.GetProperty("entities");
        for (int actor = 0; actor < ActorCount; actor++)
        {
            string? difference = Diff(vm.Entities[actor], afterEntities[actor]);
            if (difference is not null) return $"actor {actor}: {difference}";
        }
        if (after.TryGetProperty("actor_colours", out var coloursAfter))
            for (int actor = 0; actor < ActorCount; actor++) for (int i = 0; i < 6; i++)
                if (coloursAfter[actor][i].GetInt32() != host.Actor(actor).Colours[i]) return $"actor {actor} script entity +{0xfc + i:x}: retail {coloursAfter[actor][i].GetInt32():x}, runtime {host.Actor(actor).Colours[i]:x}";
        if (after.TryGetProperty("lights", out var lightsAfter))
        {
            var words = Convert.FromHexString(lightsAfter.GetString()!); var others = Convert.FromHexString(after.GetProperty("words21a0").GetString()!);
            for (int index = 0; index < host.Lighting.Matrices.Length; index++)
                if (BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(2 * index)) != host.Lighting.Matrices[index]) return $"light matrices 800b{0x221c + 2 * index:x4}: retail {BinaryPrimitives.ReadInt16LittleEndian(words.AsSpan(2 * index))}, runtime {host.Lighting.Matrices[index]}";
            for (int index = 0; index < 6; index++)
                if (BinaryPrimitives.ReadInt16LittleEndian(others.AsSpan(2 * index)) != host.Lighting.Words21a0[index]) return $"800b{0x21a0 + 2 * index:x4}: retail {BinaryPrimitives.ReadInt16LittleEndian(others.AsSpan(2 * index))}, runtime {host.Lighting.Words21a0[index]}";
        }
        if (after.TryGetProperty("distance", out var distanceAfter))
        {
            var expected = new FieldLighting(); LoadDistanceLights(expected, Convert.FromHexString(distanceAfter.GetString()!));
            var l = host.Lighting;
            if (!expected.DistanceNear.AsSpan().SequenceEqual(l.DistanceNear) || !expected.DistanceFar.AsSpan().SequenceEqual(l.DistanceFar) || !expected.DistanceAnchor.AsSpan().SequenceEqual(l.DistanceAnchor)
                || !expected.DistanceRange.AsSpan().SequenceEqual(l.DistanceRange) || !expected.DistanceActor.AsSpan().SequenceEqual(l.DistanceActor))
                return $"distance lights 800b22e2..800b2339 differ: retail {distanceAfter.GetString()}";
        }
        if (after.TryGetProperty("words", out var wordsAfter) && (wordsAfter.GetProperty("lock").GetInt32() != host.PartyLockBits || wordsAfter.GetProperty("flags").GetInt32() != host.Control.TurnFlags || wordsAfter.GetProperty("w233c").GetInt32() != host.Control.Word233C || wordsAfter.GetProperty("travel").GetInt32() != host.TravelFlags
            || Enumerable.Range(0, 3).Any(word => wordsAfter.GetProperty("steps")[word].GetInt32() != host.Control.TurnSteps[word])
            || (wordsAfter.TryGetProperty("yggdrasil", out var yggdrasilAfter) && Enumerable.Range(0, 4).Any(word => yggdrasilAfter[word].GetInt32() != host.Yggdrasil[word]))))
            return $"+0x2318 / 800b21ae..b2 / 800b21d2 / +0x182c..+0x1834 retail {wordsAfter}, runtime {host.PartyLockBits:x} {string.Join(',', host.Control.TurnSteps)} {host.Control.TurnFlags:x} {string.Join(',', host.Yggdrasil)}";
        if (after.TryGetProperty("draw", out var drawAfter) && (drawAfter[0].GetInt32() != (short)host.Control.DrawBoundary || drawAfter[1].GetInt32() != vm.ObjectTurnX || drawAfter[2].GetInt32() != vm.ObjectTurnY || drawAfter[3].GetInt32() != vm.ObjectTurnZ))
            return $"800b21d4 / 800b2184..88 retail {drawAfter}, runtime {host.Control.DrawBoundary} {vm.ObjectTurnX} {vm.ObjectTurnY} {vm.ObjectTurnZ}";
        if (after.TryGetProperty("margins", out var marginsAfter) && (marginsAfter[0].GetInt32() != host.Control.ScreenMarginX || marginsAfter[1].GetInt32() != host.Control.ScreenMarginY))
            return $"800c3a5c / 800c3a60 retail {marginsAfter}, runtime {host.Control.ScreenMarginX} {host.Control.ScreenMarginY}";
        if (after.TryGetProperty("resume", out var resumeAfter))
        {
            var r = host.Menus.Resume; int[] runtime = [r.Field, r.Camera, r.Position, r.Entry, r.Music];
            for (int word = 0; word < 5; word++) if (resumeAfter[word].GetInt32() != (runtime[word] & 0xffff)) return $"resume word +0x{0x231a + 2 * word:x} retail {resumeAfter[word]}, runtime {runtime[word]}";
            if ((after.GetProperty("frozen").GetInt32() != 0) != host.Control.RecordFrozen) return $"800b02c8 retail {after.GetProperty("frozen")}, runtime {host.Control.RecordFrozen}";
        }
        if (after.TryGetProperty("commands", out var commandsAfter) && Enumerable.Range(0, 11).Any(id => commandsAfter[id].GetInt32() != host.CommandFlags[id]))
            return $"Gear command flags +0x16da retail {commandsAfter}, runtime {string.Join(',', host.CommandFlags)}";
        if (after.TryGetProperty("campaign", out var campaignAfter))
        {
            if (campaignAfter.GetProperty("gold").GetInt32() != host.Gold || campaignAfter.GetProperty("recruited").GetInt32() != host.RecruitedBits || campaignAfter.GetProperty("frame").GetInt32() != host.PartyFrameBits)
                return $"gold / recruited retail {campaignAfter.GetProperty("gold")} / {campaignAfter.GetProperty("recruited")}, runtime {host.Gold} / {host.RecruitedBits}";
            for (int id = 0; id < 11; id++)
            {
                var record = campaignAfter.GetProperty("records")[id];
                int[] runtime = [host.Hp[id], host.MaxHp[id], host.Ep[id], host.MaxEp[id], host.Gears[id], host.WeightBase[id], host.WeightExtra[id]];
                for (int word = 0; word < 7; word++) if (record[word].GetInt32() != runtime[word]) return $"character {id} word {word} retail {record[word]}, runtime {runtime[word]}";
            }
            for (int gear = 0; gear < 20; gear++)
            {
                var fuel = campaignAfter.GetProperty("gears")[gear]; var hp = campaignAfter.GetProperty("gear_hp")[gear];
                if (fuel[0].GetInt32() != host.GearFuel[gear] || fuel[1].GetInt32() != host.GearMaxFuel[gear] || hp[0].GetInt64() != host.GearHp[gear] || hp[1].GetInt64() != host.GearMaxHp[gear])
                    return $"Gear record {gear} retail hp {hp} fuel {fuel}, runtime {host.GearHp[gear]}/{host.GearMaxHp[gear]} {host.GearFuel[gear]}/{host.GearMaxFuel[gear]}";
            }
            for (int category = 0; category < 5; category++)
                for (int index = 0; index < host.Items[category].Length; index++)
                {
                    var slot = campaignAfter.GetProperty("items")[category][index];
                    if ((slot[0].GetInt32(), slot[1].GetInt32()) != host.Items[category][index]) return $"item slot {category}/{index} retail {slot}, runtime {host.Items[category][index]}";
                }
        }
        if (after.TryGetProperty("seed", out var seedAfter) && seedAfter.GetUInt32() != host.Random.Seed) return $"seed 8005a1fc retail {seedAfter.GetUInt32():x8}, runtime {host.Random.Seed:x8}";
        if (particles && ParticleWords.Diff(host.Particles, item, after, host) is { } particleDifference) return particleDifference;
        if (after.TryGetProperty("directions", out var directionsAfter))
            for (int actor = 0; actor < ActorCount; actor++)
                if (host.Actor(actor).Direction != directionsAfter[actor][0].GetInt32() || host.Actor(actor).Direction106 != directionsAfter[actor][1].GetInt32())
                    return $"actor {actor} +0x104/+0x106 retail {directionsAfter[actor]}, runtime {host.Actor(actor).Direction:x}/{host.Actor(actor).Direction106:x}";
        var windowsAfter = after.GetProperty("windows");
        for (int index = 0; index < 4; index++)
        {
            var record = host.DialogueWindows[index]; var w = windowsAfter[index];
            var expected = (w.GetProperty("flags").GetInt32(), w.GetProperty("closing").GetInt32(), w.GetProperty("age").GetInt32(), w.GetProperty("state").GetInt32(), w.GetProperty("owner").GetInt32(), w.GetProperty("actor").GetInt32());
            var actual = ((int)record.Flags, (int)record.Closing, (int)record.Age, (int)record.State, (int)record.Owner, (int)record.Actor);
            if (expected != actual) return $"dialogue window {index}: retail {expected}, runtime {actual}";
            if (w.TryGetProperty("text_flags", out _))
            {
                var text = record.Text;
                var expectedText = (w.GetProperty("text_flags").GetInt32(), w.GetProperty("stop").GetInt32(), w.GetProperty("end").GetInt32(), w.GetProperty("timer").GetInt32(), w.GetProperty("choice").GetInt32(), w.GetProperty("first").GetInt32(), w.GetProperty("count").GetInt32(), w.GetProperty("cursor").GetInt32());
                var actualText = ((int)text.Flags, (int)text.Stop, (int)text.EndPending, (int)text.Timer, (int)record.Choice, (int)record.ChoiceFirst, (int)record.ChoiceCount, (int)record.ChoiceCursor);
                if (expectedText != actualText) return $"dialogue window {index} text/choice: retail {expectedText}, runtime {actualText}";
            }
            if (after.TryGetProperty("colours", out var colours))
            {
                var lines = colours[index];
                for (int sprite = 0; sprite < lines.GetArrayLength(); sprite++)
                {
                    var c = lines[sprite]; var wanted = (c[0].GetInt32(), c[1].GetInt32(), c[2].GetInt32());
                    var shown = sprite / 4 < record.Text.Lines && record.Text.LineColour is { } colour ? ((int)colour.R, (int)colour.G, (int)colour.B) : (0, 0, 0);
                    if (wanted != shown) return $"dialogue window {index} line sprite {sprite} colour: retail {wanted}, runtime {shown}";
                }
            }
        }
        if (after.TryGetProperty("portraits", out var cacheAfter))
        {
            var portraits = host.DialogueWindows.Portraits;
            var expected = string.Join(",", new[] { "ids", "states", "seconds" }.SelectMany(name => cacheAfter.GetProperty(name).EnumerateArray().Select(v => v.GetInt32()))) + ";" + cacheAfter.GetProperty("cursor").GetInt32();
            var actual = string.Join(",", portraits.Ids.Concat(portraits.States).Concat(portraits.Seconds)) + ";" + portraits.Cursor;
            if (expected != actual) return $"portrait cache retail {expected}, runtime {actual}";
            if (after.GetProperty("uploads").GetInt32() != 2 * host.Uploads.Count) return $"portrait 80070340 calls retail {after.GetProperty("uploads").GetInt32()}, runtime {2 * host.Uploads.Count} (picture and mirrored picture per upload)";
        }
        if (after.GetProperty("mask").GetInt32() != host.DialogueWindows.OpenMask) return $"window open mask retail {after.GetProperty("mask").GetInt32():x}, runtime {host.DialogueWindows.OpenMask:x}";
        if (after.GetProperty("opened").GetInt32() != vm.DialoguesOpened) return $"windows opened this frame retail {after.GetProperty("opened").GetInt32()}, runtime {vm.DialoguesOpened}";
        var request = after.GetProperty("request");
        if (request.ValueKind == JsonValueKind.Null) { if (host.Opened.Count != 0) return $"runtime opened a window, retail did not: {host.Opened[0]}"; }
        else
        {
            if (host.Opened.Count != 1) return $"retail opened a window ({request}), runtime opened {host.Opened.Count}";
            var r = host.Opened[0]; var v = request.EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var actual = new[] { (int)(short)r.X, (int)(short)r.Y, r.Message, r.Window, r.Width, r.Height, r.Owner, r.Anchor, r.Mode, r.Facing, r.Flags };
            if (!v.SequenceEqual(actual)) return $"window request retail [{string.Join(",", v)}], runtime [{string.Join(",", actual)}]";
        }
        if (after.TryGetProperty("transition", out var transitionAfter) && (host.Transition.Mode != (int)transitionAfter[0].GetUInt32() || host.Transition.Ticks != transitionAfter[1].GetInt32()))
            return $"dialogue transition retail ({transitionAfter[0]}, {transitionAfter[1]}), runtime {host.Transition}";
        if (after.TryGetProperty("budget", out var budgetAfter) && budgetAfter.GetInt32() != vm.Budget) return $"budget retail {budgetAfter.GetInt32()}, runtime {vm.Budget}";
        if (after.GetProperty("accumulated").GetInt32() != (host.AccumulatedButtons & 0xffff)) return $"accumulated buttons retail {after.GetProperty("accumulated").GetInt32():x}, runtime {host.AccumulatedButtons:x}";
        if ((after.GetProperty("yielded").GetInt32() != 0) != vm.Yielded) return $"yield: retail {after.GetProperty("yielded").GetInt32()}, runtime {vm.Yielded}";
        if (pictures && PictureWords.Diff(host, picturesBefore, after.GetProperty("pictures"), instruction.Length > 2 ? instruction[2] : -1) is { } pictureDifference) return "pictures " + pictureDifference;
        if (after.TryGetProperty("movie", out var movieAfter) && MovieWords.Diff(host.Movie, movieAfter) is { } movieDifference) return "movie " + movieDifference;
        if (after.TryGetProperty("sources", out var sourcesAfter))
        {
            var voices = sourcesAfter.GetProperty("voices");
            for (int voice = 0; voice < FieldSoundSources.Voices; voice++)
                if (vm.SoundSources.Actor[voice] != voices[voice * 2].GetInt32() || vm.SoundSources.Sound[voice] != voices[voice * 2 + 1].GetInt32())
                    return $"voice {voice} retail {voices[voice * 2].GetInt32():x}/{voices[voice * 2 + 1].GetInt32():x}, runtime {vm.SoundSources.Actor[voice]:x}/{vm.SoundSources.Sound[voice]:x}";
            if (sourcesAfter.GetProperty("listener").GetInt32() != vm.SoundSources.ListenerMode || sourcesAfter.GetProperty("range").GetInt32() != vm.SoundSources.Range) return "listener or range";
            var fields = sourcesAfter.GetProperty("entity_sound");
            for (int actor = 0; actor < ActorCount; actor++)
            {
                var e = vm.Entities[actor];
                if (e.SoundId != fields[actor][0].GetInt32() || e.SoundVolume != fields[actor][1].GetInt32() || e.SoundMode != fields[actor][2].GetInt32())
                    return $"actor {actor} sound fields retail {fields[actor][0]}/{fields[actor][1]}/{fields[actor][2]}, runtime {e.SoundId}/{e.SoundVolume}/{e.SoundMode}";
            }
        }
        if (after.TryGetProperty("calls", out var calls))
        {
            var expected = calls.EnumerateArray().Select(c => c.GetString()!).ToArray();
            if (after.TryGetProperty("music", out var music))
            {
                var r = host.RecordedSound; int requested = music[0].GetInt32(), pendingAfter = music[1].GetInt32(), start = music[2].GetInt32();
                if (requested != r.RequestedMusic || pendingAfter != r.PendingMusic || start != r.MusicStartVolume)
                    return $"music state retail {requested}/{pendingAfter}/{start}, runtime {r.RequestedMusic}/{r.PendingMusic}/{r.MusicStartVolume}";
            }
            if (!expected.SequenceEqual(host.RecordedSound.Calls)) return $"sound calls retail [{string.Join("; ", expected)}], runtime [{string.Join("; ", host.RecordedSound.Calls)}]";
        }
        if (after.TryGetProperty("title", out var titleAfter))
        {
            int[] retail = titleAfter.EnumerateArray().Select(e => e.GetInt32()).ToArray(), runtime = [host.Control.PauseDisabled & 0xff, host.Menus.ReturnFade, host.Control.NextMode];
            if (!retail.SequenceEqual(runtime)) return $"title words (800b2358 800afe84 800b0064) retail [{string.Join(' ', retail)}], runtime [{string.Join(' ', runtime)}]";
        }
        if (after.TryGetProperty("menus", out var menusAfter))
        {
            var m = menusAfter.EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var r = host.Menus;
            int[] runtime = [r.Request, r.Pending, r.Parameter & 0xff, r.Mode & 0xffff, r.Override & 0xffff, r.ResumeEntry & 0xffff];
            if (!m.SequenceEqual(runtime)) return $"menu words (800adb64 8004f350 80059171 800b236c 800b234c +0x2320) retail [{string.Join(' ', m)}], runtime [{string.Join(' ', runtime)}]";
        }
        if (after.TryGetProperty("battle", out var launch))
        {
            bool requested = launch.GetProperty("requested").GetInt32() != 0, change = launch.GetProperty("change").GetInt32() != 0;
            if (launch.GetProperty("requested").GetInt32() != (host.Control.BattleRequested ? 1 : 0)) return $"800adb88 retail {launch.GetProperty("requested").GetInt32()}, runtime {host.Control.BattleRequested}";
            requested = requested && requestedBefore == 0 && launch.GetProperty("mode").GetInt32() != 0xee;   // a battle writes 8005954c (fe bf sets 800adb88 for the Battling program)
            if (requested != (host.Battles.Count == 1) || host.Battles.Count > 1) return $"battle launch retail {requested}, runtime {host.Battles.Count} requests";
            if (requested)
            {
                var (formation, destination) = host.Battles[0];
                if (formation != launch.GetProperty("formation").GetInt32()) return $"formation retail {launch.GetProperty("formation").GetInt32()}, runtime {formation}";
                // 8005954c = 800b2356 (the host copies the scripted mode); 800594f8 = 0; 800adbdc cleared.
                if (launch.GetProperty("mode").GetInt32() != item.GetProperty("battle").GetProperty("scripted").GetInt32() || launch.GetProperty("music").GetInt32() != 0) return "launch words";
                if (change != destination.HasValue) return $"destination retail {change}, runtime {destination}";
                if (destination is { } d && (d.Field != after.GetProperty("field").GetInt32() || (d.Entry & 0xffff) != bank.Read(2, true))) return $"destination retail {after.GetProperty("field").GetInt32()}/{bank.Read(2, true)}, runtime {d}";
            }
            for (int slot = 0; slot < 3; slot++)
                if ((launch.GetProperty("mounts")[slot].GetInt32() != 0) != host.InGear[slot]) return $"mount byte {slot} retail {launch.GetProperty("mounts")[slot].GetInt32()}, runtime {host.InGear[slot]}";
        }
        if ((after.GetProperty("ended").GetInt32() != 0) != vm.SlotEnded) return $"slot ended: retail {after.GetProperty("ended").GetInt32()}, runtime {vm.SlotEnded}";
        return null;
    }

    internal static void Load(FieldScriptEntity entity, JsonElement e)
    {
        entity.Flags0 = e.GetProperty("flags0").GetUInt32();
        entity.Flags4 = e.GetProperty("flags4").GetUInt32();
        entity.Flags12C = e.GetProperty("flags12c").GetUInt32();
        entity.Pc = (ushort)e.GetProperty("pc").GetInt32();
        entity.CurrentSlot = (byte)e.GetProperty("current").GetInt32();
        entity.WaitedSlot = (byte)e.GetProperty("waited").GetInt32();
        for (int i = 0; i < 4; i++) entity.Stack[i] = (ushort)e.GetProperty("stack")[i].GetInt32();
        if (e.TryGetProperty("choice", out var choice))
        {
            entity.DialogueChoice = (byte)choice.GetInt32(); entity.DialoguePortrait = (byte)e.GetProperty("portrait").GetInt32();
            entity.WindowWidth = (byte)e.GetProperty("ww").GetInt32(); entity.WindowHeight = (byte)e.GetProperty("wh").GetInt32();
            entity.WindowFlags = e.GetProperty("wflags").GetUInt32(); entity.WindowX = (short)e.GetProperty("wx").GetInt32(); entity.WindowY = (short)e.GetProperty("wy").GetInt32();
        }
        for (int i = 0; i < 8; i++)
        {
            var s = e.GetProperty("slots")[i]; var slot = entity.Slots[i];
            slot.Pc = (ushort)s.GetProperty("pc").GetInt32(); slot.Counter = (byte)s.GetProperty("counter").GetInt32();
            slot.Script = (byte)s.GetProperty("script").GetInt32(); slot.Flags = s.GetProperty("flags").GetUInt32();
        }
    }

    internal static string? Diff(FieldScriptEntity entity, JsonElement e)
    {
        if (entity.Flags0 != e.GetProperty("flags0").GetUInt32()) return $"flags0 retail {e.GetProperty("flags0").GetUInt32():x}, runtime {entity.Flags0:x}";
        if (entity.Flags4 != e.GetProperty("flags4").GetUInt32()) return $"flags4 retail {e.GetProperty("flags4").GetUInt32():x}, runtime {entity.Flags4:x}";
        if (entity.Flags12C != e.GetProperty("flags12c").GetUInt32()) return $"+0x12c retail {e.GetProperty("flags12c").GetUInt32():x}, runtime {entity.Flags12C:x}";
        if (entity.Pc != e.GetProperty("pc").GetInt32()) return $"pc retail {e.GetProperty("pc").GetInt32():x}, runtime {entity.Pc:x}";
        if (entity.CurrentSlot != e.GetProperty("current").GetInt32()) return "current slot";
        if (entity.WaitedSlot != e.GetProperty("waited").GetInt32()) return $"waited slot retail {e.GetProperty("waited").GetInt32()}, runtime {entity.WaitedSlot}";
        for (int i = 0; i < 4; i++) if (entity.Stack[i] != e.GetProperty("stack")[i].GetInt32()) return $"stack[{i}]";
        if (e.TryGetProperty("choice", out var choice))
        {
            if (entity.DialoguePortrait != e.GetProperty("portrait").GetInt32()) return $"portrait retail {e.GetProperty("portrait").GetInt32():x}, runtime {entity.DialoguePortrait:x}";
            var expected = (choice.GetInt32(), e.GetProperty("ww").GetInt32(), e.GetProperty("wh").GetInt32(), e.GetProperty("wflags").GetUInt32(), e.GetProperty("wx").GetInt32(), e.GetProperty("wy").GetInt32());
            var actual = ((int)entity.DialogueChoice, (int)entity.WindowWidth, (int)entity.WindowHeight, entity.WindowFlags, (int)entity.WindowX, (int)entity.WindowY);
            if (expected != actual) return $"dialogue choice/style retail {expected}, runtime {actual}";
        }
        for (int i = 0; i < 8; i++)
        {
            var s = e.GetProperty("slots")[i]; var slot = entity.Slots[i];
            if (slot.Pc != s.GetProperty("pc").GetInt32()) return $"slot {i} pc retail {s.GetProperty("pc").GetInt32():x}, runtime {slot.Pc:x}";
            if (slot.Counter != s.GetProperty("counter").GetInt32()) return $"slot {i} counter retail {s.GetProperty("counter").GetInt32()}, runtime {slot.Counter}";
            if (slot.Script != s.GetProperty("script").GetInt32()) return $"slot {i} script retail {s.GetProperty("script").GetInt32():x}, runtime {slot.Script:x}";
            if (slot.Flags != s.GetProperty("flags").GetUInt32()) return $"slot {i} flags retail {s.GetProperty("flags").GetUInt32():x8}, runtime {slot.Flags:x8}";
        }
        return null;
    }
}
