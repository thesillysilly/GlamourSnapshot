using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GlamourSnapshot;

/// <summary>
/// The Shops side panel for a tab: a "Shops (N)" button on an item row slides a panel in from the right edge, over the tab,
/// listing every shop that sells the item. The tab underneath does not move. Each tab has its own panel.
/// </summary>
internal sealed class ShopsPanel(Plugin plugin)
{
    private uint item;
    private bool open;
    private float anim; // 0 = closed, 1 = open
    private string status = "";
    private bool hosted; // true only while the tab that owns this panel is drawing

    /// <summary>The "Shops (N)" button for an item row. <paramref name="id"/> keeps the button apart from the others.</summary>
    public void Button(uint itemId, string id)
    {
        // The same rows are also shown inside the wish list's panel, which has its own Shops button.
        if (!hosted)
            return;
        ImGui.SameLine();
        var shops = plugin.Sources.Shops(itemId);
        ImGui.BeginDisabled(shops is not { Count: > 0 });
        if (ImGui.SmallButton($"Shops ({(shops == null ? "..." : shops.Count.ToString())})##shops{id}"))
        {
            item = itemId;
            open = true;
            status = "";
        }

        ImGui.EndDisabled();
        ShopTooltip(shops == null
            ? "Looking up shops..."
            : shops.Count == 0 ? "No shop sells this item." : "Lists the shops that sell this item, with a map link and teleport.");
    }

    /// <summary>Draws the tab's content, with the panel sliding over it when open.</summary>
    public void Draw(Action content)
    {
        var target = open ? 1f : 0f;
        var step = ImGui.GetIO().DeltaTime / 0.3f;
        anim = anim < target ? MathF.Min(target, anim + step) : MathF.Max(target, anim - step);
        var eased = 1f - MathF.Pow(1f - anim, 3f);

        var size = ImGui.GetContentRegionAvail();
        var flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        if (!ImGui.BeginChild("shopshost", size, false, flags))
        {
            ImGui.EndChild();
            return;
        }

        var origin = ImGui.GetCursorPos();
        hosted = true;
        if (ImGui.BeginChild("shopscontent", size, false, flags))
            content();
        ImGui.EndChild();
        hosted = false;

        if (anim > 0f)
        {
            var panel = MathF.Min(size.X, MathF.Max(size.X * 0.66f, 640 * ImGuiHelpers.GlobalScale));
            ImGui.SetCursorPos(origin + new Vector2(size.X - eased * panel, 0));
            var window = ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg];
            ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(window.X, window.Y, window.Z, 1f));
            if (ImGui.BeginChild("shopspanel", new Vector2(panel, size.Y), true, flags))
                DrawPanel();
            ImGui.EndChild();
            ImGui.PopStyleColor();
        }

        ImGui.EndChild();
    }

    private void DrawPanel()
    {
        if (Ui.CloseButton("shopsclose"))
            open = false;
        ImGui.SameLine();
        var info = plugin.Resolver.Wearable(item);
        Ui.Icon(info?.Icon ?? 0, ImGui.GetFrameHeight());
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Accent, info?.Name ?? $"Item {item}");
        if (status.Length > 0)
            ImGui.TextWrapped(status);
        DrawTable(plugin, item, text => status = text);
    }

    private static void ShopTooltip(string text)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }

    /// <summary>The shops that sell an item, with where the NPC stands and buttons to show it on the map or teleport there.</summary>
    public static void DrawTable(Plugin plugin, uint itemId, Action<string> setStatus)
    {
        var shops = plugin.Sources.Shops(itemId);
        if (shops == null)
        {
            ImGui.TextDisabled("Looking up shops...");
            return;
        }

        if (shops.Count == 0)
        {
            ImGui.TextWrapped("No shop sells this item.");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;

        // The button column is as wide as its two buttons, so neither is ever cut off.
        var style = ImGui.GetStyle();
        var buttons = ImGui.CalcTextSize("Teleport").X + ImGui.CalcTextSize("Map link").X + 4 * style.FramePadding.X + style.ItemSpacing.X + 6 * scale;

        void Columns()
        {
            ImGui.TableSetupColumn("Shop", ImGuiTableColumnFlags.WidthStretch, 1.3f);
            ImGui.TableSetupColumn("NPC", ImGuiTableColumnFlags.WidthStretch, 0.8f);
            ImGui.TableSetupColumn("Location", ImGuiTableColumnFlags.WidthStretch, 1.4f);
            ImGui.TableSetupColumn("Cost", ImGuiTableColumnFlags.WidthStretch, 1f);
            ImGui.TableSetupColumn("##go", ImGuiTableColumnFlags.WidthFixed, buttons);
        }

        // Column headings, lined up with the cards below.
        var pad = 8 * scale;
        ImGui.Indent(pad);
        if (ImGui.BeginTable("shopheader", 5, ImGuiTableFlags.None, new Vector2(ImGui.GetContentRegionAvail().X - pad, 0)))
        {
            Columns();
            ImGui.TableNextRow();
            for (var column = 0; column < 4; column++)
            {
                ImGui.TableNextColumn();
                ImGui.TextDisabled(column switch { 0 => "Shop", 1 => "NPC", 2 => "Location", _ => "Cost" });
            }

            ImGui.EndTable();
        }

        ImGui.Unindent(pad);

        if (!ImGui.BeginChild("shoprows", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        var index = 0;
        foreach (var shop in shops.OrderByDescending(s => s.HasLocation).ThenBy(s => s.Place).ThenBy(s => s.Shop).Take(100))
        {
            var row = shop;
            var number = index++;
            Ui.Card(() =>
            {
                if (!ImGui.BeginTable($"shopcard{number}", 5, ImGuiTableFlags.None, new Vector2(Ui.CardWidth(), 0)))
                    return;
                Columns();
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextWrapped(row.Shop);
                ImGui.TableNextColumn();
                ImGui.TextWrapped(row.Npc.Length > 0 ? row.Npc : "-");
                ImGui.TableNextColumn();
                if (row.HasLocation)
                    ImGui.TextWrapped($"{row.Place} ({row.X:0.0}, {row.Y:0.0})");
                else
                    ImGui.TextDisabled("Unknown");
                ImGui.TableNextColumn();
                ImGui.TextWrapped(row.Cost);
                ImGui.TableNextColumn();
                if (row.HasLocation)
                {
                    if (ImGui.SmallButton($"Teleport##tp{number}"))
                        setStatus(ShopNav.Teleport(row));
                    ShopTooltip("Teleports to the closest aetheryte you have unlocked in that zone.");
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Map link##ml{number}"))
                        ShopNav.ShowMap(row);
                    ShopTooltip("Opens the map with a flag on the NPC.");
                }

                ImGui.EndTable();
            });
        }

        ImGui.EndChild();
    }

}
