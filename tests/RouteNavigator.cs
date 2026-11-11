using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>
/// Plans qualifier routes over the installed walkmeshes the way a player moves. Sliding surfaces are never walked
/// uphill: level ground is joined by ordinary walking, and every climb, drop or slide is one held direction (with an
/// optional jump press) whose outcome is predicted with the shared engine's own surface rules before it is used.
/// The navigator only reads field state; the qualifier still drives the body through normal input.
/// </summary>
internal sealed class RouteNavigator
{
    public struct Body
    {
        public Vector3 Position; public int Layer, Triangle; public bool Jumping; public double Elapsed, Origin; public float Slide;
        /// <summary>How far the last landing's ground stood above the altitude the body had before it moved there.</summary>
        public float Snap;
    }
    /// <summary>
    /// One held input direction from a start point, optionally with a jump press on its first tick. Hops lists where a
    /// jump came down on a sliding surface and the body jumped again at once instead of riding the slide.
    /// </summary>
    public sealed record Maneuver(int Layer, int Triangle, Vector3 Start, Vector3 Direction, bool Jump, bool Run, int EndLayer, int EndTriangle, Vector3 End, int Ticks, float Rise, float Top, Vector3[] Hops, bool Contact);
    public sealed record Route(List<Vector3> Points, Maneuver? Link, int Triangles, int Links, HashSet<int> Walk);

    private readonly FieldScene _field;
    private readonly CharacterJump? _jump;
    private readonly int[] _layers, _offsets;
    private readonly int[][] _components;
    private readonly bool[][] _sliding;
    private readonly Dictionary<int, List<Maneuver>> _links = new();
    private readonly Vector3 _basisX, _basisZ;
    private readonly string _player;
    private readonly long _materials;
    public readonly HashSet<Maneuver> Rejected = new();
    public int LinkCount { get; private set; }
    public long BuildMilliseconds { get; }
    public IReadOnlyList<int> Layers => _layers;
    public float JumpApex { get; }

    public RouteNavigator(FieldScene field)
    {
        _field = field; _player = field.PlayerId; _jump = field.CharacterDefinitions.GetValueOrDefault(field.PlayerId)?.Jump;
        _basisX = Travel(1, 0); _basisZ = Travel(0, 1); _materials = Materials(field);
        var layers = new List<int>(field.MovementLayers); int own = field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId); if (!layers.Contains(own)) layers.Add(own);
        _layers = layers.ToArray(); _offsets = new int[field.WalkmeshLayers.Length + 1]; _components = new int[field.WalkmeshLayers.Length][]; _sliding = new bool[field.WalkmeshLayers.Length][];
        for (int layer = 0; layer < field.WalkmeshLayers.Length; layer++) _offsets[layer + 1] = _offsets[layer] + field.WalkmeshLayers[layer].Triangles.Length;
        if (_jump != null) { double best = 0; for (double time = 0; time < 200; time += .25) best = Math.Max(best, time * _jump.VelocityPerTick - .5 * _jump.GravityPerTick * time * (time - 1)); JumpApex = (float)best; }
        foreach (int layer in _layers)
        {
            var surface = field.WalkmeshLayers[layer]; var sliding = _sliding[layer] = new bool[surface.Triangles.Length];
            for (int index = 0; index < sliding.Length; index++)
            {
                sliding[index] = Slides(surface, index);
            }
            var component = _components[layer] = new int[surface.Triangles.Length]; Array.Fill(component, -1); int count = 0; var pending = new Stack<int>();
            for (int index = 0; index < component.Length; index++)
            {
                if (component[index] >= 0 || !Level(layer, index)) continue;
                component[index] = count; pending.Push(index);
                while (pending.TryPop(out int current)) foreach (int next in surface.Triangles[current].Neighbours) if (next >= 0 && component[next] < 0 && Level(layer, next)) { component[next] = count; pending.Push(next); }
                count++;
            }
        }
        var clock = System.Diagnostics.Stopwatch.StartNew(); Build(); BuildMilliseconds = clock.ElapsedMilliseconds;
    }

    /// <summary>Whether a triangle carries a grounded body downhill: a flagged surface with any tilt.</summary>
    public static bool Slides(WalkSurface surface, int index)
    {
        var face = surface.Triangles[index]; if (face.SlideSpeed <= 0) return false;
        var a = surface.Vertices[face.Vertices[0]]; var normal = (surface.Vertices[face.Vertices[1]] - a).Cross(surface.Vertices[face.Vertices[2]] - a);
        return new Vector3(normal.X, 0, normal.Z).LengthSquared() > 1e-12f;
    }
    /// <summary>The navigator caches predictions for one field, controlled body and camera heading (a shaking camera keeps its heading).</summary>
    public bool Matches(FieldScene field) => ReferenceEquals(field, _field) && field.PlayerId == _player && ReferenceEquals(field.CharacterDefinitions.GetValueOrDefault(field.PlayerId)?.Jump, _jump) && Travel(1, 0).Dot(_basisX) > .9999f && Travel(0, 1).Dot(_basisZ) > .9999f && Materials(field) == _materials;
    /// <summary>Scripts open and close surfaces while a field runs; predictions made before such a change are stale.</summary>
    private static long Materials(FieldScene field)
    {
        long hash = 17;
        foreach (var layer in field.WalkmeshLayers) foreach (var face in layer.Triangles) hash = unchecked(hash * 31 + (face.Walkable ? 1 : 0) + (face.JumpUpHill ? 2 : 0) + face.BlockedClasses * 4 + face.JumpBlockedClasses * 1024);
        return hash;
    }
    public bool Sliding(int layer, int triangle) => _sliding[layer] != null && (uint)triangle < (uint)_sliding[layer].Length && _sliding[layer][triangle];
    public bool Passable(int layer, int triangle)
    {
        var surface = _field.WalkmeshLayers[layer]; var face = surface.Triangles[triangle];
        return surface.Passable(triangle) && (face.BlockedClasses & MovementClass) == 0;
    }
    /// <summary>Ground the controlled body can stand and walk on without being carried away.</summary>
    // A crossed unwalkable triangle of a non-blocking layer has no height there (8007d6f8): never ground to stand on.
    public bool Level(int layer, int triangle) => _sliding[layer] != null && (uint)triangle < (uint)_sliding[layer].Length && Passable(layer, triangle) && _field.WalkmeshLayers[layer].Triangles[triangle].Walkable && !_sliding[layer][triangle];
    public int Node(int layer, int triangle) => _offsets[layer] + triangle;
    public int Component(int layer, int triangle) => _components[layer] == null || (uint)triangle >= (uint)_components[layer].Length ? -1 : _components[layer][triangle];
    private int MovementClass => _field.ActorPhysics.GetValueOrDefault(_field.PlayerId)?.MovementClass ?? _field.MovementClasses.Player;
    public Vector3 Travel(int x, int y) { var travel = _field.Camera.Basis.X * x + _field.Camera.Basis.Z * y; travel.Y = 0; return travel.Normalized(); }
    public Body Current() => new()
    {
        Position = _field.Actors[_field.PlayerId].Position, Layer = _field.ActorWalkmeshes.GetValueOrDefault(_field.PlayerId), Triangle = _field.PlayerTriangle,
        Jumping = _field.PlayerJump.Active, Elapsed = _field.PlayerJump.Elapsed, Origin = _field.PlayerJump.Origin, Slide = _field.PlayerSlideSpeed
    };

    /// <summary>Advance a predicted body by one presentation tick under the engine's controlled-body movement rules.</summary>
    public bool Step(ref Body body, Vector3 direction, bool press, bool run = false)
    {
        var field = _field; string id = field.PlayerId; double delta = 1 / field.PresentationHz;
        var layer = field.WalkmeshLayers[body.Layer]; var rules = field.ActorCollisionLayers.GetValueOrDefault(id); field.ActorPhysics.TryGetValue(id, out var physics);
        int movementClass = MovementClass; var constraints = new SurfaceConstraints(IgnoreMaterial: rules?.Unrestricted(body.Layer) == true);
        var grounded = field.SurfacePosition(body.Position, body.Triangle, layer, rules?.Unrestricted(body.Layer) == true ? constraints : null);
        if (!grounded.Ok) return false;
        var triangles = layer.Triangles; var vertices = layer.Vertices;
        if (press && !body.Jumping && _jump != null && (triangles[grounded.Triangle].JumpBlockedClasses & (movementClass >> 1)) == 0) { body.Jumping = true; body.Elapsed = 0; body.Origin = body.Position.Y; }
        bool airborne = body.Jumping; float before = body.Position.Y;
        if (airborne)
        {
            body.Elapsed += delta * (_jump!.Hz ?? field.PresentationHz); double time = Math.Max(0, body.Elapsed - _jump.TakeoffTicks);
            body.Position = new(body.Position.X, (float)(body.Origin + time * _jump.VelocityPerTick - .5 * _jump.GravityPerTick * time * (time - 1)), body.Position.Z);
        }
        direction.Y = 0; direction = direction.LimitLength(1); var slide = Vector3.Zero;
        if (!airborne)
        {
            float terminal = triangles[grounded.Triangle].SlideSpeed;
            if (terminal > 0 && _jump != null)
            {
                var face = triangles[grounded.Triangle]; var a = vertices[face.Vertices[0]]; var normal = (vertices[face.Vertices[1]] - a).Cross(vertices[face.Vertices[2]] - a);
                if (normal.Y < 0) normal = -normal;
                var downhill = new Vector3(normal.X, 0, normal.Z);
                if (downhill.LengthSquared() > 1e-12f) slide = downhill.Normalized() * (body.Slide * (float)delta);
                double rate = _jump.Hz ?? field.PresentationHz;
                body.Slide = Math.Min(terminal, body.Slide + (float)(_jump.GravityPerTick * rate * rate / 2 * delta));
            }
            else body.Slide = 0;
        }
        var displacement = slide + direction * field.MovementSpeed * (float)delta * (run ? 2 : 1);
        Span<Vector3> candidates = stackalloc Vector3[6]; int candidateCount = 0; candidates[candidateCount++] = body.Position + displacement;
        var triangle = triangles[grounded.Triangle]; constraints = constraints with { AllowUphill = triangle.JumpUpHill };
        for (int edge = 0; edge < 3; edge++)
        {
            int neighbour = triangle.Neighbours[edge]; if (neighbour >= 0 && layer.Passable(neighbour)) continue;
            var a = vertices[triangle.Vertices[edge]]; var b = vertices[triangle.Vertices[(edge + 1) % 3]];
            var tangent = new Vector3(b.X - a.X, 0, b.Z - a.Z).Normalized(); candidates[candidateCount++] = body.Position + tangent * displacement.Dot(tangent);
        }
        candidates[candidateCount++] = body.Position + new Vector3(displacement.X, 0, 0); candidates[candidateCount++] = body.Position + new Vector3(0, 0, displacement.Z);
        var ownVolume = field.ActorBounds.GetValueOrDefault(id); float ownRadius = ownVolume?.Radius ?? .25f, ownHeight = ownVolume?.Height ?? 1.5f;
        bool checkCollisions = physics?.Collision ?? true; float airborneY = body.Position.Y; var origin = body.Position;
        var best = SurfaceHit.Missing; int bestLayer = body.Layer; float progress = 0; var first = candidates[0];
        foreach (var candidate in candidates[..candidateCount])
        {
            if (field.ActorZones.TryGetValue(id, out var zone) && !zone.Contains(new(candidate.X, candidate.Z))) continue;
            constraints = constraints with { Class = movementClass, IgnoreMaterial = rules?.Unrestricted(body.Layer) == true };
            var moved = rules?.Disabled(body.Layer) == true ? SurfaceHit.Missing : field.SurfacePosition(candidate, grounded.Triangle, layer, constraints);
            int selectedLayer = body.Layer;
            if (airborne || !moved.Ok)
            {
                float support = moved.Ok ? moved.Position.Y : float.NegativeInfinity;
                foreach (int otherLayer in field.MovementLayers)
                {
                    if (otherLayer == body.Layer || rules?.Disabled(otherLayer) == true) continue;
                    constraints = constraints with { IgnoreMaterial = rules?.Unrestricted(otherLayer) == true };
                    var alternative = field.SurfacePosition(candidate, -1, field.WalkmeshLayers[otherLayer], constraints);
                    if (!alternative.Ok) continue; float height = alternative.Position.Y;
                    if (height > body.Position.Y + .00001f || height < support - .00001f || Math.Abs(height - support) <= .00001f && otherLayer >= selectedLayer) continue;
                    moved = alternative; selectedLayer = otherLayer; support = height;
                }
            }
            if (!moved.Ok) continue;
            var position = moved.Position; bool blocked = false;
            if (checkCollisions) foreach (var collider in field.ActorBounds)
            {
                string other = collider.Key;
                if (other == id || field.ActorCollisionSurfaces.Contains(other) || !field.Actors.TryGetValue(other, out var otherActor) || !(field.ActorPhysics.GetValueOrDefault(other)?.Collision ?? (otherActor.Visible && field.CharacterDefinitions.ContainsKey(other)))) continue;
                var volume = collider.Value; var offset = otherActor.Position - new Vector3(position.X, airborne ? airborneY : position.Y, position.Z);
                bool overlaps = volume.Shape == ActorBoundsShape.Box ? Math.Abs(offset.X) < volume.Width && Math.Abs(offset.Z) < volume.Depth : new Vector2(offset.X, offset.Z).Length() < (volume.Radius ?? .25f) + ownRadius;
                if (overlaps && offset.Y < ownHeight && offset.Y > -volume.Height) { blocked = true; break; }
            }
            if (!blocked && candidate == first) { best = moved; bestLayer = selectedLayer; break; }
            float distance = new Vector2(position.X - origin.X, position.Z - origin.Z).Dot(new(direction.X, direction.Z));
            if (!blocked && distance > progress) { best = moved; bestLayer = selectedLayer; progress = distance; }
        }
        if (best.Ok)
        {
            body.Position = airborne ? new(best.Position.X, body.Position.Y, best.Position.Z) : best.Position; body.Triangle = best.Triangle; body.Layer = bestLayer;
        }
        else body.Triangle = grounded.Triangle;
        if (airborne)
        {
            float floor = best.Ok ? best.Position.Y : grounded.Position.Y;
            if (body.Elapsed > _jump!.TakeoffTicks + 1 && body.Position.Y <= floor)
            {
                double fallTime = Math.Max(0, body.Elapsed - _jump.TakeoffTicks);
                body.Slide = (float)Math.Max(0, (_jump.GravityPerTick * (fallTime - .5) - _jump.VelocityPerTick) * (_jump.Hz ?? field.PresentationHz) / 2);
                body.Snap = floor - before; body.Position = new(body.Position.X, floor, body.Position.Z); body.Jumping = false;
            }
        }
        return true;
    }

    /// <summary>
    /// Hold one direction from a level standing point and report the next different level ground it settles on.
    /// A climb only counts when jumps carry the body there: every landing must be on ground at or below the altitude
    /// the jump had reached, and the body may not ride or walk a sliding surface on the way up. With hops allowed, a
    /// jump that comes down on a sliding surface may be followed at once by another jump from where it landed.
    /// </summary>
    public Maneuver? Predict(Body body, Vector3 direction, bool jump, bool run, int hops = 0)
    {
        if (body.Jumping || !Level(body.Layer, body.Triangle) || jump && _jump == null) return null;
        int layer = body.Layer, triangle = body.Triangle, component = Component(layer, triangle); var start = body.Position; float top = start.Y; bool slid = false, uphill = false, again = false, contact = false;
        List<Vector3>? landings = null;
        for (int tick = 0; tick < 150; tick++)
        {
            bool press = jump && tick == 0 || again, flying = body.Jumping; again = false;
            if (!Step(ref body, direction, press, run)) return null;
            if (press && !body.Jumping) return null;
            contact |= Touches(body.Position);
            if (body.Jumping) { top = Math.Max(top, body.Position.Y); continue; }
            if (flying && body.Snap > .001f) uphill = true;
            if (_sliding[body.Layer] == null || !Passable(body.Layer, body.Triangle)) return null;
            if (Sliding(body.Layer, body.Triangle))
            {
                if (flying && !uphill && (landings?.Count ?? 0) < hops) { (landings ??= new()).Add(body.Position); again = true; }
                else slid = true;
                continue;
            }
            if (body.Layer != layer || Component(body.Layer, body.Triangle) != component)
            {
                float rise = body.Position.Y - start.Y;
                if (rise > .05f && (slid || uphill || !jump || body.Position.Y > top + .001f)) return null;
                if (rise <= .05f && landings != null) return null;
                return new(layer, triangle, start, direction, jump, run, body.Layer, body.Triangle, body.Position, tick + 1, rise, top - start.Y, landings?.ToArray() ?? Array.Empty<Vector3>(), contact);
            }
            if (jump || tick >= 12) return null;
        }
        return null;
    }

    /// <summary>Whether the body would set off an actor's contact event (a save point, a door) at this position.</summary>
    public bool Touches(Vector3 position)
    {
        var field = _field; float ownHeight = field.ActorBounds.GetValueOrDefault(field.PlayerId)?.Height ?? 1.5f;
        foreach (var target in field.InteractionTargets)
        {
            string id = target.Key; var settings = target.Value;
            if (id == field.PlayerId || !settings.Contact || !field.Actors.TryGetValue(id, out var actor) || settings.Eligible == null && !actor.Visible || !settings.Enabled) continue;
            var offset = actor.Position + field.ActorInteractionOffsets.GetValueOrDefault(id) - position; var volume = field.ActorBounds.GetValueOrDefault(id);
            bool inside = volume?.Shape == ActorBoundsShape.Box ? Math.Abs(offset.X) <= (volume?.Width ?? .25f) && Math.Abs(offset.Z) <= (volume?.Depth ?? .25f) : new Vector2(offset.X, offset.Z).Length() < (volume?.Radius ?? .35f) + .25f;
            if (inside && offset.Y >= -(volume?.Height ?? 1.5f) && offset.Y <= ownHeight) return true;
        }
        return false;
    }

    private void Build()
    {
        var directions = new List<Vector3>();
        for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) if (x != 0 || y != 0) directions.Add(Travel(x, y));
        float[] setbacks = { .1f, .3f, .5f, .7f, .9f, 1.1f, 1.3f, 1.5f, 1.8f, 2.1f, 2.5f };
        var constraints = new SurfaceConstraints(Class: MovementClass);
        foreach (int layer in _layers)
        {
            var surface = _field.WalkmeshLayers[layer];
            for (int index = 0; index < surface.Triangles.Length; index++)
            {
                if (!Level(layer, index)) continue; var face = surface.Triangles[index];
                var centre = (surface.Vertices[face.Vertices[0]] + surface.Vertices[face.Vertices[1]] + surface.Vertices[face.Vertices[2]]) / 3;
                for (int edge = 0; edge < 3; edge++)
                {
                    int neighbour = face.Neighbours[edge]; if (neighbour >= 0 && Level(layer, neighbour)) continue;
                    var a = surface.Vertices[face.Vertices[edge]]; var b = surface.Vertices[face.Vertices[(edge + 1) % 3]];
                    var outward = new Vector3(b.Z - a.Z, 0, a.X - b.X).Normalized(); var inside = centre - a; inside.Y = 0; if (outward.Dot(inside) > 0) outward = -outward;
                    foreach (float along in new[] { .5f, .2f, .8f })
                    {
                        var rim = a.Lerp(b, along);
                        foreach (var direction in directions)
                        {
                            if (direction.Dot(outward) < .35f) continue;
                            for (int attempt = 0; attempt <= setbacks.Length; attempt++)
                            {
                                bool jump = attempt > 0; float setback = jump ? setbacks[attempt - 1] : .1f;
                                var stand = _field.SurfacePosition(rim - direction * setback, index, surface, constraints);
                                if (!stand.Ok || !Level(layer, stand.Triangle) || Component(layer, stand.Triangle) != Component(layer, index)) continue;
                                for (int run = 0; run <= (jump ? 1 : 0); run++)
                                {
                                    var origin = new Body { Position = stand.Position, Layer = layer, Triangle = stand.Triangle };
                                    var link = Predict(origin, direction, jump, run == 1) ?? (jump ? Predict(origin, direction, true, run == 1, 3) : null); if (link == null) continue;
                                    int key = _offsets[layer] + stand.Triangle; if (!_links.TryGetValue(key, out var list)) _links.Add(key, list = new());
                                    list.Add(link); LinkCount++;
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>Shortest route from the body's level footing to a goal triangle, up to and including the first maneuver.</summary>
    public Route? Plan(int startLayer, int startTriangle, int goalLayer, int goalTriangle, Vector3 goal, Func<int, int, bool>? allowed = null, Func<int, int, bool>? landing = null)
    {
        if (!Level(startLayer, startTriangle) || !Level(goalLayer, goalTriangle)) return null;
        int total = _offsets[^1], from = _offsets[startLayer] + startTriangle, to = _offsets[goalLayer] + goalTriangle;
        var cost = new float[total]; Array.Fill(cost, float.PositiveInfinity); var previous = new int[total]; Array.Fill(previous, -1); var via = new Maneuver?[total];
        var queue = new PriorityQueue<int, float>(); cost[from] = 0; previous[from] = from; queue.Enqueue(from, 0);
        while (queue.TryDequeue(out int node, out float priority))
        {
            if (priority > cost[node]) continue; if (node == to) break;
            int layer = Array.FindLastIndex(_offsets, offset => offset <= node); if (layer >= _field.WalkmeshLayers.Length) layer = _field.WalkmeshLayers.Length - 1;
            int index = node - _offsets[layer]; var surface = _field.WalkmeshLayers[layer]; var face = surface.Triangles[index]; var centre = Centre(surface, index);
            foreach (int next in face.Neighbours)
            {
                if (next < 0 || !Level(layer, next) || allowed != null && _offsets[layer] + next != to && !allowed(layer, next)) continue;
                float reached = cost[node] + centre.DistanceTo(Centre(surface, next)); int target = _offsets[layer] + next;
                if (reached < cost[target]) { cost[target] = reached; previous[target] = node; via[target] = null; queue.Enqueue(target, reached); }
            }
            if (!_links.TryGetValue(node, out var links)) continue;
            foreach (var link in links)
            {
                if (Rejected.Contains(link) || !Level(link.EndLayer, link.EndTriangle) || landing != null && !landing(link.EndLayer, link.EndTriangle)) continue;
                float reached = cost[node] + new Vector2(link.Start.X - centre.X, link.Start.Z - centre.Z).Length() + new Vector2(link.End.X - link.Start.X, link.End.Z - link.Start.Z).Length() + (link.Jump ? 3 : 1) + (link.Run ? 1 : 0) + link.Hops.Length * 200 + (link.Contact ? 100 : 0); int target = _offsets[link.EndLayer] + link.EndTriangle;
                if (reached < cost[target]) { cost[target] = reached; previous[target] = node; via[target] = link; queue.Enqueue(target, reached); }
            }
        }
        if (previous[to] < 0) return null;
        var nodes = new List<int>(); for (int at = to; at != from; at = previous[at]) nodes.Add(at); nodes.Reverse();
        var points = new List<Vector3>(); int last = from, links2 = 0; Maneuver? firstLink = null; var walk = new HashSet<int> { from };
        foreach (int at in nodes) if (via[at] != null) links2++;
        foreach (int at in nodes)
        {
            if (via[at] is { } link) { points.Add(link.Start); firstLink = link; break; }
            int layer = Array.FindLastIndex(_offsets, offset => offset <= last); if (layer >= _field.WalkmeshLayers.Length) layer = _field.WalkmeshLayers.Length - 1;
            var surface = _field.WalkmeshLayers[layer]; var face = surface.Triangles[last - _offsets[layer]]; int edge = Array.IndexOf(face.Neighbours, at - _offsets[layer]);
            points.Add((surface.Vertices[face.Vertices[edge]] + surface.Vertices[face.Vertices[(edge + 1) % 3]]) / 2); last = at; walk.Add(at);
        }
        if (firstLink == null) points.Add(goal);
        return new(points, firstLink, nodes.Count, links2, walk);
    }

    private static Vector3 Centre(WalkSurface surface, int index)
    {
        var face = surface.Triangles[index]; return (surface.Vertices[face.Vertices[0]] + surface.Vertices[face.Vertices[1]] + surface.Vertices[face.Vertices[2]]) / 3;
    }

    /// <summary>Describe which level ground the body can reach, for a report when a destination is cut off.</summary>
    public string Describe(int startLayer, int startTriangle, int goalLayer, int goalTriangle)
    {
        var text = new System.Text.StringBuilder(); var seen = new HashSet<(int, int)>(); var pending = new Queue<(int Layer, int Triangle)>();
        if (Level(startLayer, startTriangle)) { pending.Enqueue((startLayer, startTriangle)); seen.Add((startLayer, Component(startLayer, startTriangle))); }
        var entered = new HashSet<(int, int)>();
        while (pending.TryDequeue(out var node))
        {
            if (!entered.Add(node)) continue;
            foreach (int next in _field.WalkmeshLayers[node.Layer].Triangles[node.Triangle].Neighbours) if (next >= 0 && Level(node.Layer, next)) pending.Enqueue((node.Layer, next));
            if (_links.TryGetValue(_offsets[node.Layer] + node.Triangle, out var links)) foreach (var link in links) if (Level(link.EndLayer, link.EndTriangle)) { seen.Add((link.EndLayer, Component(link.EndLayer, link.EndTriangle))); pending.Enqueue((link.EndLayer, link.EndTriangle)); }
        }
        text.Append($"jump_apex={JumpApex:0.###} speed={_field.MovementSpeed} hz={_field.PresentationHz} links={LinkCount} start=layer{startLayer}/tri{startTriangle}/level{Component(startLayer, startTriangle)} goal=layer{goalLayer}/tri{goalTriangle}/level{Component(goalLayer, goalTriangle)} goal_sliding={Sliding(goalLayer, goalTriangle)} reachable_levels=");
        foreach (var level in seen)
        {
            var low = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity); var high = -low; var surface = _field.WalkmeshLayers[level.Item1];
            for (int index = 0; index < surface.Triangles.Length; index++) if (_components[level.Item1][index] == level.Item2) foreach (int vertex in surface.Triangles[index].Vertices) { low = low.Min(surface.Vertices[vertex]); high = high.Max(surface.Vertices[vertex]); }
            text.Append($"[layer{level.Item1}/level{level.Item2} y={low.Y:0.##}..{high.Y:0.##} x={low.X:0.#}..{high.X:0.#} z={low.Z:0.#}..{high.Z:0.#}]");
        }
        return text.ToString();
    }
}
