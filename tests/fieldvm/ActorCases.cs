// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// Runs the actor-family states of retail_actor_cases.py through the runtime interpreter and compares the script
/// entities, object flags, actor words, party actors, controlled actor, yield / slot-ended and the engine calls
/// (retail stubs: 8009e574 place, 8009e810 height, 80076ac0 sprite, 8009fa54 entry).
/// </summary>
internal static class ActorCases
{
    private const int ActorCount = 4, Start = 0x200;
    // 80076ac0's callers in 16: 800a09fc / 800a0afc draw a present member, 800a0bb8 an absent one.
    private const long PresentA = 0x800a0a04, PresentB = 0x800a0b04, Absent = 0x800a0bc0;
    // 0b (800a16a0) and fe 15 (800a1588) draw a bank member; the member index is the VRAM slot argument (a1).
    private const long BankA = 0x800a16a8, BankB = 0x800a1590, DefaultDrawing = 0x800a0d7c, GearActor = 0x800a0390;
    // fe 21 (800a06e8): a present member drawn with CLUT bank 2 (800a0780), an absent one (800a084c).
    private const long DrawnMember = 0x800a0780, DrawnAbsent = 0x800a084c;

    private static Xeno.Battling.BattlingArctangent Arctangent = null!;
    /// <summary>retail_party_cases.py's slot banks (8005a414..1c).</summary>
    private static readonly long[] PartyBanks = [unchecked((int)0x801c0000), unchecked((int)0x801d4000), unchecked((int)0x801e8000)];

    public static int Run(string path, string disc1, string label = "actor", Action<JsonElement, UnboundFieldHost>? setup = null, Func<JsonElement, UnboundFieldHost, string?>? extra = null, Action<FieldInterpreter>? machine = null)
    {
        byte[] overlay;
        using (var disc = XenoDisc.OpenImage(disc1))
        {
            overlay = XenoDisc.Unpack(disc.DirectoryFile(FieldVram.OverlayDirectory, FieldVram.OverlayFile));
            Arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable());
        }
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int passed = 0, failed = 0; var per = new SortedDictionary<string, (int Pass, int Fail)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var code = Convert.FromHexString(item.GetProperty("code").GetString()!);
            int at = item.GetProperty("entities")[0].GetProperty("pc").GetInt32() - Start;
            string name = (code[at] == 0xfe ? $"fe{code[at + 1]:x2}" : $"{code[at]:x2}") + (at > 0 ? "+" : ""); string? mismatch;
            try { mismatch = Compare(item, code, overlay, setup, extra, machine); } catch (Exception error) { mismatch = "threw " + error.Message + (Environment.GetEnvironmentVariable("FIELDVM_TRACE") == "1" ? error.StackTrace : ""); }
            var tally = per.GetValueOrDefault(name);
            if (mismatch is null) { passed++; tally.Pass++; } else { failed++; tally.Fail++; if (tally.Fail <= 3) Console.WriteLine($"MISMATCH {name} {Convert.ToHexStringLower(code)}: {mismatch}"); }
            per[name] = tally;
        }
        Console.WriteLine($"retail {label} cases: {passed} match, {failed} differ over {per.Count} opcodes ({string.Join(" ", per.Select(kv => $"{kv.Key}:{kv.Value.Pass}/{kv.Value.Pass + kv.Value.Fail}"))})");
        return failed == 0 ? 0 : 1;
    }

    private static string? Compare(JsonElement item, byte[] instruction, byte[] overlay, Action<JsonElement, UnboundFieldHost>? prepare, Func<JsonElement, UnboundFieldHost, string?>? extra, Action<FieldInterpreter>? machine)
    {
        var file = new byte[FieldScript.EntryTable + ActorCount * 64 + 0x400];
        Convert.FromHexString(item.GetProperty("bitmap").GetString()!).CopyTo(file, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(FieldScript.ActorCountOffset), ActorCount);
        var entries = item.GetProperty("entries");
        for (int actor = 0; actor < ActorCount; actor++)
            for (int slot = 0; slot < 32; slot++) BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(FieldScript.EntryTable + (actor * 32 + slot) * 2), (ushort)entries[actor][slot].GetInt32());
        instruction.CopyTo(file, FieldScript.EntryTable + ActorCount * 64 + Start);
        var bank = new FieldVariableBank(new ScriptVariables(0, 0x400), new ScriptVariables(0x400, 0x400));
        var vars = Convert.FromHexString(item.GetProperty("vars").GetString()!);
        for (int offset = 0; offset < 0x800; offset += 2) bank.Write(offset, BinaryPrimitives.ReadUInt16LittleEndian(vars.AsSpan(offset)));
        int[] Ints(string name) => item.GetProperty(name).EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var host = new UnboundFieldHost(Ints("party"))
        {
            Atan2 = (a, b) => Arctangent.Atan2(a, b),
            Overlay = address => BinaryPrimitives.ReadUInt16LittleEndian(overlay.AsSpan((int)((uint)address - FieldVram.OverlayBase))),
            ControlledActor = item.GetProperty("controlled").GetInt32(),
            PartyGearGraphics = item.GetProperty("gears").GetInt32() != 0, PartyGearMode = item.GetProperty("gears").GetInt32(), IdleMarksSuppressed = item.GetProperty("idle_marks").GetInt32() != 0,
            PlayerControlHeld = item.GetProperty("held").GetInt32() != 0,
            CurrentField = item.GetProperty("field").GetInt32(), Buttons = item.GetProperty("pad").GetInt32(),
            AlternatePadDirections = item.GetProperty("alternate").GetInt32() != 0,
        };
        host.Camera.ViewHeading = item.GetProperty("view_heading").GetInt32();
        var characters = Ints("characters"); var inGear = Ints("in_gear");
        for (int slot = 0; slot < 3; slot++) { host.Characters[slot] = characters[slot]; host.InGear[slot] = inGear[slot] != 0; }
        // a7 holds the player while one of the four words 800c2a14 + 0x498*i is 0 (the record's Shown flag).
        var words800c2a14 = Ints("dialogues"); for (int index = 0; index < words800c2a14.Length; index++) host.DialogueWindows[index].Choice = (short)words800c2a14[index];
        // 8009cd18 / 27: the window records' closing (+0x06), state (+0x0c) and owner (+0x0e) words.
        var windows = item.GetProperty("windows").EnumerateArray().Select(w => (Owner: w[0].GetInt32(), Busy: w[1].GetInt32(), State: w[2].GetInt32())).ToArray();
        for (int index = 0; index < windows.Length; index++) { var record = host.DialogueWindows[index]; record.Owner = (short)windows[index].Owner; record.Closing = (short)windows[index].Busy; record.State = (short)windows[index].State; }
        if (item.TryGetProperty("layers", out var layerCount)) host.WalkLayers = layerCount.GetInt32();
        if (item.TryGetProperty("surfaces", out var surfaces)) { int index = 0; foreach (var surface in surfaces.EnumerateArray()) { if (surface.ValueKind != JsonValueKind.Null) host.Surfaces[index] = (surface[0].GetInt32(), surface[1].GetInt32()); index++; } }
        if (item.TryGetProperty("seed", out var seed)) host.Random = new(seed.GetUInt32());
        if (item.TryGetProperty("party_words", out var partyWords)) { host.PartyPlacing = partyWords[0].GetInt32(); host.PartyActorsSuspended = partyWords[1].GetInt32() != 0; host.IdleMarksSuppressed = partyWords[2].GetInt32() != 0; }
        if (item.TryGetProperty("gear_bytes", out var gearBytes)) for (int character = 0; character < gearBytes.GetArrayLength(); character++) host.Gears[character] = (sbyte)gearBytes[character].GetInt32();
        if (item.TryGetProperty("walk", out var walk))
            for (int actor = 0; actor < walk.GetProperty("triangles").GetArrayLength(); actor++)
            {
                int layer = item.GetProperty("actors")[actor].GetProperty("layer").GetInt32();
                host.MaterialIndexes[actor] = walk.GetProperty("materials")[layer][walk.GetProperty("triangles")[actor][layer].GetInt32()].GetInt32();
            }
        if (item.TryGetProperty("material_table", out var table)) for (int index = 0; index < table.GetArrayLength(); index++) host.MaterialTable[index] = table[index].GetUInt32();
        prepare?.Invoke(item, host);
        var vm = new FieldInterpreter(new FieldScript(file), bank, host) { Started = item.GetProperty("change").GetInt32() != 0 };   // 800adb1c
        if (item.TryGetProperty("jump", out var jumpSetup))
        {
            vm.StillFrames = (short)jumpSetup.GetProperty("still").GetInt32(); host.PressedButtons = jumpSetup.GetProperty("pressed").GetInt32();
            host.LaunchTicks = jumpSetup.GetProperty("ticks").GetInt32(); host.LaunchCounter = jumpSetup.GetProperty("counter").GetInt32(); host.LaunchEnabled = jumpSetup.GetProperty("enabled").GetInt32();
            host.Menus.Request = jumpSetup.GetProperty("menu").GetInt32(); host.Actor(0).Material = (int)jumpSetup.GetProperty("material").GetUInt32(); vm.JumpTrailIndex = 0x5a5a;
        }
        machine?.Invoke(vm);
        if (item.TryGetProperty("rigs", out var rigs)) vm.Rigs.Count = rigs.GetInt32();
        if (item.TryGetProperty("rig_word", out var rigWord)) vm.Rigs.FrameWord = (short)rigWord.GetInt32();
        if (item.TryGetProperty("gear_actors", out var gearActors)) for (int slot = 0; slot < 3; slot++) vm.GearActors[slot] = gearActors[slot].GetInt32();
        if (item.TryGetProperty("turn_rate", out var turnRate)) vm.TurnRate = (short)turnRate.GetInt32();
        if (item.TryGetProperty("stand", out var stand)) vm.Trail.FollowersStand = (short)stand.GetInt32();
        if (item.TryGetProperty("party_words", out var keepUp)) vm.Trail.KeepUp = (byte)keepUp[3].GetInt32();
        var entities = item.GetProperty("entities"); var actors = item.GetProperty("actors");
        for (int actor = 0; actor < ActorCount; actor++)
        {
            RetailCases.Load(vm.Entities[actor], entities[actor]);
            var words = actors[actor]; var state = host.Actor(actor);
            vm.Entities[actor].ObjectFlags = (ushort)words.GetProperty("object_flags").GetInt32();
            if (words.TryGetProperty("parts", out var parts)) for (int part = 0; part < 32; part++) state.PartWords[part] = parts[part].GetInt32();
            if (words.TryGetProperty("tilt", out var tilt)) state.Tilt = (ushort)tilt.GetInt32();
            if (words.TryGetProperty("look", out var look))
            {
                state.RigRecord = (ushort)look.GetProperty("rig").GetInt32(); state.TurnRate11E = (short)look.GetProperty("rate").GetInt32();
                state.SpriteDrawMode = (int)(look.GetProperty("w134").GetUInt32() >> 5) & 3; state.SpriteLift = (short)look.GetProperty("lift").GetInt32();
            }
            if (words.TryGetProperty("sprite", out var sprite))
            {
                host.Signals[actor] = sprite.GetProperty("signal").GetInt32();
                for (int channel = 0; channel < 6; channel++) state.Colours[channel] = (byte)sprite.GetProperty("colours")[channel].GetInt32();
                vm.Entities[actor].Flags130 = sprite.GetProperty("flags130").GetUInt32();
            }
            if (words.TryGetProperty("previous", out var previous)) { state.Previous = new(previous[0].GetInt32(), previous[1].GetInt32(), previous[2].GetInt32()); state.StuckFrames = (short)words.GetProperty("stuck").GetInt32(); }
            var rotation = words.GetProperty("rotation"); state.RotationX = (ushort)rotation[0].GetInt32(); state.RotationY = (ushort)rotation[1].GetInt32(); state.RotationZ = (ushort)rotation[2].GetInt32();
            state.Animation = (ushort)words.GetProperty("partner").GetInt32();
            state.ForwardX = (short)words.GetProperty("forward_x").GetInt32(); state.ForwardZ = (short)words.GetProperty("forward_z").GetInt32();
            state.AnimationSpeed = (ushort)words.GetProperty("speed").GetInt32(); state.ModelRate = state.AnimationSpeed; /* the sandbox gives model +0xac the same rate (80021bcc) */ state.Character = (ushort)words.GetProperty("character").GetInt32();
            Fixed3 Triple(string name) { var t = words.GetProperty(name); return new(t[0].GetInt32(), t[1].GetInt32(), t[2].GetInt32()); }
            host.Positions[actor] = Triple("position"); state.Velocity = Triple("velocity"); state.Motion40 = Triple("motion40"); state.Step = Triple("step");
            state.Frames = (short)words.GetProperty("frames").GetInt32(); state.Counter = (byte)words.GetProperty("counter").GetInt32(); state.IdleAnimation = (ushort)words.GetProperty("idle").GetInt32(); state.WalkAnimation = (ushort)words.GetProperty("walk").GetInt32();
            if (words.TryGetProperty("bounds", out var bounds)) { state.Width = (ushort)bounds[0].GetInt32(); state.Height = (ushort)bounds[1].GetInt32(); state.Depth = (ushort)bounds[2].GetInt32(); state.Radius = (ushort)bounds[3].GetInt32(); }
            if (words.TryGetProperty("drawn40", out var drawn40)) state.Drawn = (drawn40[0].GetInt32(), drawn40[1].GetInt32(), drawn40[2].GetInt32());
            if (words.TryGetProperty("model_speed", out var modelSpeed)) state.ModelSpeed = modelSpeed.GetInt32();
            if (words.TryGetProperty("elevation", out var elevation)) state.Elevation = (short)elevation.GetInt32();
            if (words.TryGetProperty("triangles", out var triangles))   // 800a0524's walk words
            {
                for (int index = 0; index < 4; index++) state.Triangles[index] = (short)triangles[index].GetInt32();
                state.WalkHeight = (short)words.GetProperty("walk_height").GetInt32();
                var n = words.GetProperty("normal"); host.Normals[actor] = (n[0].GetInt32(), n[1].GetInt32(), n[2].GetInt32());
            }
            if (words.TryGetProperty("linked", out var linked)) { state.Linked = (byte)linked.GetInt32(); state.Direction11C = (ushort)words.GetProperty("direction11c").GetInt32(); state.ObjectC = words.GetProperty("object_c").GetInt32(); state.Object14 = words.GetProperty("object_14").GetInt32(); }
            if (words.TryGetProperty("scales", out var scales)) { state.ScaleX = (short)scales[0].GetInt32(); state.ScaleY = (short)scales[1].GetInt32(); state.ScaleZ = (short)scales[2].GetInt32(); state.Model2C = (ushort)words.GetProperty("model2c").GetInt32(); state.Model82 = (ushort)words.GetProperty("model82").GetInt32(); }
            if (words.TryGetProperty("zone", out var zone)) for (int corner = 0; corner < 8; corner++) state.Zone[corner] = (short)zone[corner].GetInt32();
            if (words.TryGetProperty("jump_frames", out var jump)) state.JumpFrames = (short)jump.GetInt32();
            if (words.TryGetProperty("lift", out var lift)) state.Lift = lift.GetInt32();
            if (words.TryGetProperty("gravity", out var gravity)) state.Gravity = gravity.GetInt32();
            if (words.TryGetProperty("layer", out var layer)) host.Layers[actor] = layer.GetInt32();
            var direction = words.GetProperty("direction"); state.Direction = (ushort)direction[0].GetInt32(); state.Direction106 = (ushort)direction[1].GetInt32(); state.Direction108 = (ushort)direction[2].GetInt32();
        }
        vm.Select(0); vm.SlotEnded = item.GetProperty("ended").GetInt32() != 0; vm.Yielded = false; vm.Budget = 8;
        bool controlled = (vm.Entities[0].Flags0 & 0x4000) != 0;
        bool collision = item.TryGetProperty("collision", out _);
        bool motion = item.TryGetProperty("motion", out var moving) && !collision;
        if (collision) { CollisionCases.Prepare(item, vm, host); CollisionCases.Run(item, vm, host); }
        else if (motion)
        {
            // The actor update (8008120c..80081378) for actor 0: its frame words, the material of its layer, the settled word.
            var state = host.Actor(0); var words = actors[0];
            var materials = moving.GetProperty("materials"); host.Materials[0] = (int)materials[host.Layers.GetValueOrDefault(0)].GetUInt32();
            state.Material = (int)moving.GetProperty("material").GetUInt32(); state.Counter3 = (byte)moving.GetProperty("counter3").GetInt32(); state.Fall = moving.GetProperty("fall").GetInt32();
            state.ScaleX = (short)moving.GetProperty("scale")[0].GetInt32(); state.ScaleZ = (short)moving.GetProperty("scale")[1].GetInt32();
            if (moving.TryGetProperty("normal", out var normal)) host.Normals[0] = (normal[0].GetInt32(), normal[1].GetInt32(), normal[2].GetInt32());
            if (moving.TryGetProperty("launch", out var launch))
            {
                host.LaunchEnabled = launch.GetInt32(); host.LaunchAnimation = moving.GetProperty("jump_animation").GetInt32();
                host.Actor(0).Ground = (short)moving.GetProperty("ground").GetInt32();   // model +0x84
                state.ModelPosition = state.ModelPosition with { Y = host.Positions[0].Y };   // the sandbox's model +4 (80082fd4 reads +6)
                if (words.TryGetProperty("model82", out var model82)) state.Model82 = (ushort)model82.GetInt32();
            }
            if (moving.TryGetProperty("push_scale", out var pushScale)) { host.SurfacePushScale = pushScale.GetInt32(); host.SurfacePushHeading = moving.GetProperty("push_heading").GetInt32(); host.PartyActorsSuspended = moving.GetProperty("suspended").GetInt32() != 0; }
            if (moving.TryGetProperty("rig_words", out var rigWords)) { int slot = 0; foreach (var pair in rigWords.EnumerateArray()) { host.RigWords[(slot, 0x128)] = pair[0].GetInt32(); host.RigWords[(slot, 0x130)] = pair[1].GetInt32(); slot++; } }
            host.PlayerControlTicked = moving.GetProperty("tick").GetInt32() == 1; vm.ActorsSettled = moving.GetProperty("settled").GetInt32() == 1;
            if (moving.GetProperty("blocked").GetBoolean()) host.Blocked.Add(0);
            vm.WalkPass();
        }
        else if (item.TryGetProperty("call", out var call) && call[0].GetInt64() == 0x800ace24)
        {
            // 800ace24 after the menu: the snapshot 8006be2c, 800afd1c clear (800a22ac), then 800ad978(0).
            var seats = item.GetProperty("seats"); for (int slot = 0; slot < 3; slot++) host.Menus.SeatsAtOpen[slot] = seats[slot].GetInt32();
            vm.RidingFlags();
        }
        else if (item.TryGetProperty("call", out var toggleCall) && toggleCall[0].GetInt64() == 0x800ace90)
        {
            // 800ace90 from the field main loop (80078930): the marks, then 800ad978(1).
            var seats = item.GetProperty("seats"); for (int slot = 0; slot < 3; slot++) host.Menus.SeatsAtOpen[slot] = seats[slot].GetInt32();
            vm.GearToggle();
        }
        else if (item.TryGetProperty("call", out var walkCall)) vm.WalkTo(walkCall[1].GetInt32());   // 80099ac0 called directly
        else vm.Step();
        var after = item.GetProperty("after");
        var expectedVars = Convert.FromHexString(after.GetProperty("vars").GetString()!);
        for (int offset = 0; offset < 0x800; offset += 2)
            if (BinaryPrimitives.ReadUInt16LittleEndian(expectedVars.AsSpan(offset)) != bank.Read(offset, true)) return $"variable 0x{offset:x} retail {BinaryPrimitives.ReadUInt16LittleEndian(expectedVars.AsSpan(offset)):x4}, runtime {bank.Read(offset, true):x4}";
        for (int actor = 0; actor < ActorCount; actor++)
        {
            string? difference = RetailCases.Diff(vm.Entities[actor], after.GetProperty("entities")[actor]);
            if (difference is not null) return $"actor {actor}: {difference}";
            var words = after.GetProperty("actors")[actor]; var state = host.Actor(actor);
            // The oracle reads object words at object index "actor" (0x80110000 + 0x100 * actor); after an exchange of drawn
            // objects (16, fe 1f) another actor reaches that object.
            var model = host.Actor(Array.IndexOf(host.DrawnObjects, actor));
            if (vm.Entities[actor].ObjectFlags != words.GetProperty("object_flags").GetInt32()) return $"actor {actor} object flags retail {words.GetProperty("object_flags").GetInt32():x}, runtime {vm.Entities[actor].ObjectFlags:x}";
            var direction = words.GetProperty("direction");
            (string Name, int Retail, int Runtime)[] fields =
            [
                ("rotation x", words.GetProperty("rotation")[0].GetInt32(), state.RotationX), ("rotation y", words.GetProperty("rotation")[1].GetInt32(), state.RotationY),
                ("rotation z", words.GetProperty("rotation")[2].GetInt32(), state.RotationZ), ("+0xe8", words.GetProperty("partner").GetInt32(), state.Animation),
                ("forward x", words.GetProperty("forward_x").GetInt32(), state.ForwardX), ("forward z", words.GetProperty("forward_z").GetInt32(), state.ForwardZ),
                ("speed", words.GetProperty("speed").GetInt32(), state.AnimationSpeed), ("character", words.GetProperty("character").GetInt32(), state.Character),
                ("+0x104", direction[0].GetInt32(), state.Direction), ("+0x106", direction[1].GetInt32(), state.Direction106), ("+0x108", direction[2].GetInt32(), state.Direction108),
            ];
            foreach (var (field, retail, runtime) in fields) if (retail != runtime) return $"actor {actor} {field} retail {retail:x}, runtime {runtime:x}";
            static string Show(Fixed3 v) => $"({v.X:x},{v.Y:x},{v.Z:x})";
            Fixed3 After(string name) { var t = words.GetProperty(name); return new(t[0].GetInt32(), t[1].GetInt32(), t[2].GetInt32()); }
            if (After("position") != host.Positions[actor]) return $"actor {actor} position retail {Show(After("position"))}, runtime {Show(host.Positions[actor])}";
            if (After("velocity") != state.Velocity) return $"actor {actor} velocity retail {Show(After("velocity"))}, runtime {Show(state.Velocity)}";
            if (After("motion40") != state.Motion40) return $"actor {actor} +0x40 retail {Show(After("motion40"))}, runtime {Show(state.Motion40)}";
            if (After("step") != state.Step) return $"actor {actor} step retail {Show(After("step"))}, runtime {Show(state.Step)}";
            if (words.TryGetProperty("jump_frames", out var jumpAfter))
            {
                (string Name, int Retail, int Runtime)[] jumpWords = [("+0xe0", jumpAfter.GetInt32(), state.JumpFrames), ("lift (model +0x10)", words.GetProperty("lift").GetInt32(), model.Lift),
                    ("+0xea", words.GetProperty("walk").GetInt32(), (short)state.WalkAnimation), ("+0x18", words.GetProperty("bounds")[0].GetInt32(), state.Width),
                    ("+0x1a", words.GetProperty("bounds")[1].GetInt32(), state.Height), ("+0x1c", words.GetProperty("bounds")[2].GetInt32(), state.Depth), ("+0x1e", words.GetProperty("bounds")[3].GetInt32(), state.Radius),
                    ("model +0x18", words.GetProperty("model_speed").GetInt32(), model.ModelSpeed),
                    ("gravity (model +0x1c)", words.GetProperty("gravity").GetInt32(), model.Gravity), ("layer +0x10", words.GetProperty("layer").GetInt32(), host.Layers.GetValueOrDefault(actor))];
                foreach (var (field, retail, runtime) in jumpWords) if (retail != runtime) return $"actor {actor} {field} retail {retail:x}, runtime {runtime:x}";
            }
            if (words.TryGetProperty("zone", out var zoneAfter) && !zoneAfter.EnumerateArray().Select(e => (short)e.GetInt32()).SequenceEqual(state.Zone)) return $"actor {actor} zone (+0x114) retail [{string.Join(',', zoneAfter.EnumerateArray())}], runtime [{string.Join(',', state.Zone)}]";
            if (words.TryGetProperty("scales", out var scalesAfter) && (scalesAfter[0].GetInt32() != state.ScaleX || scalesAfter[1].GetInt32() != state.ScaleY || scalesAfter[2].GetInt32() != state.ScaleZ || words.GetProperty("model2c").GetInt32() != model.Model2C || words.GetProperty("model82").GetInt32() != model.Model82))
                return $"actor {actor} scales / model +0x2c / +0x82 retail {string.Join(',', scalesAfter.EnumerateArray())} {words.GetProperty("model2c")} {words.GetProperty("model82")}, runtime {state.ScaleX},{state.ScaleY},{state.ScaleZ} {model.Model2C} {model.Model82}";
            if (words.TryGetProperty("linked", out var linkedAfter) && (linkedAfter.GetInt32() != state.Linked || words.GetProperty("direction11c").GetInt32() != state.Direction11C || words.GetProperty("object_c").GetInt32() != model.ObjectC || words.GetProperty("object_14").GetInt32() != model.Object14))
                return $"actor {actor} +0x75 / +0x11c / model +0xc / +0x14 retail {linkedAfter} {words.GetProperty("direction11c")} {words.GetProperty("object_c")} {words.GetProperty("object_14")}, runtime {state.Linked} {state.Direction11C} {model.ObjectC} {model.Object14}";
            if (words.TryGetProperty("triangles", out var trianglesAfter))
            {
                if (!trianglesAfter.EnumerateArray().Select(e => (short)e.GetInt32()).SequenceEqual(state.Triangles)) return $"actor {actor} +8 triangles retail [{string.Join(',', trianglesAfter.EnumerateArray())}], runtime [{string.Join(',', state.Triangles)}]";
                if (words.GetProperty("walk_height").GetInt32() != state.WalkHeight) return $"actor {actor} +0x72 retail {words.GetProperty("walk_height")}, runtime {state.WalkHeight}";
                var n = words.GetProperty("normal"); var normal = host.SurfaceNormal(actor);
                if ((n[0].GetInt32(), n[1].GetInt32(), n[2].GetInt32()) != normal) return $"actor {actor} +0x50 normal retail {n}, runtime {normal}";
            }
            if (words.TryGetProperty("elevation", out var elevationAfter) && elevationAfter.GetInt32() != state.Elevation) return $"actor {actor} +0xec retail {elevationAfter.GetInt32()}, runtime {state.Elevation}";
            if (words.TryGetProperty("parts", out var partsAfter) && !partsAfter.EnumerateArray().Select(e => e.GetInt32()).SequenceEqual(state.PartWords)) return $"actor {actor} +0x118 part words retail [{string.Join(',', partsAfter.EnumerateArray())}], runtime [{string.Join(',', state.PartWords)}]";
            if (words.TryGetProperty("previous", out var previousAfter) && (previousAfter[0].GetInt32() != state.Previous.X || previousAfter[1].GetInt32() != state.Previous.Y || previousAfter[2].GetInt32() != state.Previous.Z || words.GetProperty("stuck").GetInt32() != state.StuckFrames))
                return $"actor {actor} +0x68..+0x6e retail {previousAfter} {words.GetProperty("stuck")}, runtime {state.Previous} {state.StuckFrames}";
            if (words.TryGetProperty("model_speed", out var speedAfter) && speedAfter.GetInt32() != model.ModelSpeed) return $"actor {actor} model +0x18 retail {speedAfter.GetInt32():x}, runtime {model.ModelSpeed:x}";
            if (words.TryGetProperty("tilt", out var tiltAfter) && tiltAfter.GetInt32() != state.Tilt) return $"actor {actor} +0x70 retail {tiltAfter.GetInt32():x}, runtime {state.Tilt:x}";
            if (words.TryGetProperty("idle", out var idleAfter) && (idleAfter.GetInt32() != (short)state.IdleAnimation || words.GetProperty("walk").GetInt32() != (short)state.WalkAnimation))
                return $"actor {actor} +0xe6 / +0xea retail {idleAfter} {words.GetProperty("walk")}, runtime {(short)state.IdleAnimation} {(short)state.WalkAnimation}";
            if (words.GetProperty("counter").GetInt32() != state.Counter) return $"actor {actor} +0xe2 retail {words.GetProperty("counter").GetInt32()}, runtime {state.Counter}";
            if (actor == 0 && instruction[0] is 0xe8 or 0xe9)
            {
                // e8/e9: the drawn axes retail wrote (sentinel 0x7fff0000 before) against the runtime's drawn call.
                var drawn = words.GetProperty("drawn"); string? Axis(int index) { int v = drawn[index].GetInt32(); return v == 0x7fff0000 ? "-" : v.ToString(); }
                string expected = drawn.EnumerateArray().Any(v => v.GetInt32() != 0x7fff0000) ? $"drawn(0,{Axis(0)},{Axis(1)},{Axis(2)})" : "";
                string runtime = host.Calls.LastOrDefault(call => call.StartsWith("drawn(", StringComparison.Ordinal)) ?? "";
                if (expected != runtime) return $"drawn position retail {expected}, runtime {runtime}";
            }
            if (words.TryGetProperty("object_position", out var objectAfter) && After("object_position") != model.ModelPosition) return $"object {actor} +0..+8 retail {Show(After("object_position"))}, runtime {Show(model.ModelPosition)}";
            if (words.GetProperty("frames").GetInt32() != state.Frames) return $"actor {actor} frames retail {words.GetProperty("frames").GetInt32()}, runtime {state.Frames}";
        }
        int[] charactersAfter = after.TryGetProperty("staging", out var staged) ? staged.GetProperty("characters").EnumerateArray().Select(e => (int)e.GetInt64()).ToArray() : Ints("characters");
        var party = after.GetProperty("party");
        for (int slot = 0; slot < 3; slot++) if (party[slot].GetInt32() != host.PartyActor(slot)) return $"party actor {slot} retail {party[slot].GetInt32():x}, runtime {host.PartyActor(slot):x}";
        var gear = after.GetProperty("in_gear");
        // An empty slot's in-Gear byte has no reader until fe 18 clears it (retail fe 19 leaves stale ones at field start).
        for (int slot = 0; slot < 3; slot++) if (charactersAfter[slot] != 0xff && (gear[slot].GetInt32() != 0) != host.InGear[slot]) return $"slot {slot} in Gear retail {gear[slot].GetInt32()}, runtime {host.InGear[slot]}";
        for (int index = 0; index < windows.Length; index++)
            if (after.GetProperty("windows")[index].GetInt32() != host.DialogueWindows[index].State) return $"window {index} state retail {after.GetProperty("windows")[index].GetInt32()}, runtime {host.DialogueWindows[index].State}";
        if (after.GetProperty("controlled").GetInt32() != host.ControlledActor) return $"controlled actor retail {after.GetProperty("controlled").GetInt32()}, runtime {host.ControlledActor}";
        if ((after.GetProperty("yielded").GetInt32() != 0) != vm.Yielded) return $"yield retail {after.GetProperty("yielded").GetInt32()}, runtime {vm.Yielded}";
        if ((after.GetProperty("ended").GetInt32() != 0) != vm.SlotEnded) return $"slot ended retail {after.GetProperty("ended").GetInt32()}, runtime {vm.SlotEnded}";
        // Engine calls: the retail stubs against the host's.
        var retailCalls = new List<string>(); long drawer = 0; var retailAnimations = new List<string>();   // 16's entry placement belongs to the actor it drew
        foreach (var call in after.GetProperty("calls").EnumerateArray())
        {
            var a = call.GetProperty("args").EnumerateArray().Select(e => e.GetInt64()).ToArray(); long ra = call.GetProperty("ra").GetInt64();
            if (call.GetProperty("name").GetString() == "sprite") drawer = a[0];
            switch (call.GetProperty("name").GetString())
            {
                case "place": retailCalls.Add($"place({(call.TryGetProperty("actor", out var placed) ? placed.GetInt32() : 0)},{a[0]},{a[1]})"); break;   // 800afd1c at the call
                case "height": retailCalls.Add($"height(0,{a[0]})"); break;
                case "entry": retailCalls.Add($"entry({drawer},{a[0]})"); break;
                case "sprite" when ra is Absent or DrawnAbsent or 0x8008c280: retailCalls.Add($"absent({a[0]})"); break;
                case "sprite" when ra == DrawnMember: retailCalls.Add($"member(0,{Ints("characters")[a[1]]},{a[1]},{a[3]})"); break;
                case "sprite" when ra == PresentA:   // 16 in Gear graphics: the field's own member (800ae294 slot + 800b2268), CLUT bank 0
                {
                    var drawn = host.Sprites.LastOrDefault(entry => entry.Actor == a[0]);
                    if (drawn.Setup.Scale == 0 || drawn.Setup.VramSlot != a[1] || drawn.Setup.ClutBank != a[3] || drawn.Setup.ClutX != a[4] || drawn.Setup.Scale != a[5] || drawn.Setup.Mode != a[6] || (drawn.Setup.BankMember | 0x80) != a[5])
                        return $"16 Gear drawing retail ({string.Join(',', a)}), runtime {drawn}";
                    break;
                }
                case "sprite" when ra is PresentB: { int character = after.GetProperty("actors")[(int)a[0]].GetProperty("character").GetInt32(); retailCalls.Add($"member({a[0]},{character},{Array.IndexOf(charactersAfter, character)})"); break; }
                case "sprite" when ra == 0x8008c140 && (a[5] & 0x80) == 0: retailCalls.Add($"member({a[0]},{charactersAfter[a[1]]},{a[1]})"); break;
                // Party staging (retail_party_cases.py): the disc reads, decode and free, DrawSync and the moves 80077268 commits.
                case "free" when ra == 0x8008aa8c: retailCalls.Add("free_file(0)"); break;   // fe 4e
                case "cdbusy" or "cdwait" or "cddir" or "cdread" or "free" or "drawsync" or "commit": break;
                case "cdfile": retailCalls.Add($"read-drawing({staged.GetProperty("slot").GetInt32()},{a[0] - 5})"); break;
                case "decode": retailCalls.Add($"bind-drawing({Array.IndexOf(PartyBanks, a[1])})"); break;
                case "recreate": retailCalls.Add($"recreate({a[0]})"); break;
                case "placeat": retailCalls.Add($"place-at({a[0]},{a[1]})"); break;
                case "surface" when ra == 0x80080d80: break;   // 80080a74's per-layer triangles: the host's RecreateActor
                case "sprite" when ra == 0x800a13ec:   // 93: 80076ac0 and 800a0c94 make the actor the rig body of the next slot
                {
                    // 800b21dc[slot] holds resource * 2 as a halfword: the host's call names the resource it was given.
                    int rigSlot = item.GetProperty("rigs").GetInt32(), doubled = after.GetProperty("rig_resources")[rigSlot].GetInt32();
                    string? given = host.Calls.FirstOrDefault(c => c.StartsWith($"rig(0,{rigSlot},", StringComparison.Ordinal));
                    if (given == null || ((int.Parse(given[(given.LastIndexOf(',') + 1)..^1]) * 2) & 0xffff) != doubled) return $"93: retail slot {rigSlot} resource*2 {doubled:x}, runtime {given ?? "no rig call"}";
                    retailCalls.Add(given); break;
                }
                case "sprite" when ra == GearActor: retailCalls.Add($"member({a[0]},{charactersAfter[a[1]]},{a[1]})"); break;   // 5c
                case "sprite" when ra is BankA or BankB or DefaultDrawing:
                    if (host.Sprites.Count != 1) return $"{host.Sprites.Count} runtime sprite setups";
                    var setup = host.Sprites[0].Setup;
                    if (host.Sprites[0].Actor != a[0] || setup.VramSlot != a[1] || setup.BankMember != a[1] || setup.ClutBank != a[3] || setup.ClutX != a[4] || setup.Scale != a[5] || setup.Mode != a[6])
                        return $"sprite retail ({string.Join(',', a)}), runtime {host.Sprites[0]}";
                    break;
                case "surface" when ra == 0x8009e5fc: break;   // 8009e574's own layer lookups: the host's placement
                case "surface": retailCalls.Add($"surface({a[2]},{a[0]},{a[1]})"); break;
                case "material": break;
                case "alloc": break;                             // 80031bdc: 17's zone block (the zone itself is compared)                          // 80080968 inside 8009e574 (+0x14 is the motion cases')
                case "encounter": break; // stubbed here; retail_encounter_cases.py runs 80079288 live (EncounterCases)
                case "module" or "preload": break;
                case "walkmesh" or "push" or "model": break;
                case "graphics": break; // fe 1e's kernel bank reload (drawings decode on demand) // motion cases compare the walk steps above // battle preloads; the encounter cases compare the request
                case "sound": retailCalls.Add($"sound-or-stop {a[0]} {a[1]}"); break;
                case "face": retailCalls.Add($"face(0,{(short)a[1]})"); break;
                // 800821f4's starts: 800245d8(object, animation) for a model (by the actor holding the object afterwards), 801e8330(slot, ..)
                // for a rig body. fe 20 compares them (the Gear's animation 6); elsewhere +0xe8 is compared.
                case "animate" when ra == 0x800822d0:
                {
                    int drawnObject = (int)((a[0] & 0xffffffffL) - 0x80110000L) / 0x100;
                    int holder = after.TryGetProperty("drawn_objects", out var holders) ? Enumerable.Range(0, ActorCount).FirstOrDefault(actor => holders[actor].GetInt32() == drawnObject, -1) : drawnObject;
                    retailAnimations.Add($"animate({holder},{a[1]})"); break;
                }
                case "animate" when ra is 0x800822fc or 0x80082340: retailAnimations.Add($"rig-animate({a[0]})"); break;
                case "animate": break;
                case "particles_stop": retailCalls.Add($"particles-stop({a[0]},{a[1] & 0xff})"); break;   // 800a98e8
                case "rig_remove": retailCalls.Add($"rig_remove({a[0]})"); break;     // 801e8030
                case "rig_pause": retailCalls.Add($"rig_pause({a[0]})"); break;       // the slot's controller +0x34 = 0
                case "blend": retailCalls.Add($"blend({((a[0] & 0xffffffffL) - 0x80110000L) / 0x100},{a[1]})"); break;   // 80023290 on the actor's drawn object
                case "pages": retailCalls.Add($"pages({string.Join(',', a)})"); break;                     // 8002303c's table, entries 1..
                case "speed" or "turn": break; // presented through ActorChanged
                default: return $"unexpected retail call {call.GetProperty("name").GetString()} from {ra:x}";
            }
        }
        // 800a0524's matrix copy (field entity +0xc..+0x28): an actor whose matrix changed took another's (as it stood before).
        for (int actor = 0; actor < ActorCount; actor++)
        {
            var words = after.GetProperty("actors")[actor];
            if (!words.TryGetProperty("matrix", out var matrixAfter)) continue;
            string Matrix(JsonElement m) => string.Join(',', m.EnumerateArray());
            string now = Matrix(matrixAfter), was = Matrix(actors[actor].GetProperty("matrix"));
            if (now == was) continue;
            int from = Enumerable.Range(0, ActorCount).FirstOrDefault(other => Matrix(actors[other].GetProperty("matrix")) == now, -1);
            retailCalls.Add($"matrix({actor},{from})");
        }
        if (instruction.Length > 1 && instruction[0] == 0xfe && instruction[1] == 0x20)
        {
            // The host presents an animation start as 800821f4 does: nothing without object flag 0x40, a rig body (+4 0x2000)
            // through its slot (+0x12c bits 13..15), nothing with +4 0x1000000, else the model (0xff plays 0).
            var runtimeAnimations = new List<string>();
            foreach (var (actor, animation) in host.AnimationStarts)
            {
                var entity = vm.Entities[actor];
                if ((entity.ObjectFlags & 0x40) == 0) continue;
                if ((entity.Flags4 & 0x2000) != 0) runtimeAnimations.Add($"rig-animate({entity.Flags12C >> 13 & 7})");
                else if ((entity.Flags4 & 0x1000000) == 0) runtimeAnimations.Add($"animate({actor},{((short)animation == 0xff ? 0 : animation)})");
            }
            if (!retailAnimations.SequenceEqual(runtimeAnimations)) return $"animation starts retail [{string.Join(' ', retailAnimations)}], runtime [{string.Join(' ', runtimeAnimations)}]";
        }
        if (after.TryGetProperty("seats", out var seatsAfter))
        {
            // 800ace90 on an empty slot (80062590 word 0xff): 8001acf0 reads past the character records; that mark is never read.
            bool toggle = item.TryGetProperty("call", out var called) && called[0].GetInt64() == 0x800ace90;
            for (int slot = 0; slot < 3; slot++) if (!(toggle && Ints("characters")[slot] == 0xff) && seatsAfter[slot].GetInt32() != host.Menus.SeatsAtOpen[slot]) return $"8006be2c slot {slot} retail {seatsAfter[slot].GetInt32()}, runtime {host.Menus.SeatsAtOpen[slot]}";
            if (after.GetProperty("running").GetInt32() != vm.Actor) return $"800afd1c retail {after.GetProperty("running").GetInt32()}, runtime {vm.Actor}";
        }
        if (after.TryGetProperty("drawn_objects", out var drawnObjects))
            for (int actor = 0; actor < ActorCount; actor++)
                if (drawnObjects[actor].GetInt32() != host.DrawnObjects[actor]) return $"actor {actor} drawn object (field entity +4) retail {drawnObjects[actor].GetInt32()}, runtime {host.DrawnObjects[actor]}";
        if (after.TryGetProperty("rigs", out var rigsAfter) && rigsAfter.GetInt32() != vm.Rigs.Count) return $"800b2264 retail {rigsAfter.GetInt32()}, runtime {vm.Rigs.Count}";
        if (after.TryGetProperty("rig_word", out var rigWordAfter) && rigWordAfter.GetInt32() != vm.Rigs.FrameWord) return $"800b234a retail {rigWordAfter.GetInt32():x}, runtime {vm.Rigs.FrameWord:x}";
        if (after.TryGetProperty("looks", out var looksAfter))
            for (int actor = 0; actor < ActorCount; actor++)
            {
                var look = looksAfter[actor]; var words = host.Actor(actor); var before = actors[actor].GetProperty("look");
                if (look.GetProperty("rig").GetInt32() != words.RigRecord || look.GetProperty("rate").GetInt32() != words.TurnRate11E || look.GetProperty("lift").GetInt32() != words.SpriteLift
                    || (int)(look.GetProperty("w134").GetUInt32() >> 5 & 3) != words.SpriteDrawMode || (look.GetProperty("w134").GetUInt32() & ~0x60u) != (before.GetProperty("w134").GetUInt32() & ~0x60u))
                    return $"actor {actor} +0x128 / +0x11e / +0x134 / +0xee retail {look}, runtime {words.RigRecord:x} {words.TurnRate11E:x} {words.SpriteDrawMode} {words.SpriteLift:x}";
            }
        if (after.TryGetProperty("sprites", out var spritesAfter))
            for (int actor = 0; actor < ActorCount; actor++)
            {
                var sprite = spritesAfter[actor]; var words = host.Actor(actor);
                if (sprite.GetProperty("signal").GetInt32() != (host.SpriteSignal(actor) & 0xffff)) return $"actor {actor} travel +0x0c retail {sprite.GetProperty("signal").GetInt32():x}, runtime {host.SpriteSignal(actor):x}";
                for (int channel = 0; channel < 6; channel++)
                    if (sprite.GetProperty("colours")[channel].GetInt32() != words.Colours[channel]) return $"actor {actor} +0x{0xfc + channel:x} retail {sprite.GetProperty("colours")[channel].GetInt32():x}, runtime {words.Colours[channel]:x}";
                if (sprite.GetProperty("flags130").GetUInt32() != vm.Entities[actor].Flags130) return $"actor {actor} +0x130 retail {sprite.GetProperty("flags130").GetUInt32():x}, runtime {vm.Entities[actor].Flags130:x}";
            }
        if (extra?.Invoke(item, host) is { } different) return different;
        if (after.TryGetProperty("push", out var pushAfter) && (pushAfter[0].GetInt32() != (short)host.SurfacePushScale || pushAfter[1].GetInt32() != (ushort)host.SurfacePushHeading)) return $"800b218c / 800b2178 retail {pushAfter[0].GetInt32():x} {pushAfter[1].GetInt32():x}, runtime {host.SurfacePushScale:x} {host.SurfacePushHeading:x}";
        if (after.TryGetProperty("stand", out var standAfter) && (standAfter.GetInt32() != vm.Trail.FollowersStand || after.GetProperty("ground_byte").GetInt32() != (short)host.Menus.Override
            || after.GetProperty("entry_modes")[0].GetInt32() != host.EntryModes.Encounter || after.GetProperty("entry_modes")[1].GetInt32() != host.EntryModes.Scripted))
            return $"800b234e / 800b234c / 800b2355..56 retail {standAfter} {after.GetProperty("ground_byte")} {after.GetProperty("entry_modes")}, runtime {vm.Trail.FollowersStand} {(short)host.Menus.Override} {host.EntryModes}";
        if (item.TryGetProperty("material_table", out _) && after.TryGetProperty("material_table", out var tableAfter))
            for (int index = 0; index < tableAfter.GetArrayLength(); index++)
                if (tableAfter[index].GetUInt32() != host.MaterialTable[index]) return $"material {index} (800afb20) retail {tableAfter[index].GetUInt32():x8}, runtime {host.MaterialTable[index]:x8}";
        if (after.TryGetProperty("party_words", out var wordsAfter) && item.TryGetProperty("party_words", out _)
            && (wordsAfter[0].GetInt32() != host.PartyPlacing || (wordsAfter[1].GetInt32() != 0) != host.PartyActorsSuspended || (wordsAfter[2].GetInt32() != 0) != host.IdleMarksSuppressed || wordsAfter[3].GetInt32() != vm.Trail.KeepUp))
            return $"800b2348 / 21cc / 21ce / 21cf retail {wordsAfter}, runtime {host.PartyPlacing} {host.PartyActorsSuspended} {host.IdleMarksSuppressed} {vm.Trail.KeepUp}";
        if (after.TryGetProperty("seed", out var seedAfter) && seedAfter.GetUInt32() != host.Random.Seed) return $"8005a1fc retail {seedAfter.GetUInt32():x8}, runtime {host.Random.Seed:x8}";
        if (after.TryGetProperty("turn_rate", out var turnAfter) && turnAfter.GetInt32() != vm.TurnRate) return $"800b21b4 retail {turnAfter.GetInt32():x}, runtime {vm.TurnRate:x}";
        if (after.TryGetProperty("field", out var fieldAfter) && fieldAfter.GetInt32() != host.CurrentField) return $"8004f34c retail {fieldAfter.GetInt32():x}, runtime {host.CurrentField:x}";
        if (after.TryGetProperty("gears", out var gearsAfter) && (gearsAfter.GetInt32() != 0) != host.PartyGearGraphics) return $"800b2268 retail {gearsAfter.GetInt32()}, runtime {host.PartyGearGraphics}";
        if (instruction.Length > 1 && instruction[0] == 0xfe && instruction[1] == 0xae && after.TryGetProperty("launch", out var launchAfter)
            && (launchAfter[0].GetInt32() != (ushort)host.LaunchTicks || launchAfter[1].GetInt32() != (short)host.LaunchCounter || launchAfter[2].GetInt32() != (short)host.LaunchEnabled || launchAfter[3].GetInt32() != (short)host.LaunchAnimation))
            return $"800b2340..46 retail {launchAfter}, runtime {host.LaunchTicks} {host.LaunchCounter} {host.LaunchEnabled} {host.LaunchAnimation}";
        if (after.TryGetProperty("jump", out var jumpWordsAfter) && (jumpWordsAfter.GetProperty("still").GetInt32() != vm.StillFrames || jumpWordsAfter.GetProperty("counter").GetInt32() != (short)host.LaunchCounter || jumpWordsAfter.GetProperty("index").GetInt32() != vm.JumpTrailIndex))
            return $"800adb02 / 800b2342 / 800adb28 retail {jumpWordsAfter}, runtime {vm.StillFrames} {(short)host.LaunchCounter} {vm.JumpTrailIndex:x}";
        if (collision && CollisionCases.Compare(item, vm, host) is { } collided) return collided;
        if (motion)
        {
            var expected = after.GetProperty("motion"); var state = host.Actor(0);
            if ((int)expected.GetProperty("material").GetUInt32() != state.Material) return $"+0x14 retail {expected.GetProperty("material").GetUInt32():x}, runtime {state.Material:x}";
            if (expected.GetProperty("counter3").GetInt32() != state.Counter3) return $"+0xe3 retail {expected.GetProperty("counter3").GetInt32()}, runtime {state.Counter3}";
            if (expected.GetProperty("fall").GetInt32() != state.Fall) return $"+0xf0 retail {expected.GetProperty("fall").GetInt32():x}, runtime {state.Fall:x}";
            string walks = string.Join(' ', expected.GetProperty("steps").EnumerateArray().Select(step => $"walk(0,{step[0].GetInt32()},{step[1].GetInt32()},{step[2].GetInt32()})"));
            string runtimeWalks = string.Join(' ', host.Calls.Where(call => call.StartsWith("walk(", StringComparison.Ordinal)));
            if (walks != runtimeWalks) return $"walks retail [{walks}], runtime [{runtimeWalks}]";
            host.Calls.RemoveAll(call => call.StartsWith("walk(", StringComparison.Ordinal) || call.StartsWith("face(", StringComparison.Ordinal));
        }
        var runtimeCalls = host.Calls.Where(call => !call.StartsWith("encounter(", StringComparison.Ordinal) && !call.StartsWith("party(", StringComparison.Ordinal) && !call.StartsWith("control(", StringComparison.Ordinal) && !call.StartsWith("board(", StringComparison.Ordinal) && !call.StartsWith("leave(", StringComparison.Ordinal) && !call.StartsWith("stop(", StringComparison.Ordinal) && !call.StartsWith("face(", StringComparison.Ordinal) && !call.StartsWith("commit(", StringComparison.Ordinal)).ToList();
        runtimeCalls.RemoveAll(call => call.StartsWith("drawn(", StringComparison.Ordinal));
        runtimeCalls.InsertRange(0, host.RecordedSound.Calls);
        foreach (var call in host.Calls) if (call.StartsWith("face(", StringComparison.Ordinal)) runtimeCalls.Add(call);
        retailCalls = retailCalls.Where(call => call.StartsWith("sound-or-stop", StringComparison.Ordinal)).Concat(retailCalls.Where(call => !call.StartsWith("face(", StringComparison.Ordinal) && !call.StartsWith("sound-or-stop", StringComparison.Ordinal))).Concat(retailCalls.Where(call => call.StartsWith("face(", StringComparison.Ordinal))).ToList();
        // Matrix copies (synthesised from the retail matrices) are compared apart from the call order.
        var retailMatrices = retailCalls.Where(call => call.StartsWith("matrix(", StringComparison.Ordinal)).ToList(); retailCalls.RemoveAll(call => call.StartsWith("matrix(", StringComparison.Ordinal));
        var runtimeMatrices = runtimeCalls.Where(call => call.StartsWith("matrix(", StringComparison.Ordinal)).ToList(); runtimeCalls.RemoveAll(call => call.StartsWith("matrix(", StringComparison.Ordinal));
        // Several copies in one call (800ad978 swaps up to three slots) chain: compare their effect on the matrices.
        if (!retailMatrices.SequenceEqual(runtimeMatrices) && runtimeMatrices.Count > 1)
        {
            var matrices = Enumerable.Range(0, ActorCount).Select(actor => actors[actor].TryGetProperty("matrix", out var m) ? string.Join(',', m.EnumerateArray()) : "").ToArray();
            foreach (var copy in runtimeMatrices) { var pair = copy[7..^1].Split(','); matrices[int.Parse(pair[0])] = matrices[int.Parse(pair[1])]; }
            bool same = true;
            for (int actor = 0; actor < ActorCount; actor++)
                if (after.GetProperty("actors")[actor].TryGetProperty("matrix", out var m) && string.Join(',', m.EnumerateArray()) != matrices[actor]) same = false;
            if (same) retailMatrices = runtimeMatrices;
        }
        if (!retailMatrices.SequenceEqual(runtimeMatrices)) return $"matrix copies retail [{string.Join(' ', retailMatrices)}], runtime [{string.Join(' ', runtimeMatrices)}]";
        if (!retailCalls.SequenceEqual(runtimeCalls)) return $"calls retail [{string.Join(' ', retailCalls)}], runtime [{string.Join(' ', runtimeCalls)}]";
        return null;
    }
}
