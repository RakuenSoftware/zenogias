// SPDX-License-Identifier: AGPL-3.0-only
using Godot;

namespace Xeno;

/// <summary>
/// The first autoload: registers the vendored engine assembly's scripts with Godot before the engine's own autoloads
/// (DisplaySettings, SceneManager, InputBindings) are created. The engine arrives as the binary SDK, so its script paths
/// (res://addons/wol_engine/...) are empty identity stubs whose classes live in WolEngine.dll; Godot looks up script
/// classes only in the game assembly unless another assembly is registered.
/// </summary>
public partial class EngineScripts : Node
{
    static EngineScripts() => Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(Wol.Engine.SceneManager).Assembly);
}
