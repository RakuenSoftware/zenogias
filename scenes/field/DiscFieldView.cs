using Godot;
using System;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// A field run from the copied disc: the archive decoded at load time (<see cref="FieldSceneSource"/> →
/// <see cref="FieldDiscDocument"/> → <see cref="FieldScene.LoadField"/>) and its original script executed by
/// <see cref="FieldInterpreter"/> every field frame, with the host routed to XenoWorld, XenoFieldState and the scene.
/// </summary>
public partial class DiscFieldView : Node3D
{
    private static XenoDiscSet? _discs;
    private static Xeno.Battling.BattlingArctangent? Arctangent;
    public FieldScene Field = null!;
    public FieldInterpreter Interpreter = null!;
    public XenoFieldHost Host = null!;
    public XenoFieldState State = null!;
    public int FieldId { get; private set; }

    /// <summary>The installed discs (copy install), opened once per process.</summary>
    public static XenoDiscSet Discs(string root) => _discs ??= XenoDiscSet.Open(root);

    public override void _Ready()
    {
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        try
        {
            FieldId = loop.FieldId;
            var disc = Discs(TitleLoop.DiscRoot).Disc(1);
            var archive = FieldArchive.Load(disc, FieldId);
            var data = FieldSceneSource.Load(disc, FieldId, new FieldSharedResources(disc));
            var (document, textures) = FieldDiscDocument.Build(data);
            // Retail's views are proper rotations of its y-down coordinates (look-at 80073750): draw mirrored.
            Field = new FieldScene { MirrorView = XenoHandedness.MirrorView }; AddChild(Field);
            var loaded = Field.LoadField(document, textures);
            if (loaded != Error.Ok) throw new InvalidOperationException($"Field {FieldId} from the disc did not load: {loaded}");
            Field.PrepareEnvironment();
            if (Field.SetAmbientLight(Colors.White, false) != Error.Ok) throw new InvalidOperationException("Cannot light the disc field.");
            using var program = System.Text.Json.JsonDocument.Parse($"{{\"source\":{{\"field\":{FieldId}}},\"world\":{{}}}}");
            State = new XenoFieldState(program.RootElement);
            var world = loop.Campaign ??= new XenoWorld();
            Host = new XenoFieldHost(Field, world, State) { Drawings = new FieldSpriteDrawings(archive, data.Vram, GetNode<XenogearsAssets>("/root/XenogearsAssets")) };
            Host.Arctangent = Arctangent ??= Xeno.Battling.BattlingArctangent.FromExecutable(Discs(TitleLoop.DiscRoot).Executable(1));
            State.Control.Field = loop.FieldId;
            Interpreter = FieldInterpreter.ForArchive(archive, new FieldVariableBank(world.Variables, State.Variables), Host);
            world.Variables.Write(2, loop.FieldEntry);
            Interpreter.Start();
            loop.DiscFieldReady(this);
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run field {FieldId} from the disc: {error}"); }
    }

    /// <summary>One field frame of scripts (800a2030).</summary>
    public void Tick()
    {
        Host.CameraFrame();
        Interpreter.Frame();
        // The field main loop leaves when 800adbec is clear (80079514): the transition owner holds the destination.
        if (State.Transition.Phase == FieldTransitionPhase.Ready)
        {
            var destination = State.Transition.Destination;
            GetNode<TitleLoop>("/root/TitleLoop").ChangeField(destination.Field, destination.Entry);
        }
    }
}
