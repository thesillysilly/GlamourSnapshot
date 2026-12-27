using System;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace GlamourSnapshot;

/// <summary>Reads what a player is currently showing. Must run on the game's framework thread.</summary>
public static class Capture
{
    public static unsafe Snapshot Read(IPlayerCharacter player, ItemResolver resolver)
    {
        var draw = &((Character*)player.Address)->DrawData;
        var snapshot = new Snapshot
        {
            CharacterName = player.Name.TextValue,
            World = player.HomeWorld.ValueNullable?.Name.ExtractText() ?? "",
            Job = player.ClassJob.ValueNullable?.Abbreviation.ExtractText() ?? "",
            CapturedAtUtc = DateTime.UtcNow,
        };

        void Add(Piece piece)
        {
            if (piece.Model == 0)
                return; // empty slot
            var matches = resolver.Find(piece);
            piece.Name = matches.Count > 0 ? matches[0].Name : "";
            snapshot.Pieces.Add(piece);
        }

        void Weapon(DrawDataContainer.WeaponSlot source, Slot slot)
        {
            var m = draw->Weapon(source).ModelId;
            Add(new Piece { Slot = slot, Model = m.Id, Type = m.Type, Variant = m.Variant, Dye1 = m.Stain0, Dye2 = m.Stain1 });
        }

        void Armor(DrawDataContainer.EquipmentSlot source, Slot slot)
        {
            var m = draw->Equipment(source);
            Add(new Piece
            {
                Slot = slot, Model = m.Id, Variant = m.Variant, Dye1 = m.Stain0, Dye2 = m.Stain1,
                Hidden = slot == Slot.Head && draw->IsHatHidden,
            });
        }

        Weapon(DrawDataContainer.WeaponSlot.MainHand, Slot.MainHand);
        Weapon(DrawDataContainer.WeaponSlot.OffHand, Slot.OffHand);
        Armor(DrawDataContainer.EquipmentSlot.Head, Slot.Head);
        Armor(DrawDataContainer.EquipmentSlot.Body, Slot.Body);
        Armor(DrawDataContainer.EquipmentSlot.Hands, Slot.Hands);
        Armor(DrawDataContainer.EquipmentSlot.Legs, Slot.Legs);
        Armor(DrawDataContainer.EquipmentSlot.Feet, Slot.Feet);
        Armor(DrawDataContainer.EquipmentSlot.Ears, Slot.Ears);
        Armor(DrawDataContainer.EquipmentSlot.Neck, Slot.Neck);
        Armor(DrawDataContainer.EquipmentSlot.Wrists, Slot.Wrists);
        Armor(DrawDataContainer.EquipmentSlot.RFinger, Slot.RightRing);
        Armor(DrawDataContainer.EquipmentSlot.LFinger, Slot.LeftRing);
        Add(new Piece { Slot = Slot.Facewear, Model = draw->GlassesIds[0] });

        return snapshot;
    }
}
