using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Bots;

/// <summary>
/// Texts of the bot, realm type and AI windows that the shared <see cref="LocalizationTable"/> does not have (this launcher's server is a
/// folder, not a repack), plus the localized names the Core settings give in English only. English and Russian.
/// </summary>
internal static class BotStrings
{
    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        ["ai.log"] = ("Log", "Журнал"),
        ["ai.logback"] = ("Back", "Назад"),
        ["ai.stop"] = ("Stop", "Стоп"),
        ["ai.nolog"] = ("(nothing in the log yet)", "(в журнале пока пусто)"),
        // the Model list under the tiers (0.1.36)
        ["ai.model"] = ("Model:", "Модель:"),
        ["ai.model.size"] = ("{0} GB, {1}", "{0} ГБ, {1}"),
        ["ai.model.big"] = ("too big for this PC: slow", "медленно на этом ПК"),
        ["ai.model.here"] = ("already on this PC", "уже есть на этом ПК"),
        ["ai.model.tier"] = ("the pick for {0}", "выбор для «{0}»"),
        ["ai.model.any"] = ("any Ollama model", "любая модель Ollama"),
        ["ai.model.any2"] = ("downloaded when turned on", "скачается при включении"),
        ["ai.model.empty"] = ("pick a model or type its name", "выберите модель или введите имя"),
        ["ai.model.bad"] = ("not a model name", "это не имя модели"),
        ["ai.err.model"] = ("Pick a model in the list, or type the name of an Ollama model (as on ollama.com, e.g. gemma4:12b).",
            "Выберите модель в списке или введите имя модели Ollama (как на ollama.com, например gemma4:12b)."),
        ["ai.noserver"] = (AiPanelView.NoServerNote,
            "У этого лаунчера нет своего сервера, поэтому чат ботов включить нельзя. Укажите папку сервера в FOREVER_SERVER_DIR."),
        ["ai.download.unix"] = ("Turning it on downloads what is missing: Ollama (about 1.5 GB, github.com/ollama) and the model ({0} GB). Python 3 comes from your system (python3 with venv). All free.",
            "При включении скачивается то, чего нет: Ollama (около 1,5 ГБ, github.com/ollama) и модель ({0} ГБ). Python 3 берётся из вашей системы (python3 с venv). Всё бесплатно."),
        ["ai.download.unix.mac"] = ("Turning it on downloads what is missing: Ollama (about 0.2 GB, github.com/ollama) and the model ({0} GB). Python 3 comes from your Mac (brew install python). All free.",
            "При включении скачивается то, чего нет: Ollama (около 0,2 ГБ, github.com/ollama) и модель ({0} ГБ). Python 3 берётся из вашего Mac (brew install python). Всё бесплатно."),
        ["ai.busy.keep"] = ("The chat program could not be kept running: {0}", "Не удалось поддерживать работу программы чата: {0}"),
        // who answers for the bots (0.1.37): this PC, another PC with Ollama, the player's own AI service or the player's own program (AiServiceWindow)
        ["ai.service.btn"] = ("Chat service...", "Сервис чата..."),
        ["ai.service.title"] = ("Chat service", "Сервис чата"),
        ["ai.service.ollama"] = ("This PC (Ollama)", "Этот ПК (Ollama)"),
        ["ai.service.remote"] = ("Another PC with Ollama", "Другой ПК с Ollama"),
        ["ai.service.api"] = ("My own chat service", "Свой сервис чата"),
        ["ai.service.program"] = ("My own program", "Своя программа"),
        ["ai.service.ollama.note"] = ("Free, and nothing leaves this PC. The tiers and the Model list in the tab pick the model.",
            "Бесплатно, ничего не уходит с этого ПК. Модель выбирается в самой вкладке."),
        ["ai.service.remote.note"] = ("Your own server or a stronger PC on your network: the models are downloaded there, and this tab watches it.",
            "Ваш сервер или более мощный ПК в вашей сети: модели скачиваются туда, а эта вкладка следит за ним."),
        ["ai.service.api.note"] = ("Any OpenAI-style address: another PC with Ollama, LM Studio, or an online service with your key.",
            "Любой адрес в стиле OpenAI: другой ПК с Ollama, LM Studio или онлайн-сервис с вашим ключом."),
        ["ai.service.program.note"] = ("Your own program answers for the bots: the server's bridge and its actions are turned on, ours is not started.",
            "Ботам отвечает ваша программа: мост сервера и его действия включаются, наша программа не запускается."),
        ["ai.service.url"] = ("Address:", "Адрес:"),
        ["ai.service.model"] = ("Model:", "Модель:"),
        ["ai.service.key"] = ("Key:", "Ключ:"),
        ["ai.service.all"] = ("Also download all four tier models there (about {0} GB)", "Скачать туда и модели всех четырёх уровней (около {0} ГБ)"),
        ["ai.service.keynote"] = ("Leave the key empty if the service has none. It is kept only on this PC, in {0}.",
            "Оставьте ключ пустым, если у сервиса его нет. Он хранится только на этом ПК, в {0}."),
        ["ai.service.remotenote"] = ("For example 192.168.1.20 (port 11434 when none is given). On that PC, Ollama must listen on the network: set "
            + "OLLAMA_HOST=0.0.0.0, start Ollama again and allow port 11434 in its firewall.",
            "Например 192.168.1.20 (порт 11434, если не указан). На том ПК Ollama должна слушать сеть: задайте OLLAMA_HOST=0.0.0.0, "
            + "перезапустите Ollama и откройте порт 11434 в брандмауэре."),
        ["ai.service.prognote"] = ("Your program reads and writes the files in {0}. The guide (README.txt in {1}) says how.",
            "Ваша программа читает и пишет файлы в {0}. Как это устроено, сказано в справке (README.txt в {1})."),
        ["ai.service.ok"] = ("OK", "OK"),
        ["ai.service.cancel"] = ("Cancel", "Отмена"),
        ["ai.err.service.url"] = ("Type the service's address, starting with http:// or https:// (for example http://192.168.1.20:11434/v1), and its model name.",
            "Введите адрес сервиса, начиная с http:// или https:// (например http://192.168.1.20:11434/v1), и имя модели."),
        ["ai.err.service.model"] = ("Type the model name the service uses (for example gpt-4o-mini).", "Введите имя модели сервиса (например gpt-4o-mini)."),
        ["ai.err.service.key"] = ("The key has a space, a quote or a # in it: copy it again.", "В ключе есть пробел, кавычка или #: скопируйте его ещё раз."),
        ["ai.err.remote.addr"] = ("Type the other PC's address, for example 192.168.1.20 or 192.168.1.20:11434, and pick a model.",
            "Введите адрес другого ПК, например 192.168.1.20 или 192.168.1.20:11434, и выберите модель."),
        ["ai.state.api"] = ("Bot chat is on: your own chat service ({0})", "Чат ботов включён: свой сервис чата ({0})"),
        ["ai.state.program"] = ("Bot chat is on: your own program", "Чат ботов включён: своя программа"),
        ["ai.state.remote"] = ("Bot chat is on: {0} ({1}) on {2}", "Чат ботов включён: {0} ({1}) на {2}"),
        ["ai.run.program"] = ("Your program answers in the server's BotBridge folder.", "Ваша программа отвечает в папке BotBridge сервера."),
        ["ai.box.api"] = ("On: own service", "Включены: свой сервис"),
        ["ai.box.program"] = ("On: own program", "Включены: своя программа"),
        ["ai.model.notused"] = ("not used now", "сейчас не нужна"),
        ["ai.model.there"] = ("already on that PC", "уже есть на том ПК"),
        ["ai.done.api"] = ("Bot chat is on: your own chat service ({0}).", "Чат ботов включён: свой сервис чата ({0})."),
        ["ai.done.program"] = ("Bot chat is on: your own program answers.", "Чат ботов включён: отвечает ваша программа."),
        ["ai.done.remote"] = ("Bot chat is on: {0} ({1}) on {2}.", "Чат ботов включён: {0} ({1}) на {2}."),
        ["ai.download.api"] = ("Turning it on downloads only a small Python (about 11 MB) if it is missing. Nothing is installed for the model.",
            "При включении скачивается только небольшой Python (около 11 МБ), если его нет. Для модели ничего не ставится."),
        ["ai.download.api.unix"] = ("Turning it on asks the service once. Python 3 comes from your system (python3 with venv). Nothing is installed for the model.",
            "При включении сервис опрашивается один раз. Python 3 берётся из вашей системы (python3 с venv). Для модели ничего не ставится."),
        ["ai.download.api.unix.mac"] = ("Turning it on asks the service once. Python 3 comes from your Mac (brew install python). Nothing is installed for the model.",
            "При включении сервис опрашивается один раз. Python 3 берётся из вашего Mac (brew install python). Для модели ничего не ставится."),
        ["ai.download.program"] = ("Nothing to download: the server's bridge is turned on and your program answers.",
            "Скачивать ничего не нужно: мост сервера включается, и отвечает ваша программа."),
        ["ai.download.remote"] = ("Turning it on downloads the model ({0} GB) onto that PC if it is missing, and a small Python here. Nothing is installed on this PC for Ollama.",
            "При включении модель ({0} ГБ) скачивается на тот ПК, если её там нет, а сюда - небольшой Python. Для Ollama на этот ПК ничего не ставится."),
        ["ai.download.remote.unix"] = ("Turning it on downloads the model ({0} GB) onto that PC if it is missing. Python 3 comes from your system (python3 with venv). Nothing is installed on this PC for Ollama.",
            "При включении модель ({0} ГБ) скачивается на тот ПК, если её там нет. Python 3 берётся из вашей системы (python3 с venv). Для Ollama на этот ПК ничего не ставится."),
        ["ai.download.remote.unix.mac"] = ("Turning it on downloads the model ({0} GB) onto that PC if it is missing. Python 3 comes from your Mac (brew install python). Nothing is installed on this PC for Ollama.",
            "При включении модель ({0} ГБ) скачивается на тот ПК, если её там нет. Python 3 берётся из вашего Mac (brew install python). Для Ollama на этот ПК ничего не ставится."),
        ["ai.local.api"] = ("What players say to bots is sent to your chat service ({0}).", "Сообщения игроков ботам отправляются в ваш сервис чата ({0})."),
        ["ai.local.program"] = ("Your own program decides where chat goes.", "Куда уходит чат, решает ваша программа."),
        ["ai.local.remote"] = ("What players say to bots goes to the Ollama at {0}, on your own network.", "Сообщения игроков ботам уходят в Ollama на {0}, в вашей сети."),
        ["ai.remote.card"] = ("({0} of {1} GB on its card)", "({0} из {1} ГБ на видеокарте)"),
        ["ai.remote.none"] = ("Another PC with Ollama: set its address with chat service...", "Другой ПК с Ollama: укажите адрес в «Сервис чата...»"),
        ["ai.remote.looking"] = ("Looking at {0}...", "Проверка {0}..."),
        ["ai.remote.down"] = ("{0}: Ollama does not answer.", "{0}: Ollama не отвечает."),
        ["ai.remote.up"] = ("{0}: Ollama {1} answers, {2} models there, none loaded now.", "{0}: Ollama {1} отвечает, моделей: {2}, сейчас ни одна не загружена."),
        ["ai.remote.busy"] = ("{0}: Ollama {1}, {2} models, now: {3}", "{0}: Ollama {1}, моделей: {2}, сейчас: {3}"),
        ["noserver"] = ("There is no server of its own to set up here: {0} does not exist. Set FOREVER_SERVER_DIR to the server folder (the one with worldserver.conf).",
            "Здесь нет собственного сервера для настройки: {0} не существует. Задайте FOREVER_SERVER_DIR — папку сервера (в которой лежит worldserver.conf)."),
        ["game.noconfig"] = ("No server folder is set up, so there are no game settings to edit here. Choose the server folder in the Server window first.",
            "Папка сервера не задана, поэтому настраивать здесь нечего. Сначала выберите папку сервера в окне «Сервер»."),
        ["game.nodir"] = ("The server folder \"{0}\" does not exist. Choose it again in the Server window.",
            "Папки сервера «{0}» не существует. Выберите её заново в окне «Сервер»."),
        ["untested.yourgame"] = ("Your game ({0}) is build {1}, which is not tested yet. Press Allow to play it at your own risk.",
            "Ваша игра ({0}) — версия {1}, которая ещё не проверена. Нажмите «Разрешить», чтобы играть на свой риск."),
        ["start.group"] = ("How to start the game", "Как запускать игру"),
        ["start.command"] = ("Launch command  ({exe} {args} {gameDir})", "Команда запуска  ({exe} {args} {gameDir})"),
        ["start.env"] = ("Environment (KEY=VALUE per line)", "Окружение (КЛЮЧ=ЗНАЧЕНИЕ в строке)"),
        ["start.process"] = ("Game process name (only if it differs from the exe)", "Имя процесса игры (только если оно отличается от exe)"),
        ["start.intro"] = ("Choose how the launcher starts the game: a ready-made command for the tool you use, or your own. {exe} is the game program, {args} its arguments, {gameDir} its folder.",
            "Выберите, как лаунчер запускает игру: готовую команду для вашей программы или свою. {exe} — программа игры, {args} — её аргументы, {gameDir} — её папка."),
        ["start.preset"] = ("Ready-made command", "Готовая команда"),
        ["start.direct"] = ("Runs the game directly", "Запускает игру напрямую"),
        ["start.uses"] = ("Starts the game with {0}", "Запускает игру через {0}"),
        ["start.check"] = ("Check", "Проверить"),
        ["start.save"] = ("Save", "Сохранить"),
        ["start.cancel"] = ("Cancel", "Отмена"),
        ["yes"] = ("Yes", "Да"),
        ["no"] = ("No", "Нет"),
        ["ok"] = ("OK", "OK"),
        ["pick.folder"] = ("Game folder (the one that contains Wow.exe)", "Папка игры (в которой лежит Wow.exe)"),
    };

    /// <summary>The text of <paramref name="key"/>; on macOS a ".mac" twin of the key wins when there is one.</summary>
    public static string T(string key)
    {
        if (OperatingSystem.IsMacOS() && Table.TryGetValue(key + ".mac", out var mac))
            return Localizer.Pick("BotStrings.cs", key + ".mac", mac);
        return Table.TryGetValue(key, out var entry) ? Localizer.Pick("BotStrings.cs", key, entry) : Localizer.Current.T(key);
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

    private static Localizer L => Localizer.Current;

    // ---- names the Core settings give in English -------------------------------------------------------------------------------

    /// <summary>Low, Normal, High (0..2), Off (<see cref="BotCountSetting.Off"/>) or Living world (<see cref="BotCountSetting.Living"/>), in the UI language.</summary>
    public static string BotCountName(int preset)
        => L.T(preset switch { 0 => "bots.low", 1 => "bots.normal", 2 => "bots.high", BotCountSetting.Living => "bots.living", _ => "bots.off" });

    /// <summary>"up to 250 awake, 30-45 per zone, 80 in a city" in the UI language.</summary>
    public static string Describe(IReadOnlyList<string> numbers)
        => L.T("bots.numbers", Number(numbers[1]), Number(numbers[2]), Number(numbers[3]));

    private static string Number(string value) => string.IsNullOrEmpty(value) ? "?" : value;

    private static readonly string[] RealmKeys = ["realm.normal", "realm.pvp", "realm.rp", "realm.rppvp", "realm.ffa"];

    public static string RealmName(int index) => L.T(RealmKeys[index]);

    public static string RealmDescription(int index) => L.T("realm.d" + RealmTypeSetting.Values[index]);
}
