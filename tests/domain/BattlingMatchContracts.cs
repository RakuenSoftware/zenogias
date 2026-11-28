// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>Replays the lockstep cases of tests/validate_battling_match.py: two real Gears from the installed Battling
/// content, the retail state after the round init, then every frame stage by stage (the fight update 80079df0 in its
/// 26 stages, the camera, the traversal) with the frame's pad samples. After every stage the whole modelled state of
/// the port (both records, volumes, projectiles, node words, matrices, hidden flags, motion counters and the match
/// globals) must equal retail's.</summary>
public static class BattlingMatchContracts
{
    internal sealed record Accessor(Func<BattlingMatch,long> Get, Action<BattlingMatch,long> Set);

    static readonly Dictionary<string,BattlingStage?> Stages=new()
    {
        ["projectiles_first"]=BattlingStage.ProjectilesFirst, ["projectiles_second"]=BattlingStage.ProjectilesSecond, ["reset"]=BattlingStage.Reset,
        ["hits_first"]=BattlingStage.HitsFirst, ["hits_second"]=BattlingStage.HitsSecond, ["input"]=BattlingStage.Input, ["opponents"]=BattlingStage.Opponents,
        ["pending"]=BattlingStage.Pending, ["round"]=BattlingStage.Round, ["timers_first"]=BattlingStage.TimersFirst, ["timers_second"]=BattlingStage.TimersSecond,
        ["commands_first"]=BattlingStage.CommandsFirst, ["commands_second"]=BattlingStage.CommandsSecond, ["velocity_first"]=BattlingStage.VelocityFirst,
        ["velocity_second"]=BattlingStage.VelocitySecond, ["ground_second"]=BattlingStage.GroundSecond, ["ground_first"]=BattlingStage.GroundFirst,
        ["push"]=BattlingStage.Push, ["model"]=BattlingStage.Model, ["animation_first"]=BattlingStage.AnimationFirst, ["animation_second"]=BattlingStage.AnimationSecond,
        ["replay"]=BattlingStage.Replay, ["body_first"]=BattlingStage.BodyFirst, ["body_second"]=BattlingStage.BodySecond, ["events_first"]=BattlingStage.EventsFirst,
        ["events_second"]=BattlingStage.EventsSecond, ["frame"]=null, ["camera"]=null, ["traverse"]=null,
    };

    static BattlingFighter Fighter(BattlingMatch match, int player)=>player==0?match.First:match.Second;

    static Accessor Vector3(Func<BattlingMatch,BattlingVector> get, Action<BattlingMatch,BattlingVector> set, int axis)=>new(m=>axis==0?get(m).X:axis==1?get(m).Y:get(m).Z,
        (m,v)=>{ var vector=get(m); if (axis==0) vector.X=(int)v; else if (axis==1) vector.Y=(int)v; else vector.Z=(int)v; set(m,vector); });

    internal static Dictionary<string,Accessor> Accessors(BattlingMatch sample)
    {
        var map=new Dictionary<string,Accessor>(StringComparer.Ordinal);
        foreach (var field in BattlingFighterContracts.Fields())
            for (int player=0;player<2;player++) { int p=player; map[$"p{p}.{field.Name}"]=new(m=>field.Get(Fighter(m,p)),(m,v)=>field.Set(Fighter(m,p),v)); }
        foreach (var global in BattlingFighterContracts.Globals()) map[global.Name]=new(m=>global.Get(m.State),(m,v)=>global.Set(m.State,v));
        string[] axes=["x","y","z"];
        for (int player=0;player<2;player++)
        {
            int p=player; string at=$"p{p}.";
            for (int axis=0;axis<3;axis++) map[at+"last_hit_"+axes[axis]]=Vector3(m=>Fighter(m,p).LastHit,(m,v)=>Fighter(m,p).LastHit=v,axis);
            map[at+"second_joint_y"]=new(m=>Fighter(m,p).SecondJointY,(m,v)=>Fighter(m,p).SecondJointY=(short)v);
            map[at+"first_joint_y"]=new(m=>Fighter(m,p).FirstJointY,(m,v)=>Fighter(m,p).FirstJointY=(short)v);
            map[at+"scale"]=new(m=>Fighter(m,p).Body.Pose.ScaleX,(m,v)=>{ var pose=Fighter(m,p).Body.Pose; pose.ScaleX=pose.ScaleY=pose.ScaleZ=(short)v; });
            map[at+"nearest_shot"]=new(m=>Fighter(m,p).NearestShot,(m,v)=>Fighter(m,p).NearestShot=(sbyte)v);
            map[at+"counter"]=new(m=>Fighter(m,p).StartedAnimation<BattlingGearData.Slots?Fighter(m,p).Body.Counter:0,
                (m,v)=>{ var f=Fighter(m,p); f.Body.Counter=(short)v; if (f.StartedAnimation<BattlingGearData.Slots) f.Body.Slot=f.StartedAnimation; });
            for (int index=0;index<BattlingFighter.VolumeCount;index++)
            {
                int i=index; string v=$"{at}vol{i}.";
                foreach (var (name,get,set) in new (string,Func<BattlingMeleeVolume,BattlingVector>,Func<BattlingMeleeVolume,BattlingVector,BattlingMeleeVolume>)[]
                    { ("start",x=>x.Start,(x,y)=>{x.Start=y;return x;}), ("previous_start",x=>x.PreviousStart,(x,y)=>{x.PreviousStart=y;return x;}),
                      ("end",x=>x.End,(x,y)=>{x.End=y;return x;}), ("previous_end",x=>x.PreviousEnd,(x,y)=>{x.PreviousEnd=y;return x;}) })
                    for (int axis=0;axis<3;axis++) map[v+name+"_"+axes[axis]]=Vector3(m=>get(Fighter(m,p).Volumes[i]),(m,y)=>Fighter(m,p).Volumes[i]=set(Fighter(m,p).Volumes[i],y),axis);
                map[v+"sound"]=new(m=>Fighter(m,p).Volumes[i].Sound,(m,x)=>Fighter(m,p).Volumes[i].Sound=(short)x);
                map[v+"bone"]=new(m=>Fighter(m,p).Volumes[i].Bone,(m,x)=>Fighter(m,p).Volumes[i].Bone=(byte)x);
                map[v+"shape"]=new(m=>Fighter(m,p).Volumes[i].Shape,(m,x)=>Fighter(m,p).Volumes[i].Shape=(byte)x);
                map[v+"state"]=new(m=>Fighter(m,p).Volumes[i].State,(m,x)=>Fighter(m,p).Volumes[i].State=(byte)x);
                map[v+"kind"]=new(m=>Fighter(m,p).Volumes[i].Kind,(m,x)=>Fighter(m,p).Volumes[i].Kind=(byte)x);
                map[v+"damage"]=new(m=>Fighter(m,p).Volumes[i].Damage,(m,x)=>Fighter(m,p).Volumes[i].Damage=(byte)x);
                map[v+"parity"]=new(m=>Fighter(m,p).Volumes[i].Parity,(m,x)=>Fighter(m,p).Volumes[i].Parity=(byte)x);
                map[v+"owner"]=new(m=>Fighter(m,p).Volumes[i].Owner,(m,x)=>Fighter(m,p).Volumes[i].Owner=(int)x);
                map[v+"combo_entry"]=new(m=>Fighter(m,p).Volumes[i].ComboEntry,(m,x)=>Fighter(m,p).Volumes[i].ComboEntry=(sbyte)x);
            }
            for (int index=0;index<BattlingFighter.ProjectileCount;index++)
            {
                int i=index; string s=$"{at}shot{i}.";
                for (int axis=0;axis<3;axis++)
                {
                    int a=axis;
                    map[s+"position_"+axes[a]]=Vector3(m=>Fighter(m,p).Projectiles[i].Position,(m,y)=>Fighter(m,p).Projectiles[i].Position=y,a);
                    map[s+"previous_"+axes[a]]=Vector3(m=>Fighter(m,p).Projectiles[i].Previous,(m,y)=>Fighter(m,p).Projectiles[i].Previous=y,a);
                    map[s+"velocity_"+axes[a]]=new(m=>Short(Fighter(m,p).Projectiles[i].Velocity,a),(m,y)=>Short(ref Fighter(m,p).Projectiles[i].Velocity,a,y));
                    map[s+"direction_"+axes[a]]=new(m=>Short(Fighter(m,p).Projectiles[i].Direction,a),(m,y)=>Short(ref Fighter(m,p).Projectiles[i].Direction,a,y));
                }
                map[s+"direction_pad"]=new(m=>Fighter(m,p).Projectiles[i].DirectionPad,(m,x)=>Fighter(m,p).Projectiles[i].DirectionPad=(short)x);
                map[s+"active"]=new(m=>Fighter(m,p).Projectiles[i].Active,(m,x)=>Fighter(m,p).Projectiles[i].Active=(byte)x);
                map[s+"speed"]=new(m=>Fighter(m,p).Projectiles[i].Speed,(m,x)=>Fighter(m,p).Projectiles[i].Speed=(byte)x);
                map[s+"behaviour"]=new(m=>Fighter(m,p).Projectiles[i].Behaviour,(m,x)=>Fighter(m,p).Projectiles[i].Behaviour=(byte)x);
                map[s+"mode"]=new(m=>Fighter(m,p).Projectiles[i].Mode,(m,x)=>Fighter(m,p).Projectiles[i].Mode=(byte)x);
                map[s+"distance"]=new(m=>Fighter(m,p).Projectiles[i].Distance,(m,x)=>Fighter(m,p).Projectiles[i].Distance=(int)x);
                map[s+"power"]=new(m=>Fighter(m,p).Projectiles[i].Power,(m,x)=>Fighter(m,p).Projectiles[i].Power=(short)x);
                map[s+"homing"]=new(m=>Fighter(m,p).Projectiles[i].Homing,(m,x)=>Fighter(m,p).Projectiles[i].Homing=(short)x);
                map[s+"life"]=new(m=>Fighter(m,p).Projectiles[i].Life,(m,x)=>Fighter(m,p).Projectiles[i].Life=(short)x);
            }
            for (int bone=0;bone<Fighter(sample,p).Body.Pose.Bones.Length;bone++)
            {
                int b=bone; string n=$"{at}bone{b}.";
                map[n+"rx"]=new(m=>Fighter(m,p).Body.Pose.Bones[b].RotationX,(m,x)=>Fighter(m,p).Body.Pose.Bones[b].RotationX=(short)x);
                map[n+"ry"]=new(m=>Fighter(m,p).Body.Pose.Bones[b].RotationY,(m,x)=>Fighter(m,p).Body.Pose.Bones[b].RotationY=(short)x);
                map[n+"rz"]=new(m=>Fighter(m,p).Body.Pose.Bones[b].RotationZ,(m,x)=>Fighter(m,p).Body.Pose.Bones[b].RotationZ=(short)x);
                map[n+"tx"]=new(m=>Fighter(m,p).Body.Pose.Bones[b].TranslationX,(m,x)=>Fighter(m,p).Body.Pose.Bones[b].TranslationX=(short)x);
                map[n+"ty"]=new(m=>Fighter(m,p).Body.Pose.Bones[b].TranslationY,(m,x)=>Fighter(m,p).Body.Pose.Bones[b].TranslationY=(short)x);
                map[n+"tz"]=new(m=>Fighter(m,p).Body.Pose.Bones[b].TranslationZ,(m,x)=>Fighter(m,p).Body.Pose.Bones[b].TranslationZ=(short)x);
                map[n+"hidden"]=new(m=>Fighter(m,p).Body.Gear.Modelled[b] && Fighter(m,p).Body.Hidden[b]?1:0,(m,x)=>Fighter(m,p).Body.Hidden[b]=x!=0);
                string[] cells=["m00","m01","m02","m10","m11","m12","m20","m21","m22"];
                for (int cell=0;cell<9;cell++) { int c=cell; map[n+cells[c]]=new(m=>Cell(ref Fighter(m,p).Body.Pose.World[b],c),(m,x)=>Cell(ref Fighter(m,p).Body.Pose.World[b],c)=(short)x); }
                map[n+"wx"]=new(m=>Fighter(m,p).Body.Pose.World[b].Tx,(m,x)=>Fighter(m,p).Body.Pose.World[b].Tx=(int)x);
                map[n+"wy"]=new(m=>Fighter(m,p).Body.Pose.World[b].Ty,(m,x)=>Fighter(m,p).Body.Pose.World[b].Ty=(int)x);
                map[n+"wz"]=new(m=>Fighter(m,p).Body.Pose.World[b].Tz,(m,x)=>Fighter(m,p).Body.Pose.World[b].Tz=(int)x);
            }
            map[$"readout_{p}_started"]=new(m=>m.State.Readouts[p].StartedName,(m,x)=>m.State.Readouts[p].StartedName=(byte)x);
            map[$"readout_{p}_start_clock"]=new(m=>m.State.Readouts[p].StartClock,(m,x)=>m.State.Readouts[p].StartClock=(int)x);
            map[$"readout_{p}_last_clock"]=new(m=>m.State.Readouts[p].LastClock,(m,x)=>m.State.Readouts[p].LastClock=(int)x);
        }
        map["frame_counter"]=new(m=>m.State.FrameCounter,(m,x)=>m.State.FrameCounter=(int)x);
        map["rest_trail"]=new(m=>m.State.RestTrail,(m,x)=>m.State.RestTrail=(byte)x);
        map["hit_x"]=new(m=>m.State.HitX,(m,x)=>m.State.HitX=(int)x);
        map["hit_z"]=new(m=>m.State.HitZ,(m,x)=>m.State.HitZ=(int)x);
        for (int axis=0;axis<3;axis++) map["hit_light_"+axes[axis]]=Vector3(m=>m.State.HitLight,(m,v)=>m.State.HitLight=v,axis);
        map["hit_light_level"]=new(m=>m.State.HitLightLevel,(m,x)=>m.State.HitLightLevel=(int)x);
        map["round_ticks"]=new(m=>m.RoundTicks,(m,x)=>m.RoundTicks=(int)x);
        map["decided"]=new(m=>m.Decided,(m,x)=>m.Decided=(int)x);
        map["decided_ticks"]=new(m=>m.DecidedTicks,(m,x)=>m.DecidedTicks=(int)x);
        map["outcome"]=new(m=>m.Outcome,(m,x)=>m.Outcome=(int)x);
        map["countdown"]=new(m=>m.Countdown,(m,x)=>m.Countdown=(int)x);
        map["draws"]=new(m=>m.Draws,(m,x)=>m.Draws=(int)x);
        map["match_clock"]=new(m=>m.MatchClock,(m,x)=>m.MatchClock=(int)x);
        map["round_number"]=new(m=>m.RoundNumber,(m,x)=>m.RoundNumber=(int)x);
        map["first_wins"]=new(m=>m.FirstWins,(m,x)=>m.FirstWins=(short)x);
        map["second_wins"]=new(m=>m.SecondWins,(m,x)=>m.SecondWins=(short)x);
        map["result"]=new(m=>m.Result,(m,x)=>m.Result=(byte)x);
        map["human_winner"]=new(m=>m.HumanWinner,(m,x)=>m.HumanWinner=(byte)x);
        map["program"]=new(m=>m.Program,(m,x)=>m.Program=(int)x);
        for (int axis=0;axis<3;axis++)
        {
            map["camera_eye_"+axes[axis]]=Vector3(m=>m.Camera.Eye,(m,v)=>m.Camera.Eye=v,axis);
            map["camera_reference_"+axes[axis]]=Vector3(m=>m.Camera.Reference,(m,v)=>m.Camera.Reference=v,axis);
        }
        map["camera_side_word"]=new(m=>m.Camera.Side,(m,x)=>m.Camera.Side=(int)x);
        // Computer flags, level, practice behaviour and the scripted bout's event state.
        map["first_computer"]=new(m=>m.FirstComputer,(m,x)=>m.FirstComputer=(byte)x);
        map["second_computer"]=new(m=>m.SecondComputer,(m,x)=>m.SecondComputer=(byte)x);
        map["level"]=new(m=>m.Level,(m,x)=>m.Level=(byte)x);
        map["practice_behaviour"]=new(m=>m.Computer.PracticeBehaviour,(m,x)=>m.Computer.PracticeBehaviour=(byte)x);
        map["shown_behaviour"]=new(m=>m.Computer.ShownBehaviour,(m,x)=>m.Computer.ShownBehaviour=(byte)x);
        map["event_running"]=new(m=>m.State.EventRunning,(m,x)=>m.State.EventRunning=(byte)x);
        map["event_phase"]=new(m=>m.State.EventPhase,(m,x)=>m.State.EventPhase=(int)x);
        for (int timer=0;timer<3;timer++) { int t=timer; map[$"event_timer_{t}"]=new(m=>m.State.EventTimers[t],(m,x)=>m.State.EventTimers[t]=(int)x); }
        map["script_pc"]=new(m=>m.State.ScriptPc,(m,x)=>m.State.ScriptPc=(uint)x);
        map["script_wait"]=new(m=>m.State.ScriptWait,(m,x)=>m.State.ScriptWait=(int)x);
        map["message"]=new(m=>m.State.Message,(m,x)=>m.State.Message=(int)x);
        map["message_shown"]=new(m=>m.State.MessageShown,(m,x)=>m.State.MessageShown=(int)x);
        map["event_animation_type"]=new(m=>m.State.AnimationTypes[BattlingMatchState.EventAnimation].Type,(m,x)=>m.State.AnimationTypes[BattlingMatchState.EventAnimation]=m.State.AnimationTypes[BattlingMatchState.EventAnimation] with { Type=(byte)x });
        map["event_animation_next"]=new(m=>m.State.AnimationTypes[BattlingMatchState.EventAnimation].Next,(m,x)=>m.State.AnimationTypes[BattlingMatchState.EventAnimation]=m.State.AnimationTypes[BattlingMatchState.EventAnimation] with { Next=(sbyte)x });
        for (int player=0;player<2;player++)
        {
            int p=player; string n=$"block{p}.";
            map[n+"timer"]=new(m=>m.Opponents[p].Timer,(m,x)=>m.Opponents[p].Timer=(short)x);
            map[n+"init_sixteen"]=new(m=>m.Opponents[p].InitSixteen,(m,x)=>m.Opponents[p].InitSixteen=(byte)x);
            map[n+"init_ten"]=new(m=>m.Opponents[p].InitTen,(m,x)=>m.Opponents[p].InitTen=(byte)x);
            map[n+"state"]=new(m=>m.Opponents[p].State,(m,x)=>m.Opponents[p].State=(byte)x);
            map[n+"count"]=new(m=>m.Opponents[p].Count,(m,x)=>m.Opponents[p].Count=(byte)x);
            map[n+"angle"]=new(m=>m.Opponents[p].Angle,(m,x)=>m.Opponents[p].Angle=(short)x);
            map[n+"magnitude"]=new(m=>m.Opponents[p].Magnitude,(m,x)=>m.Opponents[p].Magnitude=(short)x);
            map[n+"hold"]=new(m=>m.Opponents[p].Hold,(m,x)=>m.Opponents[p].Hold=(byte)x);
            map[n+"level"]=new(m=>m.Opponents[p].Level,(m,x)=>m.Opponents[p].Level=(byte)x);
            map[n+"weight_a"]=new(m=>m.Opponents[p].WeightA,(m,x)=>m.Opponents[p].WeightA=(int)x);
            map[n+"weight_b"]=new(m=>m.Opponents[p].WeightB,(m,x)=>m.Opponents[p].WeightB=(int)x);
            map[n+"weight_c"]=new(m=>m.Opponents[p].WeightC,(m,x)=>m.Opponents[p].WeightC=(int)x);
            map[n+"weight_d"]=new(m=>m.Opponents[p].WeightD,(m,x)=>m.Opponents[p].WeightD=(int)x);
            map[n+"phase"]=new(m=>m.Opponents[p].Phase,(m,x)=>m.Opponents[p].Phase=(int)x);
            map[n+"gauge_limit"]=new(m=>m.Opponents[p].GaugeLimit,(m,x)=>m.Opponents[p].GaugeLimit=(int)x);
            map[n+"far_distance"]=new(m=>m.Opponents[p].FarDistance,(m,x)=>m.Opponents[p].FarDistance=(int)x);
            map[n+"flags"]=new(m=>m.Opponents[p].Flags,(m,x)=>m.Opponents[p].Flags=(uint)x);
            map[n+"hit_snap"]=new(m=>m.Opponents[p].HitSnap,(m,x)=>m.Opponents[p].HitSnap=(short)x);
        }
        return map;
    }

    static long Short(BattlingDirection direction, int axis)=>axis==0?direction.X:axis==1?direction.Y:direction.Z;
    static void Short(ref BattlingDirection direction, int axis, long value) { if (axis==0) direction.X=(short)value; else if (axis==1) direction.Y=(short)value; else direction.Z=(short)value; }
    static ref short Cell(ref BattlingMatrix matrix, int cell)
    {
        switch (cell)
        {
            case 0: return ref matrix.M00; case 1: return ref matrix.M01; case 2: return ref matrix.M02;
            case 3: return ref matrix.M10; case 4: return ref matrix.M11; case 5: return ref matrix.M12;
            case 6: return ref matrix.M20; case 7: return ref matrix.M21; default: return ref matrix.M22;
        }
    }

    public static void Run(string file, string discRoot)
    {
        using var discs=Xeno.Disc.XenoDiscSet.Open(discRoot);
        var content=new BattlingContent(new BattlingProgram(discs.Disc(1)));
        using var fixture=JsonDocument.Parse(File.ReadAllBytes(file));
        var root=fixture.RootElement;
        if (root.GetProperty("schema").GetInt32()!=1) throw new Exception("Unsupported Battling match cases.");
        var cells=new uint[BattlingTerrain.CellCount]; int cellIndex=0;
        foreach (var word in root.GetProperty("terrain").EnumerateArray()) cells[cellIndex++]=word.GetUInt32();
        var terrain=new BattlingTerrain(cells);
        var staleSources=new Dictionary<string,int>(); int roundInits=0, staleOpen=0, staleUnused=0, staleUsed=0, staleChecked=0, bouts=0, frames=0, stages=0, compared=0, hits=0, shots=0, volumes=0, decided=0;
        var stageCounts=new Dictionary<string,int>();
        foreach (var bout in root.GetProperty("bouts").EnumerateArray())
        {
            var gears=bout.GetProperty("gears");
            var match=new BattlingMatch(content,terrain,gears[0].GetInt32(),gears[1].GetInt32(),0);
            var names=bout.GetProperty("names"); var accessors=new Accessor[names.GetArrayLength()]; var all=Accessors(match);
            for (int index=0;index<accessors.Length;index++)
                if (!all.TryGetValue(names[index].GetString()!,out accessors[index]!)) throw new Exception("The match contract does not model "+names[index].GetString()+".");
            var expected=new long[accessors.Length]; int at=0;
            if (bout.TryGetProperty("pre",out var pre))
            {
                // The round init 80079b44 and the start positions (80085b10) from the state before them. The record
                // fields the setup 80084c88 left are loaded; the computer opponent's blocks are reset by the round reset.
                foreach (var value in pre.EnumerateArray()) expected[at++]=value.GetInt64();
                match.Rounds=2; match.Level=0;
                for (int index=0;index<accessors.Length;index++) accessors[index].Set(match,expected[index]);
                match.StartRound();
                // The round init's own result ("round_init" when the oracle then wrote start HP, else "initial").
                at=0; foreach (var value in (bout.TryGetProperty("round_init",out var roundInit)?roundInit:bout.GetProperty("initial")).EnumerateArray()) expected[at++]=value.GetInt64();
                Check(match,accessors,names,expected,bouts,-1,"round init");
                roundInits++; at=0;
            }
            foreach (var value in bout.GetProperty("initial").EnumerateArray()) expected[at++]=value.GetInt64();
            // The round init's own result: load it (the matrices first, so that nothing derived overwrites them).
            for (int index=0;index<accessors.Length;index++) accessors[index].Set(match,expected[index]);
            match.Camera.Mirrored=match.State.CameraSide!=0; match.Camera.Divisor=match.State.CameraDivisor;
            for (int player=0;player<2;player++) { var f=Fighter(match,player); if (f.StartedAnimation<BattlingGearData.Slots) f.Body.Slot=f.StartedAnimation; }
            Check(match,accessors,names,expected,bouts,-1,"initial");
            match.State.RecordFrame=int.MinValue;
            var samples=new BattlingPadSample[2];
            int frameIndex=0;
            foreach (var frame in bout.GetProperty("frames").EnumerateArray())
            {
                int sample=0;
                foreach (var pad in frame.GetProperty("samples").EnumerateArray())
                    samples[sample++]=new BattlingPadSample { First=new BattlingPad { Held=(ushort)pad[0].GetInt32(),Pressed=(ushort)pad[1].GetInt32() },Second=new BattlingPad { Held=(ushort)pad[2].GetInt32(),Pressed=(ushort)pad[3].GetInt32() } };
                foreach (var stage in frame.GetProperty("stages").EnumerateArray())
                {
                    string name=stage[0].GetString()!;
                    foreach (var change in stage[1].EnumerateArray()) expected[change[0].GetInt32()]=change[1].GetInt64();
                    if (!Stages.TryGetValue(name,out var kind)) throw new Exception("Unknown match stage "+name+".");
                    if (kind is { } run) match.Run(run,samples.AsSpan(0,sample));
                    else if (name=="frame") match.State.FrameCounter++;
                    else if (name=="camera")
                    {
                        if (frame.TryGetProperty("camera_stale",out var stale))
                        {
                            if (stale.GetArrayLength()!=1) throw new Exception("The camera calls its wall routine once.");
                            int word=stale[0].GetInt32();
                            // Once a hit record ran, the stale word is the walker's frame that 800740e4 saved (State.RecordFrame).
                            // The word only matters when the eye's step leaves the 0x3a00 circle. Run the camera with the
                            // port's word on a copy and require the same result; count the frames where the word was used.
                            var camera=match.Camera; var saved=(camera.Eye,camera.Reference,camera.Side,camera.Mirrored,camera.Divisor,camera.Bearing,camera.DistanceXZ);
                            byte divisor=match.State.CameraDivisor, side=match.State.CameraSide; int bearing=match.State.Bearing, distance=match.State.DistanceXZ;
                            match.UseRecordFrame=true; match.UpdateCamera(); var port=(camera.Eye,camera.Side);
                            (camera.Eye,camera.Reference,camera.Side,camera.Mirrored,camera.Divisor,camera.Bearing,camera.DistanceXZ)=saved;
                            match.State.CameraDivisor=divisor; match.State.CameraSide=side; match.State.Bearing=bearing; match.State.DistanceXZ=distance;
                            match.UseRecordFrame=false; match.CameraStaleY=word+1; match.UpdateCamera(); bool used=camera.Eye.X!=port.Eye.X || camera.Eye.Y!=port.Eye.Y || camera.Eye.Z!=port.Eye.Z;
                            (camera.Eye,camera.Reference,camera.Side,camera.Mirrored,camera.Divisor,camera.Bearing,camera.DistanceXZ)=saved;
                            match.State.CameraDivisor=divisor; match.State.CameraSide=side; match.State.Bearing=bearing; match.State.DistanceXZ=distance;
                            if (word==match.State.StaleWord) staleChecked++;
                            else if (match.Countdown==0x59) staleOpen++;
                            else
                            {
                                match.UseRecordFrame=false; match.CameraStaleY=word; match.UpdateCamera(); var retail=camera.Eye;
                                (camera.Eye,camera.Reference,camera.Side,camera.Mirrored,camera.Divisor,camera.Bearing,camera.DistanceXZ)=saved;
                                match.State.CameraDivisor=divisor; match.State.CameraSide=side; match.State.Bearing=bearing; match.State.DistanceXZ=distance;
                                if (retail.X!=port.Eye.X || retail.Y!=port.Eye.Y || retail.Z!=port.Eye.Z) throw new Exception($"Camera stale word {word}, port {match.State.StaleWord}, and the eye differs (bout {bouts} frame {frameIndex}; grounds {match.State.PreviousGroundPlaneY}/{match.State.GroundPlaneY} shot {match.State.ShotPlaneY} record {match.State.RecordFrame}).");
                                staleUnused++;
                            }
                            if (used) staleUsed++;
                            match.UseRecordFrame=false; match.CameraStaleY=word; match.UpdateCamera();
                        }
                    }
                    else match.Traverse();
                    match.State.ClearEvents();
                    Check(match,accessors,names,expected,bouts,frameIndex,name);
                    stages++; compared+=accessors.Length; stageCounts[name]=stageCounts.GetValueOrDefault(name)+1;
                }
                for (int player=0;player<2;player++)
                {
                    var f=Fighter(match,player);
                    if (f.PendingReaction!=0) hits++;
                    foreach (ref var shot in f.Projectiles.AsSpan()) if (shot.Active!=0) shots++;
                    foreach (ref var volume in f.Volumes.AsSpan()) if (volume.State!=0) volumes++;
                }
                frameIndex++; frames++;
            }
            if (match.Decided!=0) decided++;
            bouts++;
        }
        Console.WriteLine($"XENO_TYPED_BATTLING_MATCH_PASS bouts={bouts} round_inits={roundInits} frames={frames} stages={stages} values_compared={compared} hit_ticks={hits} live_shot_ticks={shots} live_volume_ticks={volumes} decided={decided} camera_stale_words_equal={staleChecked} differing_but_unused={staleUnused} round_first_frames_open={staleOpen} frames_where_the_word_mattered={staleUsed}");
    }

    internal static void Check(BattlingMatch match, Accessor[] accessors, JsonElement names, long[] expected, int bout, int frame, string stage)
    {
        List<string>? wrong=null;
        for (int index=0;index<accessors.Length;index++)
        {
            long actual=accessors[index].Get(match);
            if (actual==expected[index]) continue;
            (wrong??=new()).Add($"{names[index].GetString()} port {actual} retail {expected[index]}");
            if (wrong.Count>=24) break;
        }
        if (wrong!=null) throw new Exception($"Battling match bout {bout} frame {frame} stage {stage}: "+string.Join("; ",wrong));
    }
}
