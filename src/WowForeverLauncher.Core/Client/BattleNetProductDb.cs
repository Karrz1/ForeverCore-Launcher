using System.Text;

namespace WowForeverLauncher.Core.Client;

/// <summary>
/// Install paths found in a Battle.net product database (<c>ProgramData/Battle.net/Agent/product.db</c>, or the <c>.product.db</c>
/// in a game's client folder). The files are protobuf; the paths are strings preceded by their length: Windows form (<c>C:\...</c> or
/// <c>Z:/...</c>), or on macOS the plain path (<c>/Applications/World of Warcraft</c>), which is the first field of a product record.
/// </summary>
public static class BattleNetProductDb
{
    public static IReadOnlyList<string> ExtractPaths(ReadOnlySpan<byte> data)
    {
        var paths = new List<string>();
        for (int i = 1; i < data.Length - 2; i++)
        {
            byte b = data[i];
            bool letter = (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z');
            if (!letter || data[i + 1] != ':' || (data[i + 2] != '/' && data[i + 2] != '\\'))
                continue;
            int length = data[i - 1];
            if (length >= 128)
                continue;
            if (i >= 2 && data[i - 2] >= 128)
                length = (data[i - 2] & 0x7F) + (length << 7); // two-byte varint length
            if (length >= 3 && i + length <= data.Length)
            {
                paths.Add(Encoding.UTF8.GetString(data.Slice(i, length)));
                i += length - 1;
            }
        }
        // macOS: field 1 (tag 0x0A), its length, then an absolute path of printable characters
        for (int i = 2; i < data.Length; i++)
        {
            int length = data[i - 1];
            if (data[i] != '/' || data[i - 2] != 0x0A || length < 2 || length >= 128 || i + length > data.Length)
                continue;
            var text = data.Slice(i, length);
            if (text.IndexOfAnyInRange((byte)0, (byte)0x1F) >= 0 || text.Contains((byte)0x7F))
                continue;
            paths.Add(Encoding.UTF8.GetString(text));
            i += length - 1;
        }
        return paths;
    }

    public static IReadOnlyList<string> ReadPaths(string file)
    {
        try
        {
            return ExtractPaths(File.ReadAllBytes(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
