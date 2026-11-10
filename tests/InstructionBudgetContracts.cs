using Godot;
using System;
using System.Text;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>The retail per-actor frame budget (800a1ec8 called with limit 8 by 800a2030) through the converter's
/// "instruction_budget"/"meter" output and the real field bindings: a straight run of 20 instructions spreads over
/// three field frames and an unyielding polling loop (field 147 actor 23 script 1) runs 8 instructions a frame.</summary>
public partial class InstructionBudgetContracts : Node, IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    public void Present(in PresentationReceipt receipt, in XenoPresentation command) => throw new Exception("The budget contract issues no scene command.");
    public void Cancel(in PresentationReceipt receipt) { }

    public override void _Ready()
    {
        try { Run(); GetTree().Quit(); }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    private void Run()
    {
        var audio = new AudioDirector(); AddChild(audio); audio.PresentationHz = 30;
        var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using (var document = Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true},{"id":1,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary())
        using (var textures = new Godot.Collections.Dictionary())
            if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Contract geometry did not load.");
        // Converter shape (FieldEventCompiler.meter_instructions): one node per source instruction, "meter" on its edges.
        var catalog = new StringBuilder(); var vars = new StringBuilder("\"1100\":0"); var signed = new StringBuilder("\"1100\":true");
        catalog.Append("""{"id":"field.69.actor.0.script.1","entry":"pc.0000","instruction_budget":{"group":0,"per_tick":8,"maximum":1025},"nodes":{""");
        for (int index = 0; index < 20; index++)
        {
            int variable = 0x400 + 2 * index; vars.Append($",\"{variable}\":0"); signed.Append($",\"{variable}\":true");
            catalog.Append($"\"pc.{3 * index:x4}\":{{\"transitions\":[{{\"automatic\":true,\"when\":{{}},\"effects\":[{{\"op\":\"set\",\"path\":[\"vars\",\"{variable}\"],\"value\":1}}],\"commands\":[],\"to\":\"pc.{3 * index + 3:x4}\",\"meter\":0}}]}},");
        }
        catalog.Append("\"pc.003c\":{\"transitions\":[{\"automatic\":true,\"when\":{},\"effects\":[],\"commands\":[],\"end\":\"stopped\"}]}}},");
        // 147:23:1 pc 0794..0839: a poll with no yielding instruction, closed by the back-jump 01 9407.
        catalog.Append("""{"id":"field.147.actor.23.script.1","entry":"pc.0794","instruction_budget":{"group":23,"per_tick":8,"maximum":1025},"nodes":{"pc.0794":{"transitions":[{"automatic":true,"when":{},"effects":[{"op":"add","path":["vars","1100"],"value":1}],"commands":[],"to":"pc.07c5","meter":0}]},"pc.07c5":{"transitions":[{"automatic":true,"when":{},"effects":[],"commands":[],"to":"pc.0794","meter":0}]}}}""");
        using var source = JsonDocument.Parse($"{{\"source\":{{\"field\":69,\"variable_signed\":{{{signed}}}}},\"world\":{{\"vars\":{{{vars}}},\"entities\":{{}}}},\"catalog\":[{catalog}]}}");
        var bindings = new XenoSceneBindings(source.RootElement, field, audio, static (_, _) => null);
        var authored = source.RootElement.GetProperty("catalog"); var compiled = new FlowProgram<XenoWorld, XenoPresentation>[authored.GetArrayLength()];
        for (int slot = 0; slot < compiled.Length; slot++) compiled[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(authored[slot], bindings, waitSignal: slot, observerSlot: slot);
        var world = new XenoWorld(); bindings.Seal(); _events = new(world, compiled, this, bindings.ClockObservers); bindings.Field.Events = _events;
        var locals = bindings.Field.Variables;
        int Set() { int count = 0; for (int index = 0; index < 20; index++) count += (int)locals.Read(0x400 + 2 * index, true); return count; }
        _events.Start(0); _events.Start(1); _events.Drain();
        if (Set() != 8 || locals.Read(1100, true) != 4) throw new Exception($"Frame 0 ran {Set()} straight instructions and {locals.Read(1100, true)} poll passes, not 8 and 4.");
        _events.AdvanceTick();
        if (Set() != 16 || locals.Read(1100, true) != 8) throw new Exception("Frame 1 did not run the next 8 instructions of each actor.");
        _events.AdvanceTick();
        if (Set() != 20 || _events.Status(0) != FlowStatus.Complete) throw new Exception("The straight run did not finish in its third frame.");
        for (int frame = 0; frame < 100; frame++) _events.AdvanceTick();
        if (locals.Read(1100, true) != 4 * 103 || _events.Status(1) != FlowStatus.Delayed) throw new Exception("The unyielding poll did not keep 8 instructions a frame.");
        long bytes = 0;
        for (int stage = 0; stage < 2; stage++) { long before = GC.GetAllocatedBytesForCurrentThread(); for (int frame = 0; frame < 2000; frame++) _events.AdvanceTick(); bytes = GC.GetAllocatedBytesForCurrentThread() - before; }
        if (bytes != 0) throw new Exception("The metered poll allocates per frame.");
        GD.Print("XENO_INSTRUCTION_BUDGET_PASS straight_frames=3 per_frame=8 unyielding_poll=1 field_bindings=1 runtime_bytes=", bytes);
        _events.Cancel(1); audio.Free();
    }
}
