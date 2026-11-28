// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class FootApAdmissionContracts
{
    public static void Run()
    {
        int checks=0;void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
        var world=new XenoWorld();
        var first=new CharacterState(3){Available=true,Hp=100,MaxHp=100,ApStock=28};
        var mounted=new CharacterState(0){Available=true,Hp=100,MaxHp=100,ApStock=17,Mounted=true};mounted.Gear.Hp=mounted.Gear.MaxHp=1000;
        var absent=new CharacterState(1){Available=true,Hp=100,MaxHp=100,ApStock=19};
        foreach(var member in new[]{first,mounted,absent})world.Roster.AddInactive(member);
        world.Roster.SetActive([3,0]);
        var one=world.BeginBattle();
        Check(ReferenceEquals(one[0].Character,first) && ReferenceEquals(one[1].Character,mounted),"AP admission replaced the canonical party records.");
        Check(first.ApStock==0 && mounted.ApStock==0,"A fresh foot or mounted admission carried an old battle's AP.");
        Check(absent.ApStock==19 && !absent.InEncounter,"AP admission touched a nonparticipant.");
        first.ApStock=11;mounted.ApStock=7;one[0].BindParty(3);
        Check(first.ApStock==11 && mounted.ApStock==7,"Rebinding the same current participant erased earned AP.");
        world.EndBattle();
        Check(first.ApStock==11 && mounted.ApStock==7,"Retirement changed the completed battle's AP before the next admission.");
        var two=world.BeginBattle();
        Check(ReferenceEquals(two[0].Character,first) && first.ApStock==0 && mounted.ApStock==0,"The next encounter did not empty the same canonical fighters' banks.");
        Check(absent.ApStock==19,"The next encounter changed an absent fighter's bank.");world.EndBattle();

        // Final escort selection admits the leader and two encounter-local guests once, after packing is bypassed.
        first.ApStock=23;mounted.ApStock=13;
        var escort=world.BeginBattle(fieldParty:false);
        Check(first.ApStock==23 && mounted.ApStock==13 && !first.InEncounter,"An empty escort preselection admitted or reset the packed party.");
        var guest1=new CharacterState(10){Hp=1,MaxHp=1,ApStock=8};var guest2=new CharacterState(10){Hp=1,MaxHp=1,ApStock=9};
        escort.FieldEscort(world,guest1,guest2);
        Check(first.ApStock==0 && guest1.ApStock==0 && guest2.ApStock==0,"Final escort admission did not empty its three actual banks.");
        Check(mounted.ApStock==13 && !mounted.InEncounter,"Escort admission changed its unfielded packed member.");
        first.ApStock=4;world.EndBattle();Check(first.ApStock==4 && mounted.ApStock==13,"Escort retirement changed earned or unfielded AP.");
        Console.WriteLine($"FOOT_AP_ADMISSION checks={checks} PASS fresh_party_banks=0 mounted=true identity_preserved=true reentry=0 escort_once=true nonparticipants_unchanged=true");
    }
}
