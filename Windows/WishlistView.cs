using System.Collections.Generic;
using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GlamourSnapshot;

/// <summary>The "Wish list" tab: wearable items you want, grouped and filterable by slot.</summary>
public sealed class WishlistView(
    Plugin plugin,
    Action<bool, int> select,
    Action<Snapshot> drawSnapshot,
    Action<ImportedGlam> drawImport)
{
    private static readonly Gear[] Groups = Enum.GetValues<Gear>();

    private string addText = "";
    private string filterText = "";
    private int filterGroup = -1; // -1 = every slot
    private string status = "";
    private bool byGlam;
    private float anim; // 0 = panel closed, 1 = panel open; moves toward the chosen state
    private uint selItem;
    private SetRef? selSet;

    public void Draw()
    {
        var all = plugin.Database.Wishes()
            .Select(w => plugin.Resolver.Wearable(w.ItemId))
            .OfType<GearInfo>()
            .ToList();
        if (all.Count == 0)
        {
            byGlam = false;
            anim = 0;
        }

        // The item list never moves. The glam view is a panel that slides in from the right edge and stops with the left
        // part of the list still visible beside it; closing it slides it out again.
        var target = byGlam ? 1f : 0f;
        var step = ImGui.GetIO().DeltaTime / 0.3f;
        anim = anim < target ? MathF.Min(target, anim + step) : MathF.Max(target, anim - step);
        var eased = 1f - MathF.Pow(1f - anim, 3f);

        var size = ImGui.GetContentRegionAvail();
        var flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        if (ImGui.BeginChild("slidehost", size, false, flags))
        {
            var origin = ImGui.GetCursorPos();
            if (ImGui.BeginChild("slidecards", size, false, flags))
                DrawCards();
            ImGui.EndChild();

            if (anim > 0f)
            {
                var panel = MathF.Min(size.X, MathF.Max(size.X * 0.66f, 640 * ImGuiHelpers.GlobalScale));
                ImGui.SetCursorPos(origin + new Vector2(size.X - eased * panel, 0));

                // A solid background, so the list underneath does not show through the panel.
                var window = ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg];
                ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(window.X, window.Y, window.Z, 1f));
                if (ImGui.BeginChild("slideglam", new Vector2(panel, size.Y), true, flags))
                    DrawPanel(all);
                ImGui.EndChild();
                ImGui.PopStyleColor();
            }
        }

        ImGui.EndChild();
    }

    private void DrawCards()
    {
        DrawAdd();
        ImGui.Separator();
        DrawFilters();
        ImGui.Separator();

        var wishes = plugin.Database.Wishes();
        var rows = wishes
            .Select(w => plugin.Resolver.Wearable(w.ItemId))
            .OfType<GearInfo>()
            .Where(i => (filterGroup < 0 || (int)i.Gear == filterGroup)
                        && (filterText.Length == 0 || i.Name.Contains(filterText, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (wishes.Count == 0)
        {
            ImGui.TextWrapped("Your wish list is empty. Add items above, from a saved glam (\"Wish list\" on a piece), or by right-clicking an item in your inventory, the Market board or a recipe.");
            return;
        }

        if (rows.Count == 0)
        {
            ImGui.TextDisabled("Nothing matches this filter.");
            return;
        }

        plugin.Ownership.DrawSummary(wishes.Select(w => (IReadOnlyList<uint>)[w.ItemId]), "items on your wish list");
        if (ImGui.BeginChild("wishrows", Vector2.Zero, false))
        {
            if (filterGroup >= 0)
            {
                foreach (var item in rows.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
                    DrawRow(item);
            }
            else
            {
                foreach (var group in Groups)
                {
                    var inGroup = rows.Where(i => i.Gear == group).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
                    if (inGroup.Count == 0)
                        continue;
                    if (ImGui.CollapsingHeader($"{GroupName(group)} ({inGroup.Count})###g{(int)group}", ImGuiTreeNodeFlags.DefaultOpen))
                        foreach (var item in inGroup)
                            DrawRow(item);
                }
            }
        }

        ImGui.EndChild();
    }

    private void DrawAdd()
    {
        ImGui.SetNextItemWidth(320 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##add", "Add an item: type its name or item ID", ref addText, 100);
        ImGui.SameLine();
        if (ImGui.Button("Add copied names"))
            AddFromClipboard();
        Tooltip("Adds every item name or item ID in your clipboard, one per line.\nUnknown lines and non-wearable items are skipped.");

        var text = addText.Trim();
        if (text.Length >= 2)
        {
            var results = uint.TryParse(text, out var id)
                ? plugin.Resolver.Wearable(id) is { } byId ? [byId] : []
                : plugin.Resolver.Search(text).Take(10).ToList();

            if (ImGui.BeginChild("addresults", new Vector2(0, 150 * ImGuiHelpers.GlobalScale), true))
            {
                if (results.Count == 0)
                    ImGui.TextDisabled("No wearable item found.");
                var onList = plugin.Database.Wishes().Select(w => w.ItemId).ToHashSet();
                foreach (var item in results)
                {
                    var listed = onList.Contains(item.ItemId);
                    ImGui.BeginDisabled(listed);
                    if (ImGui.Selectable($"{item.Name}  -  {GroupName(item.Gear)}{(listed ? "  (on list)" : "")}##r{item.ItemId}"))
                    {
                        plugin.Database.AddWish(item.ItemId);
                        status = $"Added {item.Name}.";
                    }

                    ImGui.EndDisabled();
                }
            }

            ImGui.EndChild();
        }

        if (status.Length > 0)
            ImGui.TextWrapped(status);
    }

    private IReadOnlyList<Snapshot>? usedSnaps;
    private IReadOnlyList<ImportedGlam>? usedImports;
    private Dictionary<string, List<SetRef>> usedIndex = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A saved glam (snapped, or imported from Eorzea Collection) that contains an item.</summary>
    private readonly record struct SetRef(bool Snapped, int Id, string Label);

    /// <summary>The saved glams and imported outfits that contain an item, found by its name. Rebuilt when either list changes.</summary>
    private List<SetRef> UsedIn(string itemName)
    {
        var snaps = plugin.Database.All();
        var imports = plugin.Database.Imports();
        if (!ReferenceEquals(snaps, usedSnaps) || !ReferenceEquals(imports, usedImports))
        {
            usedSnaps = snaps;
            usedImports = imports;
            var index = new Dictionary<string, List<SetRef>>(StringComparer.OrdinalIgnoreCase);
            void Add(string name, SetRef set)
            {
                name = name.Trim();
                if (name.Length == 0)
                    return;
                if (!index.TryGetValue(name, out var list))
                    index[name] = list = [];
                if (!list.Contains(set))
                    list.Add(set);
            }

            foreach (var snap in snaps)
                foreach (var piece in snap.Pieces)
                    Add(piece.Name, new SetRef(true, snap.Id, $"Snapped glam: {snap.CharacterName} @ {snap.World}"));
            foreach (var glam in imports)
                foreach (var piece in glam.Pieces)
                    Add(piece.Name, new SetRef(false, glam.Id, $"Eorzea collection: {glam.Title}" + (glam.Author.Length > 0 ? $" by {glam.Author}" : "")));
            usedIndex = index;
        }

        return usedIndex.TryGetValue(itemName.Trim(), out var found) ? found : [];
    }

    /// <summary>A close button for the panel: a cross and the word Close, drawn without relying on any font symbol.</summary>
    private void DrawClose()
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (ImGui.Button("      Close##panelclose"))
            byGlam = false;
        Tooltip("Closes this panel.");

        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var drawList = ImGui.GetWindowDrawList();
        var colour = ImGui.GetColorU32(ImGuiCol.Text);
        var x = min.X + 14 * scale;
        var y = (min.Y + max.Y) / 2;
        var half = 4 * scale;
        drawList.AddLine(new Vector2(x - half, y - half), new Vector2(x + half, y + half), colour, 2 * scale);
        drawList.AddLine(new Vector2(x - half, y + half), new Vector2(x + half, y - half), colour, 2 * scale);
    }

    /// <summary>
    /// The side panel: a bar with the chosen item, then the saved glams that use it and the chosen glam. The wish list
    /// itself is already visible beside the panel, where clicking an item's name chooses it.
    /// </summary>
    private void DrawPanel(List<GearInfo> items)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (items.All(i => i.ItemId != selItem))
            selItem = items[0].ItemId;
        var sel = items.First(i => i.ItemId == selItem);

        DrawClose();
        ImGui.SameLine();
        Ui.Icon(sel.Icon, ImGui.GetFrameHeight());
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Accent, sel.Name);
        ImGui.SameLine();
        if (ImGui.SmallButton("Try on##bgtry"))
            Wearing.TryOnItem(sel.ItemId);
        ImGui.SameLine();
        if (ImGui.SmallButton("Copy##bgcopy"))
            ImGui.SetClipboardText(sel.Name);
        ImGui.SameLine();
        if (ImGui.SmallButton("Allagan Tools##bgat"))
            status = Plugin.Commands.ProcessCommand($"/moreinfo {sel.ItemId}") ? "" : "Allagan Tools is not installed or not enabled.";
        ImGui.SameLine();
        if (ImGui.SmallButton("Market board##bgmb"))
            status = Plugin.Commands.ProcessCommand($"/pmb {sel.ItemId}") ? "" : "The Market board plugin (/pmb) is not installed or not enabled.";
        ImGui.SameLine();
        if (ImGui.SmallButton("Remove##bgrm"))
        {
            plugin.Database.RemoveWish(sel.ItemId);
            status = $"Removed {sel.Name}.";
        }

        if (status.Length > 0)
            ImGui.TextWrapped(status);

        var users = UsedIn(sel.Name);
        if (users.Count == 0)
            selSet = null;
        else if (selSet is not { } current || !users.Contains(current))
        {
            selSet = users[0];
            select(users[0].Snapped, users[0].Id);
        }

        if (ImGui.BeginChild("bgsets", new Vector2(220 * scale, 0), true))
        {
            if (users.Count == 0)
                ImGui.TextWrapped("No snapped glam or Eorzea collection outfit uses this item.");
            foreach (var user in users)
            {
                var chosen = selSet is { } c && c == user;
                if (ImGui.Selectable($"{user.Label}##bs{user.Snapped}{user.Id}", chosen) && !chosen)
                {
                    selSet = user;
                    select(user.Snapped, user.Id);
                }
            }
        }

        ImGui.EndChild();
        ImGui.SameLine();

        if (ImGui.BeginChild("bgdetail", Vector2.Zero, true))
        {
            if (selSet is { } set && set.Snapped && plugin.Database.All().FirstOrDefault(s => s.Id == set.Id) is { } snap)
                drawSnapshot(snap);
            else if (selSet is { } other && !other.Snapped && plugin.Database.Imports().FirstOrDefault(g => g.Id == other.Id) is { } glam)
                drawImport(glam);
            else
                ImGui.TextDisabled("Pick a glam on the left.");
        }

        ImGui.EndChild();
    }

    private void DrawFilters()
    {
        ImGui.SetNextItemWidth(140 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("##slot", filterGroup < 0 ? "All slots" : GroupName(Groups[filterGroup])))
        {
            if (ImGui.Selectable("All slots", filterGroup < 0))
                filterGroup = -1;
            foreach (var group in Groups)
                if (ImGui.Selectable(GroupName(group), filterGroup == (int)group))
                    filterGroup = (int)group;
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##filter", "Filter by name", ref filterText, 100);
    }

    private void DrawRow(GearInfo item)
    {
        Ui.Card(() =>
        {
            Ui.Icon(item.Icon, 36 * ImGuiHelpers.GlobalScale);
            ImGui.SameLine();
            ImGui.BeginGroup();
            if (byGlam)
            {
                // With the panel open, the visible part of the list is how you choose which item it shows.
                if (ImGui.Selectable($"{item.Name}##pick{item.ItemId}", item.ItemId == selItem, ImGuiSelectableFlags.None, new Vector2(ImGui.CalcTextSize(item.Name).X, 0)))
                {
                    selItem = item.ItemId;
                    selSet = null;
                }
            }
            else
            {
                ImGui.TextUnformatted(item.Name);
            }

            ImGui.SameLine();
            plugin.Ownership.DrawStatus(item.ItemId);
            Ui.Tag(GroupName(item.Gear));
            ImGui.SameLine();

            if (ImGui.SmallButton($"Try on##try{item.ItemId}"))
                Wearing.TryOnItem(item.ItemId);
            Tooltip("Opens the Fitting room with this item.");
            ImGui.SameLine();
            if (ImGui.SmallButton($"Copy##copy{item.ItemId}"))
                ImGui.SetClipboardText(item.Name);
            Tooltip("Copies the item name.");
            ImGui.SameLine();
            if (ImGui.SmallButton($"Allagan Tools##at{item.ItemId}"))
                status = Plugin.Commands.ProcessCommand($"/moreinfo {item.ItemId}") ? "" : "Allagan Tools is not installed or not enabled.";
            Tooltip($"Opens the Allagan Tools item window for {item.Name}.");
            ImGui.SameLine();
            if (ImGui.SmallButton($"Market board##mb{item.ItemId}"))
                status = Plugin.Commands.ProcessCommand($"/pmb {item.ItemId}") ? "" : "The Market board plugin (/pmb) is not installed or not enabled.";
            Tooltip($"Opens {item.Name} in the Market board plugin (/pmb).");
            ImGui.SameLine();
            var users = UsedIn(item.Name);
            ImGui.BeginDisabled(users.Count == 0);
            if (ImGui.SmallButton($"Used in ({users.Count})##used{item.ItemId}"))
            {
                byGlam = true;
                selItem = item.ItemId;
                selSet = null;
            }

            ImGui.EndDisabled();
            Tooltip(users.Count == 0
                ? "No snapped glam or Eorzea collection outfit uses this item."
                : "Shows the snapped glams and Eorzea collection outfits that use this item.");

            ImGui.SameLine();
            if (ImGui.SmallButton($"Remove##rm{item.ItemId}"))
            {
                plugin.Database.RemoveWish(item.ItemId);
                status = $"Removed {item.Name}.";
            }

            if (plugin.Sources.For(item.ItemId) is { } sources)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Ui.Muted);
                ImGui.TextWrapped("Get it: " + string.Join("  |  ", sources));
                ImGui.PopStyleColor();
            }
            else
                ImGui.TextDisabled("Looking up where to get it...");

            // Already stored in the Glamour Dresser or Armoire: it only needs to stay on the list if you want it again.
            var stored = plugin.Ownership.Where(item.ItemId) & (Place.Dresser | Place.Armoire);
            if (stored != Place.None)
                ImGui.TextColored(Ui.Alike, $"Already in your {Ownership.Describe(stored).Replace(", ", " and ")}.");

            ImGui.EndGroup();
        });
    }

    private void AddFromClipboard()
    {
        var added = 0;
        var already = 0;
        var skipped = 0;
        foreach (var line in ImGui.GetClipboardText().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(500))
        {
            var item = uint.TryParse(line, out var id) ? plugin.Resolver.Wearable(id) : plugin.Resolver.WearableByName(line);
            if (item == null)
                skipped++;
            else if (plugin.Database.AddWish(item.ItemId))
                added++;
            else
                already++;
        }

        status = $"Added {added}, already on the list {already}, not recognised {skipped}.";
    }

    public static string GroupName(Gear group) => group switch
    {
        Gear.MainHand => "Main hand",
        Gear.OffHand => "Off hand",
        _ => group.ToString(),
    };

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }
}
