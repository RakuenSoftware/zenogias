using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>One explicitly initialized UNIT world; normal input and original scripts after admission, no cards.</summary>
public partial class NativeNisanStairContracts : Node
{
    private string _output = "";
    private string? _held;
    private int _tick;
    private int _facing;
    private int _navTick, _stuck, _obstacle = -1;
    private double _bestDistance = double.MaxValue;
    private (double X, double Z)? _aim;
    private (int X, int Z) _goal;
    private ulong _view;
    private readonly Dictionary<string, (double X, double Z)> _ways = new();
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        int result = 1; bool talkStarted = false; int lastTriangle = -1;
        try
        {
            _output = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--output="))[9..]; Directory.CreateDirectory(_output);
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets();
            if (assets.Failure != "") throw new Exception(assets.Failure);
            var world = XenoNewGame.Create(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            foreach (int id in new[] { 0, 3, 2 }) world.Roster.Get(id).Available = true;
            world.Roster.SetActive([0, 3, 2]); world.Variables.Write(0, 81); world.Variables.Write(0x102, 3);
            loop.Campaign = world;
            GD.Print("NISAN_STAIR_UNIT_ASSUMPTIONS new_native_kernel=true initial=93.4 GP81 selector0102=3 party=[0,3,2] all_other_globals=unproven_kernel_defaults cards=false campaign=false no_battle_outcomes_granted=true");
            loop.ChangeField(93, 4); // Sole declared admission; no later field/script/position/state writes.
            for (_tick = 0; _tick < 16000; _tick++)
            {
                if (loop.Failure != "") throw new Exception(loop.Failure);
                string? want = null;
                if (GodotObject.IsInstanceValid(loop.DiscField) && loop.DiscField!.State != null)
                {
                    var view = loop.DiscField;
                    if (_view != view.GetInstanceId()) { _view = view.GetInstanceId(); _aim = null; _navTick = _stuck = _facing = 0; _bestDistance = double.MaxValue; }
                    if (view.FieldId != 93) throw new Exception("Original scripts left the declared room before the required Talk receipt.");
                    var vm = view.Interpreter; var host = view.Host;
                    if (host.TryActorPosition(host.ControlledActor, out var me))
                    {
                        bool active = vm.Entities[17].Slots.Any(s => !s.IsFree && s.Script == 2 && s.Priority == 3);
                        if (active && !talkStarted) { talkStarted = true; GD.Print($"NISAN_STAIR_TALK_STARTED tick={_tick} at={me.Integer}"); }
                        int triangle = host.Actor(host.ControlledActor).Triangles[host.ActorLayer(host.ControlledActor)];
                        if (triangle != lastTriangle || _tick % 120 == 0)
                        {
                            lastTriangle = triangle;
                            GD.Print($"NISAN_STAIR_FRAME tick={_tick} at={me.Integer} triangle={triangle} selector={vm.Get(0x102)} hold={view.State.Control.PlayerHold} window={host.WindowsOpen} actor17pc={vm.Entities[17].Pc:x4} talk={active} aim={_aim} obstacle={_obstacle} nav={ValidateDiscOpening.NavigationNote}");
                        }
                        if (talkStarted && !active && vm.Get(0x102) == 4 && view.State.Control.PlayerHold == 0 && !host.WindowsOpen)
                        {
                            SetInput(null); await Capture("native-talk-complete"); result = 0; break;
                        }
                        if (host.WindowsOpen || view.State.Control.PlayerHold != 0 || talkStarted)
                            want = _tick % 12 < 8 ? "ui_accept" : null;
                        else if (!loop.Paused && !GetTree().Paused && !loop.DiscMenuOpen)
                        {
                            var target = host.ActorPosition(17);
                            ValidateDiscOpening.CameraWays(view, _ways);
                            if (RouteFieldTalk.RoundReached(host, 17, me, 1))
                                want = _facing++ < 8 ? ValidateDiscOpening.AimButton(_ways, target.X - me.X, target.Z - me.Z) : _tick % 12 < 8 ? "ui_accept" : null;
                            else
                            {
                                _facing = 0;
                                var goal = (target.X >> 16, target.Z >> 16);
                                if (_tick >= _navTick || _goal != goal)
                                {
                                    _aim = ValidateDiscOpening.NavigateAim(host.Walkmesh, host, vm, me, goal.Item1, goal.Item2, -1, out _, roundTarget: 17);
                                    _navTick = _tick + 6; _goal = goal;
                                }
                                if (ValidateDiscOpening.NavWait || _aim == null)
                                {
                                    SetInput(null); await Capture("native-navigation-wait");
                                    throw new Exception($"Explicit native navigation WAIT at {me.Integer}; NPC17 not reached.");
                                }
                                double dx = _aim.Value.X - me.X / 65536.0, dz = _aim.Value.Z - me.Z / 65536.0;
                                double distance = Math.Sqrt(Math.Pow(goal.Item1 - me.X / 65536.0, 2) + Math.Pow(goal.Item2 - me.Z / 65536.0, 2));
                                if (distance < _bestDistance - 1) { _bestDistance = distance; _stuck = 0; } else _stuck++;
                                if (_stuck >= 240 && _stuck % 240 < 40) { int side = (_stuck / 240) % 2 == 1 ? 1 : -1; (dx, dz) = (-dz * side + dx * 0.2, dx * side + dz * 0.2); }
                                want = ValidateDiscOpening.AimButton(_ways, dx, dz); _obstacle = -1;
                                if (want != null) want = RouteFieldAvoidance.Alternative(host, vm, host.Walkmesh, me, _ways, want, dx, dz, 17, out _obstacle) ?? want;
                            }
                        }
                    }
                }
                SetInput(want); loop._PhysicsProcess(1.0 / 60);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (_tick == 600) await Capture("control600");
            }
            if (result != 0) throw new Exception("Bounded original93 control unit did not complete native actor17 Talk.");
            GD.Print("NISAN_STAIR_UNIT_PASS physical_native_frames=true original_actor17_talk=true selector3_to4=true cards=false campaign=false");
        }
        catch (Exception error) { GD.PrintErr("NISAN_STAIR_UNIT_FAIL " + error); if (_output != "") await Capture("failure"); }
        finally
        {
            SetInput(null);
            if (_output != "") File.WriteAllText(Path.Combine(_output, "receipt.json"), JsonSerializer.Serialize(new { kind = "ISOLATED_NISAN_STAIR_CONTROL_UNIT", campaign = false, cards = false, result, ticks = _tick, talkStarted, assumptions = "new native kernel;GP81;selector0102=3;party[0,3,2];initial93entry4;all other context unproven defaults" }, new JsonSerializerOptions { WriteIndented = true }));
        }
        GetTree().Quit(result);
    }
    private void SetInput(string? want)
    {
        if (want == _held) return;
        if (_held != null) foreach (string action in _held.Split('+')) RouteBattlePlayer.PressInput(action, false);
        if (want != null) foreach (string action in want.Split('+')) RouteBattlePlayer.PressInput(action, true);
        _held = want;
    }
    private async System.Threading.Tasks.Task Capture(string name)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_output, name + ".png"));
    }
}
