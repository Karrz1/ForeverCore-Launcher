using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Localization;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.App.Server;

/// <summary>
/// The MySQL of the repack (<c>mysql/</c> next to the server folder): its state and start / stop / restart, with the tail of MySQL's own
/// error log underneath. Not in the original, whose Start and Stop scripts handled MySQL together with the servers.
/// </summary>
public sealed class MySqlWindow : ServerFriendWindow
{
    private const int LogLines = 14;

    private readonly MySqlController _controller;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly OutlineText _status, _what, _state, _note, _logLabel;
    private readonly Lamp _lamp = new() { Radius = 4.5 };
    private readonly TextBox _log;
    private readonly FButton _start, _stop, _restart, _close;
    private readonly FCheck _withServer = new() { Width = 592, Height = 24 };
    private MySqlSnapshot? _last;
    private bool _polling;

    /// <summary>Shows the window (not modal: the state keeps being watched). Completes when it is closed.</summary>
    public static Task Open(Window owner, LauncherSettings settings)
    {
        if (ServerSession.MySql is not { } controller)
            return Task.CompletedTask;
        var window = new MySqlWindow(controller, settings);
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show(owner);
        return closed.Task;
    }

    public MySqlWindow() : this(new MySqlController(new MySqlLayout("", "", "", "", "", "", "", MySqlLayout.DefaultPort)), new LauncherSettings())
    {
    }

    private MySqlWindow(MySqlController controller, LauncherSettings settings)
    {
        _controller = controller;
        _status = AddStatusLine();
        _what = AddText("", 44, 228, 592, 62, 10);
        Place(_lamp, 44 - _lamp.Offset + 5, 306 - _lamp.Offset);
        _state = AddText("", 58, 297, 578, 18, 9.5);
        _withServer.IsChecked = settings.StopMySqlWithServer;
        _withServer.Click += (_, _) =>
        {
            settings.StopMySqlWithServer = _withServer.IsChecked;
            try
            {
                settings.Save();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Say(ServerStrings.T("console.nosave", e.Message), SkinPalette.Bad);
            }
        };
        Place(_withServer, 44, 320);
        _logLabel = AddText("", 44, 348, 592, 16, 8.5, SkinPalette.Txt2);
        _log = AddBox(44, 366, 592, 56, readOnly: true, points: 8.5, mono: true, multiline: true);
        _log.BorderThickness = new Avalonia.Thickness(0);
        _note = AddText("", 44, 428, 592, 26, 9);
        _start = AddButton("", 44, 458, 110, 40, async (_, _) => await RunAsync(controller.StartAsync, ask: null));
        _stop = AddButton("", 160, 458, 110, 40, async (_, _) => await RunAsync(controller.StopAsync, ask: "mysql.ask.stop"));
        _restart = AddButton("", 276, 458, 110, 40, async (_, _) => await RunAsync(controller.RestartAsync, ask: "mysql.ask.restart"));
        _close = AddButton("", 548, 458, 88, 40, (_, _) => Close());

        _controller.Message += OnMessage;
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        Opened += async (_, _) => await RefreshAsync();
        Closed += (_, _) =>
        {
            _controller.Message -= OnMessage;
            _timer.Stop();
        };
        OnLanguageChanged();
    }

    private static Localizer L => Localizer.Current;

    protected override void OnLanguageChanged()
    {
        FrameTitle = ServerStrings.T("mysql.title");
        _what.Text = ServerStrings.T("mysql.what");
        _withServer.Text = ServerStrings.T("mysql.withserver");
        _logLabel.Text = Path.GetFileName(_controller.Layout.ErrorLog);
        _start.Text = L.T("btn.start");
        _stop.Text = L.T("btn.stop");
        _restart.Text = L.T("btn.restart");
        _close.Text = L.T("chat.close");
        if (_last is not null)
            Apply(_last);
    }

    // ---- status ---------------------------------------------------------------------------------------------------------------

    private async Task RefreshAsync()
    {
        if (_polling)
            return;
        _polling = true;
        try
        {
            var snapshot = await Task.Run(_controller.GetSnapshot);
            var tail = await Task.Run(ReadTail);
            _last = snapshot;
            Apply(snapshot);
            if (_log.Text != tail)
            {
                _log.Text = tail;
                _log.CaretIndex = tail.Length;
                LogScroll.ToEnd(_log);
            }
        }
        finally
        {
            _polling = false;
        }
    }

    private void Apply(MySqlSnapshot s)
    {
        var port = s.Port;
        (_lamp.Kind, var head, var info) = (s.Operation, s.Running, s.Listening) switch
        {
            (MySqlOperation.Starting, _, _) => (LampKind.Amber, "mysql.btn.starting", ServerStrings.T("mysql.info.stopped", port)),
            (MySqlOperation.Stopping, _, _) => (LampKind.Amber, "mysql.btn.stopping", ServerStrings.T("mysql.info.stopped", port)),
            (_, true, true) => (LampKind.Green, "mysql.btn.running", ServerStrings.T("mysql.info.running", s.Pid!, port)),
            (_, true, false) => (LampKind.Amber, "mysql.btn.starting", ServerStrings.T("mysql.info.running", s.Pid!, port)),
            (_, false, true) => (LampKind.Red, "mysql.btn.taken", ServerStrings.T("mysql.info.taken", port)),
            _ => (LampKind.Off, "mysql.btn.stopped", ServerStrings.T("mysql.info.stopped", port)),
        };
        _status.Text = ServerStrings.T(head, port);
        _state.Text = info;
        var idle = s.Operation == MySqlOperation.Idle;
        _start.IsEnabled = idle && !s.Running && !s.PortTaken;
        _stop.IsEnabled = idle && s.Running;
        _restart.IsEnabled = idle && s.Running;
    }

    private string ReadTail()
    {
        try
        {
            using var stream = new FileStream(_controller.Layout.ErrorLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var queue = new Queue<string>();
            while (reader.ReadLine() is { } line)
            {
                queue.Enqueue(line);
                if (queue.Count > LogLines)
                    queue.Dequeue();
            }
            return string.Join('\n', queue);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    // ---- actions --------------------------------------------------------------------------------------------------------------

    private void OnMessage(string text) => Dispatcher.UIThread.Post(() => Say(text, Colors.White));

    private void Say(string text, Color color)
    {
        _note.Text = text;
        _note.Color = color;
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, string? ask)
    {
        // the game servers keep their data in this database: stopping it under them makes them fail
        if (ask is not null && await ServersRunningAsync() && !await FriendMessage.Ask(this, ServerStrings.T(ask), ServerStrings.T("mysql.title")))
            return;
        try
        {
            await action(CancellationToken.None);
        }
        catch (Exception e) when (e is ServerException or WowForeverLauncher.Core.Server.PortBusyException or IOException or UnauthorizedAccessException)
        {
            Say(e.Message, SkinPalette.Bad);
        }
        await RefreshAsync();
    }

    private static async Task<bool> ServersRunningAsync()
    {
        try
        {
            var snapshot = await Task.Run(ServerSession.Controller.GetSnapshot);
            return snapshot.AnyRunning;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
