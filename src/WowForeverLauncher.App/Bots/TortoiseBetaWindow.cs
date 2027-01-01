using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using WowForeverLauncher.App.Settings;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;

namespace WowForeverLauncher.App.Bots;

/// <summary>
/// Downloads, checks and unpacks the TortoiseBots beta into its own folder (<see cref="TortoiseBeta.UnpackAsync"/>), with the progress and a
/// Cancel button. The install itself (MySQL, certificates, first account) is the package's normal install window, opened by the caller.
/// The result is null when it worked, else the reason (empty when the player cancelled).
/// </summary>
public sealed class TortoiseBetaWindow : SettingsFriendWindow
{
    private readonly TextBlock _text = new()
    {
        FontFamily = SkinFonts.Reading,
        FontSize = 13,
        LineHeight = 18,
        TextWrapping = TextWrapping.Wrap,
        Foreground = SkinPalette.Brush(SkinPalette.Txt),
    };
    private readonly CancellationTokenSource _cancel = new();
    private string? _result = "";

    /// <summary>The window with nothing to download (the pop-up tests open every window this way); <see cref="Open"/> gives it its job.</summary>
    public TortoiseBetaWindow()
    {
        SetTitle(TortoiseStrings.T("btn.beta"));
        Place(_text, 44, 198, 592, 246);
        var cancel = Button(TortoiseStrings.T("cancel"), 492, 458, 144, 40);
        cancel.Click += (_, _) => _cancel.Cancel();
        Closing += (_, _) => _cancel.Cancel();
        Show(TortoiseStrings.T("downloading", ""));
    }

    private TortoiseBetaWindow(Func<TortoiseBetaWindow, HttpClient, CancellationToken, Task> job) : this()
    {
        Opened += async (_, _) =>
        {
            _result = await RunAsync(job);
            Close();
        };
    }

    /// <summary>Shows <paramref name="text"/> as the window's step (any thread).</summary>
    internal void Show(string text) => Dispatcher.UIThread.Post(() => _text.Text = text);

    /// <summary>Shows the download's progress (any thread).</summary>
    internal void Report(DownloadProgress p)
    {
        if (p.RetryNote is { } note)
            Show(TortoiseStrings.T("downloading", note));
        else if (p.Total > 0 && p.Completed >= p.Total)
            Show(TortoiseStrings.T("unpacking"));
        else
            Show(TortoiseStrings.T("downloading", p.Total > 0 ? $"{Mb(p.Completed)} / {Mb(p.Total)}" : Mb(p.Completed)));
    }

    private async Task<string?> RunAsync(Func<TortoiseBetaWindow, HttpClient, CancellationToken, Task> job)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        try
        {
            await job(this, http, _cancel.Token);
            return null;
        }
        catch (OperationCanceledException)
        {
            return "";
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException
            or System.IO.InvalidDataException or WowForeverLauncher.Core.Server.ServerException or System.ComponentModel.Win32Exception)
        {
            return e.Message;
        }
    }

    internal static string Mb(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes >> 20} MB";

    /// <summary>Shows the window over <paramref name="owner"/> until the download finished, failed or was cancelled.</summary>
    public static Task<string?> Open(Window owner, TortoiseBetaRelease release, string betaRoot) =>
        Run(owner, (w, http, cancel) => TortoiseBeta.UnpackAsync(http, release, betaRoot, w.Report, cancel));

    /// <summary>
    /// Shows the window over <paramref name="owner"/> while <paramref name="job"/> runs (it reports through <see cref="Show"/> and
    /// <see cref="Report"/>). Null when it worked, empty when the player cancelled, else the reason.
    /// </summary>
    public static async Task<string?> Run(Window owner, Func<TortoiseBetaWindow, HttpClient, CancellationToken, Task> job)
    {
        var window = new TortoiseBetaWindow(job);
        await window.ShowDialog(owner);
        return window._result;
    }
}
