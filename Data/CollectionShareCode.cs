using System;
using System.Collections.Generic;
using System.Linq;

namespace GlamourSnapshot;

/// <summary>One piece of a shared Eorzea Collection outfit. ItemId is 0 when the piece was not found in the game data.</summary>
public sealed record SharedPiece(uint ItemId, string Slot, string Name, byte Dye1, byte Dye2);

public sealed record SharedGlam(string Title, string Author, string Url, List<SharedPiece> Pieces);

/// <summary>
/// A saved Eorzea Collection outfit as one line of text ("EC1-..."): title, author, the link, and each piece as its
/// game item number with its two dyes. Pieces the game doesn't know travel by name. Same safety rules as
/// <see cref="ShareCode"/>: a checksum, strict bounds, and nothing from a code is ever executed or requested.
/// </summary>
public static class CollectionShareCode
{
    public const string Prefix = "EC1-";
    private const int MaxCodeLength = 3000;
    private const int MaxPieces = 20;

    public static string Encode(SharedGlam glam)
    {
        var data = new List<byte> { 1 };
        ShareCode.Text(data, glam.Title);
        ShareCode.Text(data, glam.Author);
        ShareCode.Text(data, glam.Url);

        var pieces = glam.Pieces.Take(MaxPieces).ToList();
        data.Add((byte)pieces.Count);
        foreach (var p in pieces)
        {
            data.AddRange(BitConverter.GetBytes(p.ItemId));
            data.Add(p.Dye1);
            data.Add(p.Dye2);
            if (p.ItemId == 0)
            {
                ShareCode.Text(data, p.Slot);
                ShareCode.Text(data, p.Name);
            }
        }

        var sum = ShareCode.Checksum(data);
        data.Add((byte)(sum >> 8));
        data.Add((byte)sum);
        return Prefix + Convert.ToBase64String(data.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool TryDecode(string text, out SharedGlam glam, out string error)
    {
        glam = null!;
        if (text.Length > MaxCodeLength * 2)
        {
            error = "That is too long to be a share code.";
            return false;
        }

        var start = text.IndexOf(Prefix, StringComparison.Ordinal);
        if (start < 0)
        {
            error = "No outfit share code found (it starts with EC1-).";
            return false;
        }

        // Chat can wrap a long code onto several lines and people add words after it: take words while they still look
        // like code, and let the checksum decide where it ends.
        var tokens = text[(start + Prefix.Length)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var body = "";
        string? firstError = null;
        foreach (var token in tokens)
        {
            if (!token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                if (body.Length == 0)
                    firstError = "The code has unexpected characters. Part of it may be missing.";
                break;
            }

            body += token;
            if (body.Length > MaxCodeLength)
                break;
            if (TryDecodeBody(body, out glam, out error))
                return true;
            firstError ??= error;
        }

        error = firstError ?? "The code is empty.";
        return false;
    }

    private static bool TryDecodeBody(string body, out SharedGlam glam, out string error)
    {
        glam = null!;
        byte[] bytes;
        try
        {
            var b64 = body.Replace('-', '+').Replace('_', '/');
            bytes = Convert.FromBase64String(b64 + new string('=', (4 - b64.Length % 4) % 4));
        }
        catch (FormatException)
        {
            error = "The code is damaged. Part of it may be missing.";
            return false;
        }

        if (bytes.Length < 8)
        {
            error = "The code is too short.";
            return false;
        }

        var payload = bytes[..^2];
        if (ShareCode.Checksum(payload) != (ushort)((bytes[^2] << 8) | bytes[^1]))
        {
            error = "The code failed its check. Copy it again, in full.";
            return false;
        }

        try
        {
            var pos = 0;
            if (payload[pos++] != 1)
            {
                error = "This code is from a newer version of the plugin.";
                return false;
            }

            var title = ShareCode.ReadText(payload, ref pos);
            var author = ShareCode.ReadText(payload, ref pos);
            var url = ShareCode.ReadText(payload, ref pos);
            var count = payload[pos++];
            if (title.Length == 0 || count > MaxPieces)
            {
                error = "The code is not valid.";
                return false;
            }

            // Only a real glamour link is kept; anything else in that field is dropped.
            if (!EorzeaCollection.TryParseUrl(url, out var uri) || EorzeaCollection.NormalUrl(uri) is not { } normal)
                normal = "";

            var pieces = new List<SharedPiece>();
            for (var i = 0; i < count; i++)
            {
                var id = BitConverter.ToUInt32(payload, pos);
                var dye1 = payload[pos + 4];
                var dye2 = payload[pos + 5];
                pos += 6;
                if (id == 0)
                {
                    var slot = ShareCode.ReadText(payload, ref pos);
                    var name = ShareCode.ReadText(payload, ref pos);
                    pieces.Add(new SharedPiece(0, slot, name, dye1, dye2));
                }
                else
                {
                    pieces.Add(new SharedPiece(id, "", "", dye1, dye2));
                }
            }

            if (pos != payload.Length)
            {
                error = "The code is not valid.";
                return false;
            }

            glam = new SharedGlam(title, author, normal, pieces);
            error = "";
            return true;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException)
        {
            error = "The code is not valid.";
            return false;
        }
    }
}
