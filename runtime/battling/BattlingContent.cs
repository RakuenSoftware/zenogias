using System;
using System.Text.Json;

namespace Xeno.Battling;

/// <summary>A point on a Gear's skeleton as the point reader 80073b7c takes it: a bone of the node array and a
/// vertex word. Vertex 0, or a bone without a model, is the bone origin; any other vertex is the 1-based vertex of
/// the bone's model block, whose s16 coordinates the installer resolved into Offset.</summary>
public struct BattlingJoint
{
    public byte Bone;
    public short Vertex;
    public short X, Y, Z;
}

public enum BattlingEventKind : byte { Hit=0, Sounds=1, Effect=2, Snap=3, HidePart=4, ShowPart=5 }

/// <summary>One animation event record (record byte 0 dispatched through 8006fc18): hit/shot {0, kind, boneA,
/// boneB, vA, vB}, sounds {1, -, s1, s2}, effect {2, effect, boneA, boneB, vA, vB}, snap {3}, hide {4, bone}, show
/// {5, bone}.</summary>
public sealed class BattlingEventRecord
{
    public BattlingEventKind Kind;
    /// <summary>Hit kind (record byte 1), effect number, or the part's bone.</summary>
    public byte Value;
    public BattlingJoint A, B;
    public byte FirstSound, SecondSound;
}

public readonly record struct BattlingEventEntry(byte First, byte Last, BattlingEventRecord Record);

/// <summary>One of the 48 animation slots of a Gear: the motion it plays, the slot word (low byte blend frames
/// 80074cbc, high byte rate 80074d04) and its event list (null: the list offset is 0).</summary>
public sealed class BattlingAnimationSlot
{
    public int Motion;
    public byte BlendFrames, Rate;
    public BattlingEventEntry[] Events=[];
}

/// <summary>A distinct motion as the installer expands it: for every frame counter value c = 1..Frames the six
/// channel words (rotation x, y, z, translation x, y, z) of every bone that the motion stepper 8008b730 targets
/// once its counter is c.</summary>
public sealed class BattlingMotionClip
{
    public int Frames;
    public short[] Values=[];
}

/// <summary>Everything the simulation reads of one Gear: its rule data, skeleton, motions, animation slots, events
/// and the parameter block header (Gear file word +0x10).</summary>
public sealed class BattlingGearData
{
    public const int Slots=48, Channels=6;
    public int Id;
    public string Name="";
    public BattlingGearRules Rules=null!;
    public BattlingBone[] Rest=[];
    /// <summary>Whether the bone's node is a model node (type 1): its model block is not -1.</summary>
    public bool[] Modelled=[];
    public readonly BattlingAnimationSlot[] Animations=new BattlingAnimationSlot[Slots];
    public BattlingMotionClip[] Motions=[];
    /// <summary>Parameter block +0/+8 bottom joint, +1/+4 and +2/+6 top joints (8007920c).</summary>
    public BattlingJoint Bottom, TopA, TopB;
    /// <summary>+0x13 hurt radius (80075cb0).</summary>
    public byte HurtRadius;
    /// <summary>+0xc animation speed, +0xf move speed, +0x20 model scale (80078f48).</summary>
    public short AnimationSpeed, MoveSpeed, ModelScale;
    /// <summary>The hidden-part list (+0x30, count +0xe) and, for Gear 13, bone 13 (80074a78).</summary>
    public byte[] HiddenParts=[];
    /// <summary>+0x10..+0x12: the hit-flash colour (fighter +0x15d4).</summary>
    public byte[] FlashColour=[];
    /// <summary>Rule record bytes +6..+9 (all 0x80): the computer opponent's per-Gear parameters.</summary>
    public byte[] ComputerParameters=[];
}

public readonly record struct BattlingAnimationType(byte Type, sbyte Next);

/// <summary>Projectile type record of table 800910f4.</summary>
public readonly record struct BattlingProjectileType(short Homing, byte Behaviour, byte Life, byte Speed, byte Mode, byte SpawnEffect);

/// <summary>The installed Battling catalogue (`battling/catalog.json` and the Gears' `motions.bin`) bound to typed
/// records. Godot-free: the caller supplies the file reader.</summary>
public sealed class BattlingContent
{
    public readonly BattlingArctangent Arctangent;
    public readonly BattlingFighterTables Tables;
    public readonly BattlingAnimationType[] AnimationTypes;
    public readonly BattlingProjectileType[] ProjectileTypes;
    public readonly BattlingGearData[] Gears;
    /// <summary>Program table 800925a4: the computer opponent's command sequences.</summary>
    public readonly byte[] ComputerSequences;

    static BattlingJoint Joint(JsonElement value)
    {
        var offset=value.GetProperty("offset");
        int bone=value.GetProperty("bone").GetInt32(); if ((uint)bone>255) throw new ArgumentException("A Battling joint names a bone outside the node array.");
        return new BattlingJoint { Bone=(byte)bone,Vertex=value.GetProperty("vertex").GetInt16(),X=offset[0].GetInt16(),Y=offset[1].GetInt16(),Z=offset[2].GetInt16() };
    }

    static byte[] Bytes(JsonElement array)
    {
        var bytes=new byte[array.GetArrayLength()];
        for (int index=0;index<bytes.Length;index++) bytes[index]=array[index].GetByte();
        return bytes;
    }

    /// <summary>read(path) returns the bytes of a file of the installed Battling directory, path relative to it.</summary>
    public BattlingContent(Func<string,byte[]> read)
    {
        using var catalog=JsonDocument.Parse(read("catalog.json")); var root=catalog.RootElement;
        if (root.GetProperty("schema").GetInt32()!=1) throw new ArgumentException("Unsupported Battling catalogue schema.");
        var octant=root.GetProperty("arctangent_octant"); var table=new short[octant.GetArrayLength()];
        for (int index=0;index<table.Length;index++) table[index]=octant[index].GetInt16();
        Arctangent=new(table);
        if (!root.TryGetProperty("pad_axes",out var axes) || !root.TryGetProperty("combo_tree_raw",out var tree)) throw new ArgumentException("The installed Battling catalogue predates the fighter simulation; reinstall.");
        Tables=new(Arctangent,Bytes(axes.GetProperty("x")),Bytes(axes.GetProperty("y")),Bytes(tree));
        if (!root.TryGetProperty("computer_sequences",out var sequences)) throw new ArgumentException("The installed Battling catalogue predates the computer opponent; reinstall.");
        ComputerSequences=Bytes(sequences);
        var types=root.GetProperty("animation_types"); AnimationTypes=new BattlingAnimationType[types.GetArrayLength()];
        for (int index=0;index<AnimationTypes.Length;index++)
        {
            var next=types[index].GetProperty("next");
            AnimationTypes[index]=new((byte)types[index].GetProperty("type").GetInt32(),next.ValueKind==JsonValueKind.Null?(sbyte)-1:(sbyte)next.GetInt32());
        }
        var shots=root.GetProperty("projectile_types"); ProjectileTypes=new BattlingProjectileType[shots.GetArrayLength()];
        for (int index=0;index<ProjectileTypes.Length;index++)
        {
            var shot=shots[index];
            ProjectileTypes[index]=new(shot.GetProperty("homing").GetInt16(),shot.GetProperty("behaviour").GetByte(),shot.GetProperty("life").GetByte(),shot.GetProperty("speed").GetByte(),shot.GetProperty("mode").GetByte(),shot.GetProperty("spawn_effect").GetByte());
        }
        var gears=root.GetProperty("gears"); Gears=new BattlingGearData[gears.GetArrayLength()];
        for (int index=0;index<Gears.Length;index++) Gears[index]=Gear(gears[index],index,read);
    }

    static BattlingGearData Gear(JsonElement gear, int gearId, Func<string,byte[]> read)
    {
        if (gear.GetProperty("id").GetInt32()!=gearId) throw new ArgumentException("The Battling catalogue is not in Gear order.");
        var data=new BattlingGearData { Id=gearId,Name=gear.GetProperty("name").GetString()! };
        var parameters=gear.GetProperty("parameters");
        var rules=new BattlingGearRules { Id=(byte)gearId,ClassBits=gear.GetProperty("class_bits").GetByte(),PowerPercent=gear.GetProperty("power_percent").GetInt16(),
            ShotPower=gear.GetProperty("shot_damage").GetByte(),BodyRadius=parameters.GetProperty("body_radius").GetByte() };
        data.ComputerParameters=Bytes(gear.GetProperty("computer_parameters"));
        if (data.ComputerParameters.Length!=4) throw new ArgumentException("A Battling rule record has four computer bytes.");
        // Rule record byte 9 is the damage of combo state 0, +0xa.. those of states 1..14.
        rules.MoveDamage[0]=data.ComputerParameters[3];
        for (int weight=0;weight<3;weight++) rules.ComputerWeights[weight]=data.ComputerParameters[weight];
        var damage=gear.GetProperty("combo_damage"); if (damage.GetArrayLength()!=14) throw new ArgumentException("A Battling rule record has 14 move damages.");
        for (int state=1;state<BattlingGearRules.ComboStates;state++) rules.MoveDamage[state]=damage[state-1].GetByte();
        var combos=gear.GetProperty("combos"); if (combos.GetArrayLength()!=BattlingGearRules.ComboStates) throw new ArgumentException("A Battling combo table has 15 entries.");
        for (int state=0;state<BattlingGearRules.ComboStates;state++)
        {
            var combo=combos[state]; var animation=combo.GetProperty("animation");
            rules.Combos[state]=new BattlingComboEntry { Attack=animation.ValueKind==JsonValueKind.Null?(byte)0:(byte)(animation.GetInt32()-0x12),Lunge=combo.GetProperty("lunge").GetBoolean()?(byte)1:(byte)0,
                Trail=combo.GetProperty("trail").GetBoolean()?(byte)1:(byte)0,Class=combo.GetProperty("group").GetByte() };
        }
        data.Rules=rules;
        var skeleton=gear.GetProperty("skeleton"); data.Rest=new BattlingBone[skeleton.GetArrayLength()]; data.Modelled=new bool[data.Rest.Length];
        for (int bone=0;bone<data.Rest.Length;bone++)
        {
            var source=skeleton[bone]; var rotation=source.GetProperty("rotation"); var translation=source.GetProperty("translation");
            data.Rest[bone]=new BattlingBone { Parent=source.GetProperty("parent").GetInt16(),RotationX=rotation[0].GetInt16(),RotationY=rotation[1].GetInt16(),RotationZ=rotation[2].GetInt16(),
                TranslationX=translation[0].GetInt16(),TranslationY=translation[1].GetInt16(),TranslationZ=translation[2].GetInt16() };
            data.Modelled[bone]=source.GetProperty("model_block").GetInt32()>=0;
        }
        data.Bottom=Joint(parameters.GetProperty("bottom_joint"));
        var tops=parameters.GetProperty("top_joints"); data.TopA=Joint(tops[0]); data.TopB=Joint(tops[1]);
        data.HurtRadius=parameters.GetProperty("hurt_radius").GetByte();
        data.AnimationSpeed=parameters.GetProperty("animation_speed").GetInt16(); data.MoveSpeed=parameters.GetProperty("move_speed").GetInt16(); data.ModelScale=parameters.GetProperty("model_scale").GetInt16();
        data.HiddenParts=Bytes(parameters.GetProperty("hidden_parts")); data.FlashColour=Bytes(parameters.GetProperty("hit_flash"));
        foreach (byte part in data.HiddenParts) if (part>=data.Rest.Length) throw new ArgumentException("A Battling hidden part names a missing bone.");
        string directory=gear.GetProperty("directory").GetString()!;
        byte[] motions=read(directory+"/"+gear.GetProperty("motion_file").GetString());
        int stride=gear.GetProperty("motion_stride").GetInt32(); if (stride!=data.Rest.Length*BattlingGearData.Channels*2) throw new ArgumentException("A Battling motion frame holds six words a bone.");
        var index=gear.GetProperty("motions"); data.Motions=new BattlingMotionClip[index.GetArrayLength()];
        for (int motion=0;motion<data.Motions.Length;motion++)
        {
            int frames=index[motion].GetProperty("frames").GetInt32(), offset=index[motion].GetProperty("offset").GetInt32();
            if (frames<=0 || offset<0 || offset+frames*stride>motions.Length) throw new ArgumentException("A Battling motion lies outside its file.");
            var values=new short[frames*stride/2];
            Buffer.BlockCopy(motions,offset,values,0,frames*stride);
            if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException();
            data.Motions[motion]=new BattlingMotionClip { Frames=frames,Values=values };
        }
        var animations=gear.GetProperty("animations"); if (animations.GetArrayLength()!=BattlingGearData.Slots) throw new ArgumentException("A Battling Gear has 48 animation slots.");
        for (int slot=0;slot<BattlingGearData.Slots;slot++)
        {
            var source=animations[slot]; if (source.GetProperty("slot").GetInt32()!=slot) throw new ArgumentException("The Battling animation slots are out of order.");
            int motion=source.GetProperty("motion").GetInt32(); if ((uint)motion>=(uint)data.Motions.Length) throw new ArgumentException("A Battling animation slot names a missing motion.");
            var entry=new BattlingAnimationSlot { Motion=motion,BlendFrames=source.GetProperty("blend_frames").GetByte(),Rate=source.GetProperty("rate").GetByte() };
            // An empty list and a list offset of 0 walk alike: neither runs a record before 80073ca4.
            if (source.GetProperty("events") is { ValueKind: JsonValueKind.Array } events)
            {
                entry.Events=new BattlingEventEntry[events.GetArrayLength()];
                for (int item=0;item<entry.Events.Length;item++)
                {
                    var record=events[item].GetProperty("record"); string kind=record.GetProperty("record").GetString()!;
                    var decoded=new BattlingEventRecord();
                    switch (kind)
                    {
                        case "hit": decoded.Kind=BattlingEventKind.Hit; decoded.Value=record.GetProperty("kind").GetByte(); decoded.A=Joint(record.GetProperty("point_a")); decoded.B=Joint(record.GetProperty("point_b")); break;
                        case "effect": decoded.Kind=BattlingEventKind.Effect; decoded.Value=record.GetProperty("effect").GetByte(); decoded.A=Joint(record.GetProperty("point_a")); decoded.B=Joint(record.GetProperty("point_b")); break;
                        case "sounds": decoded.Kind=BattlingEventKind.Sounds; var sounds=record.GetProperty("sounds"); decoded.FirstSound=sounds[0].GetByte(); decoded.SecondSound=sounds[1].GetByte(); break;
                        case "snap": decoded.Kind=BattlingEventKind.Snap; break;
                        case "hide_part": decoded.Kind=BattlingEventKind.HidePart; decoded.Value=record.GetProperty("bone").GetByte(); break;
                        case "show_part": decoded.Kind=BattlingEventKind.ShowPart; decoded.Value=record.GetProperty("bone").GetByte(); break;
                        default: throw new ArgumentException("Unknown Battling event record "+kind+".");
                    }
                    if (decoded.Kind is BattlingEventKind.HidePart or BattlingEventKind.ShowPart && decoded.Value>=data.Rest.Length) throw new ArgumentException("A Battling part event names a missing bone.");
                    entry.Events[item]=new(events[item].GetProperty("first").GetByte(),events[item].GetProperty("last").GetByte(),decoded);
                }
            }
            data.Animations[slot]=entry;
        }
        return data;
    }
}
