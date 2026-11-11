using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private float? _unlimitedFar;

    /// <summary>Retail field entry (800705dc) stores ordering-table boundary 0x720 at 800b21d4 (80070984..80070990)
    /// before any script runs; fe 6a (8008a604) is its only other writer.</summary>
    public const int FieldEntryDepthLimit=0x720;

    /// <summary>Slot = view depth / 16 at 64 depth units per world unit, so slot N culls beyond (N + 1) / 4 world
    /// units; the full table (4095) spans every depth and keeps the scene camera's own far plane.</summary>
    private void ApplyDepthLimit(int boundary)
    {
        float unlimited=_unlimitedFar??=_scene.Camera.Far; Field.DepthLimit=boundary;
        _scene.Camera.Far=Xeno.Field.FieldControl.DrawDistance(boundary) is { } far?Math.Max(_scene.Camera.Near*2,far):unlimited;
    }

    /// <summary>fe 6a ordering-table boundary, fe 0f music transposition and fe d0 character record overwrite.</summary>
    private Func<XenoWorld,XenoPresentation> BindAuthoredCommand(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!; var args=command.GetProperty("args");
        bool bound=command.TryGetProperty("args_from",out var operands);
        if (type=="camera.depth_limit")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name!="slot") throw new ArgumentException("Unbound depth limit argument: "+property.Name);
            Func<XenoWorld,long>? slot=args.TryGetProperty("slot",out var literal)?IntegerLiteral(literal):null;
            if (bound) foreach (var property in operands.EnumerateObject())
                if (property.Name=="slot") slot=IntegerPath(property.Value); else throw new ArgumentException("Unbound depth limit operand: "+property.Name);
            if (slot==null || args.TryGetProperty("slot",out literal) && literal.GetInt32() is <0 or >4095) throw new ArgumentException("A depth limit needs an ordering-table slot.");
            // The panorama is a clip-space backdrop with an unbounded cull box, so the far plane never removes it.
            var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _)=>
            {
                long boundary=slot(world); if (boundary is <0 or >4095) return Error.InvalidParameter;
                ApplyDepthLimit((int)boundary); return Error.Ok;
            });
            return _=>prepared;
        }
        if (type=="music.transpose")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("semitones" or "ticks")) throw new ArgumentException("Unbound music transposition argument: "+property.Name);
            if (bound && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A music transposition needs its authored interval.");
            int semitones=args.GetProperty("semitones").GetInt32(),ticks=args.GetProperty("ticks").GetInt32();
            if (semitones is < -48 or >48 || ticks<0) throw new ArgumentException("Invalid music transposition.");
            var audio=_audio; var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>audio.SetMusicTranspose(semitones,ticks));
            return _=>prepared;
        }
        if (type=="roster.overwrite")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("source" or "destination")) throw new ArgumentException("Unbound character record copy argument: "+property.Name);
            if (bound && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A character record copy needs its authored records.");
            int source=args.GetProperty("source").GetInt32(),destination=args.GetProperty("destination").GetInt32();
            if ((uint)source>10 || (uint)destination>10 || source==destination) throw new ArgumentException("Invalid character record copy.");
            var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _)=>
            {
                if (world.Battle!=null || !world.Roster.TryGet(source,out var _) || !world.Roster.TryGet(destination,out var _)) return Error.Unavailable;
                world.OverwriteCharacter(source,destination); return Error.Ok;
            });
            return _=>prepared;
        }
        throw new ArgumentException("Unbound authored instruction: "+type);
    }
}
