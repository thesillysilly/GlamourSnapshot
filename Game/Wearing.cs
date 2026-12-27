using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Ipc.Exceptions;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace GlamourSnapshot;

/// <summary>Ways to see a saved look on your own character. Both are visible only to you.</summary>
public static class Wearing
{
    /// <summary>Puts a single piece into the game's Fitting Room. Returns false if the item is unknown.</summary>
    public static unsafe bool TryOnPiece(Piece piece, ItemResolver resolver)
    {
        var matches = resolver.Find(piece);
        if (piece.Slot == Slot.Facewear || matches.Count == 0)
            return false;
        AgentTryon.TryOn(0, matches[0].ItemId, piece.Dye1, piece.Dye2, 0, false);
        return true;
    }

    /// <summary>Puts any wearable item into the game's Fitting Room.</summary>
    public static unsafe void TryOnItem(uint itemId, byte dye1 = 0, byte dye2 = 0)
        => AgentTryon.TryOn(0, itemId, dye1, dye2, 0, false);

    /// <summary>The game's own Fitting Room, with every recognised piece of a saved glam.</summary>
    public static void TryOn(Snapshot snapshot, ItemResolver resolver)
        => TryOnSet(snapshot.Pieces
            .Where(p => p.Slot != Slot.Facewear)
            .Select(p => resolver.Find(p) is { Count: > 0 } m ? (m[0].ItemId, p.Dye1, p.Dye2) : default)
            .Where(x => x.ItemId != 0), resolver, hideUnused: true);

    // The game's "New Emperor" pieces, which draw nothing. Same ids Glamaholic uses.
    private static readonly Dictionary<Gear, uint> Blank = new()
    {
        [Gear.Head] = 10032, [Gear.Body] = 10033, [Gear.Hands] = 10034, [Gear.Legs] = 10035, [Gear.Feet] = 10036,
        [Gear.Ears] = 9293, [Gear.Neck] = 9292, [Gear.Wrists] = 9294, [Gear.Ring] = 9295,
    };

    /// <summary>
    /// Puts a whole outfit into the Fitting Room. With <paramref name="hideUnused"/>, slots the outfit does not
    /// cover are blanked, so you see the outfit alone instead of the outfit mixed with what you are wearing.
    /// The Fitting Room's save toggle is switched on afterwards, which is what enables "Save Outfit".
    /// </summary>
    public static unsafe void TryOnSet(IEnumerable<(uint ItemId, byte Dye1, byte Dye2)> items, ItemResolver resolver, bool hideUnused)
    {
        var agent = AgentTryon.Instance();
        if (agent == null)
            return;

        var byGroup = items.Where(i => resolver.Wearable(i.ItemId) != null)
            .GroupBy(i => resolver.Wearable(i.ItemId)!.Gear)
            .ToDictionary(g => g.Key, g => g.ToList());

        agent->SaveDeleteOutfit = false;
        foreach (var group in Enum.GetValues<Gear>())
        {
            var worn = byGroup.GetValueOrDefault(group) ?? [];
            foreach (var (id, d1, d2) in worn)
            {
                AgentTryon.TryOn(0, id, d1, d2, 0, false);
                agent->SaveDeleteOutfit = true;
            }

            if (!hideUnused || !Blank.TryGetValue(group, out var blank) || resolver.Wearable(blank) == null)
                continue;

            // Two ring slots; blank whichever ones the outfit does not fill.
            for (var missing = (group == Gear.Ring ? 2 : 1) - worn.Count; missing > 0; missing--)
            {
                AgentTryon.TryOn(0, blank, 0, 0, 0, false);
                agent->SaveDeleteOutfit = true;
            }
        }

        Plugin.Log.Information("Fitting Room outfit set, save toggle={Save}", agent->SaveDeleteOutfit);
    }

    /// <summary>Applies the pieces to yourself through Glamourer's plugin interface, if it is installed.</summary>
    public static string ApplyWithGlamourer(Snapshot snapshot, ItemResolver resolver)
    {
        try
        {
            var setItem = Plugin.Interface.GetIpcSubscriber<int, byte, ulong, IReadOnlyList<byte>, uint, ulong, int>("Glamourer.SetItem.V3");
            var setGlasses = Plugin.Interface.GetIpcSubscriber<int, byte, ulong, uint, ulong, int>("Glamourer.SetBonusItem");
            const int self = 0;
            const ulong once = 0x01;
            var applied = 0;
            var failed = 0;

            foreach (var piece in snapshot.Pieces)
            {
                var matches = resolver.Find(piece);
                if (matches.Count == 0)
                {
                    failed++;
                    continue;
                }

                var result = piece.Slot == Slot.Facewear
                    ? setGlasses.InvokeFunc(self, 1, matches[0].ItemId, 0, once)
                    : setItem.InvokeFunc(self, GlamourerSlot(piece.Slot), matches[0].ItemId, new List<byte> { piece.Dye1, piece.Dye2 }, 0, once);
                if (result is 0 or 1) // success, or already wearing it
                    applied++;
                else
                    failed++;
            }

            return failed == 0 ? $"Applied {applied} pieces." : $"Applied {applied} pieces, {failed} could not be applied.";
        }
        catch (IpcNotReadyError)
        {
            return "Glamourer is not installed or not enabled.";
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Glamourer call failed");
            return "Glamourer call failed, see /xllog.";
        }
    }

    private static byte GlamourerSlot(Slot slot) => slot switch
    {
        Slot.MainHand => 1,
        Slot.OffHand => 2,
        Slot.Head => 3,
        Slot.Body => 4,
        Slot.Hands => 5,
        Slot.Legs => 7,
        Slot.Feet => 8,
        Slot.Ears => 9,
        Slot.Neck => 10,
        Slot.Wrists => 11,
        Slot.RightRing => 12,
        Slot.LeftRing => 14,
        _ => 0,
    };
}
