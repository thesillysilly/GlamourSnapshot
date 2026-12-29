using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GlamourSnapshot;

/// <summary>
/// The Flagged tab: every set whose items carry the red dot in the loot window, Market board and vendors, whether it was
/// flagged from a glam in this plugin or by another plugin through the flag API.
/// </summary>
internal sealed class FlaggedView
{
    private sealed record FlagSet(int Kind, int Id, string Name, string Chip, int Count);

    private readonly Plugin plugin;
    private readonly Action<int, int> open;
    private readonly HashSet<(int Kind, int Id)> expanded = [];

    /// <param name="open">Opens a flagged glam in its own tab (kind, id).</param>
    public FlaggedView(Plugin plugin, Action<int, int> open)
    {
        this.plugin = plugin;
        this.open = open;
    }

    public void Draw()
    {
        var sets = Collect();
        if (sets.Count == 0)
        {
            ImGui.TextDisabled("Nothing is flagged yet. Use Flag items on any glam, or flag items from another plugin.");
            return;
        }

        var total = plugin.Database.FlaggedItems().Count;
        ImGui.TextDisabled($"{total} item{(total == 1 ? "" : "s")} flagged across {sets.Count} set{(sets.Count == 1 ? "" : "s")}. "
            + "They get the red dot in the loot window, Market board and vendors.");
        ImGui.Spacing();

        if (!ImGui.BeginChild("flaggedlist", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        Section("From this plugin", sets.Where(s => s.Kind != FlagApi.ExternalKind).ToList());
        Section("From other plugins", sets.Where(s => s.Kind == FlagApi.ExternalKind).ToList());
        ImGui.EndChild();
    }

    private List<FlagSet> Collect()
    {
        var db = plugin.Database;
        var sets = new List<FlagSet>();

        var snapped = db.All();
        foreach (var id in db.FlagIds(0))
            if (snapped.FirstOrDefault(s => s.Id == id) is { } s)
                sets.Add(new FlagSet(0, id, s.CharacterName, "Snapped glam", db.FlagCount(0, id)));

        var outfits = db.Imports();
        foreach (var id in db.FlagIds(1))
            if (outfits.FirstOrDefault(g => g.Id == id) is { } g)
                sets.Add(new FlagSet(1, id, g.Title, "Eorzea collection", db.FlagCount(1, id)));

        var mine = db.MyGlams();
        foreach (var id in db.FlagIds(2))
            if (mine.FirstOrDefault(g => g.Id == id) is { } g)
                sets.Add(new FlagSet(2, id, g.Name, "My glam", db.FlagCount(2, id)));

        // Another plugin names its sets like "BisTracker:RPR:2.49 Relic": the part before the first colon is the plugin.
        foreach (var (id, name, count) in plugin.FlagApi.Sources())
        {
            var cut = name.IndexOf(':');
            var chip = cut > 0 ? name[..cut] : "Other plugin";
            var label = cut > 0 ? name[(cut + 1)..] : name;
            var inner = label.IndexOf(':');
            if (inner > 0)
                label = label[..inner] + ": " + label[(inner + 1)..];
            sets.Add(new FlagSet(FlagApi.ExternalKind, id, label.Length > 0 ? label : name, chip, count));
        }

        return sets;
    }

    private void Section(string title, List<FlagSet> sets)
    {
        if (sets.Count == 0)
            return;
        ImGui.TextColored(Ui.Accent, title);
        ImGui.Separator();
        foreach (var set in sets)
            DrawSet(set);
        ImGui.Spacing();
    }

    private void DrawSet(FlagSet set)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushID($"flag{set.Kind}:{set.Id}");
        Ui.Card(() =>
        {
            ImGui.TextUnformatted(set.Name);
            ImGui.SameLine();
            Ui.Tag(set.Chip);
            ImGui.SameLine();
            ImGui.TextDisabled($"{set.Count} item{(set.Count == 1 ? "" : "s")}");

            var key = (set.Kind, set.Id);
            var isOpen = expanded.Contains(key);
            if (ImGui.SmallButton(isOpen ? "Hide items" : "Show items"))
            {
                if (isOpen)
                    expanded.Remove(key);
                else
                    expanded.Add(key);
            }

            if (set.Kind != FlagApi.ExternalKind)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Open"))
                    open(set.Kind, set.Id);
            }

            ImGui.SameLine();
            if (ImGui.SmallButton("Stop flagging"))
            {
                if (set.Kind == FlagApi.ExternalKind)
                    plugin.FlagApi.Clear(set.Id);
                else
                    plugin.Database.SetFlags(set.Kind, set.Id, []);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(set.Kind == FlagApi.ExternalKind
                    ? "Removes the red dots for this set. The other plugin can flag it again."
                    : "Removes the red dots for this glam's items. The glam itself is kept.");

            if (!isOpen)
                return;

            ImGui.Spacing();
            foreach (var itemId in plugin.Database.FlagItemIds(set.Kind, set.Id))
            {
                var info = plugin.Resolver.Wearable(itemId);
                Ui.Icon(info?.Icon ?? 0, 20 * scale);
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(info?.Name ?? $"Item {itemId}");
            }
        });
        ImGui.PopID();
    }
}
