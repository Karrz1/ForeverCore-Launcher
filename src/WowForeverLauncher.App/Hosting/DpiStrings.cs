using System.Globalization;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Hosting;

/// <summary>The warnings about zapret, GoodbyeDPI, ByeDPI and the like (<see cref="WowForeverLauncher.Core.Net.DpiBypass"/>), English and Russian.</summary>
internal static class DpiStrings
{
    private const string PlayEn = "{0} is running on this PC. Tools like that change secure connections to get around blocked sites, and they break the game's login to another PC: the game says \"disconnected\" (BLZ51901016) and the server logs \"SSL Handshake failed\".\n\nClose {0} (or add trinity.actual.battle.net and {1} to its exceptions), turn off any VPN that is not the one you share with your friend, then press PLAY again.";
    private const string PlayRu = "На этом ПК запущен {0}. Такие программы меняют защищённые соединения, чтобы обходить блокировки, и ломают вход в игру на другом ПК: игра пишет «отключено» (BLZ51901016), а сервер пишет в журнал «SSL Handshake failed».\n\nЗакройте {0} (или добавьте trinity.actual.battle.net и {1} в его исключения), выключите VPN, если это не тот, что вы делите с другом, и снова нажмите «ИГРАТЬ».";
    private const string HostEn = "{0} is running on this PC. It can break your friends' logins (they get BLZ51901016, the server logs \"SSL Handshake failed\"). If they cannot get in, close {0} here and on their PCs.";
    private const string HostRu = "На этом ПК запущен {0}. Он может ломать вход вашим друзьям (у них BLZ51901016, сервер пишет «SSL Handshake failed»). Если они не могут войти, закройте {0} здесь и на их ПК.";

    /// <summary>Before PLAY to another PC's server: names the tool (<paramref name="tool"/>, e.g. "zapret, ByeDPI") and says what to do. The caller adds its own question.</summary>
    public static string PlayWarning(string tool, string serverAddress) => Format(PlayEn, PlayRu, tool, serverAddress);

    /// <summary>When Host for friends is turned on: the same tools on the server PC break the friends' logins too.</summary>
    public static string HostWarning(string tool) => Format(HostEn, HostRu, tool, "");

    private static string Format(string en, string ru, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Localizer.Current.Language == Localizer.Russian ? ru : en, args);
}
