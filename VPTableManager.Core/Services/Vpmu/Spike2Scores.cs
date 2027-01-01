using System.Buffers.Binary;
using System.Text;

namespace VPTableManager.Services;

/// <summary>
/// Reads a SPIKE 2 game's scores from the .nv file VPMU saves. The file holds the game's own files, among them a few
/// numbered copies of each part of its memory ("…/LKRAM/00000003", the highest the newest). One block of LKRAM is the
/// champions: 96 bytes each, with the initials, the score and a checksum. PIN_NVRAM has each player's score in the
/// last game, and an audit that counts the games finished.
/// </summary>
public static class Spike2Scores
{
    const int Size = 96,
        Initials = 24,
        Score = 64,
        Checksum = 80;

    /// <summary>What marks the champions among the blocks of a copy.</summary>
    const uint Champions = 0xEE0420DD;

    /// <summary>What marks the players' scores, and the audit of games finished.</summary>
    const uint LastGame = 0xFBB60F04,
        Audit = 0xC2CB0AED;

    /// <summary>The first entry is unused. Then the game's high score table; mode champions come after it.</summary>
    static readonly string[] Places =
    [
        "Grand Champion",
        "First Place",
        "Second Place",
        "Third Place",
        "Fourth Place",
    ];

    /// <summary>The file is VPMU's for a SPIKE 2 game, by how it starts.</summary>
    public static bool IsNvram(string path)
    {
        using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );
        Span<byte> start = stackalloc byte[4];
        return file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length
            && start.SequenceEqual("S1ST"u8);
    }

    /// <summary>The high score table, from the newest copy that has one; empty when none does.</summary>
    public static IReadOnlyList<HighScore> Decode(byte[] nv)
    {
        foreach (var (start, length) in Copies(nv, "/LKRAM/"u8))
        {
            var scores = Table(nv.AsSpan(start, length));
            if (scores.Count > 0)
            {
                return scores;
            }
        }

        return [];
    }

    /// <summary>
    /// The last finished game's score, when one player played it (else 0), and how many games have been finished: a
    /// score that comes with no more games than before is from a game that was left. Null when the file doesn't say.
    /// </summary>
    public static (long Score, long Games)? Last(byte[] nv)
    {
        (long Score, long Total, long Games)? end = null;
        foreach (var (start, length) in Copies(nv, "/PIN_NVRAM/"u8))
        {
            if (Record(nv.AsSpan(start, length)) is not { } copy)
            {
                continue;
            }

            // Newest first. The game's end is the oldest copy that counts it: later ones are cleared, or have the
            // score of a game that was started after it.
            if (end is { } e && copy.Games != e.Games)
            {
                // The total of all scores went up by the game's. When it didn't, the copy written at the game's
                // end has been replaced, and this score is of a game that was left.
                return (e.Total - copy.Total == e.Score ? e.Score : 0, e.Games);
            }

            end = copy;
        }

        // No copy from before the game to tell by.
        return end is { } only ? (0, only.Games) : null;
    }

    /// <summary>The total of all scores and the games finished, as last saved; null when the file doesn't say.</summary>
    public static (long Total, long Games)? Totals(byte[] nv)
    {
        foreach (var (start, length) in Copies(nv, "/PIN_NVRAM/"u8))
        {
            if (Record(nv.AsSpan(start, length)) is { } copy)
            {
                return (copy.Total, copy.Games);
            }
        }

        return null;
    }

    /// <summary>
    /// What one copy of PIN_NVRAM says: the score of its last game when one player played it (else 0), with the
    /// total of all scores and the games finished.
    /// </summary>
    internal static (long Score, long Total, long Games)? Record(ReadOnlySpan<byte> copy) =>
        Players(copy) is { } score && Audited(copy) is var (total, games)
            ? (score, total, games)
            : null;

    static long? Players(ReadOnlySpan<byte> copy)
    {
        // "NARR", its length, what it is, the size of a piece, how many bytes, then 8 bytes for each of 4 players.
        const int Header = 20,
            Length = 32;
        for (var from = 0; ; )
        {
            var found = copy[from..].IndexOf("NARR"u8);
            if (found < 0 || from + found + Header + Length > copy.Length)
            {
                return null;
            }

            var block = copy[(from + found)..];
            from += found + 4;
            if (
                BinaryPrimitives.ReadUInt32LittleEndian(block[8..]) == LastGame
                && BinaryPrimitives.ReadUInt32LittleEndian(block[16..]) == Length
            )
            {
                var scores = block.Slice(Header, Length);
                return scores[8..].ContainsAnyExcept((byte)0)
                    ? 0
                    : BinaryPrimitives.ReadInt64LittleEndian(scores);
            }
        }
    }

    static (long Total, long Games)? Audited(ReadOnlySpan<byte> copy)
    {
        // "NDAT", its length, what it is, its size, then the total of all scores, the games, and a checksum.
        const int Header = 16,
            Sum = 12;
        for (var from = 0; ; )
        {
            var found = copy[from..].IndexOf("NDAT"u8);
            if (found < 0 || from + found + Header + Sum + 2 > copy.Length)
            {
                return null;
            }

            var block = copy[(from + found)..];
            from += found + 4;
            if (BinaryPrimitives.ReadUInt32LittleEndian(block[8..]) == Audit)
            {
                var data = block[Header..];
                return Checks(data[..Sum], data[Sum..])
                    ? (
                        BinaryPrimitives.ReadInt64LittleEndian(data),
                        BinaryPrimitives.ReadUInt32LittleEndian(data[8..])
                    )
                    : null;
            }
        }
    }

    /// <summary>The game's checksum: every byte added up, and the bits turned over.</summary>
    static bool Checks(ReadOnlySpan<byte> data, ReadOnlySpan<byte> checksum)
    {
        var sum = 0;
        foreach (var b in data)
        {
            sum += b;
        }

        return BinaryPrimitives.ReadUInt16LittleEndian(checksum) == (ushort)~sum;
    }

    /// <summary>The copies of one part of the game's memory, newest first.</summary>
    static IEnumerable<(int Start, int Length)> Copies(byte[] nv, ReadOnlySpan<byte> part)
    {
        List<(string Number, int Start, int Length)> copies = [];
        for (var from = 0; ; )
        {
            var found = nv.AsSpan(from).IndexOf("NFI2"u8);
            if (found < 0)
            {
                break;
            }

            var start = from + found;
            from = start + 4;
            // "…/LKRAM/00000003", then the file's length
            var before = nv.AsSpan(Math.Max(0, start - 48)..start);
            var name = before.IndexOf(part);
            if (name < 0 || name + part.Length > before.Length - 4 || start + 8 > nv.Length)
            {
                continue;
            }

            var length = 8L + BinaryPrimitives.ReadUInt32LittleEndian(nv.AsSpan(start + 4));
            if (start + length <= nv.Length)
            {
                var number = Encoding.ASCII.GetString(before[(name + part.Length)..^4]);
                copies.Add((number, start, (int)length));
            }
        }

        return copies
            .OrderByDescending(c => c.Number, StringComparer.Ordinal)
            .Select(c => (c.Start, c.Length));
    }

    static List<HighScore> Table(ReadOnlySpan<byte> copy)
    {
        // A block: "NMEM", its length, what it is, the size of an entry, how many, 8 bytes, then the entries.
        const int Header = 28;
        for (var from = 0; ; )
        {
            var found = copy[from..].IndexOf("NMEM"u8);
            if (found < 0 || from + found + Header > copy.Length)
            {
                return [];
            }

            var block = copy[(from + found)..];
            from += found + 4;
            if (
                BinaryPrimitives.ReadUInt32LittleEndian(block[8..]) != Champions
                || BinaryPrimitives.ReadUInt32LittleEndian(block[12..]) != Size
            )
            {
                continue;
            }

            var count = BinaryPrimitives.ReadUInt32LittleEndian(block[16..]);
            List<HighScore> scores = [];
            for (var i = 1; i <= Places.Length && i < count; i++)
            {
                if (Header + (i + 1) * Size > block.Length)
                {
                    break;
                }

                if (Entry(block.Slice(Header + i * Size, Size), Places[i - 1]) is { } entry)
                {
                    scores.Add(entry);
                }
            }

            return scores;
        }
    }

    static HighScore? Entry(ReadOnlySpan<byte> entry, string place)
    {
        var score = BinaryPrimitives.ReadInt64LittleEndian(entry[Score..]);
        if (score <= 0 || !Checks(entry[..Checksum], entry[Checksum..]))
        {
            return null;
        }

        var initials = entry[Initials..(Initials + 16)];
        var end = initials.IndexOf((byte)0);
        return new(
            place,
            Encoding.Latin1.GetString(end < 0 ? initials : initials[..end]).Trim(),
            score
        );
    }
}
