using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Join;

/// <summary>Texts of the Join window the original had no key for (the info block about a typed code and native-only messages), English and Russian.</summary>
internal static class JoinStrings
{
    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        ["paste"] = ("Paste", "Вставить"),
        ["info.server"] = ("Server", "Сервер"),
        ["info.address"] = ("Address", "Адрес"),
        ["info.lan"] = ("Same network", "Та же сеть"),
        ["info.vpn"] = ("VPN", "VPN"),
        ["info.tunnel"] = ("Tunnel", "Туннель"),
        ["info.group"] = ("Region group", "Группа региона"),
        ["info.key"] = ("Public key", "Открытый ключ"),
        ["info.ca"] = ("Certificate", "Сертификат"),
        ["info.unnamed"] = ("(unnamed)", "(без названия)"),
        ["info.viatunnel"] = ("through a Cloudflare tunnel", "через туннель Cloudflare"),
        ["err.save"] = ("The server was found but the settings could not be saved: {0}", "Сервер найден, но настройки сохранить не удалось: {0}"),

        // the original's texts that name the Windows prompt, for the other systems
        ["ask.trust"] = ("Trust the server \"{0}\"?\n\nIts certificate is the one in the code your friend gave you (fingerprint {1}). It can vouch only for names under actual.battle.net, never for other websites.\n\nThe system may ask for your password once.",
            "Доверять серверу «{0}»?\n\nЕго сертификат совпадает с кодом от друга (отпечаток {1}). Он может подтверждать только имена в actual.battle.net и никогда другие сайты.\n\nСистема может один раз запросить пароль."),
        ["step.trust"] = ("Trusting your friend's certificate (the system may ask for permission)...", "Добавляю сертификат друга (система может запросить разрешение)..."),
        ["err.trust"] = ("The certificate was not added (permission refused?). Press Join to try again.", "Сертификат не добавлен (отказано в разрешении?). Нажмите «Подключиться», чтобы повторить."),
    };

    /// <summary>The original's text on Windows (it names the Windows prompt), <paramref name="neutralKey"/>'s text everywhere else.</summary>
    public static string ForSystem(string originalKey, string neutralKey, params object[] args) =>
        OperatingSystem.IsWindows() ? Localizer.Current.T(originalKey, args) : T(neutralKey, args);

    public static string T(string key, params object[] args)
    {
        var text = Localizer.Pick("JoinStrings.cs", key, Table[key]);
        return args.Length == 0 ? text : string.Format(text, args);
    }
}
