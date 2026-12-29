using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace GlamourSnapshot;

/// <summary>
/// The My glams tab: looks you saved from what you wear, a glamour plate or the Fitting Room, or built slot by slot.
/// Like the other tabs, but with no photo and no wish list button (you already own the pieces). It also draws a small
/// "Save look" panel under the game's Fitting Room window.
/// </summary>
internal sealed unsafe class MyGlamsView(Plugin plugin)
{
    private static readonly Slot[] Slots =
    [
        Slot.MainHand, Slot.OffHand, Slot.Head, Slot.Body, Slot.Hands, Slot.Legs, Slot.Feet,
        Slot.Ears, Slot.Neck, Slot.Wrists, Slot.RightRing, Slot.LeftRing,
    ];

    private readonly ShopsPanel shops = new(plugin);
    private string search = "";
    private string name = "";
    private string note = "";
    private string status = "";
    private int selectedId;
    private int loadedFor = -1;
    private bool hideUnused = true;

    // Saving the current look.
    private string newName = "";
    private int source;

    // Building by hand.
    private MyGlam? draft;
    private Slot pickSlot;
    private string pickSearch = "";
    private bool openPicker;

    // The panel under the Fitting Room.
    private bool naming;
    private string fittingName = "";
    private string fittingStatus = "";

    private static string[] SourceNames { get; } =
        ["Current", "Fitting room", .. Enumerable.Range(1, LookReader.PlateCount).Select(i => $"Plate {i}")];

    public void Draw() => shops.Draw(DrawContent);

    private void DrawContent()
    {
        var all = plugin.Database.MyGlams();
        var scale = ImGuiHelpers.GlobalScale;

        if (ImGui.BeginChild("minelist", new Vector2(230 * scale, 0), true))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##minesearch", "Name, item or note", ref search, 100);
            if (ImGui.Button("Save look", new Vector2(-1, 0)))
            {
                newName = "";
                ImGui.OpenPopup("savelook");
            }

            Tooltip("Saves your current look, the Fitting room or a glamour plate.");
            if (ImGui.Button("New glam", new Vector2(-1, 0)))
                StartDraft(new MyGlam { Name = "New glam", Source = "Built by hand" });
            Tooltip("Pick the item and dyes for each slot.");
            DrawSavePopup();
            ImGui.Separator();

            var shown = all.Where(Matches).ToList();
            if (search.Length > 0)
                ImGui.TextDisabled($"{shown.Count} of {all.Count} match");
            foreach (var glam in shown)
            {
                var found = search.Length == 0 ? null : glam.Pieces.Select(p => plugin.Resolver.Wearable(p.ItemId)?.Name)
                    .FirstOrDefault(n => n != null && n.Contains(search, StringComparison.OrdinalIgnoreCase));
                if (Ui.ListCard($"m{glam.Id}", glam.Name, $"{glam.Pieces.Count} pieces · {glam.SavedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}",
                        found == null ? null : $"Has: {found}", glam.Id == selectedId && draft == null, glam.Favorite))
                {
                    selectedId = glam.Id;
                    draft = null;
                }
            }
        }

        ImGui.EndChild();
        ImGui.SameLine();

        if (ImGui.BeginChild("minedetail", Vector2.Zero, true))
        {
            if (draft != null)
                DrawBuilder();
            else if (all.FirstOrDefault(g => g.Id == selectedId) is { } selected)
                DrawDetail(selected);
            else if (all.Count == 0)
                ImGui.TextWrapped("Nothing here yet. Press \"Save look\" to save your current look, or \"New glam\" to build one.");
            else
                ImGui.TextUnformatted("Pick a glam on the left.");
        }

        ImGui.EndChild();
    }

    private bool Matches(MyGlam glam)
    {
        bool Has(string text) => text.Contains(search, StringComparison.OrdinalIgnoreCase);
        return search.Length == 0 || Has(glam.Name) || Has(glam.Note)
            || glam.Pieces.Any(p => plugin.Resolver.Wearable(p.ItemId) is { } item && Has(item.Name));
    }

    private List<MyPiece> Read(int choice) => choice switch
    {
        0 => LookReader.Worn(plugin.Resolver),
        1 => LookReader.FittingRoom(plugin.Resolver),
        _ => LookReader.GlamourPlate(plugin.Resolver, choice - 2),
    };

    private void DrawSavePopup()
    {
        if (!ImGui.BeginPopup("savelook"))
            return;

        ImGui.TextColored(Ui.Accent, "Save look");
        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##newname", "Name it", ref newName, 100);
        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("##source", SourceNames[source]))
        {
            for (var i = 0; i < SourceNames.Length; i++)
                if (ImGui.Selectable(SourceNames[i], i == source))
                    source = i;
            ImGui.EndCombo();
        }

        if (Ui.Primary("Save"))
        {
            var pieces = Read(source);
            if (pieces.Count == 0)
                status = "Nothing found. Open your glamour plates once, or open the Fitting room.";
            else
            {
                var saved = plugin.Database.AddMine(new MyGlam
                {
                    Name = newName.Trim().Length > 0 ? newName.Trim() : SourceNames[source],
                    Source = SourceNames[source],
                    SavedAtUtc = DateTime.UtcNow,
                    Pieces = pieces,
                });
                selectedId = saved.Id;
                draft = null;
                status = $"Saved {pieces.Count} pieces.";
                ImGui.CloseCurrentPopup();
            }
        }

        if (status.Length > 0)
            ImGui.TextWrapped(status);
        ImGui.EndPopup();
    }

    private void DrawDetail(MyGlam glam)
    {
        if (loadedFor != glam.Id)
        {
            name = glam.Name;
            note = glam.Note;
            loadedFor = glam.Id;
        }

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputText($"##rename{glam.Id}", ref name, 100))
        {
            glam.Name = name;
            plugin.Database.SaveMine(glam);
        }

        Tooltip("Click to rename.");
        ImGui.TextDisabled($"{SourceLabel(glam.Source)}   saved {glam.SavedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}");
        plugin.Ownership.DrawSummary(glam.Pieces.Select(p => (IReadOnlyList<uint>)[p.ItemId]), "pieces of this glam");

        if (Ui.Primary("Try on all"))
            Wearing.TryOnSet(glam.Pieces.Select(p => (p.ItemId, p.Dye1, p.Dye2)), plugin.Resolver, hideUnused);
        Tooltip("Puts every piece, with its dyes, into the Fitting room as one outfit.");
        ImGui.SameLine();
        ImGui.Checkbox("Hide unused slots", ref hideUnused);
        ImGui.SameLine();
        if (ImGui.Button("Edit"))
            StartDraft(glam);
        ImGui.SameLine();
        if (ImGui.Button(glam.Favorite ? "Unfavorite" : "Favorite"))
            plugin.Database.SetFavorite(2, glam.Id, !glam.Favorite);
        ImGui.SameLine();
        Ui.FlagButton(plugin, 2, glam.Id, () => glam.Pieces.Select(p => p.ItemId));
        ImGui.SameLine();
        if (ImGui.Button("Copy list"))
            ImGui.SetClipboardText(string.Join("\n", glam.Pieces.Select(PieceText)));
        ImGui.SameLine();
        if (ImGui.Button("Copy share code"))
        {
            ImGui.SetClipboardText(CollectionShareCode.Encode(new SharedGlam(glam.Name, "", "",
                glam.Pieces.Select(p => new SharedPiece(p.ItemId, SlotName(p.Slot).ToUpperInvariant(), plugin.Resolver.Wearable(p.ItemId)?.Name ?? "", p.Dye1, p.Dye2)).ToList())));
            status = "Share code copied. A friend can paste it with Import share code on the Eorzea collection tab.";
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
            plugin.Database.DeleteMine(glam.Id);
            selectedId = 0;
            return;
        }

        if (status.Length > 0)
            ImGui.TextWrapped(status);

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint($"##minenote{glam.Id}", "Add a note...", ref note, 500))
        {
            glam.Note = note;
            plugin.Database.SaveMine(glam);
        }

        ImGui.Separator();
        if (ImGui.BeginChild("minerows", Vector2.Zero, false))
        {
            ImGui.BeginGroup();
            foreach (var piece in glam.Pieces.OrderBy(p => p.Slot))
                DrawRow(piece);
            ImGui.EndGroup();
        }

        ImGui.EndChild();
    }

    private void DrawRow(MyPiece piece)
    {
        var item = plugin.Resolver.Wearable(piece.ItemId);
        var id = $"{piece.Slot}{piece.ItemId}";
        Ui.Card(() =>
        {
            Ui.Icon(item?.Icon ?? 0, 36 * ImGuiHelpers.GlobalScale);
            ImGui.SameLine();
            ImGui.BeginGroup();
            if (search.Length > 0 && item != null && item.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                ImGui.TextColored(Ui.Accent, item.Name);
            else
                ImGui.TextUnformatted(item?.Name ?? $"Item {piece.ItemId}");
            ImGui.SameLine();
            plugin.Ownership.DrawStatus(piece.ItemId);

            Ui.Tag(SlotName(piece.Slot));
            Ui.Dye(plugin.Resolver.Dye(piece.Dye1));
            Ui.Dye(plugin.Resolver.Dye(piece.Dye2));

            if (ImGui.SmallButton($"Try on##try{id}"))
                Wearing.TryOnItem(piece.ItemId, piece.Dye1, piece.Dye2);
            ImGui.SameLine();
            if (ImGui.SmallButton($"Copy##copy{id}"))
                ImGui.SetClipboardText(PieceText(piece));
            ImGui.SameLine();
            if (ImGui.SmallButton($"Allagan Tools##at{id}"))
                status = Plugin.Commands.ProcessCommand($"/moreinfo {piece.ItemId}") ? "" : "Allagan Tools is not installed or not enabled.";
            ImGui.SameLine();
            if (ImGui.SmallButton($"Market board##mb{id}"))
                status = Plugin.Commands.ProcessCommand($"/pmb {piece.ItemId}") ? "" : "The Market board plugin (/pmb) is not installed or not enabled.";
            shops.Button(piece.ItemId, id);
            Ui.GetIt(plugin.Sources, piece.ItemId);
            ImGui.EndGroup();
        });
    }

    private void StartDraft(MyGlam from)
    {
        draft = new MyGlam
        {
            Id = from.Id,
            Name = from.Name,
            Note = from.Note,
            Source = from.Source,
            SavedAtUtc = from.SavedAtUtc,
            Pieces = from.Pieces.Select(p => new MyPiece { Slot = p.Slot, ItemId = p.ItemId, Dye1 = p.Dye1, Dye2 = p.Dye2 }).ToList(),
        };
    }

    /// <summary>The builder: one row per slot with an item search and two dyes.</summary>
    private void DrawBuilder()
    {
        var glam = draft!;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Ui.Accent, glam.Id == 0 ? "New glam" : "Edit glam");
        ImGui.SetNextItemWidth(-1);
        var draftName = glam.Name;
        if (ImGui.InputTextWithHint("##draftname", "Name it", ref draftName, 100))
            glam.Name = draftName;

        if (Ui.Primary("Save"))
        {
            glam.Name = glam.Name.Trim().Length > 0 ? glam.Name.Trim() : "My glam";
            glam.Pieces = glam.Pieces.Where(p => p.ItemId != 0).ToList();
            if (glam.Id == 0)
            {
                glam.SavedAtUtc = DateTime.UtcNow;
                selectedId = plugin.Database.AddMine(glam).Id;
            }
            else
            {
                plugin.Database.SaveMine(glam);
                selectedId = glam.Id;
            }

            loadedFor = -1;
            draft = null;
            return;
        }

        ImGui.SameLine();
        if (ImGui.Button("Try on all"))
            Wearing.TryOnSet(glam.Pieces.Where(p => p.ItemId != 0).Select(p => (p.ItemId, p.Dye1, p.Dye2)), plugin.Resolver, hideUnused);
        ImGui.SameLine();
        ImGui.Checkbox("Hide unused slots", ref hideUnused);
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            draft = null;
            return;
        }

        ImGui.Separator();
        if (ImGui.BeginChild("builderrows", Vector2.Zero, false))
        {
            foreach (var slot in Slots)
            {
                ImGui.PushID((int)slot);
                var piece = glam.Pieces.FirstOrDefault(p => p.Slot == slot);
                var item = piece == null ? null : plugin.Resolver.Wearable(piece.ItemId);

                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(SlotName(slot).PadRight(12));
                ImGui.SameLine(88 * scale);
                Ui.Icon(item?.Icon ?? 0, 28 * scale);
                ImGui.SameLine();
                if (ImGui.Button((item?.Name ?? "Choose an item...") + "##pick", new Vector2(260 * scale, 0)))
                {
                    pickSlot = slot;
                    pickSearch = "";
                    openPicker = true;
                }

                if (piece != null)
                {
                    ImGui.SameLine();
                    var dye1 = piece.Dye1;
                    DyeCombo("##d1", ref dye1);
                    piece.Dye1 = dye1;
                    ImGui.SameLine();
                    var dye2 = piece.Dye2;
                    DyeCombo("##d2", ref dye2);
                    piece.Dye2 = dye2;
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Clear"))
                        glam.Pieces.Remove(piece);
                }

                ImGui.PopID();
            }

            if (openPicker)
            {
                openPicker = false;
                ImGui.OpenPopup("pickitem");
            }

            DrawPicker(glam);
        }

        ImGui.EndChild();
    }

    private void DrawPicker(MyGlam glam)
    {
        if (!ImGui.BeginPopup("pickitem"))
            return;

        ImGui.TextColored(Ui.Accent, SlotName(pickSlot));
        ImGui.SetNextItemWidth(300 * ImGuiHelpers.GlobalScale);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        ImGui.InputTextWithHint("##pickfind", "Type part of an item name", ref pickSearch, 60);

        if (pickSearch.Trim().Length < 2)
        {
            ImGui.TextDisabled("Type at least two letters.");
        }
        else
        {
            var gear = GearOf(pickSlot);
            var hits = plugin.Resolver.Search(pickSearch.Trim()).Where(g => g.Gear == gear).Take(40).ToList();
            if (hits.Count == 0)
                ImGui.TextDisabled("No item found for this slot.");
            foreach (var hit in hits)
            {
                // Icon on the left, the name centred beside it.
                var icon = 28 * ImGuiHelpers.GlobalScale;
                var top = ImGui.GetCursorPosY();
                Ui.Icon(hit.Icon, icon);
                ImGui.SameLine();
                ImGui.SetCursorPosY(top + (icon - ImGui.GetTextLineHeight()) / 2);
                var chosen = ImGui.Selectable($"{hit.Name}##hit{hit.ItemId}", false, ImGuiSelectableFlags.None, new Vector2(300 * ImGuiHelpers.GlobalScale, 0));
                ImGui.SetCursorPosY(top + icon + ImGui.GetStyle().ItemSpacing.Y);
                if (!chosen)
                    continue;
                var piece = glam.Pieces.FirstOrDefault(p => p.Slot == pickSlot);
                if (piece == null)
                    glam.Pieces.Add(piece = new MyPiece { Slot = pickSlot });
                piece.ItemId = hit.ItemId;
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndPopup();
    }

    private void DyeCombo(string id, ref byte value)
    {
        ImGui.SetNextItemWidth(130 * ImGuiHelpers.GlobalScale);
        if (!ImGui.BeginCombo(id, plugin.Resolver.Dye(value)?.Name ?? "No dye"))
            return;

        if (ImGui.Selectable("No dye", value == 0))
            value = 0;
        foreach (var dye in plugin.Resolver.Dyes())
            if (ImGui.Selectable($"{dye.Name}##dye{dye.Id}", dye.Id == value))
                value = dye.Id;
        ImGui.EndCombo();
    }

    /// <summary>The small panel under the game's Fitting Room window with a button that saves its current look.</summary>
    public void DrawFittingPanel()
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("Tryon").Address;
        if (addon == null || !addon->IsVisible)
        {
            naming = false;
            fittingStatus = "";
            return;
        }

        using var style = Ui.Style();
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowPos(new Vector2(addon->X, addon->Y + addon->GetScaledHeight(true) + 4 * scale));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav;
        if (!ImGui.Begin("##glamsnap-fitting", flags))
        {
            ImGui.End();
            return;
        }

        ImGui.TextColored(Ui.Accent, "Glamour Snapshot");
        if (!naming)
        {
            if (Ui.Primary("Save look"))
            {
                naming = true;
                fittingName = "";
                fittingStatus = "";
            }
        }
        else
        {
            ImGui.SetNextItemWidth(200 * scale);
            ImGui.InputTextWithHint("##fitname", "Name it", ref fittingName, 100);
            if (Ui.Primary("Save"))
            {
                var pieces = LookReader.FittingRoom(plugin.Resolver);
                if (pieces.Count == 0)
                    fittingStatus = "Nothing found.";
                else
                {
                    plugin.Database.AddMine(new MyGlam
                    {
                        Name = fittingName.Trim().Length > 0 ? fittingName.Trim() : "Fitting room",
                        Source = "Fitting room",
                        SavedAtUtc = DateTime.UtcNow,
                        Pieces = pieces,
                    });
                    fittingStatus = $"Saved {pieces.Count} pieces to My glams.";
                    naming = false;
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                naming = false;
        }

        if (fittingStatus.Length > 0)
            ImGui.TextDisabled(fittingStatus);
        ImGui.End();
    }

    /// <summary>Glams saved by earlier versions carry the old, longer source names.</summary>
    private static string SourceLabel(string source) => source switch
    {
        "What I am wearing now" => "Current",
        "What the Fitting Room shows" or "Fitting Room" => "Fitting room",
        _ when source.StartsWith("Glamour plate ") => "Plate " + source["Glamour plate ".Length..],
        _ => source,
    };

    /// <summary>Selects a glam and switches to this tab.</summary>
    public void Show(int id)
    {
        selectedId = id;
        draft = null;
        OpenRequested = true;
    }

    /// <summary>Set when a glam was just copied here, so the window can switch to this tab once.</summary>
    public bool OpenRequested { get; set; }

    /// <summary>Saves a copy of another glam as a glam of your own, under the same name, and selects it.</summary>
    public void AddCopy(string name, string source, IEnumerable<(Gear Gear, uint ItemId, byte Dye1, byte Dye2)> pieces)
    {
        var rings = 0;
        var list = new List<MyPiece>();
        foreach (var (gear, itemId, dye1, dye2) in pieces)
        {
            var slot = gear == Gear.Ring ? (rings++ == 0 ? Slot.RightRing : Slot.LeftRing) : (Slot)(int)gear;
            if (rings > 2 || list.Any(p => p.Slot == slot))
                continue;
            list.Add(new MyPiece { Slot = slot, ItemId = itemId, Dye1 = dye1, Dye2 = dye2 });
        }

        var saved = plugin.Database.AddMine(new MyGlam { Name = name, Source = source, SavedAtUtc = DateTime.UtcNow, Pieces = list });
        selectedId = saved.Id;
        draft = null;
        search = "";
        OpenRequested = true;
    }

    private static Gear GearOf(Slot slot) => slot switch
    {
        Slot.MainHand => Gear.MainHand,
        Slot.OffHand => Gear.OffHand,
        Slot.Head => Gear.Head,
        Slot.Body => Gear.Body,
        Slot.Hands => Gear.Hands,
        Slot.Legs => Gear.Legs,
        Slot.Feet => Gear.Feet,
        Slot.Ears => Gear.Ears,
        Slot.Neck => Gear.Neck,
        Slot.Wrists => Gear.Wrists,
        _ => Gear.Ring,
    };

    private static string SlotName(Slot slot) => slot switch
    {
        Slot.MainHand => "Main hand",
        Slot.OffHand => "Off hand",
        Slot.RightRing => "Right ring",
        Slot.LeftRing => "Left ring",
        _ => slot.ToString(),
    };

    private string PieceText(MyPiece piece)
    {
        var dyes = new[] { piece.Dye1, piece.Dye2 }.Where(d => d != 0).Select(d => plugin.Resolver.Dye(d)?.Name).OfType<string>().Distinct().ToList();
        return $"{SlotName(piece.Slot)}: {plugin.Resolver.Wearable(piece.ItemId)?.Name ?? piece.ItemId.ToString()}"
            + (dyes.Count > 0 ? $" ({string.Join(", ", dyes)})" : "");
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }
}
