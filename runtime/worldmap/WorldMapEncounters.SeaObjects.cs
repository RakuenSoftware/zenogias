// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

public sealed partial class WorldMapEncounters
{
    /// <summary>The configuration's object tasks beside the Yggdrasil (<see cref="WorldMapSeaObjectSet"/>), or null.</summary>
    public WorldMapSeaObjectSet? SeaObjects { get; private set; }

    /// <summary>The map's draw clock and wave phase (8009c5bc, 8009c618) the sea surface reads.</summary>
    public WorldMapSurfaceClock Surface => _surface ??= new WorldMapSurfaceClock(Package.Program);
    private WorldMapSurfaceClock? _surface;
    private bool _objectsStarted;

    /// <summary>The set-up registers the objects (8007272c) and the first runner pass runs their inits; the ship tests their
    /// cylinders.</summary>
    private void StartSeaObjects(XenoWorld world)
    {
        if (!_objectsStarted) { SeaObjects = WorldMapSeaObjectSet.Start(Package, world); _objectsStarted = true; }
        // Without object tasks the parked hull keeps the list its Gears test (8009be6c holds both).
        if (Ship != null) Ship.Cylinders = SeaObjects?.Cylinders ?? Ship.Cylinders;
    }

    /// <summary>The battle return's set-up (8009c894 = 1, <see cref="WorldMapSeaObjectSet.Resume"/>): the object tasks keep
    /// their saved slots, the landmark instances are placed again and the configuration's resume inits are registered.
    /// The module runner cleared the cylinder list with the map's bss (80019560); without object tasks it is the parked
    /// hull's or the Gears' own list.</summary>
    public void ResumeSeaObjects()
    {
        SeaObjects?.Resume();
        Ship?.Cylinders?.Clear(); Gear?.Cylinders.Clear();
    }
}
