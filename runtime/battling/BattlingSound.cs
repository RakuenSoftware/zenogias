using System;

namespace Xeno.Battling;

/// <summary>The kernel sound driver calls the Battling program makes (the one sound service implements them).</summary>
public interface IBattlingSoundOutput
{
    /// <summary>80039f9c(sound, channel, volume, pan).</summary>
    void PlayOnChannel(int sound, int driverChannel, int volume, int pan);
    /// <summary>8003a55c(channel, pan).</summary>
    void PanChannel(int driverChannel, int pan);
    /// <summary>8003a344(channel, volume).</summary>
    void SetChannelVolume(int driverChannel, int volume);
    /// <summary>8003a20c(channel).</summary>
    void StopChannel(int driverChannel);
    /// <summary>80039ff8().</summary>
    void StopAllSounds();
    /// <summary>8003a5d0(sound): the mask of the driver channels playing the sound.</summary>
    int SoundChannels(int sound);
}

/// <summary>
/// The Battling program's sound manager (8008e620..8008ee18): four slots at 80096ea0 (0x24 bytes each: +0 kind, +1 active,
/// +2 driver channel, +3 tag, +4 age, +8 sound, +0xc channel mask, +0x10 point, +0x20 anchor) over driver channels 0, 2, 4
/// and 6. A sound of kind 0 plays at once at full volume, centred; kinds 1 (a point copied when requested) and 2 (a point
/// read again every update) start at the next update (8008e8b0) with the volume of their depth and the pan of their screen
/// x, and follow them after. Every sound is the program's set (seds, identifier 6: data file 2, registered at 80085448).
/// </summary>
public sealed class BattlingSound
{
    public const int SetIdentifier=6;
    public const int Slots=4;

    public struct Slot
    {
        public byte Kind, Active, Channel, Tag;
        public ushort Age;
        public int Sound, Mask;
        public BattlingVector Point;
        /// <summary>+0x20: the live point a kind-2 sound follows (null: the copy at +0x10).</summary>
        public Func<BattlingVector>? Anchor;
    }

    public readonly Slot[] Table=new Slot[Slots];
    readonly IBattlingSoundOutput _output;
    readonly BattlingProgram _program;

    public BattlingSound(BattlingProgram program, IBattlingSoundOutput output)
    {
        _program=program??throw new ArgumentNullException(nameof(program));
        _output=output??throw new ArgumentNullException(nameof(output));
    }

    /// <summary>8008e620 (program start 80088e74, round reset 80079c08): every sound stops; slot i takes driver channel 2i and
    /// the mask 0x300 &lt;&lt; 2i, inactive and age 0.</summary>
    public void Reset()
    {
        _output.StopAllSounds();
        int mask=0x300;
        for (int i=0;i<Slots;i++) { Table[i].Mask=mask; mask<<=2; Table[i].Active=0; Table[i].Age=0; Table[i].Channel=(byte)(2*i); }
    }

    /// <summary>8008e67c: every slot's age + 1, held at 0xffff.</summary>
    void Age() { for (int i=0;i<Slots;i++) if (Table[i].Age!=0xffff) Table[i].Age++; }

    /// <summary>8008e78c(sound, kind, anchor, tag): the slot is the first that is free or (for a kind-0 sound) holds a kind-0
    /// sound; otherwise the oldest positional one (first of equal ages; slot 3 when none is older than 0). Kind 0 plays
    /// at once at 0x7f, centred.</summary>
    public void Request(int sound, int kind, BattlingVector? point, Func<BattlingVector>? anchor, int tag)
    {
        int chosen=Slots-1, oldest=0;
        for (int i=0;i<Slots;i++)
        {
            ref var s=ref Table[i];
            if (s.Active==0 || kind==0 && s.Kind==0) { chosen=i; break; }
            if (oldest<s.Age) { oldest=s.Age; chosen=i; }
        }
        Age();
        ref var slot=ref Table[chosen];
        slot.Kind=(byte)kind; slot.Sound=sound; slot.Active=1; slot.Tag=(byte)tag; slot.Anchor=anchor;
        if (point is { } p) slot.Point=p; else if (anchor!=null) slot.Point=anchor();
        slot.Age=0;
        if (kind==0) _output.PlayOnChannel(sound,slot.Channel,0x7f,0x40);
    }

    /// <summary>8008eb4c(n): sound n of the set (none for 0), kind 0, tagged with the low byte of the vertical-blank count
    /// 80059488.</summary>
    public void Effect(int number, int vsync)
    {
        if (number!=0) Request(SetIdentifier<<16|number,0,null,null,vsync&0xff);
    }

    /// <summary>The fighter's tag bit: record +0xd0 bit 0x8000000 (player 2) as bit 7 (8008eba0).</summary>
    static int Owner(BattlingFighter fighter)=>(int)((uint)fighter.Flags>>20&0x80);

    /// <summary>8008eb88(fighter, n, anchor, kind): sound n positioned at the anchor.</summary>
    public void Cue(BattlingFighter fighter, int number, int kind, BattlingVector? point, Func<BattlingVector>? anchor)
    {
        if (number!=0) Request(SetIdentifier<<16|number,kind,point,anchor,number&0x7f|Owner(fighter));
    }

    /// <summary>8008e6f8: the Gear's sound table (fighter +0x1664) by Gear id: 9 at 80091fa0, 0x1b 80091f80, 0x1d 80091f60,
    /// 0x24 80091f70, any other 80091f90; one byte per Gear event, an index into the sound pairs 80091ee0 (0xff none).</summary>
    uint Table16(BattlingFighter fighter)=>fighter.Gear.Id switch { 9=>0x80091fa0, 0x1b=>0x80091f80, 0x1d=>0x80091f60, 0x24=>0x80091f70, _=>0x80091f90 };

    (int First, int Second)? Pair(BattlingFighter fighter, int gearEvent)
    {
        int index=_program.Bytes(Table16(fighter)+(uint)gearEvent,1)[0];
        if (index==0xff) return null;
        var pair=_program.Bytes(0x80091ee0+(uint)index*2,2);
        return (pair[0],pair[1]);
    }

    /// <summary>8008ebd0(fighter, event, anchor, kind): the event's two sounds of the Gear's table (each 0 none). Event 0's
    /// random choice (8008ec00) is the caller's.</summary>
    public void GearSound(BattlingFighter fighter, int gearEvent, int kind, BattlingVector? point, Func<BattlingVector>? anchor)
    {
        if (gearEvent==0) throw new InvalidOperationException("Gear sound event 0 draws its event from the generator (8008ec00); the simulation must make that draw.");
        if (Pair(fighter,gearEvent) is not { } pair) return;
        foreach (int sound in (ReadOnlySpan<int>)[pair.First,pair.Second])
            if (sound!=0) Request(SetIdentifier<<16|sound,kind,point,anchor,sound&0x7f|Owner(fighter));
    }

    /// <summary>8008ed6c(fighter, event): stops the slots tagged with the event's sounds (8008ecec).</summary>
    public void StopGearSound(BattlingFighter fighter, int gearEvent)
    {
        if (Pair(fighter,gearEvent) is not { } pair) return;
        foreach (int sound in (ReadOnlySpan<int>)[pair.First,pair.Second])
            if (sound!=0) StopTag(sound&0x7f|Owner(fighter));
    }

    /// <summary>8008ecec(tag): every active slot with the tag stops its channel and is freed.</summary>
    public void StopTag(int tag)
    {
        for (int i=0;i<Slots;i++)
            if (Table[i].Active!=0 && Table[i].Tag==(byte)tag) { _output.StopChannel(Table[i].Channel); Table[i].Active=0; }
    }

    /// <summary>8008eadc (the frame end, 80089020): a slot whose sound no longer plays on its channels is freed; ages + 1.</summary>
    public void Refresh()
    {
        for (int i=0;i<Slots;i++) if ((_output.SoundChannels(Table[i].Sound)&Table[i].Mask)==0) Table[i].Active=0;
        Age();
    }

    /// <summary>
    /// 8008e8b0 (the fight draw 80084394): every active positional slot's point (s16 words) minus the listener 80096fa8 (the
    /// camera's reference point, 80089a98) goes through RTPS with the view of <see cref="BattlingListener"/>: volume
    /// (0x3000 - SZ3) * 127 / 6144 held to 0x28..0x7f, pan SX2 (held to 0..0x140) * 127 / 320. A slot of age 0 starts
    /// playing with them; older ones have their channel's pan and volume set. Then every age + 1.
    /// </summary>
    public void Update(in BattlingListener listener)
    {
        for (int i=0;i<Slots;i++)
        {
            ref var s=ref Table[i];
            if (s.Active==0 || s.Kind==0) continue;
            var point=s.Kind==1 || s.Anchor==null?s.Point:s.Anchor();
            var screen=listener.Project(point);
            int x=Math.Clamp(screen.X,0,0x140);
            int volume=Math.Clamp((0x3000-screen.Z)*127/6144,0x28,0x7f), pan=x*127/320;
            if (s.Age!=0) { _output.PanChannel(s.Channel,pan); _output.SetChannelVolume(s.Channel,volume); }
            else _output.PlayOnChannel(s.Sound,s.Channel,volume,pan);
        }
        Age();
    }
}

/// <summary>
/// The fight view as the sound update projects with it: 80089a98(scene, eye, reference) builds the look-at 800898bc of
/// the eye relative to the reference (up (0, 0x1000, 0)): z = VectorNormal(-d), x = VectorNormal(up x z), y =
/// VectorNormal(z x x) (d = eye - reference in s16 words, OuterProduct12 8004a480), translation -(R . d) (80049cec), the
/// rotation then multiplied by the screen aspect 80096fe0 (MulMatrix2 80049bdc); the reference is the listener point
/// 80096fa8. The aspect (80089210 with the program's screen 0x140 x 0xda) is diag(0x1000 * 0xda / 0x140, 0xda * 0x1000 /
/// 0xf0 * 0xda / 0x140, 0x1000); the projection distance is 0xc0 and the offset (0xa0, 0x6d) (80089534).
/// </summary>
public readonly struct BattlingListener
{
    public readonly Xeno.Field.GteMatrix View;
    public readonly BattlingVector Reference;
    public const int Distance=0xc0, OffsetX=0x140/2, OffsetY=0xda/2;

    public BattlingListener(in BattlingVector eye, in BattlingVector reference)
    {
        Reference=reference;
        var d=new BattlingVector((short)(eye.X-reference.X),(short)(eye.Y-reference.Y),(short)(eye.Z-reference.Z));
        var z=Normal(new BattlingVector(-d.X,-d.Y,-d.Z));
        var x=Normal(BattlingMath.OuterProduct12(new BattlingVector(0,0x1000,0),z));
        var y=Normal(BattlingMath.OuterProduct12(z,x));
        var rotation=new BattlingMatrix { M00=(short)x.X,M01=(short)x.Y,M02=(short)x.Z,M10=(short)y.X,M11=(short)y.Y,M12=(short)y.Z,M20=(short)z.X,M21=(short)z.Y,M22=(short)z.Z };
        var t=BattlingMath.ApplyShort(rotation,d.X,d.Y,d.Z,false);
        int aspectX=(0x140<<12)/0x140*0xda/0x140, aspectY=(0xda<<12)/0xf0*0xda/0x140;
        var aspect=new BattlingMatrix { M00=(short)aspectX,M11=(short)aspectY,M22=0x1000 };
        var view=default(BattlingMatrix);
        BattlingMath.MulMatrix0(aspect,rotation,ref view);
        View=new(view.M00,view.M01,view.M02,view.M10,view.M11,view.M12,view.M20,view.M21,view.M22,-t.X,-t.Y,-t.Z);
    }

    BattlingListener(Xeno.Field.GteMatrix view, BattlingVector reference) { View=view; Reference=reference; }

    static BattlingMatrix ToMatrix(in Xeno.Field.GteMatrix m)=>new() { M00=m.M11,M01=m.M12,M02=m.M13,M10=m.M21,M11=m.M22,M12=m.M23,M20=m.M31,M21=m.M32,M22=m.M33,Tx=m.TX,Ty=m.TY,Tz=m.TZ };
    static Xeno.Field.GteMatrix ToGte(in BattlingMatrix m)=>new(m.M00,m.M01,m.M02,m.M10,m.M11,m.M12,m.M20,m.M21,m.M22,m.Tx,m.Ty,m.Tz);

    /// <summary>
    /// The GTE state the sound update 8008e8b0 projects with: the draw (800840cc) calls it right after the traversal
    /// 8008a7e0 of player 2's model (8008434c), which loads each drawn node's screen matrix (node +0xc: the scene's view
    /// composed with the root's rotation, scale and position less the render origin, then each bone's local matrix,
    /// 8004931c) into the GTE before drawing it (8008aa30..8008aa6c). The last node drawn in the depth-first order (children
    /// in the order they were linked, 80089c88) whose part is modelled and not hidden leaves its matrix.
    /// </summary>
    public static BattlingListener AfterTraversal(in BattlingVector eye, in BattlingVector reference, BattlingFighter fighter)
    {
        var view=new BattlingListener(eye,reference);
        var body=fighter.Body; var pose=body.Pose; var bones=pose.Bones; var gear=body.Gear;
        var root=pose.Root;
        root.Tx=(short)(fighter.Position.X-reference.X); root.Ty=(short)(fighter.Position.Y-reference.Y); root.Tz=(short)(fighter.Position.Z-reference.Z);
        BattlingMath.Compose(ToMatrix(view.View),in root,out var rootScreen);
        var screen=new BattlingMatrix[bones.Length];
        BattlingMatrix? last=null;
        void Visit(int parent, in BattlingMatrix parentScreen)
        {
            for (int index=0;index<bones.Length;index++)
            {
                if (bones[index].Parent!=parent) continue;
                ref readonly var bone=ref bones[index];
                BattlingMatrix local=default;
                BattlingMath.RotMatrix(bone.RotationX,bone.RotationY,bone.RotationZ,ref local);
                local.Tx=bone.TranslationX; local.Ty=bone.TranslationY; local.Tz=bone.TranslationZ;
                BattlingMath.Compose(in parentScreen,in local,out screen[index]);
                if (gear.Modelled[index] && !body.Hidden[index]) last=screen[index];
                Visit(index,screen[index]);
            }
        }
        Visit(-1,rootScreen);
        return last is { } m?new BattlingListener(ToGte(m),reference):view;
    }

    /// <summary>VectorNormal 80048d7c: VectorNormalS's arithmetic (s16 inputs) into long components.</summary>
    static BattlingVector Normal(in BattlingVector v)
    {
        BattlingMath.Normalize(v.X,v.Y,v.Z,out var n);
        return new(n.X,n.Y,n.Z);
    }

    /// <summary>RTPS of a point's s16 words minus the reference's (8008e970..8008e9c8): screen x and SZ3.</summary>
    public Xeno.Field.GteProjection Project(in BattlingVector point)=>
        Xeno.Field.FieldProjection.Rtps(View,((short)((short)point.X-Reference.X),(short)((short)point.Y-Reference.Y),(short)((short)point.Z-Reference.Z)),Distance,OffsetX,OffsetY);
}
