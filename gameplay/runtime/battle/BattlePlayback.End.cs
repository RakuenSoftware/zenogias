// SPDX-License-Identifier: AGPL-3.0-only
using System.Linq;
using Xeno.Combat;
namespace Xeno.Battle;

public sealed partial class BattlePlayback
{
    private bool _endAnimationStarted;
    /// <summary>800b853c: selector 0 starts party pose18h after retiring its status drawings; 1 leaves its poses alone;
    /// 2 starts escape pose5. The view owns camera framing and the escape fader. A dead pose15h is untouched.</summary>
    public void BeginEndAnimation(BattleEndAnimation animation)
    {
        if (_endAnimationStarted) return;
        _endAnimationStarted = true;
        if (animation == BattleEndAnimation.None) return;
        for (int slot = 0; slot < 3; slot++)
        {
            if (Sprites[slot] is not { } sprite || sprite.S8(0xaf) == 0x15) continue;
            if (animation == BattleEndAnimation.Victory)
                // 800bfc80(sprite,0,2): retire all of this owner's common-set status drawings, not unrelated effects.
                foreach (var task in Vm.Tasks.ToArray())
                    if (!task.Released && task.Parent == sprite && ReferenceEquals(task.Code, Vm.CommonBank?.Data)) Vm.Release(task);
            Vm.StartAnimation(sprite, animation == BattleEndAnimation.Victory ? 0x18 : 5);
        }
    }
}
