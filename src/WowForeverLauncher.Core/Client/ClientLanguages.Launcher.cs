using WowForeverLauncher.Core.Localization;

namespace WowForeverLauncher.Core.Client;

/// <summary>The locales to start the game with: null keeps what the player has (see <see cref="ClientLanguages.KeepLocale"/>).</summary>
/// <param name="RussianMissing">The launcher is Russian but Battle.net has no Russian text for this game: it starts in the player's language this time and the player is told how to get the pack.</param>
public sealed record LauncherLocales(string? Text, string? Audio, bool RussianMissing);

public static partial class ClientLanguages
{
    /// <summary>
    /// The game in the launcher's language (the original's DoPlay), but only when the player picked Russian in the launcher themselves
    /// (<paramref name="chosen"/>; a language guessed from Windows or the server's game data does not count) and Battle.net's list shows
    /// the Russian text pack. Russian speech too when that pack is there. Otherwise the player's own languages are kept: 0.1.36 forced
    /// ruRU whenever the list could not be read, which rewrote ForeverLauncher.wtf to Russian for players who never asked for it.
    /// </summary>
    public static LauncherLocales ForLauncherLanguage(string gameDir, string language, bool chosen = true)
    {
        if (language != Localizer.Russian || !chosen)
            return new LauncherLocales(null, null, false);
        var haveText = Read(gameDir, LanguageKind.Text);
        if (haveText is null)
            return new LauncherLocales(null, null, false);   // unknown: keep the player's languages, say nothing
        if (!haveText.Contains("ruRU"))
            return new LauncherLocales(null, null, true);
        var haveSpeech = Read(gameDir, LanguageKind.Speech);
        return new LauncherLocales("ruRU", haveSpeech is not null && haveSpeech.Contains("ruRU") ? "ruRU" : null, false);
    }
}
