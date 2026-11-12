using System;
using System.Collections.Generic;
using Xeno.Battling;

namespace Xeno;

/// <summary>The playable map's effect emitters (modes 0..7), run by the same <see cref="WorldMapEffects"/> and drawn by the
/// same <see cref="WorldMapParticleDraw"/> as the cutscenes.
/// <para>Set-up 80072238: 80088f64 (800724a8) clears the emitters and allocates the particles; when the configuration index
/// 8009c610 (80071bf0: the progress band less one, the configuration) is 0 it starts emitter group 0xe with no place (8007290c..8007292c).
/// Per frame the party task on foot (task 1, state 0, 8008a8a8..8008a930) stops group 0x2f while it stands, and while it
/// moves runs 8008c1dc (<see cref="WorldMapEffects.TerrainTrail"/>) for group 0x2f at its place and heading; then the draw
/// task 80071a58 runs 80089748 (80071a98) and the draw 80089c78 (80071aa0).</para></summary>
public sealed partial class WorldMapEncounters
{
    /// <summary>The emitter group the playable set-up starts on configuration index 0 (80072920) and the on-foot party's
    /// trail group (8008a8f4 / 8008a920) and the player Gear's (8008ca50 / 8008ca7c).</summary>
    public const int SetUpGroup = 0xe, FootGroup = 0x2f, GearGroup = 0x2c;
    public WorldMapEffects? Effects { get; private set; }
    /// <summary>The packets the last <see cref="DrawEffects"/> linked, in particle order.</summary>
    public readonly List<WorldMapParticlePacket> Packets = new();

    private static void ExpectPlayableEffects(WorldMapProgram program)
    {
        foreach (var (address, code) in new (long, uint)[]
        {
            (0x800724a8, 0x0c0223d9), (0x80072920, 0x2404000e), (0x80072924, 0x00002821), (0x80072928, 0x0c022458), (0x8007292c, 0x00003021),
            (0x8008a8c8, 0x1040000d), (0x8008a8f0, 0x0c022532), (0x8008a8f4, 0x2404002f), (0x8008a920, 0x2404002f), (0x8008a928, 0x0c023077),
            (0x80071a98, 0x0c0225d2), (0x80071aa0, 0x0c02271e), (0x8008ca24, 0x1040000d), (0x8008ca4c, 0x0c022532), (0x8008ca50, 0x2404002c), (0x8008ca7c, 0x2404002c), (0x8008ca84, 0x0c023077),
        })
            if (program.Code(address) != code) throw new System.IO.InvalidDataException($"Unverified playable map effects: {address:x8} holds {program.Code(address):x8}, expected {code:x8}.");
    }

    /// <summary>800724a8 and 8007290c..8007292c of the playable set-up (<paramref name="mode"/> 0..7).</summary>
    public void StartEffects(int mode)
    {
        if (mode is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(mode), mode, "The playable map's set-up runs for modes 0..7.");
        ExpectPlayableEffects(Package.Program);
        Effects = WorldMapEffects.Load(Package); Effects.Initialise(); Packets.Clear();
        // 80071be0..80071bf8: 8009c610 = the progress band (1-based) less one, the configuration (record table index).
        if (Package.Configuration == 0) Effects.StartGroup(SetUpGroup, null, null);
    }

    /// <summary>8008a8a8..8008a930 (the party task on foot, group 0x2f): standing (no velocity) stops the group; moving runs
    /// 8008c1dc at the place (20.12) and heading. The scene's walker moves the leader, so a frame moves when its place differs
    /// from the last.</summary>
    public void FootTrail(int x, int y, int z, int heading)
    {
        bool moving = _trailSeen && (x != _trailX || z != _trailZ); _trailSeen = true; _trailX = x; _trailZ = z;
        Emit(FootGroup, moving, x, y, z, heading);
    }
    private bool _trailSeen;
    private int _trailX, _trailZ;

    /// <summary>8008ca04..8008ca88 (the player's Gear, task 4, state 1, run from <see cref="WorldMapGear.Frame"/>): the same
    /// with group 0x2c and the Gear's velocity.</summary>
    public void GearTrail(bool moving, int x, int y, int z, int heading) => Emit(GearGroup, moving, x, y, z, heading);

    private void Emit(int group, bool moving, int x, int y, int z, int heading)
    {
        var effects = Effects ?? throw new InvalidOperationException("The party task runs the trail before the set-up's 80088f64.");
        if (!moving) effects.StopGroup(group); else effects.TerrainTrail(Package, group, x, y, z, heading);
    }

    /// <summary>80071a98 / 80071aa0: the emitters spawn and the particles move (drawing from the campaign's one generator),
    /// then the draw projects them with the view and the camera target (map units); the packets go to <see cref="Packets"/>.</summary>
    public void DrawEffects(Func<int> random, in BattlingMatrix view, int targetX, int targetZ, int centreY)
    {
        var effects = Effects ?? throw new InvalidOperationException("The draw task runs the emitters before the set-up's 80088f64.");
        effects.Frame(random, Package.Program.Yggdrasil.Arctangent);
        Packets.Clear(); WorldMapParticleDraw.Draw(Package.Program, effects, view, targetX, targetZ, Package, Package.Program.Projection, centreY, Packets);
    }
}
