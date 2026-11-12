namespace Xeno;

public sealed partial class WorldMapEncounters
{
    /// <summary>The configuration's object tasks beside the Yggdrasil (<see cref="WorldMapSeaObjectSet"/>), or null.</summary>
    public WorldMapSeaObjectSet? SeaObjects { get; private set; }

    /// <summary>The set-up registers the objects (8007272c); the ship tests their cylinders.</summary>
    private void StartSeaObjects(XenoWorld world)
    {
        SeaObjects = WorldMapSeaObjectSet.Start(Package, world);
        if (Ship != null) Ship.Cylinders = SeaObjects?.Cylinders;
    }
}
