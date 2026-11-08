using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno.Tests;

internal sealed class TitleDisplay : IFlowPresentation<TitleInstruction>
{
    public int Movies, Shows, Fades, Handoffs, LastMode;
    public string LastAsset = "";
    public void Present(in PresentationReceipt receipt, in TitleInstruction instruction)
    {
        switch (instruction.Command)
        {
            case TitleCommand.Movie movie: Movies++; LastAsset = movie.Asset; break;
            case TitleCommand.Show: Shows++; break;
            case TitleCommand.Fade: Fades++; break;
            case TitleCommand.Handoff handoff: Handoffs++; LastMode = handoff.Mode; break;
        }
    }
    public void Cancel(in PresentationReceipt receipt) { }
}

internal static class TitleSequenceContracts
{
    public static void Run(string path)
    {
        var display = new TitleDisplay(); TitleSequence title;
        using (var source = JsonDocument.Parse(File.ReadAllText(path))) title = new(source.RootElement, display);
        title.Start();
        if (display.Movies != 1 || display.LastAsset != "boot_movie") throw new Exception("The original boot logo sequence did not run first.");
        var bootReceipt = title.MovieReceipt;
        if (title.MovieFinished(bootReceipt with { Runtime = bootReceipt.Runtime + 1 }) || !title.MovieFinished(bootReceipt) || title.MovieFinished(bootReceipt)) throw new Exception("Title movie receipt ownership failed.");
        for (int tick = 0; tick < 4096 && title.Movie == null; tick++) title.AdvanceTick();
        if (display.Movies != 2 || display.LastAsset != "opening_movie" || !title.ExtraAmvNext) throw new Exception("The Eldridge opening was not the first attract movie.");
        if (!title.MovieFinished(title.MovieReceipt)) throw new Exception("The original opening movie did not complete.");
        title.SetInput(0x20);
        for (int tick = 0; tick < 4096 && !title.MenuVisible; tick++) title.AdvanceTick();
        title.SetInput(0);
        bool visible = title.MenuVisible, selected = visible && title.MenuSelected(0);
        if (!visible || !selected || display.Handoffs != 1 || display.LastMode != 0 || display.Movies != 2) throw new Exception($"New Game handoff mismatch: menu={visible}, selected={selected}, handoffs={display.Handoffs}, mode={display.LastMode}, movies={display.Movies}, clock={title.Events.Tick}, status={title.Events.Status(1)}, pc={title.Events.Instruction(1)}.");
        title.Stop();

        foreach(bool rotation in new[]{false,true})
        {
            var returnedDisplay=new TitleDisplay();
            using(var source=JsonDocument.Parse(File.ReadAllText(path)))title=new(source.RootElement,returnedDisplay,extraAmvNext:rotation);
            title.Start(returnToMenu:true);
            if(returnedDisplay.Movies!=0 || returnedDisplay.Shows!=1 || title.ExtraAmvNext!=rotation)throw new Exception("Returning from defeat replayed the boot/attract sequence or changed movie rotation.");
            title.Stop();
        }

        var nextDisplay = new TitleDisplay();
        using (var source = JsonDocument.Parse(File.ReadAllText(path))) title = new(source.RootElement, nextDisplay, extraAmvNext: true);
        title.Start(returnToMenu: true);
        for (int tick = 0; tick < 4096 && title.Movie == null; tick++) title.AdvanceTick();
        if (nextDisplay.LastAsset != "stars_movie" || nextDisplay.Movies != 1 || title.ExtraAmvNext) throw new Exception("The persisted attract rotation did not select Star of Tears.");
        title.MovieFinished(title.MovieReceipt);
        title.SetInput(0x20);
        for (int tick = 0; tick < 4096 && !title.MenuVisible; tick++) title.AdvanceTick();
        title.SetInput(0);
        for (int tick = 0; tick < 600; tick++) title.AdvanceTick();
        if (!title.MenuVisible) throw new Exception("The original 601-tick idle timeout ended early.");
        title.MenuActivity(); for (int tick = 0; tick < 600; tick++) title.AdvanceTick();
        if (!title.MenuVisible) throw new Exception("Menu activity did not restart the actual idle deadline.");
        title.AdvanceTick(); if (title.MenuVisible) throw new Exception("The menu did not complete at its source deadline.");
        for (int tick = 0; tick < 4096 && title.Movie == null; tick++) title.AdvanceTick();
        if (nextDisplay.LastAsset != "opening_movie" || nextDisplay.Movies != 2) throw new Exception("Idle rotation did not return to the Eldridge opening.");
        title.MovieFinished(title.MovieReceipt);
        title.SetInput(0x20);
        for (int tick = 0; tick < 4096 && !title.MenuVisible; tick++) title.AdvanceTick();
        title.SetInput(0);
        long runtimeBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int cycle = 0; cycle < 64; cycle++)
            {
                if (!title.MenuSelected(1)) throw new Exception("A repeated attract cycle lost its menu receipt.");
                for (int tick = 0; tick < 4096 && title.Movie == null; tick++) title.AdvanceTick();
                if (title.Movie == null) throw new Exception("A repeated attract cycle did not reach its original movie request.");
                title.MovieFinished(title.MovieReceipt);
                title.SetInput(0x20);
                for (int tick = 0; tick < 4096 && !title.MenuVisible; tick++) title.AdvanceTick();
                title.SetInput(0);
                if (!title.MenuVisible) throw new Exception("A repeated attract cycle did not restore the original menu.");
            }
            runtimeBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        if (runtimeBytes != 0 || nextDisplay.Handoffs != 0) throw new Exception("Original title execution allocates or entered the game during an idle cycle: " + runtimeBytes);
        title.Stop();
        Console.WriteLine($"XENO_TYPED_ORIGINAL_TITLE_PASS runtime_bytes={runtimeBytes} boot=1 eldridge_first=1 stars_rotation=1 source_timeout=601 new_game_handoff=1 released_json=1");
    }
}
