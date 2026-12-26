using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenScape;

// English source captions are catalog keys. Call only for application-owned UI text.
// Never apply this to transcripts, user labels, filenames, provider IDs or persisted values.
internal static class Localization
{
    internal static string Language { get; private set; } = "en";
    private static IReadOnlyDictionary<string, string> translations = LocalizationCatalog.Translations("en");
    internal static void Configure(Settings settings)
    {
        settings.NormalizeLanguageAccessibility();
        Language = settings.UiLanguage;
        translations = LocalizationCatalog.Translations(Language);
        Accessibility.Configure(settings);
        // Deliberately preserve CurrentCulture: numeric editors retain their existing parsing.
    }

    // One ordinal lookup in the selected language; a missing or blank translation returns the English key.
    internal static string Text(string english)
        => translations.TryGetValue(english, out var text) && text.Length > 0 ? text : Extra(english);

    // French also translates captions written directly in the code; other languages keep them as they are.
    internal static string Extra(string text)
        => Language == "fr" && text != null && LocalizationCatalog.FrenchExtras.TryGetValue(text, out var french) ? french : text!;

    internal static string Format(string english, params object[] values)
        => string.Format(CultureInfo.CurrentCulture, Text(english), values);
}
