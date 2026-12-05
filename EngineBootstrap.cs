// SPDX-License-Identifier: AGPL-3.0-only
using Wol.Engine;
using Wol.Engine.Host;
using Xeno;

[assembly: WolGameApp(typeof(XenoApp))]

namespace Xeno;

/// <summary>
/// First autoload anchor so the engine's compiled scripts register once Godot's .NET bridge is ready,
/// before engine autoloads and <c>startup.tscn</c> instantiate. Zero Godot references.
/// </summary>
public partial class EngineBootstrap : SceneManager
{
    static EngineBootstrap() => EngineRuntime.Initialize();
}
