using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumina.Excel.Sheets;

namespace GlamourSnapshot;

/// <summary>
/// Where an item can be got, read from the game's own data on this computer: the vendors that sell it (with the price in
/// gil, tomestones or whatever the shop takes), the craft that makes it, and whether it can be sold on the Market Board.
/// The game's data does not say which duty drops an item, so that is not listed. The index is built once in the
/// background the first time it is asked for.
/// </summary>
internal sealed class ItemSources
{
    private const int MaxVendors = 3;

    private readonly Dictionary<uint, List<string>> vendors = [];
    private readonly Dictionary<uint, string> crafts = [];
    private readonly HashSet<uint> marketable = [];
    private Task? building;
    private volatile bool ready;

    /// <summary>One line per way to get the item, or null while the index is still being built.</summary>
    public IReadOnlyList<string>? For(uint itemId)
    {
        building ??= Task.Run(Build);
        if (!ready)
            return null;

        var id = ItemResolver.Normalise(itemId);
        var lines = new List<string>();
        if (vendors.TryGetValue(id, out var sellers))
        {
            lines.AddRange(sellers.Take(MaxVendors).Select(s => "Vendor: " + s));
            if (sellers.Count > MaxVendors)
                lines.Add($"{sellers.Count - MaxVendors} more vendors");
        }

        if (crafts.TryGetValue(id, out var craft))
            lines.Add("Craft: " + craft);
        if (marketable.Contains(id))
            lines.Add("Market board");
        if (lines.Count == 0)
            lines.Add("No vendor or recipe. It drops in a duty or comes from an event.");
        return lines;
    }

    private void Build()
    {
        try
        {
            var items = Plugin.Data.GetExcelSheet<Item>();
            string Name(uint id) => items.GetRowOrDefault(id)?.Name.ExtractText() ?? "";

            // Which NPC runs which shop.
            var npcOfShop = new Dictionary<uint, string>();
            var residents = Plugin.Data.GetExcelSheet<ENpcResident>();
            foreach (var npc in Plugin.Data.GetExcelSheet<ENpcBase>())
            {
                var name = residents.GetRowOrDefault(npc.RowId)?.Singular.ExtractText() ?? "";
                if (name.Length == 0)
                    continue;
                foreach (var data in npc.ENpcData)
                    if (data.RowId != 0 && !npcOfShop.ContainsKey(data.RowId))
                        npcOfShop[data.RowId] = name;
            }

            string Seller(uint shop) => npcOfShop.TryGetValue(shop, out var n) ? n : "";

            void AddVendor(uint itemId, string seller, string price)
            {
                if (itemId == 0)
                    return;
                if (!vendors.TryGetValue(itemId, out var list))
                    vendors[itemId] = list = [];
                var line = seller.Length > 0 ? $"{seller}, {price}" : price;
                if (!list.Contains(line))
                    list.Add(line);
            }

            foreach (var row in Plugin.Data.GetSubrowExcelSheet<GilShopItem>())
                foreach (var entry in row)
                    if (entry.Item.RowId != 0 && entry.Item.ValueNullable is { } item)
                        AddVendor(entry.Item.RowId, Seller(row.RowId), $"{item.PriceMid:N0} gil");

            var tomestones = Plugin.Data.GetExcelSheet<TomestonesItem>();
            foreach (var shop in Plugin.Data.GetExcelSheet<SpecialShop>())
            {
                foreach (var entry in shop.Item)
                {
                    var costs = entry.ItemCosts
                        .Where(c => c.CurrencyCost > 0 && c.ItemCost.RowId != 0)
                        .Select(c =>
                        {
                            // Some shops number their currency by the tomestone table, not by the item table.
                            var id = shop.UseCurrencyType != 0 && tomestones.GetRowOrDefault(c.ItemCost.RowId) is { } t ? t.Item.RowId : c.ItemCost.RowId;
                            return $"{c.CurrencyCost:N0} {Name(id)}";
                        })
                        .Where(c => !c.EndsWith(' '))
                        .ToList();
                    if (costs.Count == 0)
                        continue;
                    foreach (var received in entry.ReceiveItems)
                        AddVendor(received.Item.RowId, Seller(shop.RowId), string.Join(" + ", costs));
                }
            }

            foreach (var recipe in Plugin.Data.GetExcelSheet<Recipe>())
                if (recipe.ItemResult.RowId != 0 && recipe.CraftType.ValueNullable is { } type)
                    crafts.TryAdd(recipe.ItemResult.RowId, type.Name.ExtractText());

            foreach (var item in items)
                if (item.ItemSearchCategory.RowId != 0)
                    marketable.Add(item.RowId);
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not build the item sources");
        }
        finally
        {
            ready = true;
        }
    }
}
