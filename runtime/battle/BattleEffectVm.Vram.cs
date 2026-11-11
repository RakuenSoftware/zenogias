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
    }
}
