using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Setup;

/// <summary>
/// Texts of the first-run forms that have no key in the shared <see cref="LocalizationTable"/> (the original's SetupForm wrote its texts in
/// plain English; its start form reuses the table's <c>start.*</c> keys). English and Russian, selected by the <see cref="Localizer"/> language;
/// a key that is not here is looked up in the shared table.
/// </summary>
internal static class SetupText
{
    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        // the Welcome form: the original's three choices, mapped to what this launcher does
        ["welcome.setup"] = ("Set up my server", "Настроить мой сервер"),
        ["welcome.setup.what"] = ("Your own server with bots on this PC. A guided setup: game folder, start command, server folder, certificate, hosts line and your first account.",
            "Свой сервер с ботами на этом ПК. Пошаговая настройка: папка игры, команда запуска, папка сервера, сертификат, строка hosts и первый аккаунт."),
        ["welcome.own.what"] = ("Nothing is made for you. For a server you built and run yourself on this PC: the setup asks for its folder and connects your game to it.",
            "Ничего не создаётся. Для сервера, который вы собрали и запускаете сами на этом ПК: настройка спросит его папку и подключит к нему игру."),

        // the Welcome form of a package that was never installed: its first choice installs it
        ["welcome.install"] = ("Install my server", "Установить мой сервер"),
        ["welcome.install.what"] = ("Your own server with bots on this PC, in one click: the database, your game's map data, the certificate, the add-on and the shortcuts. About 20 to 40 minutes the first time.",
            "Свой сервер с ботами на этом ПК в один клик: база данных, данные карт из вашей игры, сертификат, аддон и ярлыки. В первый раз около 20-40 минут."),

        // the install window: ready
        ["install.title"] = ("Install", "Установка"),
        ["install.ready.head"] = ("Install WoW Forever Bots on this PC", "Установка WoW Forever Bots на этот ПК"),
        ["install.ready.what"] = ("This folder is not installed yet. The install sets up the database, the certificate and the ForeverBots add-on, builds the map data from your own game, and starts the server.",
            "Эта папка ещё не установлена. Установка настроит базу данных, сертификат и аддон ForeverBots, соберёт данные карт из вашей игры и запустит сервер."),
        ["install.folder"] = ("Package folder", "Папка пакета"),
        ["install.game"] = ("Game folder", "Папка игры"),
        ["install.space"] = ("Free space", "Свободное место"),
        ["install.browse"] = ("Browse...", "Обзор..."),
        ["install.game.looking"] = ("Looking for your game folder...", "Ищем папку игры..."),
        ["install.game.ok"] = ("✓ Build {0}: the server accepts this client", "✓ Версия {0}: сервер принимает этот клиент"),
        ["install.game.none"] = ("No game folder found. Press Browse and choose the folder of your WoW Forever game.", "Папка игры не найдена. Нажмите «Обзор» и выберите папку вашей игры WoW Forever."),
        ["install.game.untested"] = ("! Build {0} is newer than this package was tested with. Install asks whether to play it anyway, at your own risk.",
            "! Версия {0} новее, чем проверена эта сборка. «Установить» спросит, играть ли на ней на свой страх и риск."),
        ["install.game.bad"] = ("✗ Build {0}: this server does not accept it. Choose another game folder.", "✗ Версия {0}: сервер её не принимает. Выберите другую папку игры."),
        ["install.space.ok"] = ("{0} free. About 50 GB are needed while the game data is built; 3 GB stay.", "Свободно {0}. Пока строятся данные игры, нужно около 50 ГБ; останется 3 ГБ."),
        ["install.space.low"] = ("Only {0} free, about 50 GB are needed. Free some space before you install.", "Свободно только {0}, нужно около 50 ГБ. Освободите место перед установкой."),
        ["install.space.unknown"] = ("About 50 GB are needed while the game data is built; 3 GB stay.", "Пока строятся данные игры, нужно около 50 ГБ; останется 3 ГБ."),
        ["install.note.win"] = ("About 20 to 40 minutes the first time. Windows asks for permission when a step needs it: the certificate and the hosts line, and the add-on if the game folder is protected.",
            "В первый раз около 20-40 минут. Windows спросит разрешение, когда оно понадобится: для сертификата и строки hosts, а для аддона - если папка игры защищена."),
        ["install.note.linux"] = ("About 20 to 40 minutes the first time. Your system asks for your password when a step needs it (certificate and hosts entry).",
            "В первый раз около 20-40 минут. Система спросит пароль, когда он понадобится (сертификат и запись в hosts)."),
        ["install.note.mac"] = ("About 20 to 40 minutes the first time. Your Mac asks for your password when a step needs it (certificate and hosts entry).",
            "В первый раз около 20-40 минут. Mac спросит пароль, когда он понадобится (сертификат и запись в hosts)."),
        ["install.btn.install"] = ("Install", "Установить"),
        ["install.btn.retry"] = ("Try again", "Повторить"),
        ["install.btn.log"] = ("Open log", "Открыть журнал"),
        ["install.btn.account"] = ("Create account", "Создать аккаунт"),
        ["install.cancelled"] = ("The install was stopped. The steps that are done are kept.", "Установка остановлена. Сделанные шаги сохранены."),

        // the install window: running, finished, stopped
        ["install.run.head"] = ("Installing... step {0} of {1}", "Установка... шаг {0} из {1}"),
        ["install.run.starting"] = ("Starting the install...", "Запускаем установку..."),
        ["install.run.slow"] = ("The slow part: 10 to 20 minutes. You can minimise this window; the install keeps running.", "Самая долгая часть: 10-20 минут. Окно можно свернуть, установка продолжится."),
        ["install.run.perm"] = ("A permission window may be waiting for you (certificate and hosts entry). Answer it so the install can go on.", "Возможно, вас ждёт окно запроса разрешения (сертификат и запись в hosts). Ответьте на него, чтобы установка продолжилась."),
        ["install.done.head"] = ("The install is finished", "Установка завершена"),
        ["install.done.next"] = ("Next: create your account, then press PLAY.", "Дальше: создайте аккаунт и нажмите «ИГРАТЬ»."),
        ["install.fail.head"] = ("The install stopped at step {0} of {1}", "Установка остановилась на шаге {0} из {1}"),
        ["install.fail.nostart"] = ("The install did not start", "Установка не запустилась"),
        ["install.fail.fix"] = ("Fix that, then press Try again: the steps already done are kept.", "Исправьте причину и нажмите «Повторить»: сделанные шаги сохраняются."),
        ["install.cancel.ask"] = ("Stop the install?\n\nThe steps that are done are kept. Press Install again to go on from there.", "Остановить установку?\n\nСделанные шаги сохранятся. Нажмите «Установить» снова, чтобы продолжить с этого места."),
        ["install.cancel.yes"] = ("Stop the install", "Остановить установку"),
        ["install.cancel.no"] = ("Keep installing", "Продолжить установку"),
        ["install.step.1"] = ("Checking the folder", "Проверка папки"),
        ["install.step.2"] = ("Finding your WoW Forever game folder", "Поиск папки игры WoW Forever"),
        ["install.step.3"] = ("Setting up the database", "Настройка базы данных"),
        ["install.step.4"] = ("Game data (maps) from your own client", "Данные игры (карты) из вашего клиента"),
        ["install.step.5"] = ("Certificate and hosts entry", "Сертификат и запись в hosts"),
        ["install.step.6"] = ("Installing the ForeverBots add-on", "Установка аддона ForeverBots"),
        ["install.step.7"] = ("Application menu and desktop shortcuts", "Меню приложений и ярлыки на рабочем столе"),
        ["install.step.7.win"] = ("Start Menu and Desktop shortcuts", "Ярлыки в меню «Пуск» и на рабочем столе"),
        ["install.step.7.mac"] = ("Applications and Desktop shortcuts", "Ярлыки в «Программах» и на рабочем столе"),
        ["install.step.8"] = ("Starting the server", "Запуск сервера"),

        // the install window: game data (maps) of an earlier install
        ["install.data"] = ("Game data", "Данные игры"),
        ["install.data.browse"] = ("Folder with game data (an install folder or its server/data)", "Папка с данными игры (папка установки или её server/data)"),
        ["install.data.looking"] = ("Looking for game data of an earlier install...", "Поиск данных игры от прежней установки..."),
        ["install.data.extract"] = ("Extract from my game (10 to 20 minutes)", "Извлечь из моей игры (10-20 минут)"),
        ["install.data.none"] = ("No game data of an earlier install was found next to this folder. Browse to pick one.", "Данных прежней установки не найдено. Нажмите «Обзор», чтобы указать папку."),
        ["install.data.none.picked"] = ("No game data in that folder.", "В этой папке нет данных игры."),
        ["install.data.counts"] = ("{0} map files, {1} pathfinding maps", "файлов карт: {0}, карт для ботов: {1}"),
        ["install.data.unfinished"] = (" (not finished)", " (не завершены)"),
        ["install.data.copy"] = ("Copy the complete data of {0} (skips the extraction)", "Скопировать готовые данные из {0} (без извлечения)"),
        ["install.data.finish"] = ("Copy the unfinished data of {0}, build what is missing", "Скопировать неполные данные из {0}, достроить недостающее"),
        ["install.data.fresh"] = ("Do not copy: extract everything from my game", "Не копировать: извлечь всё из моей игры"),
        ["install.data.fresh.info"] = ("Takes 10 to 20 minutes and about 45 GB of free space while it runs.", "Займёт 10-20 минут и около 45 ГБ свободного места на время работы."),
        ["install.data.keep"] = ("Keep the game data of this folder (skips the extraction)", "Оставить данные игры этой папки (без извлечения)"),
        ["install.data.continue"] = ("Continue where the extraction stopped", "Продолжить с места, где остановилось извлечение"),
        ["install.data.again"] = ("Delete it and extract the game data again", "Удалить и извлечь данные игры заново"),
        ["install.data.again.info"] = ("The data in this folder is deleted first. Takes 10 to 20 minutes.", "Данные в этой папке будут сначала удалены. Займёт 10-20 минут."),
        ["install.data.own"] = ("Already in this folder: {0}.", "Уже есть в этой папке: {0}."),
        ["install.data.own.partial"] = ("Not finished in this folder: {0}. Only what is missing is built.", "Не завершено в этой папке: {0}. Будет достроено только недостающее."),
        ["install.data.stale"] = ("Not used: {0} ({1}).", "Не используется: {0} ({1})."),
        ["install.data.stale.own"] = ("This folder's data was {0}. It is kept; extract again if the server does not start.", "Данные этой папки: {0}. Они сохранятся; извлеките заново, если сервер не запустится."),

        // the wizard: window chrome and buttons
        ["setup.title"] = ("Setup", "Установка"),
        ["setup.step"] = ("Step {0} of {1}", "Шаг {0} из {1}"),
        ["btn.back"] = ("Back", "Назад"),
        ["btn.next"] = ("Next", "Далее"),
        ["btn.finish"] = ("Finish", "Готово"),
        ["btn.cancel"] = ("Cancel", "Отмена"),
        ["setup.skipstep"] = ("Skip this step", "Пропустить шаг"),
        ["setup.skipsetup"] = ("Skip the setup", "Пропустить настройку"),
        ["setup.skipnow"] = ("Skip for now", "Пропустить"),
        ["setup.check"] = ("Check", "Проверить"),
        ["setup.find"] = ("Find it for me", "Найти за меня"),
        ["setup.usefolder"] = ("Use this folder", "Использовать"),
        ["setup.certs"] = ("Set up certificates and hosts", "Настроить сертификаты и hosts"),
        ["setup.copyline"] = ("Copy the hosts line", "Копировать строку hosts"),
        ["setup.getserver"] = ("Download page", "Страница загрузки"),

        // step titles
        ["setup.t.game"] = ("Your game folder", "Папка игры"),
        ["setup.t.launch"] = ("How to start the game", "Как запускать игру"),
        ["setup.t.server"] = ("Your own server (optional)", "Ваш сервер (по желанию)"),
        ["setup.t.certs"] = ("Certificates and hosts", "Сертификаты и hosts"),
        ["setup.t.account"] = ("Your account", "Ваш аккаунт"),
        ["setup.t.done"] = ("All set", "Всё готово"),

        // step texts
        ["setup.welcome"] = ("This setup gets the launcher ready to play WoW Forever on this PC. It will:\n•  find your game folder and check that its version is one the server accepts,\n•  set how the game is started on this system,\n•  if you run your own server here: check its folder, make the certificate the game needs, trust it, add the login name to your hosts file and make your first account.\nIf you only join servers of friends, you can skip the server part. Nothing is changed on your PC before you confirm it, and every step can be repeated.",
            "Эта настройка готовит лаунчер к игре в WoW Forever на этом ПК. Она:\n•  найдёт папку игры и проверит, что её версию принимает сервер,\n•  задаст, как запускать игру в этой системе,\n•  если вы запускаете свой сервер здесь: проверит его папку, создаст нужный игре сертификат, добавит ему доверие, впишет имя входа в файл hosts и создаст первый аккаунт.\nЕсли вы только заходите на серверы друзей, часть про сервер можно пропустить. Ничего не меняется на вашем ПК, пока вы не подтвердите, и любой шаг можно повторить."),
        ["setup.game.what"] = ("Choose the folder of your WoW Forever game (Wow.exe in _forever_, or WowB.exe in _classic_beta_), or let the launcher look for it.",
            "Выберите папку игры WoW Forever (Wow.exe в _forever_ или WowB.exe в _classic_beta_) или позвольте лаунчеру найти её."),
        ["setup.game.hint"] = ("Folder with Wow.exe (_forever_) or WowB.exe (_classic_beta_)", "Папка с Wow.exe (_forever_) или WowB.exe (_classic_beta_)"),
        ["setup.game.what.mac"] = ("Choose _forever_ inside World of Warcraft (it holds World of Warcraft.app, or Wow.exe for a Windows client), or let the launcher find it.",
            "Выберите _forever_ внутри World of Warcraft (в ней World of Warcraft.app или Wow.exe для клиента Windows) или позвольте лаунчеру найти её."),
        ["setup.game.hint.mac"] = ("Folder with World of Warcraft.app (_forever_), or with Wow.exe", "Папка с World of Warcraft.app (_forever_) или с Wow.exe"),
        ["setup.launch.what"] = ("Pick what starts the game (a runner for Windows programs, or nothing on Windows), or write your own command.",
            "Выберите, что запускает игру (оболочку для программ Windows или ничего на Windows), или напишите свою команду."),
        ["setup.launch.what.mac"] = ("Pick what starts the game: nothing for the Mac client, or a Windows runner (Wine, CrossOver, GPTK, Whisky), or your own command.",
            "Выберите, что запускает игру: ничего для клиента Mac, оболочку для Windows (Wine, CrossOver, GPTK, Whisky) или свою команду."),
        ["setup.launch.native"] = ("The Mac client needs no command: the launcher starts it itself. The Windows runners are only for a Windows client.", "Клиенту Mac команда не нужна: лаунчер запускает его сам. Оболочки для Windows нужны только клиенту Windows."),
        ["setup.launch.startwith"] = ("Start with", "Запуск через"),
        ["setup.launch.command"] = ("Command", "Команда"),
        ["setup.launch.env"] = ("Environment", "Окружение"),
        ["setup.launch.commandhint"] = ("Empty: start the game program itself.  {exe} = the game, {args} = its arguments, {gameDir} = its folder", "Пусто: запустить саму игру.  {exe} - игра, {args} - её аргументы, {gameDir} - её папка"),
        ["setup.launch.envhint"] = ("NAME=value, one per line", "ИМЯ=значение, по одному в строке"),
        ["setup.launch.found"] = ("Found on this PC: {0}.", "Найдено на этом ПК: {0}."),
        ["setup.launch.windows"] = ("On Windows the game can start directly.", "На Windows игру можно запускать напрямую."),
        ["setup.launch.nonefound"] = ("No ready-made command found a program on this PC. Install a runner for Windows programs, or write your own command.", "Ни одна готовая команда не нашла программу на этом ПК. Установите оболочку для программ Windows или напишите свою команду."),
        ["setup.launch.wouldrun"] = ("Would run:  {0}", "Будет запущено:  {0}"),
        ["setup.preset.ok"] = ("{0}   ✓ found on this PC", "{0}   ✓ найдено на этом ПК"),
        ["setup.preset.warn"] = ("{0}   (check it)", "{0}   (проверьте)"),
        ["setup.preset.bad"] = ("{0}   ✗ not found", "{0}   ✗ не найдено"),
        ["setup.server.what"] = ("To run a server on this PC, choose the folder you unpacked WoW-Forever-Bots into (not the game folder). Only joining friends? Skip.",
            "Чтобы запускать сервер на этом ПК, выберите папку, куда распакован WoW-Forever-Bots (не папку игры). Только к друзьям? Пропустите."),
        ["setup.server.skip"] = ("I only join friends' servers (skip the server)", "Я только захожу к друзьям (без своего сервера)"),
        ["setup.server.hint"] = ("The unpacked WoW-Forever-Bots folder (its server folder has bnetserver and worldserver)", "Распакованная папка WoW-Forever-Bots (в её папке server есть bnetserver и worldserver)"),
        ["setup.server.ports"] = ("ports: login {0}, web {1}, world {2}", "порты: вход {0}, веб {1}, мир {2}"),
        ["setup.certs.what"] = ("The game logs in to a name under actual.battle.net securely. This step makes its certificate, trusts it and adds a hosts line.",
            "Игра входит на имя в actual.battle.net по защищённому соединению. Шаг создаёт сертификат, доверяет ему и добавляет строку hosts."),
        ["setup.certs.portal"] = ("Portal name", "Имя портала"),
        ["setup.certs.certs"] = ("Certificates: ", "Сертификаты: "),
        ["setup.certs.hosts"] = ("Hosts file: ", "Файл hosts: "),
        ["setup.certs.copied"] = ("The line is on the clipboard.", "Строка в буфере обмена."),
        ["setup.account.what"] = ("An account is made through your running server, which must have finished loading (the first start takes minutes).",
            "Аккаунт создаётся через запущенный сервер, он должен закончить загрузку (первый запуск занимает несколько минут)."),
        ["setup.account.name"] = ("Account name", "Имя аккаунта"),
        ["setup.account.password"] = ("Password", "Пароль"),
        ["setup.account.again"] = ("Password again", "Пароль ещё раз"),
        ["setup.account.passhint"] = ("6 to 16 characters, no spaces", "от 6 до 16 символов, без пробелов"),
        ["setup.account.login"] = ("Log in with:", "Вход в игру:"),
        ["setup.account.differ"] = ("The two passwords differ.", "Пароли не совпадают."),
        ["setup.done.ok"] = ("The launcher is set up. This is what was saved:", "Лаунчер настроен. Вот что сохранено:"),
        ["setup.done.fail"] = ("The settings could not be saved.", "Настройки не удалось сохранить."),
        ["setup.done.next"] = ("Press Finish, then PLAY. If your server is not running yet, start it from the Server tab.", "Нажмите «Готово», затем «ИГРАТЬ». Если сервер ещё не запущен, запустите его на вкладке «Сервер»."),

        // work in progress and answers
        ["setup.work.find"] = ("Looking for your game folder (this can take up to 25 seconds)...", "Ищем папку игры (это может занять до 25 секунд)..."),
        ["setup.work.folder"] = ("Checking the folder...", "Проверяем папку..."),
        ["setup.work.server"] = ("Checking the server folder...", "Проверяем папку сервера..."),
        ["setup.work.certs"] = ("Making the certificate (a few seconds)...", "Создаём сертификат (несколько секунд)..."),
        ["setup.work.certs2"] = ("Making a new certificate (a few seconds)...", "Создаём новый сертификат (несколько секунд)..."),
        ["setup.work.hosts"] = ("Updating the hosts file...", "Обновляем файл hosts..."),
        ["setup.work.look"] = ("Looking at the server...", "Смотрим на сервер..."),
        ["setup.work.start"] = ("Starting the server (the first start can take several minutes)...", "Запускаем сервер (первый запуск занимает несколько минут)..."),
        ["setup.work.account"] = ("Creating the account (this waits for the server to finish starting)...", "Создаём аккаунт (ждём, пока сервер закончит запуск)..."),
        ["setup.cancelled"] = ("Cancelled.", "Отменено."),
        ["setup.wrong"] = ("Something went wrong: {0}", "Что-то пошло не так: {0}"),
        ["setup.choosefirst"] = ("Choose your game folder first.", "Сначала выберите папку игры."),
        ["setup.sel.title"] = ("Another game build", "Другая версия игры"),
        ["setup.sel.use"] = ("Use it anyway", "Всё равно использовать"),
        ["setup.sel.other"] = ("Choose another folder", "Выбрать другую папку"),
        ["setup.pick.game"] = ("Game folder", "Папка игры"),
        ["setup.pick.server"] = ("Server folder", "Папка сервера"),

        // questions
        ["setup.q.skip.title"] = ("Skip the setup", "Пропустить настройку"),
        ["setup.q.skip"] = ("Skip the setup? Nothing is changed on your PC. You can run it again from the Settings tab.", "Пропустить настройку? На вашем ПК ничего не изменится. Её можно запустить снова на вкладке «Настройки»."),
        ["setup.q.skip.yes"] = ("Skip it", "Пропустить"),
        ["setup.q.skip.no"] = ("Go on with the setup", "Продолжить настройку"),
        ["setup.q.certs.title"] = ("Certificates and hosts", "Сертификаты и hosts"),
        ["setup.q.install.title"] = ("Install the server", "Установка сервера"),
        ["setup.q.install"] = ("This package is not installed yet: it has no settings files, database or certificate. The install makes them (it can take 20 to 40 minutes the first time and asks for your password when a step needs it).\n\nInstall it now?", "Этот пакет ещё не установлен: в нём нет файлов настроек, базы данных и сертификата. Установка создаёт их (в первый раз это занимает 20-40 минут, пароль спросят, когда он понадобится).\n\nУстановить сейчас?"),
        ["setup.q.certs"] = ("This will:\n\n•  keep the certificate in {0}, or make a new authority and certificate there,\n•  point bnetserver.conf at the certificate files,\n•  make {1} trust the authority (the system may ask for your password),\n•  add \"{2} {3}\" to {4} (the system may ask for your password).\n\nContinue?",
            "Будет сделано:\n\n•  сертификат останется в {0} или там создадутся новый центр и сертификат,\n•  bnetserver.conf будет указывать на файлы сертификата,\n•  {1} начнёт доверять этому центру (система может спросить пароль),\n•  в {4} добавится строка «{2} {3}» (система может спросить пароль).\n\nПродолжить?"),
        ["setup.q.continue"] = ("Continue", "Продолжить"),
        ["setup.q.notnow"] = ("Not now", "Не сейчас"),
        ["setup.q.replace.title"] = ("Replace the certificate files", "Заменить файлы сертификата"),
        ["setup.q.replace.yes"] = ("Replace them", "Заменить"),
        ["setup.q.replace.no"] = ("Keep them", "Оставить"),
        ["setup.q.start.title"] = ("Start the server", "Запуск сервера"),
        ["setup.q.start"] = ("Start bnetserver and worldserver from {0}? They keep running after you close the launcher. The first start can take several minutes.", "Запустить bnetserver и worldserver из {0}? Они продолжат работать после закрытия лаунчера. Первый запуск занимает несколько минут."),
        ["setup.q.start.yes"] = ("Start", "Запустить"),

        // Welcome / wizard glue
        ["setup.logline"] = ("Could not open {0}: {1}", "Не удалось открыть {0}: {1}"),
    };

    /// <summary>The text of <paramref name="key"/>; on macOS a ".mac" twin of the key wins when there is one.</summary>
    public static string T(string key)
    {
        if (OperatingSystem.IsMacOS() && Table.TryGetValue(key + ".mac", out var mac))
            return Localizer.Pick("SetupText.cs", key + ".mac", mac);
        return Table.TryGetValue(key, out var entry) ? Localizer.Pick("SetupText.cs", key, entry) : Localizer.Current.T(key);
    }

    public static string T(string key, params object[] args)
    {
        var text = T(key);
        try
        {
            return string.Format(text, args);
        }
        catch (FormatException)
        {
            return text;
        }
    }
}
