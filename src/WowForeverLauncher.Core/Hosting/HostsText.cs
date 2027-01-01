using System.Net;

namespace WowForeverLauncher.Core.Hosting;

/// <summary>Pure text edits of a hosts file. Lines the edit does not touch keep their exact bytes and line endings.</summary>
public static class HostsText
{
    public const string Marker = "wow-forever-join";

    private readonly record struct Row(string Body, string Eol);

    public static string Line(string portal, string address) => $"{address} {portal} # {Marker}";

    /// <summary>The address the first line naming <paramref name="portal"/> gives it, or null.</summary>
    public static string? AddressOf(string content, string portal)
    {
        foreach (var row in Parse(content))
            if (Tokens(row.Body, out _) is { Length: > 1 } tokens && Names(tokens, portal))
                return tokens[0];
        return null;
    }

    /// <summary>True when the file maps the portal, and (when <paramref name="address"/> is given) every such line maps it to that address.</summary>
    public static bool Has(string content, string portal, string? address)
    {
        var found = false;
        foreach (var row in Parse(content))
        {
            if (Tokens(row.Body, out _) is not { Length: > 1 } tokens || !Names(tokens, portal))
                continue;
            if (address is not null && !SameAddress(tokens[0], address))
                return false;
            found = true;
        }
        return found;
    }

    /// <summary>Content in which the portal resolves to <paramref name="address"/> and nowhere else.</summary>
    public static string Ensure(string content, string portal, string address, string defaultEol)
    {
        if (Has(content, portal, address))
            return content;
        var rows = Parse(content);
        var eol = DominantEol(rows, defaultEol);
        var kept = StripPortal(rows, portal);
        if (kept.Count > 0 && kept[^1].Eol.Length == 0 && kept[^1].Body.Length > 0)
            kept[^1] = kept[^1] with { Eol = eol };
        kept.Add(new Row(Line(portal, address), eol));
        return Join(kept);
    }

    /// <summary>Content without any mapping of the portal.</summary>
    public static string Remove(string content, string portal)
    {
        if (!Has(content, portal, null))
            return content;
        return Join(StripPortal(Parse(content), portal));
    }

    public static bool SameAddress(string a, string b) =>
        IPAddress.TryParse(a, out var x) && IPAddress.TryParse(b, out var y) ? x.Equals(y) : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The IP address in canonical form, or null when the text is not an IP address.</summary>
    public static string? NormalizeAddress(string text) =>
        (text.Contains('.') || text.Contains(':')) && IPAddress.TryParse(text, out var ip) ? ip.ToString() : null;

    private static List<Row> StripPortal(List<Row> rows, string portal)
    {
        var result = new List<Row>(rows.Count);
        foreach (var row in rows)
        {
            if (Tokens(row.Body, out var comment) is not { Length: > 1 } tokens || !Names(tokens, portal))
            {
                result.Add(row);
                continue;
            }
            var remaining = tokens.Skip(1).Where(n => !string.Equals(n, portal, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (remaining.Length > 0)
                result.Add(row with { Body = string.Join(' ', remaining.Prepend(tokens[0])) + (comment.Length > 0 ? " " + comment : "") });
        }
        return result;
    }

    private static bool Names(string[] tokens, string portal) =>
        tokens.Skip(1).Any(n => string.Equals(n, portal, StringComparison.OrdinalIgnoreCase));

    private static string[] Tokens(string body, out string comment)
    {
        var hash = body.IndexOf('#');
        comment = hash >= 0 ? body[hash..] : "";
        return (hash >= 0 ? body[..hash] : body).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
    }

    private static List<Row> Parse(string content)
    {
        var rows = new List<Row>();
        var start = 0;
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] != '\n')
                continue;
            var crlf = i > start && content[i - 1] == '\r';
            rows.Add(new Row(content[start..(crlf ? i - 1 : i)], crlf ? "\r\n" : "\n"));
            start = i + 1;
        }
        if (start < content.Length)
            rows.Add(new Row(content[start..], ""));
        return rows;
    }

    private static string DominantEol(List<Row> rows, string defaultEol)
    {
        var crlf = rows.Count(r => r.Eol == "\r\n");
        var lf = rows.Count(r => r.Eol == "\n");
        return crlf + lf == 0 ? defaultEol : crlf >= lf ? "\r\n" : "\n";
    }

    private static string Join(List<Row> rows) => string.Concat(rows.Select(r => r.Body + r.Eol));
}
