// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class TargetMarkerContracts
{
    public static void Run(string file)
    {
        using var source=JsonDocument.Parse(File.ReadAllText(file));var controls=new BattleControls { MarkerColors=new byte[64] };int index=0;
        foreach (var color in source.RootElement.GetProperty("colors").EnumerateArray()) controls.MarkerColors[index++]=color.GetByte();
        int cases=0;long bytes=0;
        foreach (var test in source.RootElement.GetProperty("cases").EnumerateArray())
        {
            controls.Markers[3]=default;int phase=test.GetProperty("phase").GetInt32();
            long before=GC.GetAllocatedBytesForCurrentThread();
            controls.AdvanceMarker(3,true,50,0);controls.AdvanceMarker(3,true,100,phase-1);
            bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
            ref readonly var marker=ref controls.Markers[3];
            if (!marker.Visible || marker.Age!=phase || marker.Height!=test.GetProperty("height").GetDouble() || Math.Abs(marker.Angle-test.GetProperty("angle").GetDouble())>1e-12 || marker.Brightness!=test.GetProperty("color").GetDouble()) throw new Exception("Original target cursor differs at source phase "+phase);
            if (controls.AdvanceMarker(3,true,100,phase-1)) throw new Exception("The same source instant redrew or reset the cursor.");
            cases++;
        }
        for (int repeat=0;repeat<2;repeat++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int tick=0;tick<10000;tick++)
            {
                controls.AdvanceMarker(0,true,74,tick);controls.AdvanceMarker(3,true,50,tick);
                if (controls.Markers[0].Height!=106/64d) throw new Exception("Independent cursor height was lost.");
                if ((tick&31)==0)
                {
                    if (!controls.AdvanceMarker(3,false,100,tick) || controls.Markers[3].Visible || controls.Markers[3].Brightness!=1) throw new Exception("Deselection did not restore the original target color.");
                    controls.AdvanceMarker(3,true,100,tick);
                    if (controls.Markers[3].Age!=1 || controls.Markers[3].Height!=132/64d) throw new Exception("Reselection did not capture the new height and restart the source phase.");
                }
            }
            bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (bytes!=0) throw new Exception("The native target cursor allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_TARGET_MARKERS_PASS cases={cases} original_callback=1 captured_heights=1 skipped_ticks=1 group=1 same_tick_silent=1 cancellation=1 original_cosine=1 runtime_bytes={bytes}");
    }
}
