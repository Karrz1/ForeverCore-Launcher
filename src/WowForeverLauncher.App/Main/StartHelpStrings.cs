using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.App.Main;

/// <summary>
/// What the launcher says when something on this PC would stop the server or the install, and the button that puts it right. English and Russian here,
/// the other languages in the string files (<see cref="LauncherTranslations"/>).
/// </summary>
internal static class StartHelpStrings
{
    private const string ThisFile = "StartHelpStrings.cs";

    private static readonly Dictionary<string, (string En, string Ru)> Table = new()
    {
        // the Microsoft Visual C++ runtime
        ["help.runtime.old"] = ("This PC has an old Microsoft Visual C++ runtime (version {0}). The server and the map tools can crash with it.\n\nInstall the current one from Microsoft now? It is about 25 MB, and Windows asks for permission once. Your characters are not touched.",
            "На этом ПК старая версия Microsoft Visual C++ ({0}). С ней сервер и программы для карт могут вылетать.\n\nУстановить текущую версию от Microsoft? Это около 25 МБ, Windows один раз спросит разрешение. Персонажи не изменятся."),
        ["help.runtime.missing"] = ("A part of the Microsoft Visual C++ runtime is missing on this PC ({0}). The database and the server cannot start without it.\n\nInstall it from Microsoft now? It is about 25 MB, and Windows asks for permission once. Your characters are not touched.",
            "На этом ПК не хватает части Microsoft Visual C++ ({0}). Без неё база данных и сервер не запустятся.\n\nУстановить её с сайта Microsoft? Это около 25 МБ, Windows один раз спросит разрешение. Персонажи не изменятся."),
        ["help.runtime.work"] = ("Installing the Microsoft Visual C++ runtime. Press Yes when Windows asks...", "Устанавливаем Microsoft Visual C++. Нажмите «Да», когда Windows спросит..."),
        ["help.runtime.failed"] = ("The Microsoft Visual C++ runtime could not be installed, or Windows still uses the old files.\n\nRestart the PC and open the launcher again. If the question comes back, download the installer from Microsoft, run it and choose Install or Repair.",
            "Не удалось установить Microsoft Visual C++, или Windows ещё использует старые файлы.\n\nПерезагрузите ПК и откройте лаунчер снова. Если вопрос появится опять, скачайте установщик с сайта Microsoft, запустите его и выберите «Установить» или «Исправить»."),
        ["help.btn.install"] = ("Install", "Установить"),
        ["help.btn.download"] = ("Download", "Скачать"),
        ["help.btn.later"] = ("Later", "Позже"),
    };

    public static string T(string key) => Localizer.Pick(ThisFile, key, Table[key], Localizer.Current.Language);

    public static string T(string key, params object[] args) => string.Format(T(key), args);
}
