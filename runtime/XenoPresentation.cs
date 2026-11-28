// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

/// <summary>An installed presentation instruction bound once to actual state and native resources.</summary>
public delegate Error XenoPresentationAction(XenoWorld world, in PresentationReceipt receipt);
public readonly record struct XenoPresentation(XenoPresentationAction Execute, bool OwnsCompletion = false);
