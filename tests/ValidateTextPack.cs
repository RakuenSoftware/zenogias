// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Wol.Engine.Install;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// A text pack through the game's own path. The ZIP is installed by the engine installer under the game's key rule
/// into a scratch pack root (never the player's), scanned and enabled by <see cref="XenogearsAssets"/>; then for
/// every field document of the pack the field's dialogue block read from the installed disc must come back from
/// <see cref="XenogearsAssets.FieldDialogue"/> with every entry's message pointing at appended bytes that decode.
/// With the pack disabled the disc's own block comes back. Args: --pack=ZIP --root=DIR (scratch) --disc-root=PATH.
/// </summary>
public partial class ValidateTextPack : Node
{
    public override void _Ready()
    {
        var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string packRoot = assets.PackRoot; var enabled = assets.EnabledPacks.ToArray();
        int code = 1;
        try
        {
            string pack = "", root = "";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--pack=", StringComparison.Ordinal)) pack = argument[7..];
                if (argument.StartsWith("--root=", StringComparison.Ordinal)) root = argument[7..].TrimEnd('/') + "/";
            }
            if (pack == "" || root == "") throw new ArgumentException("--pack=ZIP and --root=DIR are required.");
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            string packs = root + "packs/"; if (Directory.Exists(packs)) Directory.Delete(packs, true); Directory.CreateDirectory(packs);
            string folder = ContentPackInstaller.Install(pack, packs, XenogearsAssets.PackFormat, static data => { using var image = new Image(); return image.LoadPngFromBuffer(data) == Error.Ok; });
            string id = Path.GetFileName(folder.TrimEnd('/'));
            assets.PackRoot = packs; assets.SetEnabledPacks(new[] { id });
            if (assets.Packs.Count != 1 || assets.PackErrors.Count != 0) throw new InvalidOperationException("The installed pack did not scan: " + string.Join("; ", assets.PackErrors));
            var discs = DiscFieldView.Discs(TitleLoop.DiscRoot);
            int documents = 0, entries = 0, landed = 0; var keys = assets.Packs[0].Assets.Keys.Where(static key => key.StartsWith("text/field.d", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
            foreach (string key in keys)
            {
                int number = key[12] - '0', field = int.Parse(key[14..], System.Globalization.CultureInfo.InvariantCulture);
                var disc = discs.Disc(number); var document = assets.Replacements(key) ?? throw new InvalidOperationException(key + " is not served.");
                byte[] block = FieldArchive.Load(disc, field).Dialogue, replaced = assets.FieldDialogue(disc, field, block);
                documents++; entries += document.Count; int count = XenoText.Count(block);
                foreach (int index in document.Indices)
                {
                    if (index >= count || BinaryPrimitives.ReadUInt16LittleEndian(replaced.AsSpan(4 + index * 2)) < block.Length) throw new InvalidOperationException($"{key} entry {index} did not replace its message.");
                    _ = XenoText.Message(replaced, index); landed++;
                }
            }
            if (documents == 0) throw new InvalidOperationException("The pack has no field documents.");
            assets.SetEnabledPacks(Array.Empty<string>());
            { int number = keys[0][12] - '0', field = int.Parse(keys[0][14..], System.Globalization.CultureInfo.InvariantCulture); var disc = discs.Disc(number); byte[] block = FieldArchive.Load(disc, field).Dialogue; if (!ReferenceEquals(assets.FieldDialogue(disc, field, block), block)) throw new InvalidOperationException("A disabled pack still replaced text."); }
            GD.Print($"XENO_TEXT_PACK_GAME_OK pack={id} assets={assets.Packs[0].Assets.Count} field_documents={documents} entries={entries} landed={landed} disabled_restores=1");
            code = 0;
        }
        catch (Exception error) { GD.PushError(error.ToString()); GD.Print("XENO_TEXT_PACK_GAME_FAIL " + error.Message); }
        finally { assets.PackRoot = packRoot; assets.SetEnabledPacks(enabled); GetTree().Quit(code); }
    }
}
