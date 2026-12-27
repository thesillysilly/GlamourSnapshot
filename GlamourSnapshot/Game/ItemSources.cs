using System;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Utility;
using Lumina.Excel.Sheets;

namespace GlamourSnapshot;

/// <summary>One NPC that sells an item: the shop, what it costs, and where the NPC stands (map coordinates, as the game shows them).</summary>
public sealed record ShopEntry(string Shop, string Npc, string Cost, string Place, uint Territory, uint Map, float X, float Y, bool HasLocation);

/// <summary>
/// Where an item can be got, read from the game's own data on this computer: the shops that sell it (with the NPC, where
/// the NPC stands, and the price in gil, tomestones or whatever the shop takes), the craft that makes it, and whether it
/// can be sold on the Market board. The game's data does not say which duty drops an item, so that is not listed. The
/// index is built once in the background the first time it is asked for.
/// </summary>
internal sealed class ItemSources
{
    private const int MaxLines = 3;

    private readonly Dictionary<uint, List<ShopEntry>> shops = [];
    private readonly Dictionary<uint, string> crafts = [];
    private readonly HashSet<uint> marketable = [];
    private Task? building;
    private volatile bool ready;

    /// <summary>Every NPC shop that sells the item, or null while the index is still being built.</summary>
    public IReadOnlyList<ShopEntry>? Shops(uint itemId)
    {
        building ??= Task.Run(Build);
        return ready ? shops.GetValueOrDefault(ItemResolver.Normalise(itemId)) ?? [] : null;
    }

    /// <summary>One line per way to get the item, or null while the index is still being built.</summary>
    public IReadOnlyList<string>? For(uint itemId)
    {
        if (Shops(itemId) is not { } sellers)
            return null;

        var id = ItemResolver.Normalise(itemId);
        var lines = new List<string>();
        var distinct = sellers.Select(s => s.Npc.Length > 0 ? $"{s.Npc}, {s.Cost}" : s.Cost).Distinct().ToList();
        lines.AddRange(distinct.Take(MaxLines).Select(s => "Vendor: " + s));
        if (distinct.Count > MaxLines)
            lines.Add($"{distinct.Count - MaxLines} more vendors");

        if (crafts.TryGetValue(id, out var craft))
            lines.Add("Craft: " + craft);
        if (marketable.Contains(id))
            lines.Add("Market board");
        if (lines.Count == 0)
            lines.Add("No vendor or recipe. It drops in a duty or comes from an event.");
        return lines;
    }

    /// <summary>What one shop sells: each item with its price. Shops of every kind share one id space in the game's data.</summary>
    private sealed record Stock(string Name, List<(uint Item, string Cost)> Items);

    private void Build()
    {
        try
        {
            var items = Plugin.Data.GetExcelSheet<Item>();
            string Name(uint id) => items.GetRowOrDefault(id)?.Name.ExtractText() ?? "";

            var stocks = new Dictionary<uint, Stock>();

            // Gil shops.
            var gilNames = Plugin.Data.GetExcelSheet<GilShop>().ToDictionary(s => s.RowId, s => s.Name.ExtractText());
            foreach (var row in Plugin.Data.GetSubrowExcelSheet<GilShopItem>())
                foreach (var entry in row)
                    if (entry.Item.RowId != 0 && entry.Item.ValueNullable is { } item)
                    {
                        if (!stocks.TryGetValue(row.RowId, out var stock))
                        {
                            var name = gilNames.GetValueOrDefault(row.RowId) ?? "";
                            stocks[row.RowId] = stock = new Stock(name.Length > 0 ? name : "Gil shop", []);
                        }

                        stock.Items.Add((entry.Item.RowId, $"{item.PriceMid:N0} gil"));
                    }

            // Exchanges (tomestones, scrips, items, and so on).
            var tomestones = Plugin.Data.GetExcelSheet<TomestonesItem>();
            var specials = Plugin.Data.GetExcelSheet<SpecialShop>();
            var tomeByRow = new Dictionary<uint, uint>();
            foreach (var t in tomestones)
                if (t.Tomestones.RowId != 0 && t.Item.RowId != 0)
                    tomeByRow[t.Tomestones.RowId] = t.Item.RowId;
            foreach (var shop in specials)
            {
                var stock = new Stock(shop.Name.ExtractText() is { Length: > 0 } n ? n : "Exchange", []);
                foreach (var entry in shop.Item)
                {
                    // The currency is an item id in most shops and a tomestone row in others, so both are tried.
                    var costs = entry.ItemCosts
                        .Where(c => c.ItemCost.RowId != 0)
                        .Select(c =>
                        {
                            var direct = Name(c.ItemCost.RowId);
                            var viaTomestone = tomestones.GetRowOrDefault(c.ItemCost.RowId) is { } t ? Name(t.Item.RowId) : "";
                            if (viaTomestone.Length == 0 && tomeByRow.TryGetValue(c.ItemCost.RowId, out var tomeItem))
                                viaTomestone = Name(tomeItem);
                            var name = shop.UseCurrencyType != 0 && viaTomestone.Length > 0 ? viaTomestone : direct.Length > 0 ? direct : viaTomestone;
                            return name.Length == 0 ? "" : c.CurrencyCost > 1 ? $"{c.CurrencyCost:N0} {name}" : name;
                        })
                        .Where(c => c.Length > 0)
                        .ToList();
                    var cost = costs.Count > 0 ? string.Join(" + ", costs) : "Exchange";
                    foreach (var received in entry.ReceiveItems)
                        if (received.Item.RowId != 0)
                            stock.Items.Add((received.Item.RowId, cost));
                }

                if (stock.Items.Count > 0)
                    stocks[shop.RowId] = stock;
            }

            // Free Company credit shops.
            foreach (var shop in Plugin.Data.GetExcelSheet<FccShop>())
            {
                var stock = new Stock(shop.Name.ExtractText() is { Length: > 0 } n ? n : "Free Company shop", []);
                foreach (var entry in shop.ItemData)
                    if (entry.Item.RowId != 0)
                        stock.Items.Add((entry.Item.RowId, $"{entry.Cost:N0} Free Company credits"));
                if (stock.Items.Count > 0)
                    stocks[shop.RowId] = stock;
            }

            // Grand Company seal shops: the shop names a company, and the company's categories hold the items.
            var gcCategories = Plugin.Data.GetExcelSheet<GCScripShopCategory>().ToList();
            var gcItems = Plugin.Data.GetSubrowExcelSheet<GCScripShopItem>();
            foreach (var shop in Plugin.Data.GetExcelSheet<GCShop>())
            {
                var company = shop.GrandCompany.ValueNullable?.Name.ExtractText() ?? "";
                var stock = new Stock(company.Length > 0 ? company : "Grand Company shop", []);
                foreach (var category in gcCategories.Where(c => c.GrandCompany.RowId == shop.GrandCompany.RowId))
                    if (gcItems.GetRowOrDefault(category.RowId) is { } rows)
                        foreach (var entry in rows)
                            if (entry.Item.RowId != 0)
                                stock.Items.Add((entry.Item.RowId, $"{entry.CostGCSeals:N0} Grand Company seals"));
                if (stock.Items.Count > 0)
                    stocks[shop.RowId] = stock;
            }

            // Shops that bundle several exchanges under one NPC menu.
            var inclusionSeries = Plugin.Data.GetSubrowExcelSheet<InclusionShopSeries>();
            var inclusions = new Dictionary<uint, List<uint>>();
            foreach (var shop in Plugin.Data.GetExcelSheet<InclusionShop>())
            {
                var inner = new List<uint>();
                foreach (var category in shop.Category)
                    if (category.ValueNullable is { } c && inclusionSeries.GetRowOrDefault(c.InclusionShopSeries.RowId) is { } rows)
                        foreach (var series in rows)
                            if (stocks.ContainsKey(series.SpecialShop.RowId))
                                inner.Add(series.SpecialShop.RowId);
                if (inner.Count > 0)
                    inclusions[shop.RowId] = inner;
            }

            // Which NPCs run which shop. An NPC reaches its shops directly, through a "which shop?" menu, through a
            // pre-handler, or through a script, so each of those is followed down to the shops.
            var topics = Plugin.Data.GetExcelSheet<TopicSelect>();
            var handlers = Plugin.Data.GetExcelSheet<PreHandler>();
            var talks = Plugin.Data.GetExcelSheet<CustomTalk>();
            var fates = Plugin.Data.GetExcelSheet<FateShop>().ToDictionary(f => f.RowId, f => f.SpecialShop.Where(r => r.RowId != 0).Select(r => r.RowId).ToList());
            bool IsLeaf(uint id) => stocks.ContainsKey(id) && !inclusions.ContainsKey(id);

            IEnumerable<uint> Shops(uint id, int depth)
            {
                if (id == 0 || depth > 4)
                    yield break;
                if (stocks.ContainsKey(id))
                {
                    yield return id;
                    yield break;
                }

                if (inclusions.TryGetValue(id, out var inner))
                {
                    foreach (var shop in inner)
                        yield return shop;
                }
                else if (topics.GetRowOrDefault(id) is { } topic)
                    foreach (var shop in topic.Shop)
                        foreach (var found in Shops(shop.RowId, depth + 1))
                            yield return found;
                else if (handlers.GetRowOrDefault(id) is { } handler)
                    foreach (var found in Shops(handler.Target.RowId, depth + 1))
                        yield return found;
                else if (talks.GetRowOrDefault(id) is { } talk)
                {
                    // A script can point at a shop through any of its arguments, so each one is tried as a shop.
                    var args = talk.Script.Select(x => x.ScriptArg).Append(talk.SpecialLinks.RowId).Where(x => x != 0);
                    foreach (var arg in args)
                    {
                        if (fates.TryGetValue(arg, out var fateShops))
                            foreach (var shop in fateShops)
                                yield return shop;
                        else if (IsLeaf(arg) || inclusions.ContainsKey(arg))
                            foreach (var found in Shops(arg, depth + 1))
                                yield return found;
                    }
                }
            }

            var npcsOfShop = new Dictionary<uint, HashSet<uint>>();
            foreach (var npc in Plugin.Data.GetExcelSheet<ENpcBase>())
            {
                // A fate shop shares its id with the NPC and lists the exchanges it opens.
                var own = fates.GetValueOrDefault(npc.RowId) ?? [];
                foreach (var shop in own.Concat(npc.ENpcData.SelectMany(data => Shops(data.RowId, 0))))
                {
                    if (!npcsOfShop.TryGetValue(shop, out var list))
                        npcsOfShop[shop] = list = [];
                    list.Add(npc.RowId);
                }
            }

            // Names and places of those NPCs.
            var wanted = npcsOfShop.Values.SelectMany(v => v).ToHashSet();
            var residents = Plugin.Data.GetExcelSheet<ENpcResident>();
            var npcNames = wanted.ToDictionary(id => id, id => residents.GetRowOrDefault(id)?.Singular.ExtractText() ?? "");
            var places = new Dictionary<uint, (string Place, uint Territory, uint Map, float X, float Y)>();
            foreach (var level in Plugin.Data.GetExcelSheet<Level>())
            {
                if (!wanted.Contains(level.Object.RowId) || places.ContainsKey(level.Object.RowId) || level.Map.ValueNullable is not { } map)
                    continue;
                var at = MapUtil.WorldToMap(new Vector2(level.X, level.Z), map);
                var region = map.PlaceNameRegion.ValueNullable?.Name.ExtractText() ?? "";
                var place = map.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
                places[level.Object.RowId] = (region.Length > 0 && region != place ? $"{region}, {place}" : place, level.Territory.RowId, level.Map.RowId, at.X, at.Y);
            }

            // Newer NPCs are not in the Level sheet. Their spot is stored in each zone's layout file, so read those.
            var missing = wanted.Where(id => !places.ContainsKey(id)).ToHashSet();
            var mapsByIndex = new Dictionary<(uint, sbyte), Map>();
            foreach (var m in Plugin.Data.GetExcelSheet<Map>())
                mapsByIndex.TryAdd((m.TerritoryType.RowId, m.MapIndex), m);
            if (missing.Count > 0)
                foreach (var zone in Plugin.Data.GetExcelSheet<TerritoryType>())
                {
                    if (missing.Count == 0)
                        break;
                    var bg = zone.Bg.ExtractText();
                    var cut = bg.LastIndexOf('/');
                    if (cut <= 0)
                        continue;
                    try
                    {
                        var layout = Plugin.Data.GetFile<LgbFile>($"bg/{bg[..cut]}/planevent.lgb");
                        if (layout?.Layers == null)
                            continue;
                        for (var index = 0; index < layout.Layers.Length; index++)
                        {
                            var layer = layout.Layers[index];
                            Map zoneMap;
                            if (zone.Map.ValueNullable is { } defaultMap)
                                zoneMap = defaultMap;
                            else
                            {
                                // Zones without one map pick it by the layer's index.
                                var layerIndex = layer.LayerSetReferences.Length != 0 ? layer.LayerSetReferences[0].LayerSetId : (uint)index + 1;
                                if (!mapsByIndex.TryGetValue((zone.RowId, (sbyte)layerIndex), out zoneMap) && !mapsByIndex.TryGetValue((zone.RowId, 0), out zoneMap))
                                    continue;
                            }

                            foreach (var instance in layer.InstanceObjects)
                                if (instance.AssetType == LayerEntryType.EventNPC && instance.Object is LayerCommon.ENPCInstanceObject npc
                                    && missing.Contains(npc.ParentData.ParentData.BaseId) && !places.ContainsKey(npc.ParentData.ParentData.BaseId))
                                {
                                    var at = MapUtil.WorldToMap(new Vector2(instance.Transform.Translation.X, instance.Transform.Translation.Z), zoneMap);
                                    var region = zoneMap.PlaceNameRegion.ValueNullable?.Name.ExtractText() ?? "";
                                    var place = zoneMap.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
                                    places[npc.ParentData.ParentData.BaseId] = (region.Length > 0 && region != place ? $"{region}, {place}" : place, zone.RowId, zoneMap.RowId, at.X, at.Y);
                                    missing.Remove(npc.ParentData.ParentData.BaseId);
                                }
                        }
                    }
                    catch
                    {
                        // A zone without a layout file is skipped.
                    }
                }

            // The same NPC can exist under several ids, only some of which stand somewhere. Fall back on the one place
            // that every NPC of that name shares.
            var placeByName = places
                .Where(p => wanted.Contains(p.Key) && npcNames.GetValueOrDefault(p.Key) is { Length: > 0 })
                .GroupBy(p => npcNames[p.Key])
                .Where(g => g.Select(p => (p.Value.Territory, p.Value.Map)).Distinct().Count() == 1)
                .ToDictionary(g => g.Key, g => g.First().Value);

            // One entry per item, shop and NPC.
            var seen = new HashSet<(uint Item, string Shop, string Npc, string Cost)>();
            var orphans = new Dictionary<uint, List<ShopEntry>>();
            foreach (var (shopId, stock) in stocks)
            {
                var sellers = npcsOfShop.TryGetValue(shopId, out var set) ? set.OrderByDescending(id => places.ContainsKey(id)).ToList() : [0u];
                foreach (var (itemId, cost) in stock.Items)
                {
                    if (!shops.TryGetValue(itemId, out var list))
                        shops[itemId] = list = [];
                    foreach (var npcId in sellers)
                    {
                        var npc = npcNames.GetValueOrDefault(npcId) ?? "";
                        if (!seen.Add((itemId, stock.Name, npc, cost)))
                            continue;
                        if (npcId == 0)
                        {
                            if (!orphans.TryGetValue(itemId, out var lone))
                                orphans[itemId] = lone = [];
                            lone.Add(new ShopEntry(stock.Name, "", cost, "", 0, 0, 0, 0, false));
                            continue;
                        }

                        if (places.TryGetValue(npcId, out var p) || placeByName.TryGetValue(npc, out p))
                            list.Add(new ShopEntry(stock.Name, npc, cost, p.Place, p.Territory, p.Map, p.X, p.Y, true));
                        else
                            list.Add(new ShopEntry(stock.Name, npc, cost, "", 0, 0, 0, 0, false));
                    }
                }
            }

            // A shop no NPC was found for is kept only when it is the item's sole source.
            foreach (var (itemId, lone) in orphans)
                if (!shops.TryGetValue(itemId, out var known) || known.Count == 0)
                    shops[itemId] = lone;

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
