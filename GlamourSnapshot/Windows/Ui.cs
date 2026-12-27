using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;

namespace GlamourSnapshot;

/// <summary>The plugin's look: colours, rounded cards, pill badges, dye swatches and item icons.</summary>
internal static class Ui
{
    public static readonly Vector4 Accent = new(0.64f, 0.48f, 0.96f, 1);
    public static readonly Vector4 Good = new(0.45f, 0.86f, 0.52f, 1);
    public static readonly Vector4 Alike = new(0.93f, 0.78f, 0.38f, 1);
    public static readonly Vector4 Missing = new(0.82f, 0.52f, 0.52f, 1);
    public static readonly Vector4 Muted = new(0.68f, 0.68f, 0.72f, 1);

    private static float S => ImGuiHelpers.GlobalScale;

    /// <summary>Right inner edge (screen x) of the card being drawn, so badges can sit against it. 0 outside a card.</summary>
    private static float cardRight;

    /// <summary>Rounded corners, a little more air, and the accent colour for tabs and selections. Dispose to undo.</summary>
    public static StyleScope Style()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5 * S);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 8 * S);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 5 * S);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 8 * S);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 5 * S);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6 * S);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8 * S, 6 * S));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8 * S, 4 * S));
        ImGui.PushStyleColor(ImGuiCol.Tab, With(Accent, 0.25f));
        ImGui.PushStyleColor(ImGuiCol.TabHovered, With(Accent, 0.80f));
        ImGui.PushStyleColor(ImGuiCol.TabActive, With(Accent, 0.60f));
        ImGui.PushStyleColor(ImGuiCol.Header, With(Accent, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, With(Accent, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, With(Accent, 0.60f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Accent);
        return default;
    }

    public readonly struct StyleScope : IDisposable
    {
        public void Dispose()
        {
            ImGui.PopStyleColor(7);
            ImGui.PopStyleVar(8);
        }
    }

    private static Vector4 With(Vector4 c, float alpha) => c with { W = alpha };

    /// <summary>A close button for a side panel: a cross and the word Close, drawn without relying on any font symbol.</summary>
    public static bool CloseButton(string id)
    {
        var pressed = ImGui.Button($"      Close##{id}");
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var drawList = ImGui.GetWindowDrawList();
        var colour = ImGui.GetColorU32(ImGuiCol.Text);
        var x = min.X + 14 * S;
        var y = (min.Y + max.Y) / 2;
        var half = 4 * S;
        drawList.AddLine(new Vector2(x - half, y - half), new Vector2(x + half, y + half), colour, 2 * S);
        drawList.AddLine(new Vector2(x - half, y + half), new Vector2(x + half, y - half), colour, 2 * S);
        return pressed;
    }

    /// <summary>A muted "Get it: ..." line with the vendors, craft and Market board for an item, once the index is ready.</summary>
    public static void GetIt(ItemSources sources, uint itemId)
    {
        if (sources.For(itemId) is { } lines)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Muted);
            ImGui.TextWrapped("Get it: " + string.Join("  |  ", lines));
            ImGui.PopStyleColor();
        }
        else
        {
            ImGui.TextDisabled("Looking up where to get it...");
        }
    }

    /// <summary>A filled five-point star, drawn as a shape so it does not depend on the font.</summary>
    public static void Star(Vector2 centre, float radius, Vector4 colour)
    {
        var dl = ImGui.GetWindowDrawList();
        var inner = radius * 0.45f;
        var points = new Vector2[10];
        for (var i = 0; i < 10; i++)
        {
            var angle = -MathF.PI / 2 + i * MathF.PI / 5;
            var r = i % 2 == 0 ? radius : inner;
            points[i] = centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
        }

        var c = ImGui.GetColorU32(colour);
        for (var i = 0; i < 10; i++)
            dl.AddTriangleFilled(centre, points[i], points[(i + 1) % 10], c);
    }

    /// <summary>Marks the list row just drawn with a star at its right edge.</summary>
    public static void StarOnRow()
    {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        Star(new Vector2(max.X - 12 * S, min.Y + 12 * S), 6 * S, Alike);
    }

    /// <summary>A glass card for a list entry: a title, a dimmer line under it, and an optional match line. True when clicked.</summary>
    public static bool ListCard(string id, string title, string sub, string? match, bool selected, bool favorite)
    {
        var dl = ImGui.GetWindowDrawList();
        var pad = new Vector2(10 * S, 7 * S);
        var line = ImGui.GetTextLineHeight();
        var lines = match == null ? 2 : 3;
        var size = new Vector2(ImGui.GetContentRegionAvail().X, lines * line + (lines - 1) * 2 * S + pad.Y * 2);
        var min = ImGui.GetCursorScreenPos();
        var max = min + size;

        var clicked = ImGui.InvisibleButton($"##{id}", size);
        var hovered = ImGui.IsItemHovered();

        var fill = selected ? With(Accent, 0.32f) : new Vector4(1, 1, 1, hovered ? 0.09f : 0.055f);
        var edge = selected ? With(Accent, 0.75f) : new Vector4(1, 1, 1, 0.09f);
        dl.AddRectFilled(min, max, ImGui.GetColorU32(fill), 8 * S);
        dl.AddRect(min, max, ImGui.GetColorU32(edge), 8 * S);

        var right = favorite ? 22 * S : 0;
        dl.PushClipRect(min, new Vector2(max.X - pad.X - right, max.Y), true);
        var at = min + pad;
        dl.AddText(at, ImGui.GetColorU32(ImGuiCol.Text), title);
        at.Y += line + 2 * S;
        dl.AddText(at, ImGui.GetColorU32(ImGuiCol.TextDisabled), sub);
        if (match != null)
        {
            at.Y += line + 2 * S;
            dl.AddText(at, ImGui.GetColorU32(Accent), match);
        }

        dl.PopClipRect();
        if (favorite)
            Star(new Vector2(max.X - 13 * S, min.Y + 13 * S), 6 * S, Alike);

        ImGui.Dummy(new Vector2(0, 0));
        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y + 4 * S));
        return clicked;
    }

    /// <summary>Flags a glam's items with the same red dot the wish list uses in loot, Market board and vendor windows. Lit while flagged.</summary>
    public static void FlagButton(Plugin plugin, int kind, int id, Func<IEnumerable<uint>> items)
    {
        var count = plugin.Database.FlagCount(kind, id);
        var on = count > 0;
        if (on)
            ImGui.PushStyleColor(ImGuiCol.Button, With(Accent, 0.60f));
        if (ImGui.Button(on ? $"Flagging {count} item{(count == 1 ? "" : "s")}##flag" : "Flag items##flag"))
            plugin.Database.SetFlags(kind, id, on ? [] : items());
        if (on)
            ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Marks this glam's items with a red dot in the loot window, Market board and vendors,\nthe same as wish list items. Click again to stop.");
    }

    /// <summary>Width left inside the card being drawn, from the cursor to its padded right edge.</summary>
    public static float CardWidth() => MathF.Max(40 * S, cardRight - ImGui.GetCursorScreenPos().X);

    /// <summary>Runs the content inside a softly shaded rounded card.</summary>
    public static void Card(Action content)
    {
        var dl = ImGui.GetWindowDrawList();
        var pad = 8 * S;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + new Vector2(pad, pad));
        cardRight = start.X + width - pad;
        ImGui.BeginGroup();
        try
        {
            content();
        }
        finally
        {
            cardRight = 0;
        }

        ImGui.EndGroup();
        var end = ImGui.GetItemRectMax();

        dl.ChannelsSetCurrent(0);
        var min = start;
        var max = new Vector2(start.X + MathF.Max(width, end.X - start.X + pad), end.Y + pad);
        dl.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.045f)), 8 * S);
        dl.AddRect(min, max, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.09f)), 8 * S);
        dl.ChannelsMerge();

        ImGui.SetCursorScreenPos(new Vector2(start.X, max.Y));
        ImGui.Dummy(new Vector2(0, 4 * S));
    }

    /// <summary>A game item icon in a thin rounded frame. Icon 0 draws an empty frame.</summary>
    public static void Icon(uint iconId, float size)
    {
        var box = new Vector2(size);
        if (iconId != 0)
            ImGui.Image(Plugin.Textures.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty().Handle, box);
        else
            ImGui.Dummy(box);
        Frame();
    }

    /// <summary>A thin rounded outline around the item just drawn.</summary>
    public static void Frame()
        => ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin() - new Vector2(1), ImGui.GetItemRectMax() + new Vector2(1),
            ImGui.GetColorU32(new Vector4(1, 1, 1, 0.18f)), 5 * S);

    /// <summary>A small neutral pill, used for the slot name.</summary>
    public static void Tag(string text) => Pill(text, Muted, null, false);

    /// <summary>A coloured pill with text. With <paramref name="right"/>, inside a card it sits against the card's right edge.</summary>
    public static void Badge(string text, Vector4 color, bool right = false) => Pill(text, color, null, right);

    /// <summary>A coloured pill showing the game's own icons (by icon number), against the card's right edge.</summary>
    public static void GameIcons(Vector4 color, IReadOnlyList<uint> iconIds) => Pill(null, color, iconIds, true);

    private static void Pill(string? text, Vector4 color, IReadOnlyList<uint>? gameIcons, bool right)
    {
        var dl = ImGui.GetWindowDrawList();
        var padX = 7 * S;
        var padY = 1 * S;
        var gap = 5 * S;
        var pos = ImGui.GetCursorScreenPos();

        Vector2 inner;
        if (gameIcons != null)
        {
            var side = ImGui.GetTextLineHeight();
            inner = new Vector2(side * gameIcons.Count + gap * Math.Max(0, gameIcons.Count - 1), side);
        }
        else
        {
            inner = ImGui.CalcTextSize(text!);
        }

        var total = inner + new Vector2(padX * 2, padY * 2);
        if (right && cardRight > 0)
        {
            pos.X = MathF.Max(pos.X, cardRight - total.X);
            ImGui.SetCursorScreenPos(pos);
        }

        dl.AddRectFilled(pos, pos + total, ImGui.GetColorU32(With(color, 0.20f)), total.Y / 2);
        dl.AddRect(pos, pos + total, ImGui.GetColorU32(With(color, 0.55f)), total.Y / 2);

        var colour = ImGui.GetColorU32(color);
        if (gameIcons != null)
        {
            var side = ImGui.GetTextLineHeight();
            var x = pos.X + padX;
            foreach (var id in gameIcons)
            {
                ImGui.SetCursorScreenPos(new Vector2(x, pos.Y + padY));
                ImGui.Image(Plugin.Textures.GetFromGameIcon(new GameIconLookup(id)).GetWrapOrEmpty().Handle, new Vector2(side));
                x += side + gap;
            }

            ImGui.SetCursorScreenPos(pos);
        }
        else
        {
            dl.AddText(new Vector2(pos.X + padX, pos.Y + padY), colour, text!);
        }

        ImGui.Dummy(total);
    }

    /// <summary>On the current line: a colour swatch and the dye's name.</summary>
    public static void Dye(DyeInfo? dye)
    {
        if (dye == null)
            return;
        ImGui.SameLine();
        var size = ImGui.GetTextLineHeight() * 0.85f;
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0, (ImGui.GetTextLineHeight() - size) / 2);
        var color = new Vector4(((dye.Rgb >> 16) & 0xFF) / 255f, ((dye.Rgb >> 8) & 0xFF) / 255f, (dye.Rgb & 0xFF) / 255f, 1);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(size), ImGui.GetColorU32(color), 3 * S);
        dl.AddRect(pos, pos + new Vector2(size), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.35f)), 3 * S);
        ImGui.Dummy(new Vector2(size, ImGui.GetTextLineHeight()));
        ImGui.SameLine(0, 4 * S);
        ImGui.TextDisabled(dye.Name);
    }

    /// <summary>A button in the accent colour, for the main action of a view.</summary>
    public static bool Primary(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, With(Accent, 0.70f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, With(Accent, 0.90f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Accent);
        var pressed = ImGui.Button(label);
        ImGui.PopStyleColor(3);
        return pressed;
    }
}
