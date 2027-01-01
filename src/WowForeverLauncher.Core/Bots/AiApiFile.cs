using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Bots;

/// <summary>
/// <c>BotBridge/api.txt</c>: the player's own AI service for our program (it reads the file at its start). The key is kept only here, never in
/// <c>ai-bots.txt</c>. It sits in the realm's BotBridge folder, so a repack update leaves it alone. The launcher deletes only a file it
/// wrote itself (the first line), never one written by hand.
/// </summary>
public sealed partial class AiApiFile(BotPaths paths)
{
    public const string Mark = "# Your own AI service, set by the launcher's AI BOTS tab (change it there). The key stays on this PC.";

    public string FilePath => paths.ApiFile;

    public void Write(string url, string model, string key)
    {
        Directory.CreateDirectory(paths.BridgeDir);
        var text = Mark + "\r\nurl = " + url + "\r\nmodel = " + model + "\r\nkey = " + key + "\r\n";
        var file = FilePath;
        var temp = file + ".tmp";
        // the key must not be readable by other accounts of this PC (the mode is ignored on Windows)
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temp, options))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            writer.Write(text);
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>Deletes api.txt when this launcher wrote it.</summary>
    public void Clear()
    {
        try
        {
            if (File.Exists(FilePath) && File.ReadLines(FilePath).FirstOrDefault() == Mark)
                File.Delete(FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The key in the file ("" when there is none, or no file).</summary>
    public string ReadKey()
    {
        try
        {
            foreach (var line in File.ReadLines(FilePath))
            {
                var hash = line.IndexOf('#');
                if (KeyLine().Match(hash >= 0 ? line[..hash] : line) is { Success: true } m)
                    return m.Groups[1].Value.Trim('"');
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return "";
    }

    [GeneratedRegex(@"^\s*key\s*=\s*(.*?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex KeyLine();
}
