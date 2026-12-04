// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// The actor's place on the field's walkmesh: its triangles (+8..+0xe), layer (+0x10), ground (model +0x84), walk height
/// (+0x72) and normal (+0x50), kept by the walk step (8007b814 / 8007bac0, <see cref="SurfaceStep"/>) and the move
/// (80084a40, <see cref="Commit"/>) over <see cref="FieldWalkSurface"/>. The engine is told only the resulting position.
/// </summary>
public sealed partial class FieldInterpreter
{
    private FieldWalkSurface? _walkSurface;

    /// <summary>Diagnostic seam: the move (80084a40) reports the height it worked with. Null (the default) costs nothing.</summary>
    public static Action<string>? MoveTrace;

    /// <summary>Diagnostic seam: the walk step (80082d94) reports what it was given. Null (the default) costs nothing.</summary>
    public static Action<string>? StepTrace;

    /// <summary>The walk surface of the host's walkmesh (null for a host without one: the opcode harness, whose oracles stub
    /// the walk and the move).</summary>
    public FieldWalkSurface? WalkSurface
    {
        get
        {
            var mesh = Host.Walkmesh;
            if (mesh == null) return null;
            if (_walkSurface?.Mesh != mesh) _walkSurface = new FieldWalkSurface(mesh, Host.Ratan2);
            return _walkSurface;
        }
    }

    /// <summary>The script entity's words the walk-surface routines take.</summary>
    private FieldWalkSurface.Body Body(int index)
    {
        var entity = Entities[index]; var actor = Host.Actor(index);
        var body = new FieldWalkSurface.Body
        {
            Flags0 = entity.Flags0, Flags4 = entity.Flags4, Layer = (short)Host.ActorLayer(index), Position = Host.ActorPosition(index),
            Velocity = actor.Velocity, WalkHeight = actor.WalkHeight, Elevation = actor.Elevation, Material = actor.Material,
        };
        Array.Copy(actor.Triangles, body.Triangles, 4);
        return body;
    }

    /// <summary>
    /// An actor found where the walk surface did not leave it was placed (a script's placement, party staging, a field
    /// start, a battle return): its triangles are found again as entity creation (80080d54..80080df4) and placement
    /// (8009e5e4..8009e75c) find them: 8007b1c4 on every body layer (triangle 0 off a layer), and on its own layer the
    /// ground (model +0x84), the walk height +0x72 and the normal +0x50; its material +0x14 follows (80080968).
    /// </summary>
    public void LocateSurface(int index)
    {
        if (WalkSurface is not { } surface || !Host.TryActorPosition(index, out var at)) return;
        var actor = Host.Actor(index);
        if (actor.Located == at) return;
        int layer = (short)Host.ActorLayer(index);
        int x = (short)(at.X >> 16), z = (short)(at.Z >> 16);
        for (int l = 0; l < surface.Layers - 1; l++)
        {
            actor.Triangles[l] = (short)surface.Locate(l, x, z, out int height, out var normal);
            if (l != layer) continue;
            actor.Ground = (short)height; actor.WalkHeight = (short)height; Host.SetSurfaceNormal(index, normal);
        }
        if ((uint)layer < (uint)(surface.Layers - 1)) actor.Material = surface.Material(Entities[index].Flags4, layer, actor.Triangles[layer]);
        actor.Located = at;
        actor.ModelPosition = at;                                                                     // 8009e760..8009e780 / 800a0d04
    }

    /// <summary>
    /// 80082d94..80082f44: the walk's step along the surface. The direction becomes the step's own (-ratan2(z, x)) when it
    /// moves on x or z; an actor without a triangle on its layer (+8 + 2 * layer = -1) is blocked. The controlled actor
    /// walks with the movement classes of party slots 1 and 2 (8005a448 / 8005a44c: their +0 bits 9..10) added for the step.
    /// On the ground (+0 &amp; 0x41800 clear, no carrier +0x74, 800adb98 clear) 8007bac0 takes it, otherwise 8007b814
    /// (<see cref="FieldWalkSurface.Step"/>). -1 when blocked; the step then holds the surface's step.
    /// </summary>
    private int SurfaceStep(int index, ref Fixed3 step, int direction)
    {
        var entity = Entities[index]; var actor = Host.Actor(index);
        if (WalkSurface is not { } surface)
            return Host.WalkActor(index, ref step, (entity.Flags0 & 0x40000) != 0 ? actor.Elevation : null) ? 0 : -1;
        LocateSurface(index);
        if (step.X != 0 || step.Z != 0) direction = -(short)Host.Ratan2(step.Z, step.X) & 0xfff;   // 80082dc8
        int layer = (short)Host.ActorLayer(index);
        if ((uint)layer > 3) throw Error($"actor {index} walks on layer {layer} (+0x10), past the four triangle words +8..+0xe");
        if (actor.Triangles[layer] == -1) return -1;                                                  // 80082dfc
        uint own = entity.Flags0;
        if (index == Host.ControlledActor)
            for (int slot = 1; slot <= 2; slot++)
            {
                int member = Host.PartyActor(slot);
                if (member != 0xff && (uint)member < (uint)Entities.Length) entity.Flags0 |= Entities[member].Flags0 & 0x600;
            }
        var body = Body(index);
        bool ground = (entity.Flags0 & 0x41800) == 0 && actor.Carrier == 0xff;
        StepTrace?.Invoke($"step actor={index} dir={direction} ground={ground} step=({step.X},{step.Z}) vel=({actor.Velocity.X},{actor.Velocity.Z}) m40=({actor.Motion40.X},{actor.Motion40.Z}) mspd={actor.ModelSpeed} anim={actor.Animation} animSpd={actor.AnimationSpeed} mrate={actor.ModelRate} m82={actor.Model82} obj=0x{entity.ObjectFlags:x} f4={entity.Flags4:x} mat={actor.Material:x8} tri=T{actor.Triangles[layer]} carrier={actor.Carrier} ctl={Host.ControlledActor}");
        var edge = default(FieldWalkSurface.Edge);
        int result = surface.Step(body, ref step, (short)direction, ground, Host.PartyActorsSuspended, ref edge);
        entity.Flags0 = (body.Flags0 & ~0x600u) | (own & 0x600);                                    // 80082f30
        actor.WalkHeight = body.WalkHeight;
        return result;
    }

    /// <summary>800adb00: the pad mask the field frame applies to its gathered words (8007480c): 0xffff at the controlled
    /// actor's move, 0xfff (no direction buttons) after a move a triangle's classes refused (80084f18).</summary>
    public int MoveMask { get => Host.MoveMask; set => Host.MoveMask = value; }

    /// <summary>
    /// 80084a40(actor, carrier top, ..., carrier count): the move. Gates: +0 0x1000000 / 0x10000 or +4 0x200000 do not move,
    /// nor does an actor standing still on its ground (no lift, 8008492c, model +0x84 = its feet) unless it is the controlled
    /// actor while 800b21cf is 1. Every body layer gives its surface under position + velocity (8007d3d4); +4 bits 0..2 free
    /// layers 0..2 (no height). The heights are sorted from the highest down (two bubble passes over three). With every layer
    /// found the triangles are kept, and an actor above its own layer's surface or in the air (+0 0x1800) takes the highest
    /// surface not above its feet, else keeps its layer; a step-on triangle (material 4) lifts it one surface. A triangle
    /// whose material refuses its classes (+0 bits 8..10 against bits 5..7) or has 0x800000 refuses the move (the controlled
    /// actor's pad loses its directions for a frame, 800adb00 = 0xfff); otherwise x / z take the velocity, the ground the
    /// layer's height and +0x50 its normal (VectorNormal). Carriers set the ground to their top (and leave +0x74 when the
    /// walk surface is more than 10 below it); +0 0x40000 holds the feet at +0xec. The lift falls by gravity while the feet
    /// are above the ground (+0 0x1000, +0xf0), else the feet stand on it, unless a slope walk (+0 0x4000000, kept on its
    /// layer) holds them. A surface of another layer between feet and head (height +0x1a) or a negative-depth triangle above
    /// the head undoes the move (x / z, layer, triangles); then the trail records the controlled actor (80081c54).
    /// </summary>
    public void Commit(int index, int carrierTop, int count)
    {
        var entity = Entities[index]; var actor = Host.Actor(index);
        bool controlled = index == Host.ControlledActor;
        if (controlled) MoveMask = 0xffff;                                                             // 80084aa8
        if ((entity.Flags0 & 0x1000000) != 0 || (entity.Flags4 & 0x200000) != 0 || (entity.Flags0 & 0x10000) != 0) return;
        if (!(controlled && Trail.KeepUp == 1))
            if (actor.Lift == 0 && StillCheck(index) == 0 && actor.Ground == (short)(Host.ActorPosition(index).Y >> 16)) return;
        if (WalkSurface is not { } surface)
        {
            // The opcode harness: its oracles stub 80084a40.
            Host.CommitActor(index, actor.Velocity, (entity.Flags0 & 0x40000) != 0 ? actor.Elevation : count != 0 ? carrierTop : null);
            RecordTrail(index);
            return;
        }
        LocateSurface(index);
        var body = Body(index);
        var start = body.Position; int startLayer = body.Layer;
        if ((uint)body.Layer >= (uint)surface.Layers)
        {
            // An unchecked native entrance can place an OFF body past the layer table. Native Commit still reads
            // unrelated RAM there. Retain only the observed inert state; never invent a surface or simulate that RAM.
            if (RetainOffBodyOutsideSurfaces(index, body, surface))
            {
                actor.Fall = 0;
                RecordTrail(index);
                return;
            }
            throw Error($"actor {index} moves on layer {body.Layer} (+0x10), outside the walkmesh's {surface.Layers} layers");
        }
        var saved = (short[])actor.Triangles.Clone();
        int layers = surface.Layers;
        Span<int> top = stackalloc int[4], depth = stackalloc int[4], order = stackalloc int[4];
        Span<short> triangles = stackalloc short[4];
        var normals = new (int X, int Y, int Z)[4];
        for (int l = 0; l < 4; l++) { top[l] = depth[l] = 0x7fffffff; order[l] = l; }
        int scanned = 0;
        for (; scanned < layers - 1; scanned++)
            if (surface.LayerSurface(body, scanned, Host.PartyActorsSuspended, out top[scanned], out depth[scanned], out triangles[scanned], out normals[scanned]) != 0) break;
        for (int l = 0; l < 3; l++) if ((entity.Flags4 & (1u << l)) != 0) top[l] = depth[l] = 0x7fffffff;   // 80084c2c..80084c88
        if ((uint)body.Layer > 3) throw Error($"actor {index} moves on layer {body.Layer} (+0x10), past the four layer heights 80084a40 keeps");
        int own = top[body.Layer];
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < 2; i++)
                if (top[i + 1] < top[i]) { (top[i], top[i + 1]) = (top[i + 1], top[i]); (depth[i], depth[i + 1]) = (depth[i + 1], depth[i]); (order[i], order[i + 1]) = (order[i + 1], order[i]); }
        var at = body.Position; int layer = body.Layer; bool refused = false;
        if (scanned == layers - 1)
        {
            for (int l = 0; l < layers - 1; l++) actor.Triangles[l] = triangles[l];
            int feet = (short)(at.Y >> 16), s0 = 0;
            if (feet < own || (entity.Flags0 & 0x1800) != 0)
            {
                while (s0 < layers - 1 && top[s0] < feet) s0++;
                if (s0 < layers - 1) layer = order[s0];
            }
            else while (s0 < layers - 1 && order[s0] != layer) s0++;
            if ((MaterialAt(surface, index, layer) & 4) != 0 && s0 != 0 && !(layers - 1 < layer)) layer = order[s0 - 1];   // 80084e44
            uint material = MaterialAt(surface, index, layer);
            if ((((entity.Flags0 >> 8) & 7) & (material >> 5)) != 0 || (material & 0x800000) != 0)
            {
                // 80084eb0..80084f38 (the debug print 800379c8 only with 800c268c clear).
                if (controlled) MoveMask = 0xfff;
                at = at with { Y = unchecked(at.Y + actor.Lift) };
                refused = true;
            }
            else
            {
                at = new(unchecked(at.X + actor.Velocity.X), at.Y, unchecked(at.Z + actor.Velocity.Z));
                for (int i = 0; i < layers - 1; i++) if (order[i] == layer) { actor.Ground = (short)top[i]; break; }
                // 80084fac: VectorNormal of the layer's plane normal (a layer past the body layers has none: not written).
                if (layer < layers - 1)
                {
                    var n = normals[layer];
                    Xeno.Battling.BattlingMath.Normalize(n.X, n.Y, n.Z, out var unit);
                    Host.SetSurfaceNormal(index, (unit.X, unit.Y, unit.Z));
                }
            }
        }
        else actor.Fall = 0;                                                                           // 80084fcc
        if (!refused)
        {
            // 80084fd0 (800adb98 is only cleared): the carriers.
            if (count != 0)
            {
                if (actor.Ground < carrierTop + 10) actor.Carrier = 0xff;
                actor.Ground = (short)carrierTop; at = at with { Y = carrierTop << 16 };
            }
            if ((entity.Flags0 & 0x40000) != 0) { at = at with { Y = actor.Elevation << 16 }; actor.Lift = 0; }
            MoveTrace?.Invoke($"move in y={(body.Position.Y >> 16)} lift={actor.Lift} ground={actor.Ground} flags={entity.Flags0:x} vel=({actor.Velocity.X},{actor.Velocity.Z})");
            at = at with { Y = unchecked(at.Y + actor.Lift) };
            MoveTrace?.Invoke($"move lift={actor.Lift} atY={at.Y >> 16} ground={actor.Ground} feet={(short)(at.Y >> 16)}");
            Host.SetActorLayer(index, layer);
            uint material = MaterialAt(surface, index, layer);
            if ((short)layer != (short)startLayer) entity.Flags0 &= ~0x4000000u;
            int feet = (short)(at.Y >> 16);
            if ((entity.Flags0 & 0x4000000) == 0 && feet < actor.Ground)
            {
                actor.Lift = unchecked(actor.Lift + actor.Gravity);
                entity.Flags0 |= 0x1000; actor.Fall = actor.Lift;
            }
            else
            {
                if ((material & 0x420000) == 0) actor.Fall = 0;
                if (actor.Lift > 0) actor.Lift = 0;
                entity.Flags0 &= 0xffbfefff;
                at = at with { Y = actor.Ground << 16 };
            }
            entity.Flags0 &= ~0x4000000u;
            // 8008515c: a surface above the feet whose depth reaches the head.
            feet = (short)(at.Y >> 16);
            int s0 = 0;
            for (; s0 < layers - 1; s0++)
                if (top[s0] < feet && feet - actor.Height < depth[s0] && top[s0] != depth[s0]) break;
            bool undo = s0 != layers - 1;
            if (!undo)
            {
                var row = surface.Mesh.Layers[layer].Triangles[actor.Triangles[layer]];
                int thickness = (sbyte)row.Flags << 2;
                undo = thickness < 0 && feet - actor.Height < thickness + actor.Ground;
            }
            if (!undo)
            {
                MoveTrace?.Invoke($"move kept y={at.Y >> 16} lift={actor.Lift} fall={actor.Fall} flags={entity.Flags0:x}");
                Place(index, at, layer);
                actor.Material = unchecked((int)MaterialAt(surface, index, layer));                   // 852ac
                RecordTrail(index);
                return;
            }
            // 800852c0: the move is undone.
            MoveTrace?.Invoke($"move undone y={at.Y >> 16} lift={actor.Lift} ground={actor.Ground} thickness-threshold");
            at = new(start.X, at.Y, start.Z); layer = startLayer; actor.Fall = 0; Array.Copy(saved, actor.Triangles, 4);
            if (actor.Ground != feet) actor.Lift = unchecked(actor.Lift + actor.Gravity);
            if (actor.Lift < 0) { actor.Lift = 0; at = at with { Y = start.Y }; }
            Place(index, at, layer);
            RecordTrail(index);
            return;
        }
        // 80085398: refused by the triangle's classes.
        at = new(start.X, at.Y, start.Z); layer = startLayer; actor.Fall = 0; Array.Copy(saved, actor.Triangles, 4);
        int stand = (short)(at.Y >> 16);
        if (stand < actor.Ground) actor.Lift = unchecked(actor.Lift + actor.Gravity);
        else
        {
            if (actor.Lift > 0) actor.Lift = 0;
            entity.Flags0 &= 0xffbfefff;
            at = at with { Y = actor.Ground << 16 };
        }
        Place(index, at, layer);
        RecordTrail(index);
    }

    // This is a typed-domain observational boundary, not an original OFF movement gate. Active, visible,
    // scripted, moving, carried or surface-backed bodies continue to require a real layer.
    private bool RetainOffBodyOutsideSurfaces(int index, FieldWalkSurface.Body body, FieldWalkSurface surface)
    {
        var entity = Entities[index]; var actor = Host.Actor(index);
        if ((entity.Flags0 & 1) == 0 || (entity.Flags4 & 0x100000) == 0 || (entity.ObjectFlags & 0x20) == 0 ||
            actor.Velocity != default || actor.Motion40 != default || actor.Lift != 0 || actor.Fall != 0 ||
            actor.ModelSpeed != 0 || actor.ObjectC != 0 || actor.Object14 != 0 || actor.Carrier != 0xff)
            return false;
        int x = (short)(body.Position.X >> 16), z = (short)(body.Position.Z >> 16);
        for (int layer = 0; layer < surface.Layers - 1; layer++)
            if (surface.Mesh.Layers[layer].Surface(x, z, out _) >= 0 ||
                surface.LayerSurface(body, layer, Host.PartyActorsSuspended, out _, out _, out _, out _) == 0)
                return false;
        return true;
    }

    /// <summary>80080968 on the actor's triangle of <paramref name="layer"/>.</summary>
    private uint MaterialAt(FieldWalkSurface surface, int index, int layer)
    {
        if ((uint)layer >= (uint)(surface.Layers)) throw Error($"actor {index} stands on layer {layer} of a walkmesh with {surface.Layers} (80080968)");
        return unchecked((uint)surface.Material(Entities[index].Flags4, layer, Host.Actor(index).Triangles[layer & 3]));
    }

    /// <summary>The move's result: the position (+0x20..+0x28) and layer (+0x10) the engine is told; the drawn object takes the
    /// position too (model +0..+8: 80085258, 8008534c, 80085444).</summary>
    private void Place(int index, Fixed3 at, int layer)
    {
        Host.SetActorLayer(index, layer);
        if (Host.ActorPosition(index) != at) Host.MoveActorTo(index, at);
        var actor = Host.Actor(index);
        actor.Located = Host.ActorPosition(index);
        actor.ModelPosition = at;
    }
}
