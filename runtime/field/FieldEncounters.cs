using System;

namespace Xeno.Field;

/// <summary>
/// The field's random encounters, one owner of the retail words 800b2294..800b22e0 and the field's encounter weights:
/// the timers f7 arms (8008e85c -> 8008e718), the step the controlled actor's a7 takes while a direction is held
/// (80079288) and the weighted formation choice. The counterpart of <c>WorldMapEncounters</c>; the world map's program
/// uses other routines (modulo draws, its own regions), so only the kernel generator 8003fa38 is shared
/// (<see cref="Xeno.Battling.BattlingRandom"/> over the campaign seed 8005a1fc).
/// </summary>
public sealed class FieldEncounters
{
    public const int TimerSlots = 32, Formations = 16;
    /// <summary>Offset of the 16 formation weights in the archive's encounter section: the loader unpacks the section
    /// (header +0x148) to 800658dc (80071054..80071068) and 80079288 sums the bytes at 80065adc.</summary>
    public const int WeightsOffset = 0x200;
    /// <summary>800b2270..800b228e: the music of each formation; field start fills all sixteen with 0x1d (80070960..80070a1c)
    /// and nothing else writes them.</summary>
    public const int EncounterMusic = 0x1d;

    /// <summary>800b2298: steps between refills; 0 disables the encounters (cleared on field load 80070b88).</summary>
    public int Period;
    /// <summary>800b229c: timers in use (at most 32, 8008e884).</summary>
    public int Count;
    /// <summary>800b2294: steps until the next refill.</summary>
    public int Countdown;
    /// <summary>800b22a0: the step on which each timer falls due; 0xffff is unused.</summary>
    public readonly ushort[] Timers = new ushort[TimerSlots];
    /// <summary>80065adc: the formation weights of the field's encounter section.</summary>
    public readonly byte[] Weights = new byte[Formations];
    /// <summary>800b2270: the music each formation plays.</summary>
    public readonly ushort[] Music = new ushort[Formations];
    /// <summary>800b2290: the music of the chosen encounter (0x1d on field start, 80070a30).</summary>
    public int BattleMusic = EncounterMusic;
    /// <summary>80059508: the formation the last step chose; -1 before any.</summary>
    public int Formation = -1;

    public FieldEncounters() { Array.Fill(Music, (ushort)EncounterMusic); Array.Fill(Timers, (ushort)0xffff); }

    /// <summary>The field's encounter section (archive section 6): its weights at +0x200. A section without them (shorter
    /// than 0x210) leaves the weights zero: such a field never chooses a formation.</summary>
    public static FieldEncounters ForSection(ReadOnlySpan<byte> section)
    {
        var encounters = new FieldEncounters();
        if (section.Length >= WeightsOffset + Formations) section.Slice(WeightsOffset, Formations).CopyTo(encounters.Weights);
        return encounters;
    }

    /// <summary>f7 (8008e85c): period and timer count from the operands (count clamped to 32), then the refill.</summary>
    public void Arm(int period, int count, ref Xeno.Battling.BattlingRandom random)
    {
        Period = period; Count = count > 32 ? 32 : count;
        Refill(ref random);
    }

    /// <summary>
    /// 8008e718: the countdown restarts at the period; with no timers the period is cleared. Otherwise every slot is
    /// emptied (0xffff) and each timer in use draws (rand * (period + 1)) &gt;&gt; 15, redrawing a value any of the 32
    /// slots already holds; then each timer in use is incremented.
    /// </summary>
    public void Refill(ref Xeno.Battling.BattlingRandom random)
    {
        Countdown = Period;
        if (Count == 0) { Period = 0; return; }
        Array.Fill(Timers, (ushort)0xffff);
        for (int timer = 0; timer < Count; timer++)
        {
            ushort step;
            for (int draws = 0; ; draws++)
            {
                // Retail redraws forever when every value is taken (period + 1 smaller than the timers in use).
                if (draws > 0x100000) throw new InvalidOperationException($"Field encounter refill (8008e718) cannot find a free step: period {Period}, {Count} timers.");
                step = (ushort)(unchecked(random.Next() * (Period + 1)) >> 15);
                if (Array.IndexOf(Timers, step) < 0) break;
            }
            Timers[timer] = step;
        }
        for (int timer = 0; timer < Count; timer++) Timers[timer]++;
    }

    /// <summary>
    /// 80079288 after its gates: one movement step. The countdown falls and refills at 0; every timer in use that is not
    /// 0xffff falls by one; the first that reaches 0 is spent (0xffff) and chooses a formation: the 16 weights sum to S,
    /// the draw is (rand * (S + 1)) &gt;&gt; 15 and, from formation 15 down, the first with a weight whose preceding
    /// weights sum below the draw is chosen (<see cref="Formation"/>, <see cref="BattleMusic"/>). False when no timer is
    /// due or nothing lies below the draw.
    /// </summary>
    public bool Step(ref Xeno.Battling.BattlingRandom random)
    {
        if (--Countdown == 0) Refill(ref random);
        for (int timer = 0; timer < Count; timer++) if (Timers[timer] != 0xffff) Timers[timer]--;
        int due = -1;
        for (int timer = 0; timer < Count; timer++) if (Timers[timer] == 0) { due = timer; break; }
        if (due < 0) return false;
        Timers[due] = 0xffff;
        Span<int> before = stackalloc int[Formations];
        int sum = 0;
        for (int row = 0; row < Formations; row++) { before[row] = sum; sum += Weights[row]; }
        int draw = unchecked(random.Next() * (sum + 1)) >> 15;
        for (int row = Formations - 1; row >= 0; row--)
        {
            if (Weights[row] == 0 || before[row] >= draw) continue;
            Formation = row; BattleMusic = Music[row];
            return true;
        }
        return false;
    }
}
