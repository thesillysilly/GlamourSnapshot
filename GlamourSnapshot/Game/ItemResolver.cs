using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace GlamourSnapshot;

public sealed record ItemMatch(uint ItemId, string Name, uint Icon);

public sealed record DyeInfo(string Name, uint Rgb);

public sealed record DyeEntry(byte Id, string Name);

/// <summary>An item that can be worn, with the group it belongs to.</summary>
public sealed record GearInfo(uint ItemId, string Name, uint Icon, Gear Gear);

/// <summary>
/// The game only tells us which 3D model another player is showing, not which item it came from.
/// Several items can share one model, so a lookup returns every match.
/// </summary>
public sealed class ItemResolver
{
    private readonly Dictionary<(Slot, ulong), List<ItemMatch>> items = [];
    private readonly Dictionary<uint, GearInfo> gear = [];
    private readonly Dictionary<string, GearInfo> gearByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<uint>> idsByName = new(StringComparer.OrdinalIgnoreCase);

    public ItemResolver()
    {
        foreach (var item in Plugin.Data.GetExcelSheet<Item>())
        {
            var name = item.Name.ExtractText();
            if (name.Length == 0 || item.EquipSlotCategory.RowId == 0)
                continue;

            var c = item.EquipSlotCategory.Value;
            var match = new ItemMatch(item.RowId, name, item.Icon);

            if (c.MainHand == 1)
            {
                Add(Slot.MainHand, WeaponKey(item.ModelMain), match);
                // Paired weapons (fists, daggers, ...) carry their off-hand model here.
                if (item.ModelSub != 0)
                    Add(Slot.OffHand, WeaponKey(item.ModelSub), match);
            }

            if (c.OffHand == 1) Add(Slot.OffHand, WeaponKey(item.ModelMain), match);

            var group = c.MainHand == 1 ? Gear.MainHand
                : c.OffHand == 1 ? Gear.OffHand
                : c.Head == 1 ? Gear.Head
                : c.Body == 1 ? Gear.Body
                : c.Gloves == 1 ? Gear.Hands
                : c.Legs == 1 ? Gear.Legs
                : c.Feet == 1 ? Gear.Feet
                : c.Ears == 1 ? Gear.Ears
                : c.Neck == 1 ? Gear.Neck
                : c.Wrists == 1 ? Gear.Wrists
                : c.FingerL == 1 || c.FingerR == 1 ? Gear.Ring
                : (Gear?)null;
            if (group is { } g)
            {
                var info = new GearInfo(item.RowId, name, item.Icon, g);
                gear[item.RowId] = info;
                gearByName.TryAdd(Plain(name), info);
                if (!idsByName.TryGetValue(Plain(name), out var sameName))
                    idsByName[Plain(name)] = sameName = [];
                sameName.Add(item.RowId);
            }

            var armor = ArmorKey((ushort)item.ModelMain, (ushort)(item.ModelMain >> 16));
            if (c.Head == 1) Add(Slot.Head, armor, match);
            if (c.Body == 1) Add(Slot.Body, armor, match);
            if (c.Gloves == 1) Add(Slot.Hands, armor, match);
            if (c.Legs == 1) Add(Slot.Legs, armor, match);
            if (c.Feet == 1) Add(Slot.Feet, armor, match);
            if (c.Ears == 1) Add(Slot.Ears, armor, match);
            if (c.Neck == 1) Add(Slot.Neck, armor, match);
            if (c.Wrists == 1) Add(Slot.Wrists, armor, match);
            if (c.FingerL == 1 || c.FingerR == 1)
            {
                Add(Slot.RightRing, armor, match);
                Add(Slot.LeftRing, armor, match);
            }
        }
    }

    public IReadOnlyList<ItemMatch> Find(Piece p)
    {
        if (p.Slot == Slot.Facewear)
        {
            return Plugin.Data.GetExcelSheet<Glasses>().TryGetRow(p.Model, out var g)
                ? [new ItemMatch(g.RowId, g.Name.ExtractText(), (uint)g.Icon)]
                : [];
        }

        var key = p.Slot is Slot.MainHand or Slot.OffHand
            ? p.Model | ((ulong)p.Type << 16) | ((ulong)p.Variant << 32)
            : ArmorKey(p.Model, p.Variant);
        return items.TryGetValue((p.Slot, key), out var list) ? list : [];
    }

    /// <summary>Wearable item by id, or null for anything else (food, materials, soul crystals...).</summary>
    public GearInfo? Wearable(uint itemId) => gear.GetValueOrDefault(Normalise(itemId));

    /// <summary>Every wearable item with this name. Several items can share a name, and owning any of them counts.</summary>
    public IReadOnlyList<uint> IdsByName(string name) => idsByName.GetValueOrDefault(Plain(name)) ?? [];

    public GearInfo? WearableByName(string name) => gearByName.GetValueOrDefault(Plain(name));

    /// <summary>Some item names contain a non-breaking space where the website has a normal one.</summary>
    private static string Plain(string name) => name.Replace('\u00A0', ' ').Trim();

    /// <summary>Wearable items whose name contains the text, best matches first.</summary>
    public IEnumerable<GearInfo> Search(string text)
        => gear.Values
            .Where(g => g.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(g => g.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase))
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Removes the high-quality and collectable markers the game adds to item ids.</summary>
    public static uint Normalise(uint id) => id >= 1_000_000 ? id - 1_000_000 : id >= 500_000 ? id - 500_000 : id;

    private Dictionary<string, byte>? dyesByName;

    /// <summary>Dye id for a dye name such as "Jet Black", or 0 if unknown.</summary>
    public byte DyeIdByName(string name)
    {
        dyesByName ??= Plugin.Data.GetExcelSheet<Stain>()
            .Where(s => s.RowId is > 0 and < 256 && s.Name.ExtractText().Length > 0)
            .GroupBy(s => s.Name.ExtractText(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (byte)g.First().RowId, StringComparer.OrdinalIgnoreCase);
        return dyesByName.GetValueOrDefault(name.Trim());
    }

    private List<DyeEntry>? dyes;

    /// <summary>Every dye the game has, in the game's order.</summary>
    public IReadOnlyList<DyeEntry> Dyes()
        => dyes ??= Plugin.Data.GetExcelSheet<Stain>()
            .Where(s => s.RowId is > 0 and < 256 && s.Name.ExtractText().Length > 0)
            .Select(s => new DyeEntry((byte)s.RowId, s.Name.ExtractText()))
            .ToList();

    public DyeInfo? Dye(byte id)
        => id != 0 && Plugin.Data.GetExcelSheet<Stain>().TryGetRow(id, out var s)
            ? new DyeInfo(s.Name.ExtractText(), s.Color)
            : null;

    private static ulong WeaponKey(ulong model) => model & 0xFFFF_FFFF_FFFF;

    private static ulong ArmorKey(ushort model, ushort variant) => model | ((ulong)(variant & 0xFF) << 16);

    private void Add(Slot slot, ulong key, ItemMatch match)
    {
        if (!items.TryGetValue((slot, key), out var list))
            items[(slot, key)] = list = [];
        list.Add(match);
    }
}
