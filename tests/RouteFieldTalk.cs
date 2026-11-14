using Xeno.Battling;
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
        if(bottom<feet-player.Height || feet<bottom-box.Height)return false;
        // Preserve the source's packed signed coordinates, including the low-half carry across Z=0.
        int point=unchecked((x<<16)+z),left=unchecked((bx-box.Width-16)<<16),right=unchecked((bx+box.Width+16)<<16);
        int far=bz+box.Depth+16,near=bz-box.Depth-16;
        int a=unchecked(left+far),b=unchecked(right+far),c=unchecked(right+near),d=unchecked(left+near);
        return BattlingMath.NormalClip(a,b,point)>=0 && BattlingMath.NormalClip(b,c,point)>=0 &&
            BattlingMath.NormalClip(c,d,point)>=0 && BattlingMath.NormalClip(d,a,point)>=0;
    }
}
