using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace GlamourSnapshot;

public sealed class MainWindow : Window
{
    private readonly Plugin plugin;
    private string search = "";
    private string note = "";
    private string status = "";
    private string dataStatus = "";
    private readonly FileDialogManager dialogs = new();
    private readonly DataExport dataExport;
    private string importStatus = "";
    private int selectedId;
    private readonly WishlistView wishlist;
    private readonly CollectionView collection;
    private readonly ShopsPanel shops;
    private readonly FlaggedView flagged;
    private string? requestedTab;

    public MainWindow(Plugin plugin)
        : base("Glamour Snapshot###GlamourSnapshot")
    {
        this.plugin = plugin;
        collection = new CollectionView(plugin);
        shops = new ShopsPanel(plugin);
        flagged = new FlaggedView(plugin, OpenFlagged);
        dataExport = new DataExport(plugin);
        wishlist = new WishlistView(plugin, SelectOnly, DrawDetail, collection.DrawSelected);
        Size = new Vector2(820, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose() => collection.Dispose();

    private void ImportFromClipboard()
    {
        if (!ShareCode.TryDecode(ImGui.GetClipboardText() ?? "", out var imported, out var error))
        {
            importStatus = error;
            return;
        }

        foreach (var piece in imported.Pieces)
            piece.Name = plugin.Resolver.Find(piece) is { Count: > 0 } matches ? matches[0].Name : "";
        plugin.Database.Add(imported);
        Select(imported.Id);
        importStatus = $"Imported {imported.CharacterName}'s glam.";
    }

    /// <summary>Picks a saved glam without switching tab, for views that show it somewhere else.</summary>
    private void SelectOnly(bool snapped, int id)
    {
        if (snapped)
            Select(id);
        else
            collection.Show(id);
    }

    /// <summary>Opens a flagged glam in its own tab. Kind 0 is a snapped glam, 1 an Eorzea outfit, 2 one of My glams.</summary>
    private void OpenFlagged(int kind, int id)
    {
        if (kind == 0)
        {
            Select(id);
            requestedTab = "Snapped glams";
        }
        else if (kind == 1)
        {
            collection.Show(id);
            requestedTab = "Eorzea collection";
        }
        else if (kind == 2)
            plugin.MyGlams.Show(id);
    }

    private ImGuiTabItemFlags TabFlags(string name) => requestedTab == name ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;

    public void Select(int id)
    {
        selectedId = id;
        status = "";
        note = plugin.Database.All().FirstOrDefault(s => s.Id == id)?.Note ?? "";
    }

    private void DrawSettings()
    {
        var version = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "unknown";

        ImGui.TextColored(Ui.Accent, "About");
        ImGui.Separator();
        ImGui.TextUnformatted("Glamour Snapshot");
        ImGui.TextUnformatted($"Version {version}");
        ImGui.Spacing();
        ImGui.TextWrapped("Saves glamours you see on other players and outfits from Eorzea collection to a database on this computer.");
        ImGui.Spacing();
        ImGui.TextWrapped("Your saved glams, wish list and photos stay on this computer. The only thing that goes online is fetching a link in the Eorzea collection tab.");
        ImGui.Spacing();
        ImGui.TextDisabled("Saved data folder");
        ImGui.TextWrapped(plugin.DataFolder);

        ImGui.Spacing();
        ImGui.TextColored(Ui.Accent, "Wish list markers");
        ImGui.Separator();
        ImGui.TextDisabled("A red dot on wish list items. It only reads what the window shows, on this computer.");
        var loot = plugin.Markers.Loot;
        if (ImGui.Checkbox("Loot window", ref loot))
            plugin.Markers.Loot = loot;
        var market = plugin.Markers.Market;
        if (ImGui.Checkbox("Market board", ref market))
            plugin.Markers.Market = market;
        var vendors = plugin.Markers.Vendors;
        if (ImGui.Checkbox("Vendors", ref vendors))
            plugin.Markers.Vendors = vendors;

        ImGui.Spacing();
        ImGui.TextColored(Ui.Accent, "Reminders");
        ImGui.Separator();
        var reminder = plugin.Markers.Reminder;
        if (ImGui.Checkbox("Chat reminder for wish list drops", ref reminder))
            plugin.Markers.Reminder = reminder;
        ImGui.TextDisabled("Says a line in chat when a wish list item, or a coffer that can hold one, is in the loot window. Only you see it.");

        ImGui.Spacing();
        ImGui.TextColored(Ui.Accent, "Your data");
        ImGui.Separator();
        ImGui.TextDisabled("Everything, with photos, in one zip file.");
        if (ImGui.Button("Export zip..."))
            dialogs.SaveFileDialog("Export zip", ".zip", "GlamourSnapshot-backup", ".zip", (ok, path) => Transfer(ok, path, dataExport.Export));
        ImGui.SameLine();
        if (ImGui.Button("Import zip..."))
            dialogs.OpenFileDialog("Import a zip file", ".zip", (ok, path) => Transfer(ok, path, dataExport.Import));
        ImGui.Spacing();
        ImGui.TextDisabled("Everything as plain text (JSON), without photos.");
        if (ImGui.Button("Export JSON..."))
            dialogs.SaveFileDialog("Export JSON", ".json", "GlamourSnapshot-data", ".json", (ok, path) => Transfer(ok, path, dataExport.ExportJson));
        ImGui.SameLine();
        if (ImGui.Button("Import JSON..."))
            dialogs.OpenFileDialog("Import JSON", ".json", (ok, path) => Transfer(ok, path, dataExport.ImportJson));
        if (dataStatus.Length > 0)
            ImGui.TextWrapped(dataStatus);
    }

    private void Transfer(bool ok, string path, Func<string, string> run)
    {
        if (!ok || path.Length == 0)
            return;
        try
        {
            dataStatus = run(path);
        }
        catch (Exception e)
        {
            dataStatus = "That did not work: " + e.Message;
        }
    }

    public override void Draw()
    {
        dialogs.Draw();
        using var style = Ui.Style();
        if (!ImGui.BeginTabBar("##tabs"))
            return;

        if (ImGui.BeginTabItem("Snapped glams", TabFlags("Snapped glams")))
        {
            shops.Draw(DrawSnapshots);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Eorzea collection", TabFlags("Eorzea collection")))
        {
            collection.Draw();
            ImGui.EndTabItem();
        }

        var openMine = plugin.MyGlams.OpenRequested;
        plugin.MyGlams.OpenRequested = false;
        if (ImGui.BeginTabItem("My glams", openMine ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
        {
            plugin.MyGlams.Draw();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Wish list"))
        {
            wishlist.Draw();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Flagged"))
        {
            flagged.Draw();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Settings"))
        {
            DrawSettings();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
        requestedTab = null;
    }

    private void DrawSnapshots()
    {
        var all = plugin.Database.All();
        var scale = ImGuiHelpers.GlobalScale;

        if (ImGui.BeginChild("list", new Vector2(230 * scale, 0), true))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##search", "Name, world, item or note", ref search, 100);
            if (ImGui.Button("Import share code", new Vector2(-1, 0)))
                ImportFromClipboard();
            Tooltip("Copy a share code a friend sent you (it starts with GS1-), then click this.");
            if (importStatus.Length > 0)
                ImGui.TextWrapped(importStatus);
            ImGui.Separator();

            var shown = all.Where(Matches).ToList();
            if (search.Length > 0)
                ImGui.TextDisabled($"{shown.Count} of {all.Count} match");
            foreach (var s in shown)
            {
                var found = search.Length == 0 ? null : s.Pieces.FirstOrDefault(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))?.Name;
                if (Ui.ListCard($"s{s.Id}", s.CharacterName, $"{s.World} · {s.CapturedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}",
                        found == null ? null : $"Has: {found}", s.Id == selectedId, s.Favorite))
                    Select(s.Id);
            }
        }

        ImGui.EndChild();
        ImGui.SameLine();

        if (ImGui.BeginChild("detail", Vector2.Zero, true))
        {
            var selected = all.FirstOrDefault(s => s.Id == selectedId);
            if (selected != null)
                DrawDetail(selected);
            else if (all.Count == 0)
                ImGui.TextWrapped("Nothing saved yet. Right-click a player and choose \"Save glamour\", or target one and type /glamsnap save.");
            else
                ImGui.TextUnformatted("Pick a character on the left.");
        }

        ImGui.EndChild();
    }

    private bool Matches(Snapshot s)
    {
        bool Has(string text) => text.Contains(search, StringComparison.OrdinalIgnoreCase);
        return search.Length == 0 || Has(s.CharacterName) || Has(s.World) || Has(s.Note) || s.Pieces.Any(p => Has(p.Name));
    }

    private void DrawDetail(Snapshot s)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Ui.Accent, $"{s.CharacterName} @ {s.World}");
        ImGui.TextDisabled($"{s.Job}  saved {s.CapturedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}");

        if (Ui.Primary("Try on"))
            Wearing.TryOn(s, plugin.Resolver);

        Tooltip("Opens the game's Fitting room with these items.");
        ImGui.SameLine();
        if (ImGui.Button("Apply with Glamourer"))
            status = Wearing.ApplyWithGlamourer(s, plugin.Resolver);
        Tooltip("Dresses your own character. Only you can see it. Revert in Glamourer.\nSlots the saved player had empty are left as they are.");
        ImGui.SameLine();
        if (ImGui.Button("Copy names"))
            ImGui.SetClipboardText(AsText(s));
        ImGui.SameLine();
        if (ImGui.Button("Copy share code"))
        {
            ImGui.SetClipboardText(ShareCode.Encode(s));
            status = "Share code copied. Paste it to a friend in chat or Discord.";
        }

        Tooltip("One line of text a friend can import. Contains the character name, world, job, items and dyes.\nNo photo and no note. Nothing is sent anywhere by the plugin.");
        ImGui.SameLine();
        if (ImGui.Button(s.Favorite ? "Unfavorite" : "Favorite"))
            plugin.Database.SetFavorite(0, s.Id, !s.Favorite);
        Tooltip("Pins this glam to the top of the list.");
        ImGui.SameLine();
        if (ImGui.Button("Copy to My glams"))
        {
            var found = s.Pieces.Select(p => (Piece: p, Item: plugin.Resolver.Find(p) is { Count: > 0 } m ? m[0].ItemId : 0u)).ToList();
            var items = found.Where(f => f.Item != 0 && plugin.Resolver.Wearable(f.Item) != null)
                .Select(f => (plugin.Resolver.Wearable(f.Item)!.Gear, f.Item, f.Piece.Dye1, f.Piece.Dye2)).ToList();
            plugin.MyGlams.AddCopy(s.CharacterName, "Copied from a snapped glam", items);
            status = items.Count == found.Count ? "" : $"Copied. {found.Count - items.Count} piece(s) with no known item were left out.";
        }

        Tooltip("Saves a copy of this glam in My glams, with the same name, so you can swap items and dyes by hand.");
        ImGui.SameLine();
        Ui.FlagButton(plugin, 0, s.Id, () => s.Pieces.Select(p => plugin.Resolver.Find(p) is { Count: > 0 } m ? m[0].ItemId : 0u));
        ImGui.SameLine();
        if (ImGui.Button("Retake photo"))
        {
            var player = plugin.FindPlayer(s.CharacterName, s.World);
            if (player == null)
                status = "That player is not nearby.";
            else
            {
                plugin.Photographer.Take(s.Id, player.GameObjectId);
                status = "Taking a new photo (the saved items stay as they were).";
            }
        }

        ImGui.SameLine();
        var confirm = ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!confirm);
        var delete = ImGui.Button("Delete");
        ImGui.EndDisabled();
        if (!confirm && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Hold Ctrl to delete.");

        if (delete)
        {
            plugin.Database.Delete(s.Id);
            plugin.Photographer.Delete(s.PhotoFile);
            selectedId = 0;
            return;
        }

        if (status.Length > 0)
            ImGui.TextWrapped(status);

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint($"##note{s.Id}", "Add a note...", ref note, 500))
            plugin.Database.SetNote(s.Id, note);
        ImGui.Separator();

        if (s.PhotoFile.Length > 0)
        {
            var photo = Plugin.Textures.GetFromFileAbsolute(plugin.Photographer.PathOf(s.PhotoFile)).GetWrapOrDefault();
            if (photo != null)
            {
                var width = 240 * scale;
                var fit = MathF.Min(width / photo.Width, 400 * scale / photo.Height);
                ImGui.BeginGroup();
                ImGui.Image(photo.Handle, new Vector2(photo.Width, photo.Height) * fit);
                if (ImGui.SmallButton($"Show in folder##photo{s.Id}"))
                    plugin.Photographer.Reveal(s.PhotoFile);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(plugin.Photographer.PathOf(s.PhotoFile));
                ImGui.EndGroup();
                ImGui.SameLine();
            }
        }

        // The header, the photo and the owned count stay in place; only the item list scrolls.
        ImGui.BeginGroup();
        plugin.Ownership.DrawSummary(s.Pieces.Select(p => (IReadOnlyList<uint>)plugin.Resolver.Find(p).Select(m => m.ItemId).ToList()), "pieces of this glam");
        if (ImGui.BeginChild($"pieces{s.Id}", Vector2.Zero, false))
        {
            foreach (var slot in Enum.GetValues<Slot>())
                DrawPiece(s, slot, s.Pieces.FirstOrDefault(p => p.Slot == slot));
        }

        ImGui.EndChild();
        ImGui.EndGroup();
    }

    private void DrawPiece(Snapshot s, Slot slot, Piece? piece)
    {
        var iconSize = new Vector2(36 * ImGuiHelpers.GlobalScale);
        IReadOnlyList<ItemMatch> matches = piece == null ? [] : plugin.Resolver.Find(piece);

        void Body()
        {

        if (matches.Count > 0)
            Ui.Icon(matches[0].Icon, iconSize.X);
        else
            ImGui.Dummy(iconSize);

        ImGui.SameLine();
        ImGui.BeginGroup();
        if (piece == null)
        {
            ImGui.TextDisabled($"{SlotName(slot)}: empty");
        }
        else
        {
            var itemName = matches.Count > 0 ? matches[0].Name : $"Unknown model {piece.Model}-{piece.Variant}";
            if (search.Length > 0 && itemName.Contains(search, StringComparison.OrdinalIgnoreCase))
                ImGui.TextColored(Ui.Accent, itemName);
            else
                ImGui.TextUnformatted(itemName);
            if (matches.Count > 1)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"(+{matches.Count - 1} alike)");
                Tooltip("These items look identical:\n" + string.Join("\n", matches.Skip(1).Take(20).Select(m => m.Name)));
            }

            if (matches.Count > 0)
            {
                ImGui.SameLine();
                plugin.Ownership.DrawStatus(matches.Select(m => m.ItemId).ToList());
            }

            Ui.Tag(piece.Hidden ? $"{SlotName(slot)} (hidden)" : SlotName(slot));
            DrawDye(piece.Dye1);
            DrawDye(piece.Dye2);

            if (ImGui.SmallButton($"Try on##try{slot}"))
                status = Wearing.TryOnPiece(piece, plugin.Resolver) ? "" : "No known item for that piece, so it can't be tried on.";
            Tooltip("Opens the Fitting room with just this piece.");
            ImGui.SameLine();
            if (ImGui.SmallButton($"Copy##copy{slot}"))
                ImGui.SetClipboardText(PieceText(piece));
            Tooltip("Copies this piece's name and dyes.");
            if (matches.Count > 0)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"Allagan Tools##at{slot}"))
                    status = Plugin.Commands.ProcessCommand($"/moreinfo {matches[0].ItemId}")
                        ? ""
                        : "Allagan Tools is not installed or not enabled.";
                Tooltip($"Opens the Allagan Tools item window for {matches[0].Name}.");
                ImGui.SameLine();
                if (ImGui.SmallButton($"Market board##mb{slot}"))
                    status = Plugin.Commands.ProcessCommand($"/pmb {matches[0].ItemId}")
                        ? ""
                        : "The Market board plugin (/pmb) is not installed or not enabled.";
                Tooltip($"Opens {matches[0].Name} in the Market board plugin (/pmb).");
                shops.Button(matches[0].ItemId, $"s{slot}");
                ImGui.SameLine();
                var listed = plugin.Database.Wishes().Any(w => w.ItemId == matches[0].ItemId);
                ImGui.BeginDisabled(listed);
                if (ImGui.SmallButton($"{(listed ? "On wish list" : "Wish list")}##wish{slot}"))
                    status = plugin.Database.AddWish(matches[0].ItemId) ? $"Added {matches[0].Name} to your wish list." : "";
                ImGui.EndDisabled();
                Tooltip("Adds this item to your wish list.");
                Ui.GetIt(plugin.Sources, matches[0].ItemId);
            }
        }

        ImGui.EndGroup();
        }

        Ui.Card(Body);
    }

    private void DrawDye(byte id) => Ui.Dye(plugin.Resolver.Dye(id));

    private string PieceText(Piece p)
    {
        var dyes = new[] { plugin.Resolver.Dye(p.Dye1)?.Name, plugin.Resolver.Dye(p.Dye2)?.Name }.Where(n => n != null).ToList();
        var name = plugin.Resolver.Find(p) is { Count: > 0 } m ? m[0].Name : (p.Name.Length > 0 ? p.Name : "unknown");
        return $"{SlotName(p.Slot)}: {name}" + (dyes.Count > 0 ? $" ({string.Join(", ", dyes)})" : "");
    }

    private string AsText(Snapshot s)
    {
        var text = new StringBuilder($"{s.CharacterName} @ {s.World}\n");
        foreach (var p in s.Pieces)
        {
            text.Append(PieceText(p)).Append('\n');
        }

        return text.ToString();
    }

    private static string SlotName(Slot slot) => slot switch
    {
        Slot.MainHand => "Main hand",
        Slot.OffHand => "Off hand",
        Slot.RightRing => "Right ring",
        Slot.LeftRing => "Left ring",
        _ => slot.ToString(),
    };

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }
}
