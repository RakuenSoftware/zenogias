// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Numerics;
using Wol.Engine.Imaging;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Disc;
using Xeno.Ui;

namespace Xeno.Stages;

public sealed partial class PortableBattleStage
{
    private readonly Dictionary<BattleEffectTask, (string Id, (SpriteBank Bank, int ClutX, int ClutY) Key)> _effectActors = new();
    private readonly Dictionary<(SpriteBank Bank, int ClutX, int ClutY), Stack<string>> _effectActorPool = new();
    private readonly Dictionary<(SpriteBank Bank, int ClutX, int ClutY), (PortableCharacterBank Bank, Dictionary<string, RasterImage> Images)> _effectBanks = new();
    private readonly List<BattleEffectTask> _retiredEffects = new();
    private int _effectActorSeq;

    private void OnBattleInterface(BattleAction action)
    {
        if (_hud.Labels is not { } labels) return;
        switch (action.Kind)
        {
            case BattleActionKind.ShowName:
                if (action.Label is >= 1 and < BattleHudLabels.Count)
                    labels.Show(action.Label);
                break;
            case BattleActionKind.HideName:
                if (action.Label is >= 1 and < BattleHudLabels.Count)
                    labels.Hide(action.Label);
                break;
        }
    }

    private void SyncEffectTasks()
    {
        var tasks = Playback.Vm.Tasks;
        _retiredEffects.Clear();
        foreach (var (task, entry) in _effectActors)
        {
            if (task.Released || !tasks.Contains(task))
            {
                if (_mount.Field.HasActor(entry.Id))
                {
                    _mount.Field.SetActorVisible(entry.Id, false);
                    _mount.Field.SetCharacterVisibility(entry.Id, false);
                }
                if (!_effectActorPool.TryGetValue(entry.Key, out var pool))
                    _effectActorPool[entry.Key] = pool = new Stack<string>();
                pool.Push(entry.Id);
                _retiredEffects.Add(task);
            }
        }
        for (int i = 0; i < _retiredEffects.Count; i++)
            _effectActors.Remove(_retiredEffects[i]);

        for (int i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            if (task.Released || IsCombatantSpriteTask(task)) continue;
            var bank = task.FrameSet;
            if (bank == null) continue;
            if (task.Frame <= 0)
            {
                if (_effectActors.TryGetValue(task, out var hidden) && _mount.Field.HasActor(hidden.Id))
                {
                    _mount.Field.SetActorVisible(hidden.Id, false);
                    _mount.Field.SetCharacterVisibility(hidden.Id, false);
                }
                continue;
            }
            var pos = new Vector3(task.S32(0) / (64f * 65536f), -task.S32(4) / (64f * 65536f), task.S32(8) / (64f * 65536f));
            var clut = task.Place.Clut;
            var key = (bank, clut.X, clut.Y);
            if (!_effectActors.TryGetValue(task, out var entry) || !entry.Key.Equals(key))
            {
                if (_effectActors.TryGetValue(task, out var prev))
                {
                    if (_mount.Field.HasActor(prev.Id))
                    {
                        _mount.Field.SetActorVisible(prev.Id, false);
                        _mount.Field.SetCharacterVisibility(prev.Id, false);
                    }
                    if (!_effectActorPool.TryGetValue(prev.Key, out var prevPool))
                        _effectActorPool[prev.Key] = prevPool = new Stack<string>();
                    prevPool.Push(prev.Id);
                }

                string id;
                if (_effectActorPool.TryGetValue(key, out var pool) && pool.Count > 0)
                {
                    id = pool.Pop();
                }
                else
                {
                    id = $"fx_{++_effectActorSeq}";
                    _mount.Field.AddActor(id, -1, pos);
                    if (!_effectBanks.TryGetValue(key, out var built))
                    {
                        if (!bank.SheetPictures)
                        {
                            var words = bank.PaletteWords(0);
                            if (words.Length > 0 && clut.X >= 0 && clut.Y >= 0 && clut.X + words.Length <= PsxVram.Width && clut.Y < PsxVram.Height)
                                Vram.Write(clut.X, clut.Y, words.Length, 1, words);
                        }
                        var sheet = bank.SheetPictures
                            ? new SpriteSheet(Vram, task.SetOrigin)
                            : new SpriteSheet(Vram, task.SetOrigin, null, clut);
                        built = PortableCharacterBankBuilder.FromSpriteBank(bank, SpriteHost.Battle, sheet, 0, $"bfx_{_effectBanks.Count}", pixelSize: 0.032f);
                        _effectBanks[key] = built;
                    }
                    if (built.Bank.Frames.Count > 0)
                        _mount.Field.SetCharacter(id, built.Bank, built.Images);
                }
                entry = (id, key);
                _effectActors[task] = entry;
            }
            if (!_mount.Field.HasActor(entry.Id)) continue;
            _mount.Field.SetActorPosition(entry.Id, pos);
            _mount.Field.SetActorVisible(entry.Id, true);
            _mount.Field.SetCharacterVisibility(entry.Id, true);
            _mount.Field.SetActorAnimation(entry.Id, $"frame.{task.Frame}{((task.U32(0x3c) & 8) != 0 ? ".m" : "")}");
        }
    }

    private bool IsCombatantSpriteTask(BattleEffectTask task)
    {
        for (int s = 0; s < Playback.Sprites.Length; s++)
            if (ReferenceEquals(Playback.Sprites[s], task)) return true;
        return false;
    }
}
