using System;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno;

/// <summary>Installed rules of the world map's Yggdrasil task (init 8008e190, update 8008e76c): speed by type
/// (8008e23c/8008e244), arrival reach (8008bef8), turn step (8008fe0c), the scripted departures by arrival mode and
/// the kernel ratan2 octant they aim with.</summary>
public sealed class WorldMapYggdrasilRules
{
    public required int?[] Speeds { get; init; }
    public required int Arrive { get; init; }
    public required int Turn { get; init; }
    public required BattlingArctangent Arctangent { get; init; }
    public required System.Collections.Generic.Dictionary<int, WorldMapDeparture> Departures { get; init; }

    public static WorldMapYggdrasilRules Load(JsonElement source)
    {
        var speeds = source.GetProperty("speeds"); var values = new int?[speeds.GetArrayLength()]; int index = 0;
        foreach (var speed in speeds.EnumerateArray()) values[index++] = speed.ValueKind == JsonValueKind.Null ? null : speed.GetInt32();
        var octantSource = source.GetProperty("arctangent"); var octant = new short[octantSource.GetArrayLength()]; index = 0;
        foreach (var entry in octantSource.EnumerateArray()) octant[index++] = entry.GetInt16();
        var departures = new System.Collections.Generic.Dictionary<int, WorldMapDeparture>();
        foreach (var mode in source.GetProperty("departures").EnumerateObject())
        {
            var record = mode.Value; var points = record.GetProperty("waypoints"); var waypoints = new (int X, int Z)[points.GetArrayLength()]; index = 0;
            foreach (var point in points.EnumerateArray()) waypoints[index++] = (point[0].GetInt32(), point[1].GetInt32());
            departures[int.Parse(mode.Name)] = new(waypoints, record.GetProperty("wait").GetInt32(), record.GetProperty("field").GetInt32(), record.GetProperty("entry").GetInt32());
        }
        return new() { Speeds = values, Arrive = source.GetProperty("arrive").GetInt32(), Turn = source.GetProperty("turn").GetInt32(), Arctangent = new BattlingArctangent(octant), Departures = departures };
    }
}

/// <summary>One scripted departure: waypoints of 8009b1ac, the wait of state 0x2a and the field it names.</summary>
public sealed record WorldMapDeparture((int X, int Z)[] Waypoints, int Wait, int Field, int Entry);

/// <summary>
/// The Yggdrasil flying a scripted departure (states 0x28..0x2a of 8008e76c). Positions are 20.12 map units. One
/// Advance is one 30 Hz map frame; the saved Yggdrasil cells of the campaign follow it (800905e8..8009066c). The
/// height (80093978) is the scene's business.
/// </summary>
public sealed class WorldMapYggdrasil
{
    private readonly WorldMapYggdrasilRules _rules;
    private readonly WorldMapDeparture _departure;
    private readonly int _speed;
    public int X { get; private set; }
    public int Z { get; private set; }
    /// <summary>The drawn heading (+48, 4096 to the turn).</summary>
    public int Heading { get; private set; }
    public int State { get; private set; } = 0x28;
    public int Aim { get; private set; }
    public int Index { get; private set; }
    public int Timer { get; private set; }
    public bool Done { get; private set; }
    private int _saved, _targetX, _targetZ, _directionX, _directionZ;

    /// <summary>8008e190 + 8008e474: the task starts at the arrival position with the saved heading and the type's speed.</summary>
    public WorldMapYggdrasil(WorldMapYggdrasilRules rules, int mode, int x, int z, int heading, int type)
    {
        _rules = rules;
        if (!rules.Departures.TryGetValue(mode, out var departure)) throw new InvalidOperationException($"World-map arrival mode {mode} has no converted Yggdrasil sequence.");
        if ((uint)type >= (uint)rules.Speeds.Length || rules.Speeds[type] is not int speed) throw new InvalidOperationException($"Yggdrasil type {type} has no speed.");
        _departure = departure; _speed = speed; X = x << 12; Z = z << 12; Heading = heading & 0xffff; _saved = Heading;
    }

    /// <summary>800941c4.</summary>
    private void AimAt(int x, int z)
    {
        Heading = (_rules.Arctangent.Atan2((z << 12) - Z, (x << 12) - X) + 0x400) & 0xfff;
        _directionX = BattlingMath.Sin(Heading); _directionZ = -BattlingMath.Cos(Heading);
    }

    /// <summary>8008bec8: each axis steps until it is within reach; 3 once both are. 80093354 wraps the position.</summary>
    private int Move()
    {
        int half = _speed / 2, result = 0;
        if (Math.Abs(_targetX - (X >> 12)) < _rules.Arrive) result |= 1; else X = unchecked(X + _directionX * half);
        if (Math.Abs(_targetZ - (Z >> 12)) < _rules.Arrive) result |= 2; else Z = unchecked(Z + _directionZ * half);
        X &= (1 << 27) - 1; Z &= (1 << 27) - 1;
        return result;
    }

    /// <summary>One map frame. Returns true on the frame the departure names its field.</summary>
    public bool Advance()
    {
        if (Done) return false;
        bool moving = State is 0x28 or 0x29;
        if (State == 0x28)
        {
            State = 0x29; (_targetX, _targetZ) = _departure.Waypoints[Index]; AimAt(_targetX, _targetZ); Aim = Heading; Index++;
            if (Index == _departure.Waypoints.Length) { State = 0x2a; Timer = _departure.Wait; }
        }
        else if (State == 0x2a && --Timer < 0) Done = true;
        if (moving && Move() == 3) State--;
        // 8008fda0..8008fe34: turn the drawn heading by the step toward the aim.
        int difference = Aim - _saved;
        if (Math.Abs(difference) > 0x800) difference += difference < 0 ? 0x1000 : -0x1000;
        if (Math.Abs(difference) > _rules.Turn) Heading = _saved + (difference >= 0 ? _rules.Turn : -_rules.Turn);
        Heading &= 0xfff; _saved = Heading;
        return Done;
    }

    public WorldMapDeparture Departure => _departure;

    /// <summary>800905e8..8009066c: the campaign keeps the position in map units and the heading.</summary>
    public void Store(WorldMapTravelState travel)
    {
        travel.YggdrasilX = unchecked((ushort)(X >> 12)); travel.YggdrasilZ = unchecked((ushort)(Z >> 12)); travel.YggdrasilHeading = (ushort)Heading;
    }
}
