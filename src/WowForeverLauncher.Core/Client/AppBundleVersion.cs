using System.Diagnostics;
using System.Xml;
using System.Xml.Linq;

namespace WowForeverLauncher.Core.Client;

/// <summary>
/// The version of a macOS app, from <c>CFBundleVersion</c> in its <c>Contents/Info.plist</c> (the native client's is its build, like <c>1.60.1.70938</c>,
/// the same string the Windows program's version resource gives). The Mach-O program itself has no version resource.
/// </summary>
public static class AppBundleVersion
{
    private static readonly string[] Keys = ["CFBundleVersion", "CFBundleShortVersionString"];

    /// <summary>
    /// The version of the app in <paramref name="appDir"/> (the <c>X.app</c> folder); null when there is no readable plist or it has none.
    /// A binary plist is converted to XML by <paramref name="toXml"/> (default: <c>/usr/bin/plutil -convert xml1 -o -</c>).
    /// </summary>
    public static string? Read(string appDir, Func<string, string?>? toXml = null)
    {
        try
        {
            var plist = Path.Combine(appDir, "Contents", "Info.plist");
            if (!File.Exists(plist))
                return null;
            var bytes = File.ReadAllBytes(plist);
            var text = bytes.AsSpan().StartsWith("bplist"u8) ? (toXml ?? PlutilXml)(plist) : System.Text.Encoding.UTF8.GetString(bytes);
            return text is null ? null : Parse(text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The first of <c>CFBundleVersion</c> and <c>CFBundleShortVersionString</c> in an XML property list, or null.</summary>
    public static string? Parse(string xml)
    {
        try
        {
            // the plist's DOCTYPE names Apple's DTD: skipped, never fetched
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            var dict = XDocument.Load(reader).Root?.Element("dict");
            if (dict is null)
                return null;
            var values = new Dictionary<string, string>();
            foreach (var key in dict.Elements("key"))
            {
                // the value is the next element: whitespace between them is a text node
                if (key.ElementsAfterSelf().FirstOrDefault() is { Name.LocalName: "string" } value)
                    values[key.Value] = value.Value.Trim();
            }
            return Keys.Select(k => values.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static string? PlutilXml(string plist)
    {
        try
        {
            var info = new ProcessStartInfo("/usr/bin/plutil") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "-convert", "xml1", "-o", "-", plist })
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            if (process is null)
                return null;
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(5000))
            {
                process.Kill();
                return null;
            }
            return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
