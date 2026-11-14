using Xeno.Field;
namespace Xeno.Tests;
/// <summary>Test-player arrival geometry. The original interpreter still owns facing, eligibility and Talk execution.</summary>
internal static class RouteFieldTalk
{
    // 80083c14/8008237c: boxes use their full half-extents widened by16, not distance to the talk hotspot.
    // Unlike round actors, ForwardX/Z affect the facing direction but do not move the box.
    internal static bool BoxReached(IFieldHost host, int target, Fixed3 position)
    {
        var at=host.ActorPosition(target);var box=host.Actor(target);var player=host.Actor(host.ControlledActor);
        int x=(short)(position.X>>16),z=(short)(position.Z>>16),feet=(short)(position.Y>>16);
        int bx=(short)(at.X>>16),bz=(short)(at.Z>>16),bottom=(short)(at.Y>>16);
        return bottom>=feet-player.Height && feet>=bottom-box.Height &&
            x>=bx-box.Width-16 && x<=bx+box.Width+16 && z>=bz-box.Depth-16 && z<=bz+box.Depth+16;
    }
}
