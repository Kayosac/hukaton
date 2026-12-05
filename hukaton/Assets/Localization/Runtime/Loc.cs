using System;
using System.Collections.Generic;
using I2.Loc;

namespace Hakaton.Localization
{
    /// <summary>
    /// The game's door to I2 Localization. Code keeps its Russian text as the fallback, so a missing term or an
    /// empty translation never shows a key: <c>Loc.T("Menu/Quit", "Выйти из игры?")</c>.
    /// Terms live in <c>Assets/Resources/I2Languages.asset</c>, synced with the Google spreadsheet.
    /// </summary>
    public static class Loc
    {
        static readonly Dictionary<string, string> NativeNames = new Dictionary<string, string>
        {
            { "ru", "Русский" }, { "en", "English" }, { "de", "Deutsch" }, { "fr", "Français" }, { "es", "Español" },
            { "pt", "Português" }, { "pl", "Polski" }, { "uk", "Українська" }, { "zh", "中文" }, { "ja", "日本語" },
        };

        static bool hooked;
        static event Action changed;

        /// <summary>Raised after the language changes (and on I2's own re-localize passes).</summary>
        public static event Action Changed
        {
            add
            {
                if (!hooked) { hooked = true; LocalizationManager.OnLocalizeEvent += () => changed?.Invoke(); }
                changed += value;
            }
            remove => changed -= value;
        }

        /// <summary>The translation of <paramref name="term"/> in the current language, or <paramref name="fallback"/>.</summary>
        public static string T(string term, string fallback)
        {
            if (string.IsNullOrEmpty(term)) return fallback;
            return LocalizationManager.TryGetTranslation(term, out var text) && !string.IsNullOrEmpty(text) ? text : fallback;
        }

        /// <summary>Like <see cref="T"/>, then fills {0}, {1}… with <paramref name="args"/>.</summary>
        public static string F(string term, string fallback, params object[] args)
        {
            string format = T(term, fallback);
            try { return string.Format(format, args); }
            catch (FormatException) { return string.Format(fallback, args); }
        }

        public static string Language => LocalizationManager.CurrentLanguage;
        public static string LanguageCode => LocalizationManager.CurrentLanguageCode;

        public static List<string> Languages => LocalizationManager.GetAllLanguages();

        /// <summary>Switches the language, remembers it for the next launch and re-localizes everything on screen.</summary>
        public static void SetLanguage(string language)
        {
            if (string.IsNullOrEmpty(language) || language == LocalizationManager.CurrentLanguage) return;
            LocalizationManager.CurrentLanguage = language;
        }

        /// <summary>The next enabled language after the current one (wraps around).</summary>
        public static void NextLanguage()
        {
            var all = Languages;
            if (all.Count < 2) return;
            int index = all.IndexOf(LocalizationManager.CurrentLanguage);
            SetLanguage(all[(index + 1) % all.Count]);
        }

        /// <summary>How a language calls itself: «Русский», «English».</summary>
        public static string NativeName(string language)
        {
            string code = LocalizationManager.GetLanguageCode(language) ?? string.Empty;
            int dash = code.IndexOf('-');
            if (dash > 0) code = code.Substring(0, dash);
            return NativeNames.TryGetValue(code, out var name) ? name : language;
        }
    }
}
