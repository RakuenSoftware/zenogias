// SPDX-License-Identifier: AGPL-3.0-only
using System;
namespace Xeno.Tests.Domain;
internal static class FootDamageComparisonContracts
{
    public static void Run()
    {
        int checks=0;void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
        var actor=new CharacterState(0);var comparison=new RouteFootDamageComparison();
        int version=comparison.Prepare(0,actor,0xe000,5,[1,1,3]);
        Check(comparison.Allow(0,3,0,2),"Untried offense suppressed");
        comparison.Physical(0,3,version,95);comparison.Trial(0,3,0,2);comparison.Cast(0,3,0,version,1);
        Check(comparison.Allow(0,3,0,4),"One sample suppressed a trial");
        comparison.Physical(0,3,version,90);comparison.Trial(0,3,0,4);comparison.Cast(0,3,0,version,1);
        Check(!comparison.Allow(0,3,0,6)&&comparison.Allow(0,3,0,8),"Dominance/retrial cadence");
        Check(comparison.Allow(0,3,0,8),"Intent consumed retrial without commitment");
        comparison.Trial(0,3,0,8);Check(!comparison.Allow(0,3,0,10)&&comparison.Allow(0,3,0,12),"Committed trial did not renew cooldown");
        comparison.Physical(0,3,version,999,record:5);Check(comparison.Allow(0,3,0,10),"Different committed physical record retained evidence");
        comparison.Physical(0,3,version,999,record:5);Check(!comparison.Allow(0,3,0,10),"Two matching new records did not restore evidence");
        Check(comparison.Allow(0,4,0,8)&&comparison.Allow(0,3,1,8)&&comparison.Allow(1,3,0,8),"Target/ability/actor evidence leaked");
        int changed=comparison.Prepare(0,actor,0xf000,5,[1,1,3]);comparison.Physical(0,3,version,1000);comparison.Physical(0,3,version,1000);
        Check(changed!=version&&comparison.Allow(0,3,0,10),"Learned change retained stale physical evidence");
        comparison.Physical(0,3,changed,90);comparison.Physical(0,3,changed,95);Check(!comparison.Allow(0,3,0,10),"New matching physical samples did not recover preference");
        version=comparison.Prepare(0,actor,0xf000,6,[1,1,3]);Check(comparison.Allow(0,3,0,10),"AP change retained physical evidence");
        comparison.Physical(0,3,version,90);comparison.Physical(0,3,version,95);
        comparison.Prepare(0,actor,0xf000,6,[2,1,3]);Check(comparison.Allow(0,3,0,10),"Plan change retained physical evidence");
        version=comparison.Prepare(0,new CharacterState(0),0xf000,6,[2,1,3]);comparison.Physical(0,3,version,95);comparison.Physical(0,3,version,95);
        Check(comparison.Allow(0,3,0,10),"Replacement actor borrowed prior Ether evidence");
        var boundary=new RouteFootDamageComparison();version=boundary.Prepare(0,actor,0,5,[2,3]);
        boundary.Physical(0,3,version,20);boundary.Physical(0,3,version,20);boundary.Trial(0,3,0,4);boundary.Cast(0,3,0,version,10);boundary.Cast(0,3,0,version,10);
        Check(!boundary.Allow(0,3,0,6),"Exact2x boundary failed");boundary.Physical(0,3,version,19);Check(boundary.Allow(0,3,0,6),"Sub2x gap suppressed offense");
        boundary.Cast(0,3,0,version,100);Check(boundary.Allow(0,3,0,6),"Stronger retrial did not remove preference");
        Check(boundary.Allow(0,-1,0,6),"Unknown target was suppressed");
        var optimistic=new RouteFootDamageComparison();version=optimistic.Prepare(0,actor,0,5,[2,3]);
        optimistic.Physical(0,3,version,100);optimistic.Physical(0,3,version,100);optimistic.Trial(0,3,0,4);
        optimistic.Cast(0,3,0,version,1);optimistic.Cast(0,3,0,version,100);Check(optimistic.Allow(0,3,0,6),"Better recent Ether sample was ignored");
        var typed=new RouteFootDamageComparison();int signature=typed.Prepare(0,actor,0,7,[1,1,1,1,1,1,1]);
        Check(signature==typed.Prepare(0,actor,0,7,[1,1,1,1,1,1,1]),"Stable seven-input signature changed");
        signature=typed.Prepare(0,actor,0,5,[1,1,3]);Check(signature!=typed.Prepare(0,actor,0,5,[1,3,1]),"Equal-cost reordered plan collided");
        bool rejected=false;try{typed.Prepare(0,actor,0,7,[1,1,1,1,1,1,1,1]);}catch(ArgumentOutOfRangeException){rejected=true;}
        Check(rejected,"More than seven native input costs accepted");
        Console.WriteLine($"XENO_FOOT_DAMAGE_COMPARISON checks={checks} failed=0");
    }
}
