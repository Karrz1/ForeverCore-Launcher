using System.Globalization;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Hosting;

/// <summary>
/// Texts of the host window that the original had no key for (the native launcher edits the conf files, certificates and hosts file itself instead of running
/// PowerShell scripts) and the original's texts that name Windows-only things (the Windows prompt, the Windows firewall), reworded for the other systems.
/// English and Russian; everything else (host.*, tunnel.*, chat.close) comes from <see cref="Localizer"/>.
/// </summary>
internal static class HostStrings
{
    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        ["ways.title"] = ("Settings", "Настройки"),
        ["settings"] = ("Settings...", "Настройки..."),
        ["working"] = ("Working...", "Работаю..."),
        ["kit"] = ("Friend kit", "Набор для друга"),
        ["kit.tip"] = ("A zip with ca.pem, instructions and join scripts, for a friend who joins without the join code. Never contains ca.key.", "Zip с ca.pem, инструкцией и скриптами подключения, для друга, который заходит без кода. Никогда не содержит ca.key."),
        ["back"] = ("Back", "Назад"),
        ["tab.address"] = ("Address", "Адрес"),
        ["tab.folders"] = ("Folders", "Папки"),
        ["tab.cert"] = ("Certificate and hosts", "Сертификат и hosts"),
        ["mode.auto"] = ("My internet address", "Мой адрес в интернете"),
        ["mode.auto.note"] = ("Looked up each time you turn hosting on. Friends anywhere reach you through the ports your router forwards.", "Определяется при каждом включении. Друзья из любой сети заходят через проброшенные порты роутера."),
        ["mode.lan"] = ("Home network only", "Только домашняя сеть"),
        ["mode.lan.note"] = ("Only players in your home network can join. Nothing to set up in your router.", "Зайти могут только игроки вашей домашней сети. Роутер настраивать не нужно."),
        ["mode.custom"] = ("This name or address:", "Это имя или адрес:"),
        ["custom.hint"] = ("myserver.duckdns.org", "myserver.duckdns.org"),
        ["vpn"] = ("VPN address (optional)", "Адрес в VPN (необязательно)"),
        ["vpn.hint"] = ("Radmin VPN / ZeroTier address of this PC", "Адрес этого ПК в Radmin VPN / ZeroTier"),
        ["realm"] = ("Realm id", "Номер мира"),
        ["dir.server"] = ("Server folder (contains bnetserver.conf and worldserver.conf)", "Папка сервера (в ней bnetserver.conf и worldserver.conf)"),
        ["dir.certs"] = ("Certificate folder (chain.pem, server.key, ca.pem, ca.key; keep ca.key private)", "Папка сертификатов (chain.pem, server.key, ca.pem, ca.key; ca.key держите в тайне)"),
        ["browse"] = ("Browse...", "Обзор..."),
        ["portal"] = ("Portal", "Портал"),
        ["portal.note"] = ("The login page name; ends in .{0}", "Имя страницы входа; заканчивается на .{0}"),
        ["pick.server"] = ("Server folder", "Папка сервера"),
        ["pick.certs"] = ("Certificate folder", "Папка сертификатов"),
        ["cert.gen"] = ("Generate", "Создать"),
        ["cert.regen"] = ("Regenerate (new CA)", "Создать заново (новый CA)"),
        ["cert.renew"] = ("Renew server certificate", "Обновить сертификат сервера"),
        ["cert.renew.tip"] = ("New server certificate under the same CA: friends keep trusting it.", "Новый сертификат сервера от того же CA: друзьям ничего менять не нужно."),
        ["cert.trust"] = ("Trust on this PC", "Доверять на этом ПК"),
        ["cert.untrust"] = ("Remove trust", "Убрать доверие"),
        ["hosts.add"] = ("Point the portal at this PC", "Направить портал на этот ПК"),
        ["hosts.remove"] = ("Remove the line", "Убрать строку"),

        // one summary line of the main page (the first problem, else the certificate) and the certificate tab (full)
        ["sum.cert"] = ("Certificate for {0}, valid until {1} ({2}).", "Сертификат для {0}, действует до {1} ({2})."),
        ["sum.cert.none"] = ("No certificate yet: make one under Settings...", "Сертификата ещё нет: создайте его в «Настройки...»"),
        ["sum.cert.bad"] = ("The certificate files cannot be read.", "Файлы сертификата не читаются."),
        ["sum.trust.no"] = ("The CA is not trusted in {0} yet: the game will refuse the certificate.", "CA пока не в доверенных ({0}): игра отвергнет сертификат."),
        ["sum.hosts.no"] = ("{0} is not in the hosts file yet.", "{0} пока нет в файле hosts."),
        ["days.left"] = ("{0} days left", "осталось дней: {0}"),
        ["days.expired"] = ("expired", "истёк"),
        ["full.cert"] = ("Certificate for {0}, valid until {1} ({2}).\nCA fingerprint (SHA-256): {3}", "Сертификат для {0}, действует до {1} ({2}).\nОтпечаток CA (SHA-256): {3}"),
        ["full.cert.bad"] = ("The certificate files in {0} cannot be read: {1}", "Файлы сертификата в {0} не читаются: {1}"),
        ["full.cert.none"] = ("No certificate yet in {0}. Generate one: a CA of your own, limited to names under {1}, and a certificate for the portal.", "В {0} сертификата ещё нет. Создайте его: собственный CA, ограниченный именами в {1}, и сертификат для портала."),
        ["full.trust.yes"] = ("The CA is trusted in {0}.", "CA в доверенных: {0}."),
        ["full.trust.no"] = ("The CA is NOT trusted in {0} yet: the game will refuse the server's certificate.", "CA пока НЕ в доверенных ({0}): игра отвергнет сертификат сервера."),
        ["full.hosts.no"] = ("{0} is not in the hosts file ({1}). bnetserver and the game need it to find the login server.", "{0} нет в файле hosts ({1}). bnetserver и игре он нужен, чтобы найти сервер входа."),
        ["full.hosts.yes"] = ("{0} → {1} in {2}.", "{0} → {1} в {2}."),

        // log lines
        ["log.nosave"] = ("Could not save the hosting settings: {0}", "Не удалось сохранить настройки: {0}"),
        ["log.failed"] = ("Failed: {0}", "Ошибка: {0}"),
        ["log.portal"] = ("The portal must end in .{0}.", "Портал должен заканчиваться на .{0}."),
        ["ask.newca"] = ("This makes a new certificate authority. Friends who trusted the old one need a new friend kit. This PC stops trusting the old one. Continue?",
            "Будет создан новый центр сертификации. Друзьям, доверявшим старому, понадобится новый набор. Этот ПК перестанет доверять старому. Продолжить?"),
        ["log.oldca"] = ("This PC still trusts the old certificate authority, so no new one was made: {0}", "Этот ПК всё ещё доверяет старому центру сертификации, поэтому новый не создан: {0}"),
        ["log.certs"] = ("Certificates written to {0}.", "Сертификаты записаны в {0}."),
        ["log.conf.ok"] = ("bnetserver.conf now points at the new files. Restart the server.", "bnetserver.conf теперь указывает на новые файлы. Перезапустите сервер."),
        ["log.conf.manual"] = ("Point CertificatesFile at {0} and PrivateKeyFile at {1} in bnetserver.conf.", "Укажите в bnetserver.conf CertificatesFile = {0} и PrivateKeyFile = {1}."),
        ["log.renewed"] = ("New server certificate written under the same CA. Restart the server; friends need nothing new.", "Новый сертификат сервера записан под тем же CA. Перезапустите сервер; друзьям ничего нового не нужно."),
        ["log.hosts.ok"] = ("The hosts file is up to date.", "Файл hosts актуален."),
        ["log.clipboard"] = ("The line is on the clipboard.", "Строка в буфере обмена."),
        ["log.nolan"] = ("No network card with a router was found. Connect this PC to your network and try again.", "Сетевая карта с роутером не найдена. Подключите этот ПК к сети и повторите."),
        ["log.badaddress"] = ("That is not an address or name.", "Это не адрес и не имя."),
        ["log.nolookup"] = ("Could not look up your internet address. Check the internet connection, or type an address.", "Не удалось определить ваш адрес в интернете. Проверьте подключение или введите адрес вручную."),
        ["log.fw.no"] = ("The Windows Firewall rule was not added. Allow TCP ports 1119, 8081 and 8085 in the firewall yourself, or friends cannot join.", "Правило брандмауэра Windows не добавлено. Сами разрешите в брандмауэре порты TCP 1119, 8081 и 8085, иначе друзья не смогут зайти."),
        ["log.gencert"] = ("Generate the certificate first.", "Сначала создайте сертификат."),
        ["kit.save"] = ("Save the friend kit", "Сохранить набор для друга"),
        ["kit.zip"] = ("Zip file", "Zip-файл"),
        ["log.kit"] = ("Friend kit written to {0}. It holds the certificate of your CA, never its key. Send it only to people you trust.", "Набор для друга записан в {0}. В нём сертификат вашего CA, но никогда не его ключ. Отправляйте его только тем, кому доверяете."),

        // the original's texts that name the Windows prompt or the Windows firewall, for the other systems
        ["ask.on"] = ("Let friends join this server?\n\nThe login and world ports (TCP 1119, 8081, 8085) of this PC are opened to the internet in your router when it allows that. Open them in your firewall too if you use one. The database stays closed.\n\nOnly give the code to people you trust. Turn it off here any time.",
            "Разрешить друзьям заходить на этот сервер?\n\nПорты входа и мира (TCP 1119, 8081, 8085) этого ПК откроются в интернет в роутере, если он это позволяет. Если у вас есть брандмауэр, откройте их и в нём. База данных остаётся закрытой.\n\nОтдавайте код только тем, кому доверяете. Выключить доступ можно здесь в любой момент."),
        ["ask.all"] = ("Let friends join this server?\n\nThe login and world ports (TCP 1119, 8081, 8085) of this PC are opened in your router when it allows that. Open them in your firewall too if you use one. A Cloudflare tunnel is opened too, as a backup. The database stays closed.\n\nOnly give the code to people you trust. Turn it off here any time.",
            "Разрешить друзьям заходить на этот сервер?\n\nПорты входа и мира (TCP 1119, 8081, 8085) этого ПК откроются в роутере, если он это позволяет. Если у вас есть брандмауэр, откройте их и в нём. Дополнительно откроется туннель Cloudflare как запасной путь. База данных остаётся закрытой.\n\nОтдавайте код только тем, кому доверяете. Выключить доступ можно здесь в любой момент."),
        ["vpn.ask"] = ("Let friends join this server through {0}?\n\nFriends reach this PC at {1} in {0}. The login and world ports (TCP 1119, 8081, 8085) must be open in your firewall if you use one; the database stays closed. Nothing changes in your router.\n\nYour friends must be in the same {0} network.",
            "Разрешить друзьям заходить на этот сервер через {0}?\n\nДрузья подключаются к этому ПК по адресу {1} в {0}. Порты входа и мира (TCP 1119, 8081, 8085) должны быть открыты в брандмауэре, если он у вас есть; база данных остаётся закрытой. В роутере ничего не меняется.\n\nДрузья должны быть в той же сети {0}."),
        ["step.conf"] = ("Setting up the server for friends...", "Настраиваю сервер для друзей..."),
        ["nocode"] = ("No code could be made: the internet address or the certificate (ca.pem) is missing. Make the certificate under Settings first.",
            "Код не создан: нет интернет-адреса или сертификата (ca.pem). Сначала создайте сертификат в «Настройки»."),
        ["fw.hint"] = ("Open TCP 1119, 8081 and 8085 in your firewall if you use one.", "Если у вас есть брандмауэр, откройте в нём TCP 1119, 8081 и 8085."),
        ["fw.hint.mac"] = ("If the macOS firewall asks whether bnetserver and worldserver may accept incoming connections, choose Allow (System Settings > Network > Firewall).", "Если брандмауэр macOS спросит, можно ли bnetserver и worldserver принимать входящие подключения, выберите «Разрешить» (Системные настройки > Сеть > Брандмауэр)."),
    };

    /// <summary>The text of <paramref name="key"/>; on macOS a ".mac" twin of the key wins when there is one.</summary>
    public static string T(string key)
    {
        if (OperatingSystem.IsMacOS() && Table.TryGetValue(key + ".mac", out var mac))
            return Localizer.Pick("HostStrings.cs", key + ".mac", mac);
        return Table.TryGetValue(key, out var entry) ? Localizer.Pick("HostStrings.cs", key, entry) : Localizer.Current.T(key);
    }

    public static string T(string key, params object[] args)
    {
        var text = T(key);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, text, args);
        }
        catch (FormatException)
        {
            return text;
        }
    }

    /// <summary>The original's text on Windows (it names the Windows prompt and firewall), <paramref name="neutralKey"/>'s text everywhere else.</summary>
    public static string ForSystem(string originalKey, string neutralKey, params object[] args) =>
        OperatingSystem.IsWindows() ? Localizer.Current.T(originalKey, args) : T(neutralKey, args);
}
