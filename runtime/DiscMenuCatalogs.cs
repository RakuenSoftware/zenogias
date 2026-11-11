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

    private DiscMenuCatalogs(XenoDisc disc)
    {
        var tables = new MenuTables(disc);
        MainMenu = new(tables.MainMenu());
        Merchants = Enumerable.Range(0, MenuTables.Merchants).Select(m => new ShopCatalog(tables.Merchant(m))).ToArray();
        GearEquipment = new(tables.GearEquipment());
        GearMerchants = Enumerable.Range(0, MenuTables.GearMerchants).Select(m =>
        {
            try { return new GearMerchantCatalog(tables.GearMerchant(m)); }
            catch (ArgumentException error) { GearMerchantErrors[m] = $"Gear merchant {m}: {error.Message} ({tables.GearMerchant(m).GetRawText()})"; return null; }
        }).OfType<GearMerchantCatalog>().ToArray();
        var names = tables.Names;
        NameEntry = tables.NameEntry(Enumerable.Range(0, names.Length).Where(slot => names[slot].Length != 0));
        CharacterNames = names[..11];
    }

    public static DiscMenuCatalogs For(XenoDisc disc) => Cache.GetValue(disc, static d => new DiscMenuCatalogs(d));
}
