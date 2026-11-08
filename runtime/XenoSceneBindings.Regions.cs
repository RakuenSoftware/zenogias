using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    public override Predicate<XenoWorld> BindCondition(JsonElement condition)
    {
        if (!condition.TryGetProperty("op", out var operation) || operation.GetString() != "inside_polygon") return base.BindCondition(condition);
        foreach (var property in condition.EnumerateObject()) if (property.Name is not ("op" or "path" or "value" or "plane_height" or "height" or "scope")) throw new ArgumentException("Unbound polygon condition property: " + property.Name);
        if (condition.TryGetProperty("scope", out var scope) && scope.GetString() != "world") throw new ArgumentException("A field region reads actual world positions.");
        var path = condition.GetProperty("path");
        if (path.GetArrayLength() != 3 || path[0].GetString() != "entities" || path[2].GetString() != "position") throw new ArgumentException("A field region requires an installed actor position.");
        string actor = path[1].GetString()!; var scene = _scene;
        if (!scene.Actors.ContainsKey(actor)) throw new ArgumentException("A region has no installed actor.");
        var source = condition.GetProperty("value"); var corners = new Vector2[source.GetArrayLength()]; int index = 0;
        foreach (var corner in source.EnumerateArray()) { if (corner.GetArrayLength() != 2) throw new ArgumentException("Invalid region corner."); corners[index++] = new(corner[0].GetSingle(), corner[1].GetSingle()); }
        float? plane = condition.TryGetProperty("plane_height", out var value) ? value.GetSingle() : null, height = condition.TryGetProperty("height", out value) ? value.GetSingle() : null;
        if (height is { } span && (!float.IsFinite(span) || span < 0)) throw new ArgumentException("Invalid trigger span.");
        var region = new PolygonRegion(corners, plane);
        var x = NumberPath(path, observe: true, component: "x"); var y = NumberPath(path, observe: true, component: "y"); var z = NumberPath(path, observe: true, component: "z");
        return world =>
        {
            // Source trigger tests use integer source positions. Converted Y has the opposite sign.
            var point = new Vector3((float)(Math.Floor(x(world) * 64) / 64), (float)(Math.Ceiling(y(world) * 64) / 64), (float)(Math.Floor(z(world) * 64) / 64));
            return region.Intersects(point, height ?? scene.ActorBounds.GetValueOrDefault(actor)?.Height ?? .75f);
        };
    }
}
