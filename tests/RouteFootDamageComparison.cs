// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Tests;

/// <summary>Conservative single-target comparisons of completed visible damage; never predicts damage or increases Ether use.</summary>
public sealed class RouteFootDamageComparison
{
    private struct Samples
    {
        public int Count, Previous, Latest;
        public void Add(int amount) { Previous = Latest; Latest = amount; Count = Math.Min(2, Count + 1); }
        public readonly int Minimum => Math.Min(Previous, Latest);
        public readonly int Maximum => Math.Max(Previous, Latest);
    }
    private struct PhysicalResult { public Samples Values; public int Record; }
    private struct EtherResult { public Samples Values; public long LastTrial; }
    private readonly record struct PhysicalPlan(int Learned,int Ap,ushort Inputs,byte Length)
    {
        public static PhysicalPlan From(int learned,int ap,ReadOnlySpan<int> inputs)
        {
            if (inputs.Length > 7) throw new ArgumentOutOfRangeException(nameof(inputs));
            ushort packed = 0;
            for (int i = 0; i < inputs.Length; i++)
            {
                if (inputs[i] is <1 or >3) throw new ArgumentOutOfRangeException(nameof(inputs));
                packed |= (ushort)(inputs[i] << (i * 2));
            }
            return new(learned,ap,packed,(byte)inputs.Length);
        }
    }
    private readonly CharacterState?[] _actors = new CharacterState?[3];
    private readonly PhysicalPlan[] _plans = new PhysicalPlan[3];
    private readonly int[] _versions = new int[3];
    private readonly PhysicalResult[,] _physical = new PhysicalResult[3,11];
    private readonly EtherResult[,,] _ether = new EtherResult[3,11,16];

    public int Prepare(int slot,CharacterState actor,int learned,int ap,ReadOnlySpan<int> inputs)
    {
        var plan = PhysicalPlan.From(learned,ap,inputs);
        bool replaced = !ReferenceEquals(_actors[slot],actor);
        if (replaced || _plans[slot] != plan)
        {
            for (int target = 0; target < 11; target++)
            {
                _physical[slot,target] = default;
                if (replaced) for (int ability = 0; ability < 16; ability++) _ether[slot,target,ability] = default;
            }
            _actors[slot] = actor; _plans[slot] = plan; _versions[slot]++;
        }
        return _versions[slot];
    }
    public int Version(int actor,CharacterState identity) => ReferenceEquals(_actors[actor],identity) ? _versions[actor] : 0;
    public void Physical(int actor,int target,int version,int amount,int record = 0)
    {
        if (version == 0 || version != _versions[actor] || !Target(target) || amount < 0) return;
        ref var result = ref _physical[actor,target];
        if (result.Values.Count > 0 && result.Record != record) result = default;
        result.Record = record; result.Values.Add(amount);
    }
    public void Trial(int actor,int target,int ability,long opportunity)
    {
        if (_versions[actor] != 0 && Target(target)) _ether[actor,target,ability].LastTrial = opportunity;
    }
    public void Cast(int actor,int target,int ability,int version,int amount)
    {
        if (version != 0 && version == _versions[actor] && Target(target) && amount >= 0) _ether[actor,target,ability].Values.Add(amount);
    }
    public bool Allow(int actor,int target,int ability,long opportunity)
    {
        if (!Target(target)) return true;
        ref readonly var physical = ref _physical[actor,target]; ref readonly var ether = ref _ether[actor,target,ability];
        if (physical.Values.Count < 2 || ether.Values.Count < 2) return true;
        int p = physical.Values.Minimum, e = ether.Values.Maximum;
        // Both physical lower bounds must beat even the better cast by at least 2x. No permanent low-damage blacklist.
        if (p <= e || (long)p < 2L * e) return true;
        return opportunity - ether.LastTrial >= 4;
    }
    private static bool Target(int target) => target is >=3 and <11;
}
