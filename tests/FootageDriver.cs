using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// Footage comparison driver: the disc path from power-on, played with pad presses only, capturing frames to set beside
/// retail footage. Unlike the route validator it does not hurry: the boot movie, the title and its attract showings and
/// New Game's opening movie can be watched (<c>--watch-boot=N</c>, <c>--watch-opening</c>), and a pad script presses
/// buttons at given ticks (menus, walks). Everything else is a player's default: confirm taps through dialogue windows,
/// the route battle player in battles.
/// Args: --disc-root=PATH --ticks=N (all phases) --capture=PREFIX --frames=N (a capture every N ticks)
/// [--frames-from=T] [--frames-to=T] [--watch-boot=N (no input for the first N ticks)] [--watch-opening (New Game's
/// movie plays out)] [--save-root=DIR --continue=N (Continue, slot N; DIR is never the player's user://saves)]
/// [--pad=T:ACTION[:LEN],... (ticks counted from the first field the run enters after the title; ACTION one of the
/// input map's actions, '+' joins several; LEN frames held, default 2)] [--no-auto (no confirm taps, no battle player)].
/// [--bare (each capture is followed by one with the dialogue windows' canvas hidden, for the window oracle's backdrop)]
/// [--pages (a capture whenever a window's text has stood still for eight field frames: a full page, a pause or the
/// message's end, once per text shown)].
/// Prints FOOTAGE lines: phase changes with the tick, every field entered, battles, captures (with the windows' frame
/// count, XenoFieldHost.DialogueFrames; XENO_WINDOW_TRACE=1 logs the windows' opens and pad words against it).
/// </summary>
public partial class FootageDriver : Node
{
    private string _capture = ""; private int _captures; private static int _tick;
    private bool _bare, _pages; private DiscFieldView? _counted; private readonly string[] _page = new string[Xeno.Field.FieldDialogueWindows.Count], _captured = new string[Xeno.Field.FieldDialogueWindows.Count]; private readonly int[] _still = new int[Xeno.Field.FieldDialogueWindows.Count]; private int _pageFrame = -1;

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int ticks = 3600, frames = 0, framesFrom = 0, framesTo = int.MaxValue, watchBoot = 0, continueSlot = 0; bool watchOpening = false, auto = true; string saveRoot = ""; double frameTimes = 0; bool newMaterials = false;
            var pad = new List<(int At, string Action, int Length)>(); var dumps = new HashSet<int>(); int traceFrom = -1, traceTo = -1;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                string Value() => arg[(arg.IndexOf('=') + 1)..];
                if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(Value());
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) _capture = Value();
                else if (arg.StartsWith("--frames=", StringComparison.Ordinal)) frames = int.Parse(Value());
                else if (arg.StartsWith("--frames-from=", StringComparison.Ordinal)) framesFrom = int.Parse(Value());
                else if (arg.StartsWith("--frames-to=", StringComparison.Ordinal)) framesTo = int.Parse(Value());
                else if (arg.StartsWith("--watch-boot=", StringComparison.Ordinal)) watchBoot = int.Parse(Value());
                else if (arg == "--watch-opening") watchOpening = true;
                else if (arg == "--no-auto") auto = false;
                else if (arg == "--bare") _bare = true;
                else if (arg == "--pages") _pages = true;
                else if (arg == "--new-materials") newMaterials = true;
                else if (arg.StartsWith("--frame-times=", StringComparison.Ordinal)) frameTimes = double.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--trace-ops=", StringComparison.Ordinal)) { var range = Value().Split('-'); traceFrom = int.Parse(range[0]); traceTo = int.Parse(range[1]); }
                else if (arg.StartsWith("--dump-at=", StringComparison.Ordinal)) foreach (string at in Value().Split(',')) dumps.Add(int.Parse(at));
                else if (arg.StartsWith("--save-root=", StringComparison.Ordinal)) saveRoot = Value();
                else if (arg.StartsWith("--continue=", StringComparison.Ordinal)) continueSlot = int.Parse(Value());
                else if (arg.StartsWith("--pad=", StringComparison.Ordinal))
                    foreach (string step in Value().Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = step.Split(':');
                        if (parts.Length is < 2 or > 3) throw new ArgumentException("Bad --pad step: " + step);
                        foreach (string action in parts[1].Split('+')) if (!InputMap.HasAction(action)) throw new ArgumentException($"No input action {action} in --pad step {step}");
                        pad.Add((int.Parse(parts[0]), parts[1], parts.Length == 3 ? int.Parse(parts[2]) : 2));
                    }
            }
            if (continueSlot > 0 && saveRoot == "") throw new ArgumentException("--continue needs --save-root (the player's own saves are never used).");
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            if (saveRoot != "") loop.SaveRoot = saveRoot;
            // --load-timings (analysis only): each field opcode's time joins the load report as op_XX (sums per opcode).
            if (LoadTimings.Enabled && traceFrom < 0)
                DiscFieldView.InterpreterCreated = vm =>
                {
                    var table = (Action<FieldInterpreter>?[])typeof(FieldInterpreter).GetField("_handlers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(vm)!;
                    for (int code = 0; code < table.Length; code++)
                        if (table[code] is { } original) { string name = $"op_{code:x2}"; table[code] = machine => { using var timing = LoadTimings.Measure(name); original(machine); }; }
                };
            // --trace-ops=FROM-TO (analysis only): every field instruction executed in that tick range, with actor and PC.
            if (traceFrom >= 0)
                DiscFieldView.InterpreterCreated = vm =>
                {
                    var table = (Action<FieldInterpreter>?[])typeof(FieldInterpreter).GetField("_handlers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(vm)!;
                    for (int code = 0; code < table.Length; code++)
                        if (table[code] is { } original)
                            table[code] = machine =>
                            {
                                if (_tick >= traceFrom && _tick <= traceTo)
                                {
                                    var info = FieldOpcodes.At(machine.Code, machine.Entity.Pc);
                                    GD.Print($"FOOTAGE op tick={_tick} actor={machine.Actor} pc={machine.Entity.Pc:x4} {info.Name} bytes={Convert.ToHexString(machine.Code.Slice(machine.Entity.Pc, Math.Min(info.Length > 0 ? info.Length : 8, machine.Code.Length - machine.Entity.Pc)))}");
                                }
                                original(machine);
                            };
                };
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.ReturnToTitle();
            string phase = "", held = ""; int screenTicks = 0, fieldStart = -1, lastField = int.MinValue, confirmAge = 0; bool chosen = false;
            RouteBattlePlayer? battlePlayer = null; Xeno.Combat.BattleEncounter? battleOf = null;
            // --frame-times=MS: each iteration's wall time (one rendered frame plus the game tick), every frame over MS printed
            // with what happened in it: the tick's own time, the pipelines the renderer compiled and the collections the GC ran.
            ulong lastFrame = Time.GetTicksUsec(); double tickMs = 0, worst = 0; int slow = 0; string worstAt = "";
            long[] pipelines = PipelineCounts(); int[] gcs = { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
            for (int tick = 0; tick < ticks; tick++)
            {
                _tick = tick;
                if (frameTimes > 0)
                {
                    ulong nowUs = Time.GetTicksUsec(); double ms = (nowUs - lastFrame) / 1000.0; lastFrame = nowUs;
                    long[] p = PipelineCounts(); int[] g = { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
                    if (ms > frameTimes && tick > 1)
                    {
                        slow++; string fieldInfo = IsInstanceValid(loop.DiscField) ? $" windows={loop.DiscField!.Host.WindowsOpen}" : "";
                        string at = $"tick={tick - 1} phase={phase} field={loop.FieldId}{fieldInfo} battle={loop.DiscBattle != null}";
                        GD.Print($"FOOTAGE slow_frame ms={ms:F1} tick_ms={tickMs:F1} {at} pipelines(canvas,mesh,surface,draw,spec)=" +
                            string.Join(',', p.Select((v, i) => v - pipelines[i])) + $" gc={g[0] - gcs[0]},{g[1] - gcs[1]},{g[2] - gcs[2]}");
                        if (ms > worst) { worst = ms; worstAt = at; }
                        LoadTimings.Report($"slow_frame tick={tick - 1}"); // --load-timings: what was built in it
                    }
                    pipelines = p; gcs = g;
                }
                bool battle = loop.DiscBattle != null || loop.DiscBattleFormation >= 0 && !IsInstanceValid(loop.DiscField);
                bool window = IsInstanceValid(loop.DiscField) && loop.DiscField!.Host.WindowsOpen;
                string now = loop.Boot != null ? "boot" : loop.DiscLoadScreenOpen ? "load" : battle ? "battle" : loop.MainMenu.IsOpen ? "menu"
                    : loop.FieldId == TitleLoop.TitleField ? (chosen ? "opening" : "title") : loop.FieldId < 0 ? "none" : $"field{loop.FieldId}";
                if (now != phase) { GD.Print($"FOOTAGE phase {now} tick={tick} field={loop.FieldId} entry={loop.FieldEntry}"); phase = now; }
                if (loop.FieldId != lastField) { lastField = loop.FieldId; if (fieldStart < 0 && chosen && loop.FieldId >= 0 && loop.FieldId != TitleLoop.TitleField) { fieldStart = tick; GD.Print($"FOOTAGE pad_zero tick={tick} field={loop.FieldId}"); } }
                if (loop.Failure != "") { GD.Print("FOOTAGE stop reason=" + loop.Failure.Split('\n')[0]); await Capture($"stop-t{tick}"); break; }
                // Input: the pad script first, then the player's defaults.
                string want = "";
                if (fieldStart >= 0) foreach (var (at, action, length) in pad) if (tick - fieldStart >= at && tick - fieldStart < at + length) want = action;
                if (want == "" && tick >= watchBoot)
                {
                    if (loop.DiscLoadScreenOpen)
                    {
                        // The load screen: New Game (cursor up, confirm) or Continue (confirm, down to slot N, confirm).
                        screenTicks++; int step = screenTicks / 20, at = screenTicks % 20;
                        string? key = continueSlot > 0 ? (step == 1 ? "ui_accept" : step >= 2 && step < continueSlot + 1 ? "ui_down" : step == continueSlot + 1 ? "ui_accept" : null)
                            : (step == 1 ? "ui_up" : step == 2 ? "ui_accept" : null);
                        if (key != null && at < 2) want = key;
                        if (key != null && step >= (continueSlot > 0 ? continueSlot + 1 : 2)) chosen = true;
                    }
                    else if (phase == "boot") { confirmAge++; if (confirmAge % 16 < 2) want = "field_start"; } // start skips the boot movie (800769a4)
                    else if (phase == "title" || phase == "opening" && !watchOpening || auto && window) { confirmAge++; if (confirmAge % 16 < 2) want = "ui_accept"; }
                    else if (auto && battle && IsInstanceValid(loop.DiscBattle) && loop.DiscBattle!.Encounter is { } encounter)
                    {
                        if (battlePlayer == null || battleOf != encounter) { battlePlayer = new RouteBattlePlayer(line => GD.Print($"FOOTAGE battle_player tick={tick} {line}")); battleOf = encounter; }
                        want = battlePlayer.Step(encounter) ?? "";
                    }
                    else if (auto && battle) { confirmAge++; if (confirmAge % 12 < 2) want = "ui_accept"; }
                }
                if (want != held) { if (held != "") Press(held, false); if (want != "") Press(want, true); held = want; }
                if (dumps.Contains(tick)) Dump(GetTree().Root, tick);
                if (newMaterials) NewMaterials(GetTree().Root, tick);
                // Each dialogue window record that starts (the opener's arguments, for the retail window-drawing oracle).
                if (IsInstanceValid(loop.DiscField)) _counted = loop.DiscField;
                if (frames > 0 && tick >= framesFrom && tick <= framesTo && tick % frames == 0) await Capture($"{phase}-t{tick}");
                if (_pages && IsInstanceValid(loop.DiscField)) await PageCapture(loop.DiscField!, phase, tick);
                ulong tickStart = Time.GetTicksUsec();
                if (!GetTree().Paused) loop._PhysicsProcess(1.0 / 60);
                tickMs = (Time.GetTicksUsec() - tickStart) / 1000.0;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (held != "") Press(held, false);
            if (frameTimes > 0) GD.Print($"FOOTAGE frame_times over={frameTimes} slow={slow} worst_ms={worst:F1} {worstAt}");
            await Capture("end");
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("FOOTAGE error " + error); }
        GetTree().Quit(code);
    }

    /// <summary>--dump-at: every visible drawn node under the tree with its blend, colour and texture (analysis only).</summary>
    private static void Dump(Node node, int tick)
    {
        if (node is GeometryInstance3D geometry && geometry.IsVisibleInTree())
        {
            string material = "";
            Material? m = geometry.MaterialOverride ?? (geometry is MeshInstance3D mesh && mesh.Mesh != null && mesh.Mesh.GetSurfaceCount() > 0 ? mesh.GetActiveMaterial(0) : null);
            if (m is BaseMaterial3D b) material = $"blend={b.BlendMode} transparency={b.Transparency} albedo={b.AlbedoColor} unshaded={b.ShadingMode} vcolor={b.VertexColorUseAsAlbedo}";
            else if (m is ShaderMaterial sm) material = $"shader={sm.Shader?.ResourcePath}#{sm.Shader?.GetInstanceId()} transparency={geometry.Transparency} cast={geometry.CastShadow}";
            if (geometry.MaterialOverlay is { } overlay) material += $" overlay={overlay.GetType().Name}#{(overlay as ShaderMaterial)?.Shader?.GetInstanceId()}";
            string extra = geometry is SpriteBase3D sprite ? $" modulate={sprite.Modulate} size={sprite.GetItemRect().Size}" : geometry is MeshInstance3D mi ? $" aabb={mi.GetAabb().Size}" : "";
            GD.Print($"FOOTAGE dump tick={tick} {geometry.GetPath()} {geometry.GetType().Name} {material}{extra} pos={geometry.GlobalPosition}");
        }
        else if (node is CanvasItem item && item.IsVisibleInTree() && node is not Control { Size.X: 0 })
            GD.Print($"FOOTAGE dump tick={tick} {item.GetPath()} {item.GetType().Name} modulate={item.Modulate} material={(item.Material as CanvasItemMaterial)?.BlendMode}{(item.Material as ShaderMaterial)?.Shader?.GetInstanceId()}{(item is ColorRect rect ? " color=" + rect.Color : "")}");
        else if (node is WorldEnvironment world && world.Environment is { } environment)
            GD.Print($"FOOTAGE dump tick={tick} {world.GetPath()} background={environment.BackgroundMode} color={environment.BackgroundColor}");
        else if (node is Camera3D camera && camera.Current)
            GD.Print($"FOOTAGE dump tick={tick} {camera.GetPath()} camera environment={camera.Environment?.BackgroundMode} color={camera.Environment?.BackgroundColor}");
        foreach (var child in node.GetChildren()) Dump(child, tick);
    }

    private static readonly HashSet<string> _materialsSeen = new();
    private static readonly HashSet<ulong> _inView = new();
    /// <summary>--new-materials (analysis only): each visible drawing whose material state is drawn for the first time.</summary>
    private static void NewMaterials(Node node, int tick)
    {
        string? signature = null;
        static string Describe(Material? m) => m switch
        {
            ShaderMaterial sm => $"shader#{sm.Shader?.GetInstanceId()}{(sm.NextPass != null ? "+next" : "")}",
            BaseMaterial3D b => $"base blend={b.BlendMode} transparency={b.Transparency} unshaded={b.ShadingMode} cull={b.CullMode} depth={b.DepthDrawMode} nodepth={b.NoDepthTest} vcolor={b.VertexColorUseAsAlbedo} billboard={b.BillboardMode} fixed={b.FixedSize} grow={b.Grow} prox={b.ProximityFadeEnabled} dist={b.DistanceFadeMode} next={b.NextPass != null}",
            null => "none", _ => m.GetType().Name,
        };
        if (node is MeshInstance3D surfaces && surfaces.IsVisibleInTree() && surfaces.Mesh != null)
            for (int surface = 1; surface < surfaces.Mesh.GetSurfaceCount(); surface++)
            {
                string extra = $"surface{surface} {Describe(surfaces.GetActiveMaterial(surface))} fmt={(surfaces.Mesh as ArrayMesh)?.SurfaceGetFormat(surface)}";
                if (_materialsSeen.Add(extra)) GD.Print($"FOOTAGE new_material tick={tick} {node.GetPath()} {extra}");
            }
        if (node is Light3D light && light.IsVisibleInTree()) signature = $"{light.GetType().Name} shadow={light.ShadowEnabled}";
        else if (node is WorldEnvironment world && world.Environment is { } environment) signature = $"environment glow={environment.GlowEnabled} fog={environment.FogEnabled} volumetric={environment.VolumetricFogEnabled} ssao={environment.SsaoEnabled} ssr={environment.SsrEnabled} sdfgi={environment.SdfgiEnabled} bg={environment.BackgroundMode} tonemap={environment.TonemapMode}";
        else if (node is Camera3D camera && camera.Current) signature = $"camera env={camera.Environment?.GetInstanceId()} glow={camera.Environment?.GlowEnabled} fog={camera.Environment?.FogEnabled} attributes={camera.Attributes?.GetInstanceId()} projection={camera.Projection}";
        else if (node is Viewport port) signature = $"viewport {port.GetType().Name} hdr={port.UseHdr2D} msaa={port.Msaa3D} transparent={port.TransparentBg} debanding={port.UseDebanding} scaling={port.Scaling3DMode}";
        else if (node is GeometryInstance3D geometry && geometry.IsVisibleInTree())
        {
            Material? m = geometry.MaterialOverride ?? (geometry is MeshInstance3D mesh && mesh.Mesh != null && mesh.Mesh.GetSurfaceCount() > 0 ? mesh.GetActiveMaterial(0) : null);
            string material = Describe(m);
            string format = geometry is MeshInstance3D mi && mi.Mesh != null && mi.Mesh.GetSurfaceCount() > 0 ? $" surfaces={mi.Mesh.GetSurfaceCount()} prim={(mi.Mesh as ArrayMesh)?.SurfaceGetPrimitiveType(0)} fmt={(mi.Mesh as ArrayMesh)?.SurfaceGetFormat(0)}" : "";
            signature = $"{geometry.GetType().Name} {material} transparency={geometry.Transparency} cast={geometry.CastShadow} overlay={Describe(geometry.MaterialOverlay)}{format}{(geometry is SpriteBase3D sb ? $" alphacut={sb.AlphaCut} billboard={sb.Billboard} shaded={sb.Shaded} dd={sb.DoubleSided} nodepth={sb.NoDepthTest} transp={sb.Transparent}" : "")}";
        }
        else if (node is CanvasItem item && item.IsVisibleInTree())
            signature = $"{item.GetType().Name} material={(item.Material as CanvasItemMaterial)?.BlendMode}{(item.Material as ShaderMaterial)?.Shader?.GetInstanceId()}";
        if (node is GeometryInstance3D placed && signature != null)
        {
            signature += placed.GlobalTransform.Basis.Determinant() < 0 ? " mirrored" : " proper";
            var camera = placed.GetViewport()?.GetCamera3D();
            if (camera != null && camera.IsPositionInFrustum(placed.GlobalPosition) && _inView.Add(placed.GetInstanceId()))
                GD.Print($"FOOTAGE first_in_view tick={tick} {node.GetPath()} {signature}");
        }
        if (signature != null && _materialsSeen.Add(signature)) GD.Print($"FOOTAGE new_material tick={tick} {node.GetPath()} {signature}");
        foreach (var child in node.GetChildren()) NewMaterials(child, tick);
    }

    private static long[] PipelineCounts() => new[]
    {
        RenderingServer.RenderingInfo.PipelineCompilationsCanvas, RenderingServer.RenderingInfo.PipelineCompilationsMesh,
        RenderingServer.RenderingInfo.PipelineCompilationsSurface, RenderingServer.RenderingInfo.PipelineCompilationsDraw,
        RenderingServer.RenderingInfo.PipelineCompilationsSpecialization,
    }.Select(info => (long)RenderingServer.GetRenderingInfo(info)).ToArray();

    private static void Press(string action, bool pressed) { foreach (var part in action.Split('+')) Input.ParseInputEvent(new InputEventAction { Action = part, Pressed = pressed }); }

    /// <summary>--pages: once per field frame, each window in use whose shown text (not empty) has not changed for eight frames
    /// is captured once.</summary>
    private async System.Threading.Tasks.Task PageCapture(DiscFieldView view, string phase, int tick)
    {
        if (view.Host.DialogueFrames == _pageFrame) return;
        _pageFrame = view.Host.DialogueFrames;
        for (int index = 0; index < _page.Length; index++)
        {
            var record = view.Host.DialogueWindows[index];
            string text = record.Closing == 0 ? record.Text.Shown() : "";
            if (text != _page[index]) { _page[index] = text; _still[index] = 0; continue; }
            if (++_still[index] == 8 && text.Trim('\n', ' ') != "" && text != _captured[index]) { _captured[index] = text; await Capture($"{phase}-page-w{index}-t{tick}"); }
        }
    }

    private async System.Threading.Tasks.Task Capture(string what)
    {
        if (_capture == "" || DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        string path = $"{_capture}-{++_captures:d4}-{what}.png";
        image.SavePng(path); GD.Print($"FOOTAGE capture {path} frame={(IsInstanceValid(_counted) ? _counted!.Host.DialogueFrames - 1 : -1)}");
        if (_bare && IsInstanceValid(_counted) && _counted!.WindowCanvas is { } canvas)
        {
            canvas.Visible = false;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var bare = GetViewport().GetTexture().GetImage();
            bare.SavePng(path[..^4] + "-bare.png"); canvas.Visible = true;
        }
    }
}
