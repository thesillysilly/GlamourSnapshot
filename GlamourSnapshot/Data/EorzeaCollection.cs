using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GlamourSnapshot;

public sealed record EcPiece(string SlotLabel, string Name, IReadOnlyList<string> Dyes);

public sealed record EcGlamour(string Title, string Author, IReadOnlyList<EcPiece> Pieces, string Url = "");

/// <summary>Reads an Eorzea Collection glamour page. No game or Dalamud types, so it can be tested on its own.</summary>
public static class EorzeaCollection
{
    public const string Host = "ffxiv.eorzeacollection.com";

    /// <summary>Only https glamour pages on the real site are accepted.</summary>
    public static bool TryParseUrl(string text, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u)
            || u.Scheme != Uri.UriSchemeHttps
            || !u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase)
            || !u.AbsolutePath.StartsWith("/glamour/", StringComparison.Ordinal))
            return false;

        uri = new Uri($"https://{Host}{u.AbsolutePath}"); // drops query strings and fragments
        return true;
    }

    /// <summary>One form for every link to the same glamour: https://ffxiv.eorzeacollection.com/glamour/&lt;id&gt;.</summary>
    public static string? NormalUrl(Uri page)
    {
        var parts = page.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[0] == "glamour" && long.TryParse(parts[1], out var id) ? $"https://{Host}/glamour/{id}" : null;
    }

    /// <summary>The site's JSON endpoint for a glamour page link, or null if the link has no numeric id.</summary>
    public static Uri? ApiUrl(Uri page)
    {
        var parts = page.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries); // glamour, <id>, <slug>
        return parts.Length >= 2 && long.TryParse(parts[1], out var id) ? new Uri($"https://{Host}/api/glamour/{id}") : null;
    }

    /// <summary>Accepts either the API's JSON or the page's HTML.</summary>
    public static EcGlamour? ParseAny(string text)
        => text.AsSpan().TrimStart().StartsWith("{") ? ParseJson(text) : ParsePage(text);

    // Slot names used by the site's API, in the order they are shown.
    private static readonly (string Key, string Label)[] ApiSlots =
    [
        ("weapon", "WEAPON"), ("offhand", "OFFHAND"), ("head", "HEAD"), ("body", "BODY"), ("hands", "HANDS"),
        ("legs", "LEGS"), ("feet", "FEET"), ("earrings", "EARRINGS"), ("necklace", "NECKLACE"),
        ("bracelets", "BRACELETS"), ("right_ring", "RIGHT RING"), ("left_ring", "LEFT RING"),
    ];

    public static EcGlamour? ParseJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("gear", out var gear) || gear.ValueKind != JsonValueKind.Object)
                return null;

            var pieces = new List<EcPiece>();
            foreach (var (key, label) in ApiSlots)
            {
                if (!gear.TryGetProperty(key, out var slot) || slot.ValueKind != JsonValueKind.Object
                    || !slot.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
                    continue;
                var name = nameElement.GetString()!.Trim();
                if (name.Length == 0)
                    continue;

                var dyes = new List<string>();
                if (slot.TryGetProperty("dyes", out var dyeElement))
                {
                    var raw = dyeElement.ValueKind switch
                    {
                        JsonValueKind.String => dyeElement.GetString()!.Split(','),
                        JsonValueKind.Array => dyeElement.EnumerateArray().Select(e => e.GetString() ?? "").ToArray(),
                        _ => [],
                    };
                    dyes.AddRange(raw.Select(NormaliseDye).Where(d => d.Length > 0));
                }

                pieces.Add(new EcPiece(label, name, dyes));
            }

            if (pieces.Count == 0)
                return null;

            string Text(string property) => root.TryGetProperty(property, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()!.Trim() : "";
            var character = Text("character");
            var server = Text("server");
            var url = root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var number)
                ? $"https://{Host}/glamour/{number}"
                : "";
            return new EcGlamour(Text("name") is { Length: > 0 } title ? title : "Untitled",
                server.Length > 0 && character.Length > 0 ? $"{character} @ {server}" : character, pieces, url);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The API writes dyes like "jet-black"; the game calls it "Jet Black". "none" means undyed.</summary>
    private static string NormaliseDye(string dye)
    {
        dye = dye.Trim().ToLowerInvariant();
        if (dye is "" or "none")
            return "";
        return dye == "opo-opo-brown" ? "opo-opo brown" : dye.Replace('-', ' ');
    }

    public static EcGlamour? ParsePage(string html)
    {
        var start = html.IndexOf(">Equipment</div>", StringComparison.Ordinal);
        if (start < 0)
            return null;
        var end = html.IndexOf(">Creator</div>", start, StringComparison.Ordinal);
        var region = html[start..(end < 0 ? html.Length : end)];

        var pieces = new List<EcPiece>();
        var blocks = Regex.Matches(region,
            @"gear-icon-box-slot-name[^>]*>\s*([^<]+?)\s*</span>(.*?)(?=gear-icon-box-slot-name|\z)", RegexOptions.Singleline);
        foreach (Match block in blocks)
        {
            var name = Regex.Match(block.Groups[2].Value, @"<span class=""has-text-rarity-[^""]*"">([^<]+)</span>");
            if (!name.Success)
                continue;
            var dyes = Regex.Matches(block.Groups[2].Value, @"<span class=""has-text-dye-[^""]*"">[^<]*</span>([^<]+)</span>")
                .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim())
                .ToList();
            pieces.Add(new EcPiece(block.Groups[1].Value.Trim(), WebUtility.HtmlDecode(name.Groups[1].Value).Trim(), dyes));
        }

        if (pieces.Count == 0)
            return null;

        var title = Regex.Match(html, @"<h1 class=""title[^""]*""[^>]*>\s*<span class=""has-text-primary"">(.*?)</span>", RegexOptions.Singleline);
        var author = Regex.Match(html, @"<h3 class=""title is-5"">(.*?)</h3>", RegexOptions.Singleline);
        var canonical = Regex.Match(html, @"<meta property=""og:url"" content=""([^""]+)""");
        var url = canonical.Success && TryParseUrl(WebUtility.HtmlDecode(canonical.Groups[1].Value), out var page) ? NormalUrl(page) ?? "" : "";
        return new EcGlamour(
            title.Success ? WebUtility.HtmlDecode(title.Groups[1].Value).Trim() : "Untitled",
            author.Success ? WebUtility.HtmlDecode(author.Groups[1].Value).Trim() : "",
            pieces, url);
    }
}
