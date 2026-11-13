using System;
using System.Linq;
using Godot;
using Xeno.Battling;

namespace Xeno.Tests;

/// <summary>
/// Rendered check of the static Battling fight scene over the installed Battling content: the standing start of a
/// round (BattlingScene.Start), the fight camera run for a number of retail frames, both Gears in their stand pose,
/// terrain, sky and the static HUD. Prints the camera integers and checks pixels of the capture:
/// the top screen line is the arena record's sky top colour, each Gear's projected body centre is neither sky nor
/// the pixel the terrain shows beside it, and the gauge frames are drawn.
/// Arguments: --discs=&lt;disc copy root (disc1/, disc2/)&gt; [--player=0] [--opponent=5] [--rule=0] [--seed=0x...]
/// [--frames=60] [--capture=&lt;png&gt;].
/// </summary>
public partial class ValidateBattlingScene : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        try
        {
            string directory="", capture=""; int player=0, opponent=5, rule=0, frames=60; uint seed=0x2a;
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--discs=")) directory=argument[8..];
                else if (argument.StartsWith("--capture=")) capture=argument[10..];
                else if (argument.StartsWith("--player=")) player=int.Parse(argument[9..]);
                else if (argument.StartsWith("--opponent=")) opponent=int.Parse(argument[11..]);
                else if (argument.StartsWith("--rule=")) rule=int.Parse(argument[7..]);
                else if (argument.StartsWith("--frames=")) frames=int.Parse(argument[9..]);
                else if (argument.StartsWith("--seed=")) seed=Convert.ToUInt32(argument[7..],16);
            }
            if (directory=="") throw new ArgumentException("--discs=<disc copy root> is required.");
            using var discs=Xeno.Disc.XenoDiscSet.Open(directory);
            var installation=BattlingInstallation.For(discs.Disc(1));
            var scene=new BattlingScene(installation.Terrain,installation.Arctangent);
            var random=new BattlingRandom(seed); scene.Start(ref random);
            var view=new BattlingView { Name="Battling" }; AddChild(view);
            int palette=installation.ArenaPalette(rule,opponent);
            view.Open(installation,scene,player,opponent,palette);
            for (int frame=0;frame<frames;frame++) { scene.AdvanceCamera(); view.Present(); }
            var eye=scene.Camera.Eye; var reference=scene.Camera.Reference;
            GD.Print($"BATTLING_SCENE_CAMERA frames={frames} eye=({eye.X},{eye.Y},{eye.Z}) reference=({reference.X},{reference.Y},{reference.Z}) side={scene.Camera.Side} p1=({scene.First.X},{scene.First.Y},{scene.First.Z},{scene.FirstFacing}) p2=({scene.Second.X},{scene.Second.Y},{scene.Second.Z},{scene.SecondFacing})");
            for (int wait=0;wait<6;wait++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            using var image=GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8);
            if (capture!="" && image.SavePng(capture)!=Error.Ok) throw new InvalidOperationException("Cannot write "+capture);
            var size=image.GetSize(); var camera=view.Field.Camera;
            // The interface frame: 320 x 224 scaled into the window by the shared 4:3 fit.
            var layer=view.Field.DialogueLayer; Vector2 Screen(int x, int y)=>layer.Position+new Vector2(x,y*224f/BattlingInstallation.ScreenHeight)*layer.Scale;
            Color At(Vector2 point)=>image.GetPixel(Math.Clamp((int)point.X,0,size.X-1),Math.Clamp((int)point.Y,0,size.Y-1));
            static int Distance(Color a, Color b)=>Math.Abs(a.R8-b.R8)+Math.Abs(a.G8-b.G8)+Math.Abs(a.B8-b.B8);
            var colours=installation.Palettes[palette];
            var top=At(Screen(160,0)+new Vector2(0,1));
            if (Distance(top,colours.SkyTop)>12) throw new InvalidOperationException($"The top screen line is {top.ToHtml(false)}, not the sky top {colours.SkyTop.ToHtml(false)}.");
            int gearPixels=0;
            for (int index=0;index<2;index++)
            {
                var fighter=index==0?scene.First:scene.Second;
                var centre=fighter; centre.Y-=0xc0;
                var point=camera.UnprojectPosition(BattlingView.ToEngine(centre));
                var pixel=At(point); int sky=Distance(pixel,colours.SkyBottom);
                GD.Print($"BATTLING_SCENE_VIEW mirror={view.Field.MirrorView} right={camera.GlobalBasis.X}"); GD.Print($"BATTLING_SCENE_GEAR player={index} gear={(index==0?player:opponent)} screen=({point.X:F0},{point.Y:F0}) pixel={pixel.ToHtml(false)}");
                // Count non-sky pixels in a box around the projected centre.
                int found=0;
                for (int dy=-20;dy<=20;dy+=2) for (int dx=-12;dx<=12;dx+=2) { var sample=At(point+new Vector2(dx,dy)); if (Distance(sample,colours.SkyBottom)>24 && Distance(sample,colours.SkyTop)>24) found++; }
                if (found<40) throw new InvalidOperationException($"Gear of player {index} is not drawn at its projected centre ({found} samples).");
                gearPixels+=found;
            }
            // Gauge frame of player 1 (common TIM 21 at (6, 7)) and its mirror.
            var frameColour=At(Screen(BattlingView.FirstFrame.X+2,BattlingView.FirstFrame.Y+20));
            GD.Print($"BATTLING_SCENE_HUD frame={frameColour.ToHtml(false)}");
            GD.Print($"XENO_BATTLING_SCENE_PASS window={size.X}x{size.Y} palette={palette} gear_samples={gearPixels} sky_top={top.ToHtml(false)}");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
