using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GlamourSnapshot;

/// <summary>
/// A snapped glam as one line of text ("GS1-..."), for pasting into chat. Holds the character name, world, job and
/// the pieces with their dyes. No photo, no note, no date. A checksum catches typos and chat cut-offs.
/// A code from someone else is untrusted input: everything is bounds-checked and nothing is executed.
/// </summary>
public static class ShareCode
{
    public const string Prefix = "GS1-";
    private const int MaxCodeLength = 2000;
    internal const int MaxText = 60;
    private const int PieceBytes = 10;

    public static string Encode(Snapshot s)
    {
        var data = new List<byte> { 1 };
        Text(data, s.CharacterName);
        Text(data, s.World);
        Text(data, s.Job);

        var pieces = s.Pieces.Take(Enum.GetValues<Slot>().Length).ToList();
        data.Add((byte)pieces.Count);
        foreach (var p in pieces)
        {
            data.Add((byte)p.Slot);
            data.AddRange(BitConverter.GetBytes(p.Model));
            data.AddRange(BitConverter.GetBytes(p.Type));
            data.AddRange(BitConverter.GetBytes(p.Variant));
            data.Add(p.Dye1);
            data.Add(p.Dye2);
            data.Add((byte)(p.Hidden ? 1 : 0));
        }

        var sum = Checksum(data);
        data.Add((byte)(sum >> 8));
        data.Add((byte)sum);
        return Prefix + Convert.ToBase64String(data.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool TryDecode(string text, out Snapshot snapshot, out string error)
    {
        snapshot = null!;
        if (text.Length > MaxCodeLength * 2)
        {
            error = "That is too long to be a share code.";
            return false;
        }

        var start = text.IndexOf(Prefix, StringComparison.Ordinal);
        if (start < 0)
        {
            error = "No share code found (it starts with GS1-).";
            return false;
        }

        // Chat can wrap a long code onto several lines, and people add words after it. Take the first word, and if
        // that fails its check, keep adding following words while they still look like code. The checksum decides.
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
            if (TryDecodeBody(body, out snapshot, out error))
                return true;
            firstError ??= error;
        }

        error = firstError ?? "The code is empty.";
        return false;
    }

    private static bool TryDecodeBody(string body, out Snapshot snapshot, out string error)
    {
        snapshot = null!;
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
        if (Checksum(payload) != (ushort)((bytes[^2] << 8) | bytes[^1]))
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

            var name = ReadText(payload, ref pos);
            var world = ReadText(payload, ref pos);
            var job = ReadText(payload, ref pos);
            var count = payload[pos++];
            if (name.Length == 0 || count > Enum.GetValues<Slot>().Length || payload.Length - pos != count * PieceBytes)
            {
                error = "The code is not valid.";
                return false;
            }

            var result = new Snapshot { CharacterName = name, World = world, Job = job, CapturedAtUtc = DateTime.UtcNow, Note = "Imported from a share code" };
            var seen = new HashSet<Slot>();
            for (var i = 0; i < count; i++)
            {
                var slot = (Slot)payload[pos];
                if (!Enum.IsDefined(slot) || !seen.Add(slot))
                {
                    error = "The code is not valid.";
                    return false;
                }

                result.Pieces.Add(new Piece
                {
                    Slot = slot,
                    Model = BitConverter.ToUInt16(payload, pos + 1),
                    Type = BitConverter.ToUInt16(payload, pos + 3),
                    Variant = BitConverter.ToUInt16(payload, pos + 5),
                    Dye1 = payload[pos + 7],
                    Dye2 = payload[pos + 8],
                    Hidden = payload[pos + 9] != 0,
                });
                pos += PieceBytes;
            }

            snapshot = result;
            error = "";
            return true;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException)
        {
            error = "The code is not valid.";
            return false;
        }
    }

    internal static void Text(List<byte> data, string value)
    {
        var clean = new string(value.Where(c => !char.IsControl(c)).ToArray());
        var bytes = Encoding.UTF8.GetBytes(clean.Length > MaxText ? clean[..MaxText] : clean);
        data.Add((byte)bytes.Length);
        data.AddRange(bytes);
    }

    internal static string ReadText(byte[] data, ref int pos)
    {
        var length = data[pos++];
        if (length > MaxText * 4)
            throw new ArgumentException("text too long");
        var text = Encoding.UTF8.GetString(data, pos, length);
        pos += length;
        return new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
    }

    internal static ushort Checksum(IEnumerable<byte> data)
    {
        // Fletcher-16
        int a = 0, b = 0;
        foreach (var x in data)
        {
            a = (a + x) % 255;
            b = (b + a) % 255;
        }

        return (ushort)((b << 8) | a);
    }
}
