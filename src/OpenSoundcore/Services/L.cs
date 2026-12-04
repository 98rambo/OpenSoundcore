using System.Globalization;

namespace OpenSoundcore.Services;

/// <summary>Localization: English strings are keys, translations live in <see cref="Translations"/>.</summary>
public static partial class L
{
    public static string Language { get; private set; } = "en";

    public static void Init(string configured)
    {
        Language = configured switch
        {
            "ru" => "ru",
            "en" => "en",
            _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "ru" or "uk" or "be" or "kk" ? "ru" : "en",
        };
    }

    public static string T(string key)
    {
        if (Language == "ru" && Ru.TryGetValue(key, out var value)) return value;
        return key;
    }

    public static string F(string key, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);
}
