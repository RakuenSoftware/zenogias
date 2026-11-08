using System.Collections.Generic;
using Godot;
using Wol.Engine.World;

namespace Xeno;

/// <summary>An installed native rig and its original animation-program identities.</summary>
public sealed class XenoRigAsset(Node3D scene, Dictionary<string,RigAnimation> plans)
{
    public Node3D Scene { get; } = scene;
    public IReadOnlyDictionary<string,RigAnimation> Plans { get; } = plans;
}
