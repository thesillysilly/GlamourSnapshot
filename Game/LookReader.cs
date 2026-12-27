using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace GlamourSnapshot;

/// <summary>
/// Reads a look from the game's memory on your own computer: what you wear, a glamour plate, or what the Fitting Room
/// shows. Nothing is sent anywhere. Each returns the pieces it found, empty if the game has nothing loaded for it.
/// </summary>
internal static unsafe class LookReader
{
    /// <summary>The game's order of equipment, in the equipment container and in the Fitting Room. Null entries are not glamour slots.</summary>
    private static readonly Slot?[] Equipment =
    [
        Slot.MainHand, Slot.OffHand, Slot.Head, Slot.Body, Slot.Hands, null, Slot.Legs, Slot.Feet,
        Slot.Ears, Slot.Neck, Slot.Wrists, Slot.RightRing, Slot.LeftRing, null,
    ];

    /// <summary>The order of the twelve entries of a glamour plate.</summary>
    private static readonly Slot[] Plate =
    [
        Slot.MainHand, Slot.OffHand, Slot.Head, Slot.Body, Slot.Hands, Slot.Legs, Slot.Feet,
        Slot.Ears, Slot.Neck, Slot.Wrists, Slot.RightRing, Slot.LeftRing,
    ];

    /// <summary>The game's blank pieces ("New Emperor" and friends) that draw nothing; they mean "nothing here".</summary>
    private static readonly HashSet<uint> Blank = [10032, 10033, 10034, 10035, 10036, 9292, 9293, 9294, 9295];

    public const int PlateCount = 20;

    /// <summary>What your character wears, as it looks (the glamour if there is one).</summary>
    public static List<MyPiece> Worn(ItemResolver resolver)
    {
        var pieces = new List<MyPiece>();
        var inventory = InventoryManager.Instance();
        var container = inventory == null ? null : inventory->GetInventoryContainer(InventoryType.EquippedItems);
        if (container == null || !container->IsLoaded || container->Items == null)
            return pieces;

        for (var i = 0; i < Math.Min(container->Size, Equipment.Length); i++)
        {
            if (Equipment[i] is not { } slot)
                continue;
            var item = container->Items + i;
            var id = item->GlamourId != 0 ? item->GlamourId : item->ItemId;
            Add(pieces, resolver, slot, id, item->Stains[0], item->Stains[1]);
        }

        return pieces;
    }

    /// <summary>One glamour plate, numbered from 0.</summary>
    public static List<MyPiece> GlamourPlate(ItemResolver resolver, int index)
    {
        var pieces = new List<MyPiece>();
        var mirage = MirageManager.Instance();
        if (mirage == null || !mirage->GlamourPlatesLoaded || index < 0 || index >= mirage->GlamourPlates.Length)
            return pieces;

        var plate = mirage->GlamourPlates[index];
        for (var i = 0; i < Plate.Length; i++)
            Add(pieces, resolver, Plate[i], plate.ItemIds[i], plate.Stain0Ids[i], plate.Stain1Ids[i]);
        return pieces;
    }

    /// <summary>What the Fitting Room shows: each slot's tried-on piece, or what you wear there if nothing is tried on.</summary>
    public static List<MyPiece> FittingRoom(ItemResolver resolver)
    {
        var pieces = new List<MyPiece>();
        var agent = AgentTryon.Instance();
        if (agent == null)
            return pieces;

        var tried = agent->TryOnItems;
        var worn = agent->GearItems;
        for (var i = 0; i < Math.Min(Equipment.Length, Math.Min(tried.Length, worn.Length)); i++)
        {
            if (Equipment[i] is not { } slot)
                continue;
            var item = tried[i].Id != 0 ? tried[i] : worn[i];
            var glamour = item.GlamourId != 0;
            Add(pieces, resolver, slot, glamour ? item.GlamourId : item.Id,
                glamour ? item.GlamourStain0Id : item.Stain0Id, glamour ? item.GlamourStain1Id : item.Stain1Id);
        }

        return pieces;
    }

    private static void Add(List<MyPiece> pieces, ItemResolver resolver, Slot slot, uint id, byte dye1, byte dye2)
    {
        id = ItemResolver.Normalise(id);
        if (id == 0 || Blank.Contains(id) || resolver.Wearable(id) == null)
            return;
        pieces.Add(new MyPiece { Slot = slot, ItemId = id, Dye1 = dye1, Dye2 = dye2 });
    }
}
