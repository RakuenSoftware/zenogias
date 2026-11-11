using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// The disc path's menu, shop and name-entry catalogues: the typed owners' immutable tables read from the disc once per
/// disc (<see cref="MenuTables"/>, one decoder per table) and shared by every field. The converted pipeline keeps reading its
/// installed documents; the disc path reads these.
/// </summary>
public sealed class DiscMenuCatalogs
{
    private static readonly ConditionalWeakTable<XenoDisc, DiscMenuCatalogs> Cache = new();
    public MainMenuCatalog MainMenu { get; }
    public ShopCatalog[] Merchants { get; }
    public GearEquipmentCatalog GearEquipment { get; }
    public GearMerchantCatalog[] GearMerchants { get; }
    /// <summary>Gear merchants whose stock the typed owner refuses (merchant 15 lists weapon 101 of a 100-row table), with the
    /// reason; a script that opens one stops with it.</summary>
    public string?[] GearMerchantErrors { get; } = new string?[MenuTables.GearMerchants];
    /// <summary>The name-entry program's targets: every named slot of the kernel's 31 (fe 58 may name any of them).</summary>
    public JsonElement NameEntry { get; }
    /// <summary>The kernel's eleven character names (party organisation).</summary>
    public string[] CharacterNames { get; }
    /// <summary>fe da's two questions (menu request 6, module 11): 801cacf8 -> 801d2f4c draws menu text rows 0x7d..0x7f
    /// ("Do you want to save?" and the answers) and, after a left answer or cancel, 0x80..0x82.</summary>
    public SavePromptPlan SavePrompt { get; }

    private DiscMenuCatalogs(XenoDisc disc)
    {
        var tables = new MenuTables(disc);
        MainMenu = new(tables.MainMenu());
        Merchants = Enumerable.Range(0, MenuTables.Merchants).Select(m => new ShopCatalog(tables.Merchant(m))).ToArray();
        // One Gear parts table: the menu's Gear entry and the Gear merchants share it.
        GearEquipment = (MainMenu.Gear ?? throw new InvalidOperationException("The disc's main-menu catalogue has no Gear tables.")).Equipment;
        GearMerchants = Enumerable.Range(0, MenuTables.GearMerchants).Select(m =>
        {
            try { return new GearMerchantCatalog(tables.GearMerchant(m)); }
            catch (ArgumentException error) { GearMerchantErrors[m] = $"Gear merchant {m}: {error.Message} ({tables.GearMerchant(m).GetRawText()})"; return null; }
        }).OfType<GearMerchantCatalog>().ToArray();
        var names = tables.Names;
        NameEntry = tables.NameEntry(Enumerable.Range(0, names.Length).Where(slot => names[slot].Length != 0));
        CharacterNames = names[..11];
        var menuText = tables.MenuText();
        SavePromptQuestion Question(int first)
        {
            if (first + 2 >= menuText.Length) throw new InvalidOperationException($"Save prompt text {first:x} lies outside the menu text.");
            var lines = new[] { menuText[first].Trim(), menuText[first + 1].Trim() }.Where(line => line.Length > 0).ToArray();
            var answers = menuText[first + 2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0 || answers.Length != 2) throw new InvalidOperationException($"Save prompt text {first:x} is not two rows and two answers.");
            return new(lines, answers[0], answers[1]);
        }
        SavePrompt = new(Question(0x7d), Question(0x80));
    }

    public static DiscMenuCatalogs For(XenoDisc disc) => Cache.GetValue(disc, static d => new DiscMenuCatalogs(d));
}
