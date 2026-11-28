// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xeno.Disc;
using Xeno.Battle;
using Xeno.Combat;
using Wol.Engine.World;
using Wol.Engine.Combat;

namespace Xeno.Tests;

/// <summary>Repeated original learned-heal presentation on an immutable earned party, not combat or progress.</summary>
public partial class BattleSpriteLifetimeViewContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        int exit = 1;
        try
        {
            string[] args = OS.GetCmdlineUserArgs(); string card = args.Single(a => a.StartsWith("--world-card="))[13..];
            int casts = int.Parse(args.Single(a => a.StartsWith("--casts="))[8..]);
            int renderEvery = args.FirstOrDefault(a => a.StartsWith("--render-every=")) is { } cadence ? int.Parse(cadence[15..]) : 32;
            if (renderEvery < 1) throw new Exception("Invalid render cadence");
            byte[] before = File.ReadAllBytes(card);
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            loop.Campaign = TitleLoop.ReadCard(before, DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            loop.StartDiscBattle(new BattleHandoff(131, 0, false, null, BattleEntryMode.Scripted));
            for (int f = 0; f < 1800 && loop.DiscBattle == null && loop.Failure == ""; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var view = loop.DiscBattle ?? throw new Exception(loop.Failure); var state = view.Encounter.State; var p = view.Playback;
            int actor = Enumerable.Range(0, 3).Single(s => state[s].Filled && state[s].Character.Id == 0);
            state.Cycle.Slot = actor;
            var technique = view.Encounter.Techniques[1] ?? throw new Exception("Earned Fei heal unavailable");
            GD.Print($"SPRITE_LIFETIME_HEAL record={technique.Record} animation={technique.Animation} cost={technique.Cost}");
            var resources = Enumerable.Range(0, 3).Where(s => state[s].Filled).Select(s => (state[s].Hp, state[s].Character.Ep)).ToArray();
            var present = typeof(DiscBattleView).GetMethod("PresentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var assets = (IEnumerable<CharacterAsset>)typeof(DiscBattleView).GetField("_assets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            int bankLimit = assets.Count(), firstTextures = -1;
            void Report(int cast)
            {
                var textures = new HashSet<ulong>();
                foreach (var bank in assets) foreach (var name in bank.Frames.GetAnimationNames())
                    for (int f = 0; f < bank.Frames.GetFrameCount(name); f++) textures.Add(bank.Frames.GetFrameTexture(name, f).GetInstanceId());
                if (cast > 0)
                {
                    if (assets.Count() != bankLimit || view.Field.CharacterAssets.Count != bankLimit) throw new Exception("Retired banks accumulated");
                    if (firstTextures < 0) firstTextures = textures.Count;
                    else if (textures.Count != firstTextures) throw new Exception("Repeated heal textures accumulated");
                }
                GD.Print($"SPRITE_LIFETIME cast={cast} assets={assets.Count()} engine_banks={view.Field.CharacterAssets.Count} textures={textures.Count} resources={Performance.GetMonitor(Performance.Monitor.ObjectResourceCount)} texture_bytes={RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed)}");
            }
            Report(0);
            for (int cast = 1; cast <= casts; cast++)
            {
                var plan = new List<BattleAction> { new(BattleActionKind.Attack, DamageRecord: technique.Record, Animation: technique.Animation, TargetMask: 1 << actor), new(BattleActionKind.Return) };
                state.Queue.Actor = state[actor]; state.Queue.Playback.Begin(ref plan); state.Queue.Playback.Advance();
                int frames = 0;
                do
                {
                    if (!state.Queue.Playback.AwaitingPlayback) { state.Queue.Playback.Advance(); if (state.Queue.Playback.Phase == SequencePhase.Complete) break; }
                    p.Frame(); p.UpdateCamera(); present.Invoke(view, null);
                    if (view.Pictures.Flush() != Error.Ok) throw new Exception("VRAM flush failed");
                    if (++frames % renderEvery == 0) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (frames > 5000) throw new Exception("Native heal presentation did not finish");
                } while (state.Queue.Playback.Phase != SequencePhase.Complete);
                GD.Print($"SPRITE_LIFETIME_CLOCK cast={cast} source_frames={frames} render_every={renderEvery}");
                Report(cast);
            }
            // Explicit renderer-owner boundary: one active and one hidden pooled drawing, including screen-drawn state.
            var field = view.Field;
            var slotAssets = (IDictionary)typeof(DiscBattleView).GetField("_slotAssets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            var extra = (IDictionary)typeof(DiscBattleView).GetField("_extraSets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            var known = (IDictionary)typeof(DiscBattleView).GetField("_knownSets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            var shown = (IDictionary)typeof(DiscBattleView).GetField("_shownEffects", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            var show = typeof(DiscBattleView).GetMethod("ShowFrame", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var prefix = typeof(DiscBattleView).GetMethod("Prefix", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var banks = (IList)extra[actor]!; var bank = (SpriteBank)banks[0]!;
            var task = new BattleEffectTask { Primary = bank, Frame = 1 };
            foreach (string id in new[] { "9100", "9101" }) show.Invoke(view, new object[] { id, task, actor });
            field.SetCharacterVisibility("9100", true); field.SetCharacterVisibility("9101", false); field.SetCharacterScreenDrawn("9101", true);
            field.ApplySpriteStyle("9100", new SpriteStyle { TransformMirror = true });
            field.TryGetActorAppearance("9100", out var appearance);
            var hidden = field.SpriteStates["9101"]; string clip = hidden.Clip;
            var old = (CharacterAsset)slotAssets[actor]!;
            ((HashSet<int>)typeof(DiscBattleView).GetField("_staleSheetSlots", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!).Add(actor);
            show.Invoke(view, new object[] { "9100", task, actor });
            field.TryGetActorAppearance("9100", out var refreshedAppearance);
            if (ReferenceEquals(old, slotAssets[actor]) || GodotObject.IsInstanceValid(old.Frames) || field.CharacterAssets.Contains(old) ||
                !field.SpriteStates["9100"].Visible || hidden.Visible || !hidden.ScreenDrawn || hidden.Clip != clip || appearance != refreshedAppearance ||
                !ReferenceEquals(((ITuple)shown["9100"]!)[0], slotAssets[actor]) || !ReferenceEquals(((ITuple)shown["9101"]!)[0], slotAssets[actor]))
                throw new Exception("A refresh retained a retired alias or changed pooled presentation");
            // A shared bank can be primary in one slot and an added set in another; cache identity must include the slot.
            int other = Enumerable.Range(0, 3).First(s => s != actor && state[s].Filled);
            var primary = p.Sprites[actor]!.Primary!;
            string ownPrefix = (string)prefix.Invoke(view, new object[] { actor, primary })!;
            string otherPrefix = (string)prefix.Invoke(view, new object[] { other, primary })!;
            if (ownPrefix != "frame" || !otherPrefix.StartsWith("set", StringComparison.Ordinal)) throw new Exception("Shared bank reused another slot's prefix");
            int knownBefore = known.Count, extraBefore = banks.Count;
            for (int copy = 0; copy < 12; copy++)
                if ((string)prefix.Invoke(view, new object[] { actor, new SpriteBank((byte[])bank.Data.Clone()) })! != "set0") throw new Exception("Same-content bank changed prefix");
            if (known.Count != knownBefore || banks.Count != extraBefore) throw new Exception("Duplicate content retained decoded banks");
            GD.Print("SPRITE_LIFETIME_OWNERS_PASS hidden_pool=1 active_pool=1 style=1 screen_drawn=1 stale_alias=1 slot_prefix=1 duplicate_content=12");
            if (!resources.SequenceEqual(Enumerable.Range(0, 3).Where(s => state[s].Filled).Select(s => (state[s].Hp, state[s].Character.Ep)))) throw new Exception("Presentation changed earned resources");
            if (!before.AsSpan().SequenceEqual(File.ReadAllBytes(card))) throw new Exception("Card changed");
            bool childOffTree = false;
            view.TreeExiting += () => childOffTree = !field.IsInsideTree();
            long beforeExit = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed);
            view.Free();
            for (int fence = 0; fence < 8; fence++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            long afterExit = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed);
            if (!childOffTree || afterExit >= beforeExit) throw new Exception("Battle teardown did not release texture ownership after its child exited");
            GD.Print($"SPRITE_LIFETIME_EXIT before={beforeExit} after={afterExit} child_off_tree=1 fences=8");
            GD.Print("SPRITE_LIFETIME_VIEW_PASS original_heal=1 resources_unchanged=1 card_unchanged=1 analysis_only=1"); exit = 0;
        }
        catch (Exception e) { GD.PrintErr("SPRITE_LIFETIME_VIEW_ERROR " + e); }
        GetTree().Quit(exit);
    }
}
