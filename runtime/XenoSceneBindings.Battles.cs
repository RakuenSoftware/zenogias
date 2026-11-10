using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindBattleHandoff(JsonElement command)
    {
        if (!command.TryGetProperty("await",out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A battle handoff requires an owned source invocation.");
        var args=command.GetProperty("args");
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("asset" or "source" or "resume" or "return_field" or "entry")) throw new ArgumentException("Unbound battle handoff argument: "+property.Name);
        bool resume=args.TryGetProperty("resume",out var value) && value.GetBoolean();
        Func<XenoWorld,long>? asset=args.TryGetProperty("asset",out value)?IntegerLiteral(value):null,
            target=args.TryGetProperty("return_field",out value)?IntegerLiteral(value):null,
            entry=args.TryGetProperty("entry",out value)?IntegerLiteral(value):null,
            // The owner of the formation block: this field, or a world-map encounter region (0x800 + configuration*16 + region).
            source=args.TryGetProperty("source",out value)?IntegerLiteral(value):null;
        if (command.TryGetProperty("args_from",out var operands)) foreach (var property in operands.EnumerateObject())
            switch (property.Name)
            {
                case "asset": asset=IntegerPath(property.Value); break;
                case "source": source=IntegerPath(property.Value); break;
                case "return_field": target=IntegerPath(property.Value); break;
                case "entry": entry=IntegerPath(property.Value); break;
                default: throw new ArgumentException("Unbound battle handoff operand: "+property.Name);
            }
        if (asset==null || resume && (target!=null || entry!=null) || !resume && (target==null || entry==null)) throw new ArgumentException("A battle must either resume its actual field or declare its return destination.");
        var field=Field;
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>
        {
            long formation=asset(world),returnField=target?.Invoke(world)??0,spawn=entry?.Invoke(world)??0,owner=source?.Invoke(world)??field.FieldId;
            if (formation is < 0 or > 32767 || returnField is < 0 or > 65535 || spawn is < 0 or > 65535 || owner is < 0 or > 65535) return Error.InvalidParameter;
            if (field.Transition.Phase!=FieldTransitionPhase.Idle || field.Movie.Active!=null || world.Battle!=null) return Error.Busy;
            return field.BattleHandoff.Request(new((int)owner,(int)formation,resume,resume?null:new((int)returnField,(int)spawn),field.BattleEntry.Selected),receipt)?Error.Ok:Error.Busy;
        },OwnsCompletion:true);
        return _=>prepared;
    }
    /// <summary>Field fe bf (80087848): six byte operands for the Battling program, each an installed literal or
    /// the low byte of a script variable (800acdec then sb).</summary>
    private Func<XenoWorld,XenoPresentation> BindBattlingHandoff(JsonElement command)
    {
        if (!command.TryGetProperty("await",out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A Battling launch requires an owned source invocation.");
        var values=new Func<XenoWorld,long>?[6];
        static int Slot(string name)=>name switch { "launch"=>0, "rule"=>1, "player_gear"=>2, "opponent_gear"=>3, "rounds"=>4, "level"=>5, _=>throw new ArgumentException("Unbound Battling operand: "+name) };
        foreach (var property in command.GetProperty("args").EnumerateObject()) values[Slot(property.Name)]=IntegerLiteral(property.Value);
        if (command.TryGetProperty("args_from",out var operands)) foreach (var property in operands.EnumerateObject())
        {
            int slot=Slot(property.Name);
            if (values[slot]!=null) throw new ArgumentException("A Battling operand is bound twice: "+property.Name);
            values[slot]=IntegerPath(property.Value);
        }
        foreach (var value in values) if (value==null) throw new ArgumentException("A Battling launch needs all six source operands.");
        var field=Field;
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>
        {
            byte launch=unchecked((byte)values[0]!(world)),rule=unchecked((byte)values[1]!(world));
            if (launch>2 || rule>2) return Error.InvalidParameter;
            if (field.Transition.Phase!=FieldTransitionPhase.Idle || field.Movie.Active!=null || world.Battle!=null || field.BattleHandoff.Active.HasValue) return Error.Busy;
            var request=new BattlingRequest((BattlingLaunch)launch,(BattlingRule)rule,unchecked((byte)values[2]!(world)),unchecked((byte)values[3]!(world)),unchecked((byte)values[4]!(world)),unchecked((byte)values[5]!(world)));
            return field.Battling.Request(request,receipt)?Error.Ok:Error.Busy;
        },OwnsCompletion:true);
        return _=>prepared;
    }
}
