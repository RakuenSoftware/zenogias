// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>
/// The ribbon a sprite draws behind it (ec 01, 800b572c): a kernel task (0xb8 bytes; tick 800b5588, draw 800b56e4, end the
/// default 8001d19c) holding the owner sprite (+38), its frame (+3c), its animation (+40), its semi-transparency bits (+44,
/// object mode byte >> 5), the width (+48: operand byte 0, 0 = 4) and the operand pointer (+4c: byte 0 the width, bytes 1..
/// the per-segment layer flags 800b51b0 reads while drawing). Five control points come from the owner's current frame:
/// subgroups 1, 2, 3, 5, 6 (table 800c356c), x mirrored with +ac bit 2, both scaled by +2c &gt;&gt; 13 (800b50d4): the current
/// ones (+50) taken again whenever the owner's frame changes, the drawn ones (+78) each tick moving half of the remaining
/// distance (truncated toward zero) except the first, which takes its point. The ribbon ends when the owner plays another
/// animation or its program state (+a8 bits 28..29) is 0 or 1.
/// </summary>
public sealed class BattleRibbonDrawing : BattleModuleDrawing
{
    /// <summary>800c356c: the owner subgroups of the five control points.</summary>
    public static readonly int[] Subgroups = [1, 2, 3, 5, 6];
    public readonly BattleEffectTask Owner;
    /// <summary>+4c: the operand bytes (width, then layer flags) as the task that started the ribbon addresses them.</summary>
    public readonly BattleEffectTask OperandTask;
    public readonly (bool Local, int Address) Operand;
    public int OwnerFrame;
    public readonly int Animation, SemiTransparency, Width;
    /// <summary>+50 (current) and +78 (drawn) points: x, y (z is 0).</summary>
    public readonly (int X, int Y)[] Current = new (int, int)[5], Drawn = new (int, int)[5];

    public BattleRibbonDrawing(BattleEffectTask owner, BattleEffectTask operandTask, (bool Local, int Address) operand)
    {
        Owner = owner; OperandTask = operandTask; Operand = operand;
        OwnerFrame = owner.Frame; Animation = (sbyte)owner.U8(0xaf); SemiTransparency = owner.U8(0x3c) >> 5;
        int width = BattleEffectVm.ReadLocal(operandTask, operand); Width = width == 0 ? 4 : width;
        Snapshot(Drawn); Snapshot(Current);
    }

    /// <summary>The operand byte at <paramref name="index"/> (0 the width, 1.. layer flags), read live as 800b51b0 does.</summary>
    public int OperandByte(int index) => BattleEffectVm.ReadLocal(OperandTask, (Operand.Local, Operand.Address + index));

    /// <summary>800b50d4: the owner's subgroup offsets when it draws a sprite (+3c mode 1) with a subgroup table.</summary>
    private void Snapshot((int X, int Y)[] points)
    {
        if ((Owner.U32(0x3c) & 3) != 1 || Owner.FrameSet is not { } set) return;
        var groups = set.Subgroups(Owner.Frame); int scale = Owner.S16(0x2c);
        for (int k = 0; k < 5; k++)
        {
            int x = groups[Subgroups[k]].X, y = groups[Subgroups[k]].Y;
            if ((Owner.SpeedWord & 4) != 0) x = -x;
            int dx = x * scale; if (dx < 0) dx += 0x1fff;
            int dy = y * scale; if (dy < 0) dy += 0x1fff;
            points[k] = ((short)(dx >> 13), (short)(dy >> 13));
        }
    }

    /// <summary>800b51b0's quad for a segment from screen point <paramref name="from"/> to <paramref name="to"/> (RotTransPers of
    /// two consecutive spline points): the half-width offsets rcos / rsin(ratan2(dy, dx) + 400h) * width &gt;&gt; 13 (toward zero)
    /// across the segment; the first drawn segment starts at from -/+ the offset, each later one at the previous one's end
    /// corners (800c3ca4..800c3caa). Corners in the POLY_FT4's order: start -, start +, end -, end +.</summary>
    public static ((int X, int Y) C0, (int X, int Y) C1, (int X, int Y) C2, (int X, int Y) C3) Quad(Xeno.Battling.BattlingArctangent arctangent,
        (int X, int Y) from, (int X, int Y) to, int width, ((int X, int Y) Minus, (int X, int Y) Plus)? previous)
    {
        int angle = arctangent.Atan2(to.Y - from.Y, to.X - from.X) + 0x400;
        int Half(int v) { int p = v * width; if (p < 0) p += 0x1fff; return p >> 13; }
        int dx = Half(Xeno.Battling.BattlingMath.Cos(angle)), dy = Half(Xeno.Battling.BattlingMath.Sin(angle));
        var start = previous ?? ((from.X - dx, from.Y - dy), (from.X + dx, from.Y + dy));
        return (start.Minus, start.Plus, (to.X - dx, to.Y - dy), (to.X + dx, to.Y + dy));
    }

    /// <summary>800b53d4..800b5448: segment <paramref name="n"/>'s POLY_FT4 (code 2dh: textured, raw) samples texel column
    /// n &amp; 7 of the captured swatch: u c0h + (n &amp; 7) .. +1, v f0h .. f7h; texture page GetTPage(4-bit, the semi bits less one
    /// (0 stays 0), 3f0h, 1f0h), CLUT (3f0h, 1eeh). Segments n &gt;&gt; 3 lie behind the owner when operand byte n &gt;&gt; 3 is not 0
    /// (OT depth owner +2e + 2, else - 2).</summary>
    public static (int U0, int U1, int V0, int V1, int Page, int Clut) Texture(int n, int semi)
    {
        int abr = semi == 0 ? 0 : semi - 1;
        int page = (abr & 3) << 5 | (0x1f0 & 0x100) >> 4 | (0x3f0 & 0x3ff) >> 6;
        return ((0xc0 + (n & 7)) & 0xff, (0xc1 + (n & 7)) & 0xff, 0xf0, 0xf7, page, 0x1ee << 6 | (0x3f0 >> 4 & 0x3f));
    }

    /// <summary>800b52bc..800b5334: segment <paramref name="n"/>'s order-table entry, the owner's +2e (800d3334, set by 800b5588)
    /// plus 2 (behind) when operand byte n &gt;&gt; 3 (800d2fd8) is not 0, else minus 2 (in front); the segment is drawn only at an
    /// entry 1 .. fffh (<see cref="BattleCamera.EntryDrawn"/>), and an undrawn one neither counts (800d2fcc) nor chains its
    /// corners.</summary>
    public static int Entry(int ownerEntry, int layerByte) => (short)ownerEntry + (layerByte != 0 ? 2 : -2);

    /// <summary>800b5588; true when the ribbon ends (its +0c, the default free).</summary>
    public override bool Tick()
    {
        if (Owner.Frame != OwnerFrame) { OwnerFrame = Owner.Frame; Snapshot(Current); }
        for (int k = 1; k < 5; k++)
            Drawn[k] = ((short)(Drawn[k].X + (Current[k].X - Drawn[k].X) / 2), (short)(Drawn[k].Y + (Current[k].Y - Drawn[k].Y) / 2));
        Drawn[0] = Current[0];
        if ((sbyte)Owner.U8(0xaf) != Animation) return true;
        int state = (int)((Owner.VmWord >> 28) & 3);
        return state is 0 or 1;
    }
}

public sealed partial class BattleEffectVm
{
    private static void RegisterRibbon()
    {
        // ec 01 800b4cb4: 8001d4e8 gives the drawing object a subgroup table (+34, filled from the frame by 800234ac; the
        // frame's subgroups here), 8001fba4 resolves operand byte 0, and 800b572c starts the ribbon on the task's object.
        RegisterSub(static (vm, task, at, o) =>
        {
            task.MakeSubgroupTable();
            var ribbon = new BattleRibbonDrawing(task, task, Local(task, o[0]));
            var child = new BattleEffectTask { Name = $"{task.Name}/ribbon", Parent = task, Ticker = BattleEffectTicker.ModuleDrawing, ModuleDrawing = ribbon };
            task.Children.Add(child); vm.Add(child); vm.Host.Spawned(child);
        }, 0x01);
        // ec 02 800b4d04: 8001d0a4 finds the first task of the object running 800b5588 and ends it (its +0c).
        RegisterSub(static (vm, task, at, o) =>
        {
            foreach (var child in task.Children)
                if (!child.Released && child.ModuleDrawing is BattleRibbonDrawing) { vm.EndTask(child); return; }
        }, 0x02);
    }
}
