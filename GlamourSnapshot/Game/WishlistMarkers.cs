using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace GlamourSnapshot;

/// <summary>
/// Puts a small red dot on every item on your wish list: on the icons in the dungeon loot window (and on coffers that can
/// hold one), and at the end of the rows in the Market Board and vendor windows. It only reads what those windows show, on your own
/// computer, and draws on top of them. It never changes the game's windows.
/// </summary>
internal sealed unsafe class WishlistMarkers
{
    private readonly Plugin plugin;
    private IReadOnlyList<WishEntry>? source;
    private HashSet<uint> wished = [];
    private HashSet<string> wishedNames = new(StringComparer.OrdinalIgnoreCase);
    private List<(uint Id, string Name, Gear Gear)> wishPieces = [];
    private object? flaggedSource;
    private string lastProblem = "";

    public WishlistMarkers(Plugin plugin)
    {
        this.plugin = plugin;
        // The earlier single switch decides the starting value of the three new ones.
        var before = plugin.Database.GetSetting("wishlist-markers", "1");
        loot = plugin.Database.GetSetting("markers-loot", before) == "1";
        market = plugin.Database.GetSetting("markers-market", before) == "1";
        vendors = plugin.Database.GetSetting("markers-vendors", before) == "1";
        reminder = plugin.Database.GetSetting("reminder-drops", "1") == "1";
    }

    private bool loot, market, vendors, reminder;

    /// <summary>A line in chat when a wish list item (or a coffer that can hold one) shows up in the loot window.</summary>
    public bool Reminder
    {
        get => reminder;
        set => Save(ref reminder, value, "reminder-drops");
    }

    /// <summary>Dots in the dungeon loot window, on coffers, and in the coffer tooltip.</summary>
    public bool Loot
    {
        get => loot;
        set => Save(ref loot, value, "markers-loot");
    }

    /// <summary>Dots in the Market Board's item list and seller window.</summary>
    public bool Market
    {
        get => market;
        set => Save(ref market, value, "markers-market");
    }

    /// <summary>Dots in gil shops and in currency, scrip, tomestone, item, Grand Company and Free Company exchanges.</summary>
    public bool Vendors
    {
        get => vendors;
        set => Save(ref vendors, value, "markers-vendors");
    }

    private void Save(ref bool field, bool value, string key)
    {
        field = value;
        plugin.Database.SetSetting(key, value ? "1" : "0");
    }

    /// <summary>Every window that lists items for sale or for roll. Each is read the same way: by what it shows on screen.</summary>
    private static readonly string[] Windows =
    [
        "NeedGreed", "ItemSearch", "Shop", "ShopExchangeCurrency", "ShopExchangeItem", "InclusionShop",
        "GrandCompanyExchange", "FreeShop", "SkyIslandExchange2", "FreeCompanyCreditShop",
    ];

    private readonly record struct Box(float X, float Y, float W, float H)
    {
        public float Right => X + W;
        public float CenterY => Y + H / 2;
    }

    public void Draw()
    {
        if (!loot && !market && !vendors && !reminder)
            return;

        try
        {
            var wishes = plugin.Database.Wishes();
            var flagged = plugin.Database.FlaggedItems();
            if (!ReferenceEquals(wishes, source) || !ReferenceEquals(flagged, flaggedSource))
            {
                source = wishes;
                flaggedSource = flagged;
                // Items flagged from a glam are marked exactly like wish list items.
                var ids = wishes.Select(w => w.ItemId).Concat(flagged).Distinct().ToList();
                wished = ids.Select(ItemResolver.Normalise).ToHashSet();
                wishPieces = ids
                    .Select(i => plugin.Resolver.Wearable(i))
                    .OfType<GearInfo>()
                    .Select(g => (g.ItemId, CleanText(g.Name), g.Gear))
                    .ToList();
                wishedNames = ids
                    .Select(i => plugin.Resolver.Wearable(i)?.Name)
                    .OfType<string>()
                    .Select(CleanText)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }

            if (wishedNames.Count == 0)
                return;

            foreach (var name in Windows)
                if (name == "NeedGreed" ? loot : name == "ItemSearch" ? market : vendors)
                    Scan(name);
            if (market)
                DrawMarketListings();
            if (loot)
                DrawCofferTooltip();
            if (reminder)
                Announce();
        }
        catch (Exception e)
        {
            // Never let an overlay problem reach the game: say it once, then carry on.
            if (e.Message != lastProblem)
            {
                lastProblem = e.Message;
                Plugin.Log.Warning(e, "Wish list markers failed");
            }
        }
    }

    /// <summary>One wish list name found in a window: where its text is, the row it sits in and the list that clips it.</summary>
    private readonly record struct Hit(Box Text, Box? Row, Box? Clip);

    /// <summary>
    /// Reads one window's visible text and puts a red dot at the end of every row whose text is a wish list item's name.
    /// It does not depend on how the window stores its rows, only on what it draws.
    /// </summary>
    private void Scan(string name)
    {
        var addon = Addon(name);
        if (addon == null)
            return;

        if (name == "NeedGreed")
        {
            ScanLoot((AddonNeedGreed*)addon);
            return;
        }

        var scale = addon->Scale;
        var hits = new List<Hit>();
        var budget = 2500;
        Collect(&addon->UldManager, 6, scale, null, null, hits, ref budget);

        var bounds = new Box(addon->X, addon->Y, addon->GetScaledWidth(true), addon->GetScaledHeight(true));
        foreach (var hit in hits)
        {
            var text = hit.Text;

            // A row scrolled out of its list keeps its place in the tree but is not on screen: only mark what the list shows.
            if (hit.Clip is { } clip && (text.CenterY < clip.Y || text.CenterY > clip.Y + clip.H))
                continue;
            if (text.CenterY < bounds.Y || text.CenterY > bounds.Y + bounds.H)
                continue;

            // The end of the row: the right edge of the row itself, else of the list, else of the window.
            var size = 14 * scale;
            var edge = hit.Row is { } row && row.Right > text.Right
                ? row.Right
                : hit.Clip is { } list ? list.Right - 18 * scale : bounds.Right - 30 * scale;
            var at = new Vector2(edge - size - 4 * scale, text.CenterY - size / 2);

            // Vendor rows end in a status such as Owned or Available, so the dot goes on the corner of the item's icon.
            if (name != "ItemSearch")
                at = new Vector2(text.X - 5 * scale - size / 2, text.CenterY - 11 * scale - size / 2);

            Dot(at, size);
        }
    }

    /// <summary>
    /// The loot window: a dot on the corner of each item's icon that is on the wish list (or a coffer that can hold one), so
    /// every one shows at once and not only the selected item. The window lists its items in order, and its icons are the
    /// square slots in the same order. If the icons cannot be matched one to one, nothing is drawn.
    /// </summary>
    private void ScanLoot(AddonNeedGreed* loot)
    {
        var addon = &loot->AtkUnitBase;
        var scale = addon->Scale;
        var count = loot->NumItems;
        if (count <= 0 || count > 16)
            return;

        var slots = new List<Box>();
        var budget = 2500;
        FindSlots(&addon->UldManager, 3, scale, slots, ref budget);
        if (slots.Count != count)
            return;

        // Row by row, left to right, like the window lists them.
        slots = slots.OrderBy(b => MathF.Round(b.Y / (8 * scale))).ThenBy(b => b.X).ToList();
        var items = loot->Items;
        for (var i = 0; i < count; i++)
        {
            var item = items[i];
            var name = CleanText(item.ItemName.ToString());
            var wishedItem = wished.Contains(ItemResolver.Normalise(item.ItemId)) || (name.Length > 2 && (IsWished(name) || HoldsWish(name)));
            if (!wishedItem)
                continue;

            var size = 14 * scale;
            var slot = slots[i];
            Dot(new Vector2(slot.Right - size * 0.85f, slot.Y - size * 0.15f), size);
        }
    }

    private readonly HashSet<(uint Item, int Index)> announced = [];

    /// <summary>Says once in chat, for each item that appears in the loot window, if it is on your wish list.</summary>
    private void Announce()
    {
        var addon = Addon("NeedGreed");
        if (addon == null)
        {
            announced.Clear();
            return;
        }

        var loot = (AddonNeedGreed*)addon;
        var count = Math.Clamp(loot->NumItems, 0, 16);
        var items = loot->Items;
        for (var i = 0; i < count; i++)
        {
            var item = items[i];
            if (item.ItemId == 0 || !announced.Add((item.ItemId, i)))
                continue;

            var name = CleanText(item.ItemName.ToString());
            if (wished.Contains(ItemResolver.Normalise(item.ItemId)))
            {
                Plugin.Chat.Print($"[Glamour Snapshot] {name} is on your wish list, and it is in the loot window.");
                continue;
            }

            var holds = wishPieces.Where(p => Coffers.Holds(name, p.Name, p.Gear)).Select(p => $"{p.Name} ({JobsFor(p.Id)})").Distinct().ToList();
            if (holds.Count > 0)
                Plugin.Chat.Print($"[Glamour Snapshot] {name} can hold {string.Join(", ", holds.Take(3))}, which {(holds.Count > 1 ? "are" : "is")} on your wish list.");
        }
    }

    /// <summary>The square, icon-sized components in a window: the item slots.</summary>
    private void FindSlots(AtkUldManager* manager, int depth, float scale, List<Box> slots, ref int budget)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible())
                continue;
            if (--budget < 0)
                return;
            if ((int)node->Type < 1000)
                continue;

            var w = node->GetWidth();
            var h = node->GetHeight();
            if (w is >= 36 and <= 64 && MathF.Abs(w - h) <= 2)
            {
                var box = new Box(node->ScreenX, node->ScreenY, w * scale, h * scale);
                if (!slots.Any(b => MathF.Abs(b.X - box.X) < 2 && MathF.Abs(b.Y - box.Y) < 2))
                    slots.Add(box);
                continue;
            }

            var component = ((AtkComponentNode*)node)->Component;
            if (depth > 0 && component != null)
                FindSlots(&component->UldManager, depth - 1, scale, slots, ref budget);
        }
    }

    private void Collect(AtkUldManager* manager, int depth, float scale, Box? clip, Box? row, List<Hit> hits, ref int budget)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible())
                continue;
            if (--budget < 0)
                return;

            var box = new Box(node->ScreenX, node->ScreenY, node->GetWidth() * scale, node->GetHeight() * scale);
            if (node->Type == NodeType.Text)
            {
                var text = CleanText(ReadText((AtkTextNode*)node));
                if (text.Length is > 2 and < 120 && IsWished(text))
                    hits.Add(new Hit(box, row, clip));
                continue;
            }

            if (depth > 0 && (int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component == null)
                    continue;

                var type = component->GetComponentType();
                var isList = type is ComponentType.List or ComponentType.TreeList;
                // A list clips what is inside it; the outermost component under it is the row.
                Collect(&component->UldManager, depth - 1, scale, isList ? box : clip, isList ? null : row ?? box, hits, ref budget);
            }
        }
    }

    /// <summary>True when the text names a coffer that can contain a piece from the wish list.</summary>
    private bool HoldsWish(string text)
    {
        if (!Coffers.TryParse(text, out _, out _))
            return false;
        foreach (var (_, name, gear) in wishPieces)
            if (Coffers.Holds(text, name, gear))
                return true;
        return false;
    }

    /// <summary>
    /// True when the text is a wish list item's name, allowing a few stray characters around it: some windows wrap names in
    /// formatting codes that are not always fully removed.
    /// </summary>
    private bool IsWished(string text)
    {
        if (wishedNames.Contains(text))
            return true;
        foreach (var name in wishedNames)
            if (text.Length <= name.Length + 12 && text.Contains(name, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>The text a node shows, with the game's formatting codes (colour, item link, HQ mark) removed.</summary>
    private static string ReadText(AtkTextNode* node)
    {
        try
        {
            return new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(node->NodeText.AsSpan()).ExtractText();
        }
        catch
        {
            return "";
        }
    }

    private static string CleanText(string text)
        => new string(text.Where(c => !char.IsControl(c)).ToArray()).Replace('\u00A0', ' ').Trim();

    /// <summary>The window listing the sellers of one item: a dot in its title bar if that item is on the wish list.</summary>
    private void DrawMarketListings()
    {
        var addon = Addon("ItemSearchResult");
        if (addon == null)
            return;

        var agent = AgentItemSearch.Instance();
        if (agent == null || !wished.Contains(ItemResolver.Normalise(agent->ResultItemId)))
            return;

        var size = 18 * addon->Scale;
        Dot(new Vector2(addon->X + addon->GetScaledWidth(true) - 64 * addon->Scale, addon->Y + 10 * addon->Scale), size);
    }

    /// <summary>
    /// Under the item tooltip of a coffer (in your bags, say): the wish list items that coffer can hold. It goes by the
    /// coffer's name, like the loot window, and only reads which item the cursor is over.
    /// </summary>
    private void DrawCofferTooltip()
    {
        var hovered = Plugin.GameGui.HoveredItem;
        if (hovered == 0 || hovered >= 2_000_000)
            return;
        var tip = Addon("ItemDetail");
        if (tip == null)
            return;

        var id = ItemResolver.Normalise((uint)hovered);
        if (!cofferNames.TryGetValue(id, out var coffer))
        {
            var name = Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(id)?.Name.ExtractText() ?? "";
            cofferNames[id] = coffer = Coffers.TryParse(name, out _, out _) ? CleanText(name) : "";
        }

        if (coffer.Length == 0)
            return;
        var matches = wishPieces.Where(p => Coffers.Holds(coffer, p.Name, p.Gear)).Select(p => $"{p.Name}  ({JobsFor(p.Id)})").Distinct().ToList();
        if (matches.Count == 0)
            return;

        var scale = tip->Scale;
        var pad = 6 * scale;
        var line = ImGui.GetTextLineHeightWithSpacing();
        var shown = matches.Take(10).ToList();
        var lines = new List<string> { "On your wish list, can drop from this coffer (open it on):" };
        lines.AddRange(shown);
        if (matches.Count > shown.Count)
            lines.Add($"+{matches.Count - shown.Count} more");

        var width = MathF.Max(tip->GetScaledWidth(true), lines.Max(l => ImGui.CalcTextSize(l).X) + pad * 2);
        var top = new Vector2(tip->X, tip->Y + tip->GetScaledHeight(true) + 4 * scale);
        var dl = ImGui.GetForegroundDrawList();
        dl.AddRectFilled(top, top + new Vector2(width, line * lines.Count + pad * 2 - ImGui.GetStyle().ItemSpacing.Y), ImGui.GetColorU32(new Vector4(0.08f, 0.08f, 0.09f, 0.96f)), 4 * scale);
        dl.AddRect(top, top + new Vector2(width, line * lines.Count + pad * 2 - ImGui.GetStyle().ItemSpacing.Y), ImGui.GetColorU32(Ui.Accent), 4 * scale);
        for (var i = 0; i < lines.Count; i++)
            dl.AddText(top + new Vector2(pad, pad + i * line), ImGui.GetColorU32(i == 0 ? Ui.Accent : new Vector4(0.92f, 0.92f, 0.92f, 1f)), lines[i]);
    }

    private readonly Dictionary<uint, string> cofferNames = [];

    /// <summary>The classes and jobs that can wear an item, as the game abbreviates them (for example "BRD" or "PLD WAR DRK GNB").</summary>
    private static string JobsFor(uint itemId)
    {
        var item = Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(itemId);
        var jobs = item?.ClassJobCategory.ValueNullable?.Name.ExtractText() ?? "";
        return jobs.Length > 0 ? jobs : "all jobs";
    }

    private static AtkUnitBase* Addon(string name)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsVisible ? addon : null;
    }

    /// <summary>A red dot with a dark rim, drawn as a shape so it does not depend on any font.</summary>
    private static void Dot(Vector2 at, float size)
    {
        var dl = ImGui.GetForegroundDrawList();
        var centre = at + new Vector2(size / 2);
        dl.AddCircleFilled(centre, size * 0.42f, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.85f)));
        dl.AddCircleFilled(centre, size * 0.32f, ImGui.GetColorU32(new Vector4(0.93f, 0.17f, 0.17f, 1f)));
    }
}
