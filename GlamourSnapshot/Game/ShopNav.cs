using System;
using System.Linq;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Map = Lumina.Excel.Sheets.Map;

namespace GlamourSnapshot;

/// <summary>Opens the map on a shop's NPC, or teleports to the closest aetheryte you have unlocked in that zone.</summary>
internal static unsafe class ShopNav
{
    public static void ShowMap(ShopEntry shop)
        => Plugin.GameGui.OpenMapWithMapLink(new MapLinkPayload(shop.Territory, shop.Map, shop.X, shop.Y));

    /// <summary>Returns a message to show when it could not teleport, or an empty string.</summary>
    public static string Teleport(ShopEntry shop)
    {
        var telepo = Telepo.Instance();
        if (telepo == null)
            return "Teleporting is not available right now.";

        var here = Plugin.Aetherytes.Where(a => a.TerritoryId == shop.Territory).ToList();
        if (here.Count == 0)
            return "You have no unlocked aetheryte in that zone.";

        var map = Plugin.Data.GetExcelSheet<Map>().GetRowOrDefault(shop.Map);
        var markers = map is { } m
            ? Plugin.Data.GetSubrowExcelSheet<MapMarker>().GetRowOrDefault(m.MapMarkerRange)
            : null;
        var scale = (map?.SizeFactor ?? 100) / 100f;

        // Where each aetheryte is on this map, in the same coordinates as the shop.
        float Distance(uint aetheryteId)
        {
            if (markers is not { } rows)
                return float.MaxValue;
            foreach (var marker in rows)
            {
                if (marker.DataType != 3 || marker.DataKey.RowId != aetheryteId)
                    continue;
                var x = marker.X / 2048f * 41f / scale + 1f;
                var y = marker.Y / 2048f * 41f / scale + 1f;
                return MathF.Sqrt((x - shop.X) * (x - shop.X) + (y - shop.Y) * (y - shop.Y));
            }

            return float.MaxValue;
        }

        var best = here.OrderBy(a => Distance(a.AetheryteId)).First();
        return telepo->Teleport(best.AetheryteId, best.SubIndex) ? "" : "Could not teleport right now.";
    }
}
