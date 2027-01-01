using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Tabs;

// The Core job and installers write their steps and errors in English (Core has no UI language). The original showed every one of them in
// the launcher's language; the texts of the Windows installer path are in the shared table (ai.err.*, ai.step.*), the Linux and macOS ones are here.
internal static partial class AiTexts
{
    // English pattern -> shared table key (null: the Russian text is given here). Groups 1.. become {0}.. of the Russian text.
    private static readonly (Regex English, string? Key, string? Russian)[] Known =
    [
        (R(@"^Looking up the latest Ollama\.\.\.$"), null, "Поиск последней версии Ollama..."),
        (R(@"^Unpacking Ollama \(a minute or two\)\.\.\.$"), null, "Распаковка Ollama (минута-две)..."),
        (R(@"^Setting up Python for the chat program\.\.\.$"), null, "Настройка Python для программы чата..."),
        (R(@"^Asking your chat service\.\.\.$"), null, "Проверка вашего сервиса чата..."),
        (R(@"^Connecting to the Ollama at (.+)\.\.\.$"), null, "Подключение к Ollama по адресу {0}..."),

        (R(@"^Your chat service at (.+) does not answer \((.*)\)\. Check the address and that it runs, then press the button again\.$"), null,
            "Ваш сервис чата по адресу {0} не отвечает ({1}). Проверьте адрес и что он запущен, затем нажмите кнопку ещё раз."),
        (R(@"^Your chat service at (.+) refused the key \(HTTP (\d+)\)\. Check the key, then press the button again\.$"), null,
            "Ваш сервис чата по адресу {0} не принял ключ (HTTP {1}). Проверьте ключ и нажмите кнопку ещё раз."),
        (R(@"^The Ollama at (.+) does not answer\. On that PC, start Ollama with OLLAMA_HOST=0\.0\.0\.0 and allow port 11434 in its firewall, then press the button again\.$"), null,
            "Ollama по адресу {0} не отвечает. На том ПК запустите Ollama с OLLAMA_HOST=0.0.0.0 и откройте порт 11434 в брандмауэре, затем нажмите кнопку ещё раз."),

        (R(@"^Stopped\. Press the button again to continue; finished downloads are kept\.$"), "ai.cancelled", null),
        (R(@"^The model (.+) could not be downloaded: (.+)\. A newer Ollama may be needed \(ollama\.com\)\.$"), "ai.err.pull", null),
        (R(@"^The model (.+) could not be downloaded: (.+)\. Ollama cannot reach its download site \(registry\.ollama\.ai\): it is blocked or very slow on some networks\. Try again later, or with a VPN\.$"), null,
            "Не удалось скачать модель {0}: {1}. Ollama не может достучаться до своего сайта загрузки (registry.ollama.ai): у некоторых провайдеров он заблокирован или очень медленный. Попробуйте позже или через VPN."),
        (R(@"^Ollama is installed but does not answer\. Start Ollama \(for example: ollama serve\) and try again\.$"), null,
            "Ollama установлена, но не отвечает. Запустите Ollama (например: ollama serve) и попробуйте снова."),
        (R(@"^Ollama's installer did not finish \(code (.+)\)\. You can install it from ollama\.com yourself, then press the button again\.$"), "ai.err.install", null),
        (R(@"^The downloaded Ollama installer is not signed by Ollama \((.+)\), so it was not run and was deleted\. Press the button again, or install Ollama yourself from ollama\.com\.$"),
            "ai.err.signed", null),
        (R(@"^Python could not be set up \((.+)\)\. Check the internet connection and press the button again\.$"), "ai.err.python", null),

        (R(@"^Ollama could not be downloaded \((.+)\)\. Check the internet connection and press the button again, or install Ollama yourself \(ollama\.com\)\.$"), null,
            "Не удалось скачать Ollama ({0}). Проверьте подключение к интернету и нажмите кнопку ещё раз или установите Ollama сами (ollama.com)."),
        (R(@"^Ollama could not be downloaded \((.+)\)\. Check the internet connection and press the button again\.$"), null,
            "Не удалось скачать Ollama ({0}). Проверьте подключение к интернету и нажмите кнопку ещё раз."),
        (R(@"^The downloaded Ollama archive does not match its SHA-256, so it was not unpacked and was deleted\. Press the button again\.$"), null,
            "Скачанный архив Ollama не совпал с SHA-256, поэтому он не распакован и удалён. Нажмите кнопку ещё раз."),
        (R(@"^The Ollama archive did not contain bin/ollama\.$"), null, "В архиве Ollama нет bin/ollama."),
        (R(@"^The tar program is missing, so Ollama could not be unpacked\. Install tar and zstd with your package manager and press the button again\.$"), null,
            "Программы tar нет, поэтому Ollama не распакована. Установите tar и zstd через менеджер пакетов и нажмите кнопку ещё раз."),
        (R(@"^Ollama could not be unpacked \((.*)\)\. Install zstd with your package manager if it is missing, then press the button again\.$"), null,
            "Не удалось распаковать Ollama ({0}). Если zstd нет, установите его через менеджер пакетов и нажмите кнопку ещё раз."),
        (R(@"^Ollama has no Linux build for this processor \((.+)\)\. Install it yourself from ollama\.com\.$"), null,
            "Для этого процессора нет сборки Ollama для Linux ({0}). Установите её сами с ollama.com."),
        (R(@"^The latest Ollama release could not be looked up \((.+)\)\. Check the internet connection and press the button again\.$"), null,
            "Не удалось узнать последнюю версию Ollama ({0}). Проверьте подключение к интернету и нажмите кнопку ещё раз."),
        (R(@"^The latest Ollama release has no (.+)\. Install Ollama yourself from ollama\.com\.$"), null,
            "В последней версии Ollama нет файла {0}. Установите Ollama сами с ollama.com."),
        (R(@"^No checksum is published for (.+), so it was not downloaded\. Install Ollama yourself from ollama\.com\.$"), null,
            "Для {0} не опубликована контрольная сумма, поэтому файл не скачан. Установите Ollama сами с ollama.com."),

        (R(@"^Python 3 is not installed\. Install it with your package manager \(on Debian or Ubuntu: sudo apt install python3 python3-venv\), then press the button again\.$"), null,
            "Python 3 не установлен. Установите его через менеджер пакетов (в Debian и Ubuntu: sudo apt install python3 python3-venv) и нажмите кнопку ещё раз."),
        (R(@"^Python could not be started \((.+)\)\.$"), null, "Не удалось запустить Python ({0})."),
        (R(@"^Python could not be set up \((.*)\)\. On Debian or Ubuntu install python3-venv, then press the button again\.$"), null,
            "Не удалось настроить Python ({0}). В Debian и Ubuntu установите python3-venv и нажмите кнопку ещё раз."),
        (R(@"^Python 3\.(\d+) or newer is needed for the chat program \(found (.+)\)\. Install a newer python3 and press the button again\.$"), null,
            "Для программы чата нужен Python 3.{0} или новее (найден: {1}). Установите более новый python3 и нажмите кнопку ещё раз."),

        // macOS (Homebrew's python, Ollama's .tgz unpacked with the system tar)
        (R(@"^Ollama could not be downloaded \((.+)\)\. Check the internet connection and press the button again, or install Ollama yourself \(ollama\.com, or brew install ollama\)\.$"), null,
            "Не удалось скачать Ollama ({0}). Проверьте подключение к интернету и нажмите кнопку ещё раз или установите Ollama сами (ollama.com или brew install ollama)."),
        (R(@"^The tar program is missing, so Ollama could not be unpacked\. Install the Xcode command line tools \(xcode-select --install\) and press the button again\.$"), null,
            "Программы tar нет, поэтому Ollama не распакована. Установите инструменты командной строки Xcode (xcode-select --install) и нажмите кнопку ещё раз."),
        (R(@"^Ollama could not be unpacked \((.*)\)\. Press the button again\.$"), null,
            "Не удалось распаковать Ollama ({0}). Нажмите кнопку ещё раз."),
        (R(@"^The Ollama archive did not contain the ollama program\.$"), null, "В архиве Ollama нет программы ollama."),
        (R(@"^Python could not be set up \((.*)\)\. Run brew install python, then press the button again\.$"), null,
            "Не удалось настроить Python ({0}). Выполните brew install python и нажмите кнопку ещё раз."),
        (R(@"^Python 3\.(\d+) or newer is needed for the chat program \(found (.+)\)\. Install it with Homebrew \(brew install python; get Homebrew from brew\.sh\), then press the button again\.$"), null,
            "Для программы чата нужен Python 3.{0} или новее (найден: {1}). Установите его через Homebrew (brew install python; Homebrew берите на brew.sh) и нажмите кнопку ещё раз."),
    ];

    private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant);

    /// <summary>The message in the UI language when it is one of the Core's known English texts and the language is Russian; else <paramref name="fallback"/>.</summary>
    public static string Translate(string english, string fallback)
    {
        var l = Localizer.Current;
        if (l.Language != Localizer.Russian)
            return fallback;
        foreach (var (pattern, key, russian) in Known)
        {
            if (pattern.Match(english) is not { Success: true } m)
                continue;
            var args = m.Groups.Cast<Group>().Skip(1).Select(g => (object)g.Value).ToArray();
            if (key == "ai.err.signed" && args[0] is "no valid signature")
                args[0] = l.T("ai.err.unsigned");
            return key is not null ? l.T(key, args) : string.Format(russian!, args);
        }
        return fallback;
    }
}
