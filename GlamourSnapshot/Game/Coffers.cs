using System;
using System.Text.RegularExpressions;

namespace GlamourSnapshot;

/// <summary>
/// Works out, from a coffer's name alone, whether it can hold a given piece of gear. The game's data does not list a
/// coffer's contents, but coffers are named "&lt;Set&gt; &lt;Slot&gt; Coffer" (for example "Asphodelos Chest Gear Coffer"),
/// and the pieces they hold are named after the same set. This is a name rule, so it is right for coffers that follow
/// that pattern and silent about the rest.
/// </summary>
internal static class Coffers
{
    private static readonly Regex Pattern = new(
        @"(?<set>[\p{L}][\p{L}0-9'’. -]*?) (?<kind>Weapon|Ring|Earring|Necklace|Bracelet|Head Gear|Chest Gear|Hand Gear|Leg Gear|Foot Gear|Armor|Attire|Garb|Gear) Coffer",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));

    /// <summary>True when <paramref name="text"/> is the name of a coffer, with the set and kind it names.</summary>
    public static bool TryParse(string text, out string set, out string kind)
    {
        set = kind = "";
        try
        {
            var match = Pattern.Match(text);
            if (!match.Success)
                return false;
            set = match.Groups["set"].Value.Trim();
            kind = match.Groups["kind"].Value;
            return set.Length > 0;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>Whether a coffer called <paramref name="coffer"/> can hold <paramref name="itemName"/> worn in <paramref name="gear"/>.</summary>
    public static bool Holds(string coffer, string itemName, Gear gear)
    {
        if (!TryParse(coffer, out var set, out var kind))
            return false;
        if (!itemName.StartsWith(set + " ", StringComparison.OrdinalIgnoreCase))
            return false;

        return kind.ToLowerInvariant() switch
        {
            "weapon" => gear is Gear.MainHand or Gear.OffHand,
            "ring" => gear == Gear.Ring,
            "earring" => gear == Gear.Ears,
            "necklace" => gear == Gear.Neck,
            "bracelet" => gear == Gear.Wrists,
            "head gear" => gear == Gear.Head,
            "chest gear" => gear == Gear.Body,
            "hand gear" => gear == Gear.Hands,
            "leg gear" => gear == Gear.Legs,
            "foot gear" => gear == Gear.Feet,
            // "Armor", "Attire", "Garb" and plain "Gear" coffers hold armour for a group of classes.
            _ => gear is Gear.Head or Gear.Body or Gear.Hands or Gear.Legs or Gear.Feet,
        };
    }
}
