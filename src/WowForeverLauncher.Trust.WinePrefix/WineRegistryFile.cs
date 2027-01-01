using System.Text;

namespace WowForeverLauncher.Trust.WinePrefix;

/// <summary>
/// Reads and edits the certificate keys of a Wine registry file (system.reg). Wine keeps one section per key:
/// <c>[Software\\Microsoft\\...] &lt;unix time&gt;</c>, a <c>#time=</c> line, the values, an empty line. Only the root certificate
/// sections are touched; every other byte of the file is kept. The file is read as Latin-1 so that it round-trips exactly.
/// </summary>
public sealed class WineRegistryFile
{
    private const string StoreKey = @"Software\\Microsoft\\SystemCertificates\\Root\\Certificates";
    private static readonly Encoding Latin1 = Encoding.Latin1;
    private readonly List<string> _lines;

    private WineRegistryFile(List<string> lines) => _lines = lines;

    public static WineRegistryFile Load(string path) => Parse(File.ReadAllText(path, Latin1));

    public static WineRegistryFile Parse(string text) => new([.. text.Split('\n')]);

    public string Text => string.Join('\n', _lines);

    public void Save(string path)
    {
        var temp = path + ".forever-tmp";
        File.WriteAllText(temp, Text, Latin1);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The Blob value of the certificate with this SHA-1 thumbprint, or null when the prefix does not have it.</summary>
    public byte[]? FindBlob(string thumbprint)
    {
        var start = FindSection(thumbprint);
        if (start < 0)
            return null;
        var end = SectionEnd(start);
        for (var i = start + 1; i < end; i++)
        {
            if (!_lines[i].StartsWith("\"Blob\"=hex", StringComparison.OrdinalIgnoreCase))
                continue;
            var hex = new StringBuilder(_lines[i][(_lines[i].IndexOf(':') + 1)..]);
            while (hex.Length > 0 && hex[^1] == '\\' && i + 1 < end)
            {
                hex.Length--;
                hex.Append(_lines[++i].Trim());
            }
            return ParseHex(hex.ToString());
        }
        return null;
    }

    /// <summary>Adds the certificate (or replaces the section of the same thumbprint). Returns true when the text changed.</summary>
    public bool Add(string thumbprint, byte[] blob, DateTimeOffset now)
    {
        thumbprint = thumbprint.ToUpperInvariant();
        var section = BuildSection(thumbprint, blob, now);
        var existing = FindSection(thumbprint);
        if (existing >= 0)
        {
            if (FindBlob(thumbprint)?.AsSpan().SequenceEqual(blob) == true)
                return false;
            _lines.RemoveRange(existing, SectionEnd(existing) - existing);
            _lines.InsertRange(existing, section);
            return true;
        }
        _lines.InsertRange(InsertionPoint(thumbprint), section);
        return true;
    }

    /// <summary>Removes the section of this thumbprint. Returns true when it was there.</summary>
    public bool Remove(string thumbprint)
    {
        var start = FindSection(thumbprint);
        if (start < 0)
            return false;
        _lines.RemoveRange(start, SectionEnd(start) - start);
        return true;
    }

    private static List<string> BuildSection(string thumbprint, byte[] blob, DateTimeOffset now)
    {
        var fileTime = now.ToFileTime();
        var section = new List<string>
        {
            $"[{StoreKey}\\\\{thumbprint}] {now.ToUnixTimeSeconds()}",
            $"#time={fileTime:x}",
        };
        var value = new StringBuilder("\"Blob\"=hex:");
        var lineStart = 0;
        for (var i = 0; i < blob.Length; i++)
        {
            value.Append(blob[i].ToString("x2"));
            if (i == blob.Length - 1)
                break;
            value.Append(',');
            if (value.Length - lineStart >= 76)
            {
                value.Append("\\\n  ");
                lineStart = value.Length - 2;   // Wine counts the two spaces of the indent
            }
        }
        section.AddRange(value.ToString().Split('\n'));
        section.Add("");
        return section;
    }

    private static byte[]? ParseHex(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var bytes = new byte[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!byte.TryParse(parts[i], System.Globalization.NumberStyles.HexNumber, null, out bytes[i]))
                return null;
        return bytes;
    }

    private static bool IsHeader(string line) => line.Length > 0 && line[0] == '[';

    private int FindSection(string thumbprint)
    {
        var header = $"[{StoreKey}\\\\{thumbprint}]";
        for (var i = 0; i < _lines.Count; i++)
            if (_lines[i].StartsWith(header, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    private int SectionEnd(int start)
    {
        var i = start + 1;
        while (i < _lines.Count && !IsHeader(_lines[i]))
            i++;
        // the empty element after the file's last newline belongs to no section
        if (i == _lines.Count && _lines[^1].Length == 0)
            i--;
        return i;
    }

    private int InsertionPoint(string thumbprint)
    {
        var prefix = $"[{StoreKey}\\\\";
        var last = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            if (!_lines[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;
            var name = _lines[i][prefix.Length..];
            name = name[..Math.Max(name.IndexOf(']'), 0)];
            if (string.CompareOrdinal(name.ToUpperInvariant(), thumbprint) > 0)
                return i;
            last = i;
        }
        if (last >= 0)
            return SectionEnd(last);
        var crls = _lines.FindIndex(l => l.StartsWith(@"[Software\\Microsoft\\SystemCertificates\\Root\\CRLs]", StringComparison.OrdinalIgnoreCase));
        if (crls >= 0)
            return crls;
        // appending: the file ends with "\n", which split into a last empty element; keep that element last
        var end = _lines.Count > 0 && _lines[^1].Length == 0 ? _lines.Count - 1 : _lines.Count;
        if (end > 0 && _lines[end - 1].Length != 0)
            _lines.Insert(end++, "");
        return end;
    }
}
