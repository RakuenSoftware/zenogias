// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>Effect sub-opcodes that move VRAM rectangles through the battle's one VRAM (the host's MoveImage).</summary>
public sealed partial class BattleEffectVm
{
    /// <summary>800c3668 (battle overlay data, never written): the VRAM places of the three party Gears' model textures
    /// (800bb540 hands the first free one, 800c3666, to a Gear body's model).</summary>
    public static readonly (int X, int Y)[] GearTexturePlaces = [(0x340, 0), (0x2c0, 0x100), (0x300, 0x100)];
    /// <summary>The VRAM column each Gear texture place is kept in while an ability's pictures take its place (800b3e04 /
    /// 800b7c34): 280h, 240h, 200h at row 100h, 64 x 256 words each.</summary>
    public static readonly int[] GearTextureStores = [0x280, 0x240, 0x200];

    private static void RegisterVramSubs()
    {
        // sub 6b 800b3f48 -> 800b3e04: the three 64 x 256 rectangles at (280h / 240h / 200h, 100h) move back to the Gear
        // texture places 800c3668 (8004495c each).
        RegisterSub(static (vm, task, at, o) =>
        {
            for (int n = 0; n < 3; n++) vm.Host.MoveImage(GearTextureStores[n], 0x100, 0x40, 0x100, GearTexturePlaces[n].X, GearTexturePlaces[n].Y);
        }, 0x6b);
        // f9 3d 800b450c -> 800b4edc: the drawing's first built part (object +30) is captured: MoveImage of its 8 x 8 words at
        // (u / 4 + (page &amp; f) * 64, v + (page &lt;&lt; 4 &amp; 100h)) to (3f0h, 1f0h), and of 16 x 1 words at (CLUT &amp; 3f, CLUT &gt;&gt; 6
        // &amp; 1ffh) to (3f0h, 1eeh) (the CLUT's x is taken as stored, in 16-word units: a retail quirk). The ribbon (ec 01)
        // samples them.
        RegisterSub(static (vm, task, at, o) =>
        {
            if (!task.PartsBuilt) throw new BattleEffectException($"Battle effect f9 3d on {task.Name} captures the drawing's first built part (object +30), and no frame of the task was built (8001dae8).");
            int u = task.Parts[4], v = task.Parts[5], page = task.Parts[0xa] | task.Parts[0xb] << 8, clut = task.Parts[0xc] | task.Parts[0xd] << 8;
            vm.Host.MoveImage((u >> 2) + (page & 0xf) * 64, v + ((page << 4) & 0x100), 8, 8, 0x3f0, 0x1f0);
            vm.Host.MoveImage(clut & 0x3f, (clut >> 6) & 0x1ff, 16, 1, 0x3f0, 0x1ee);
        }, 0x3d);
        // f9 27 800b4698 -> 800b6464: every built part (+40 bits 2..7) takes its CLUT moved by operand byte 0 (x, in 16-word
        // units) and byte 1 (rows); the next frame build writes the CLUTs again.
        RegisterSub(static (vm, task, at, o) =>
        {
            for (int n = 0; n < task.PartCount; n++)
            {
                int at2 = n * Xeno.Disc.SpriteBank.PartSize + 0xc, clut = task.Parts[at2] | task.Parts[at2 + 1] << 8;
                int moved = ((clut & 0x3f) + o[0]) | (((clut >> 6) & 0x1ff) + o[1]) << 6;
                task.Parts[at2] = (byte)moved; task.Parts[at2 + 1] = (byte)(moved >> 8);
            }
            vm.Host.Drew(task);
        }, 0x27);
    }
}
