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

        static Dictionary<string, string> byText;
        static Dictionary<string, string> byUpper;
        static Dictionary<string, string> byLoose;

        static readonly System.Text.RegularExpressions.Regex Spaces = new System.Text.RegularExpressions.Regex(" {2,}");

        static string Loose(string text) => Spaces.Replace(text, " ");
        static List<Template> templates;
        static readonly Dictionary<string, string> AutoCache = new Dictionary<string, string>();
        static string cachedLanguage;
        static int indexedTerms = -1;
        const int AutoCacheLimit = 4000;

        /// <summary>Forget the text index, so the next <see cref="Auto"/> rebuilds it (after terms were edited in place).</summary>
        public static void Reindex() { byText = null; AutoCache.Clear(); }

        /// <summary>
        /// <paramref name="text"/> in the current language when it is, as a whole, the text of a term in any language
        /// (Russian inspector and code texts, or a label already switched to another language). Failing that, a term with
        /// placeholders — <c>{0}</c>, <c>{price}</c>, <c>{penalty|монету|монеты|монет}</c> — whose Russian text matches,
        /// its pieces translated in turn: «Продано: Банка мёда за 40 монет.» → «Sold: Jar of honey for 40 coins.».
        /// Otherwise unchanged.
        /// </summary>
        public static string Auto(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var index = Index();
            if (index.TryGetValue(text, out var term)) return T(term, text);
            // A term shown in capitals (card titles): «ОГНЕННЫЙ ПЛЕВОК» → «FIRE SPIT».
            if (byUpper.TryGetValue(text, out term) && text == text.ToUpperInvariant())
                return (T(term, null) ?? text).ToUpperInvariant();
            // The same text with other runs of spaces (a scene's copy of a prefab's text).
            if (text.IndexOf("  ", System.StringComparison.Ordinal) >= 0 && byLoose.TryGetValue(Loose(text), out term)) return T(term, text);
            if (templates.Count == 0) return text;
            string language = LocalizationManager.CurrentLanguage;
            if (cachedLanguage != language || AutoCache.Count > AutoCacheLimit) { AutoCache.Clear(); cachedLanguage = language; }
            if (AutoCache.TryGetValue(text, out var known)) return known;
            string result = text;
            foreach (var template in templates)
            {
                var match = template.Pattern.Match(text);
                if (!match.Success) continue;
                string target = T(template.Term, null);
                if (string.IsNullOrEmpty(target)) break;
                result = template.Fill(target, match);
                break;
            }
            if (ReferenceEquals(result, text) && Splits(text)) result = ByLines(text);
            AutoCache[text] = result;
            return result;
        }

        static readonly System.Text.RegularExpressions.Regex Separators =
            new System.Text.RegularExpressions.Regex(@"(<[^<>]+>|\n)");

        /// <summary>Several lines, or rich-text tags: worth translating piece by piece.</summary>
        static bool Splits(string text) => text.IndexOf('\n') >= 0 || text.IndexOf('<') >= 0;

        /// <summary>
        /// The text between tags and line breaks, each piece on its own (spaces around it kept): «Конец демо\n&lt;size=52%&gt;
        /// Он ещё постучит.\nСпасибо за игру&lt;/size&gt;» → three terms, tags and breaks kept.
        /// </summary>
        static string ByLines(string text)
        {
            var parts = Separators.Split(text);
            bool changed = false;
            for (int i = 0; i < parts.Length; i += 2)
            {
                string part = parts[i], core = part.Trim();
                if (core.Length == 0 || core == text || !HasRussian(core)) continue;
                string local = Auto(core);
                if (local == core) continue;
                int lead = part.IndexOf(core, System.StringComparison.Ordinal);
                parts[i] = part.Substring(0, lead) + local + part.Substring(lead + core.Length);
                changed = true;
            }
            return changed ? string.Concat(parts) : text;
        }

        /// <summary>
        /// True when <paramref name="text"/> has a term: as a whole (any language, or in capitals), or through a template
        /// whose Russian pieces are themselves covered. Used to list texts that still lack a translation.
        /// </summary>
        public static bool Covers(string text) => Covers(text, 0);

        static bool Covers(string text, int level)
        {
            if (string.IsNullOrEmpty(text)) return true;
            var index = Index();
            if (index.ContainsKey(text) || byUpper.ContainsKey(text) || byLoose.ContainsKey(Loose(text))) return true;
            if (!HasRussian(text)) return true;
            if (level > 3) return false;
            foreach (var template in templates)
            {
                var match = template.Pattern.Match(text);
                if (!match.Success) continue;
                bool all = true;
                for (int i = 1; i < match.Groups.Count && all; i++) all = Covers(match.Groups[i].Value, level + 1);
                if (all) return true;
            }
            if (!Splits(text)) return false;
            var parts = Separators.Split(text);
            for (int i = 0; i < parts.Length; i += 2)
            {
                string core = parts[i].Trim();
                if (core == text || !Covers(core, level + 1)) return false;
            }
            return true;
        }

        /// <summary>Has a Cyrillic letter.</summary>
        public static bool HasRussian(string text)
        {
            if (text == null) return false;
            foreach (char c in text) if (c >= '\u0400' && c <= '\u04FF') return true;
            return false;
        }

        /// <summary>Text of every language → term, rebuilt when the sources change.</summary>
        static Dictionary<string, string> Index()
        {
            LocalizationManager.InitializeIfNeeded();
            int count = 0;
            foreach (var source in LocalizationManager.Sources) count += source.mTerms.Count;
            if (byText != null && count == indexedTerms) return byText;
            byText = new Dictionary<string, string>();
            byUpper = new Dictionary<string, string>();
            byLoose = new Dictionary<string, string>();
            templates = new List<Template>();
            AutoCache.Clear();
            indexedTerms = count;
            foreach (var source in LocalizationManager.Sources)
            {
                int russian = source.GetLanguageIndexFromCode("ru");
                foreach (var term in source.mTerms)
                {
                    if (term.Languages == null || term.TermType != eTermType.Text) continue;
                    foreach (var text in term.Languages)
                        if (!string.IsNullOrEmpty(text) && !byText.ContainsKey(text))
                        {
                            byText[text] = term.Term;
                            string upper = text.ToUpperInvariant();
                            if (!byUpper.ContainsKey(upper)) byUpper[upper] = term.Term;
                            string loose = Loose(text);
                            if (!byLoose.ContainsKey(loose)) byLoose[loose] = term.Term;
                        }
                    if (russian >= 0 && russian < term.Languages.Length)
                    {
                        var template = Template.From(term.Term, term.Languages[russian]);
                        if (template != null) templates.Add(template);
                    }
                }
            }
            // The most specific first: longer fixed text wins over a looser pattern.
            templates.Sort((a, b) => b.FixedLength.CompareTo(a.FixedLength));
            return byText;
        }

        /// <summary>A term whose Russian text has placeholders, as a pattern over finished Russian text.</summary>
        sealed class Template
        {
            static readonly System.Text.RegularExpressions.Regex Token =
                new System.Text.RegularExpressions.Regex(@"\{([A-Za-z0-9_]+)(\|[^{}]*)?\}");
            public string Term;
            public System.Text.RegularExpressions.Regex Pattern;
            public int FixedLength;
            readonly List<string> names = new List<string>();
            readonly List<bool> plural = new List<bool>();

            public static Template From(string term, string russian)
            {
                if (string.IsNullOrEmpty(russian) || russian.IndexOf('{') < 0) return null;
                var tokens = Token.Matches(russian);
                if (tokens.Count == 0) return null;
                var template = new Template { Term = term };
                var pattern = new System.Text.StringBuilder("^");
                int at = 0;
                foreach (System.Text.RegularExpressions.Match token in tokens)
                {
                    string literal = russian.Substring(at, token.Index - at);
                    template.FixedLength += literal.Length;
                    pattern.Append(System.Text.RegularExpressions.Regex.Escape(literal));
                    bool isPlural = token.Groups[2].Success && token.Groups[2].Value.Length > 1;
                    if (isPlural)
                    {
                        var forms = token.Groups[2].Value.Substring(1).Split('|');
                        template.FixedLength += forms[forms.Length - 1].Length;
                        pattern.Append(@"(-?\d+) (?:");
                        for (int i = 0; i < forms.Length; i++)
                            pattern.Append(i > 0 ? "|" : "").Append(System.Text.RegularExpressions.Regex.Escape(forms[i]));
                        pattern.Append(")");
                    }
                    else pattern.Append("(.+?)");
                    template.names.Add(token.Groups[1].Value);
                    template.plural.Add(isPlural);
                    at = token.Index + token.Length;
                }
                string tail = russian.Substring(at);
                template.FixedLength += tail.Length;
                if (template.FixedLength < 2) return null;
                pattern.Append(System.Text.RegularExpressions.Regex.Escape(tail)).Append("$");
                template.Pattern = new System.Text.RegularExpressions.Regex(pattern.ToString(),
                    System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                return template;
            }

            /// <summary>The translation with each placeholder replaced by its captured piece (itself translated when it
            /// is a term); a plural one gets the number and the form the translation gives for it (one, or other).</summary>
            public string Fill(string target, System.Text.RegularExpressions.Match match)
            {
                return Token.Replace(target, token =>
                {
                    int slot = names.IndexOf(token.Groups[1].Value);
                    if (slot < 0) return token.Value;
                    string piece = match.Groups[slot + 1].Value;
                    if (!plural[slot]) return Exact(piece);
                    var forms = token.Groups[2].Success && token.Groups[2].Value.Length > 1
                        ? token.Groups[2].Value.Substring(1).Split('|') : new string[0];
                    if (forms.Length == 0) return piece;
                    int.TryParse(piece, out int n);
                    return piece + " " + (System.Math.Abs(n) == 1 || forms.Length == 1 ? forms[0] : forms[1]);
                });
            }

            /// <summary>A captured piece in the current language: a term, or itself a template («5 карт» → «5 cards»).</summary>
            static string Exact(string piece)
            {
                if (byText.TryGetValue(piece, out var term)) return T(term, piece);
                if (depth > 3) return piece;
                depth++;
                try { return Auto(piece); } finally { depth--; }
            }

            static int depth;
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

        /// <summary>The game is in Russian, the source language (also before any language is set).</summary>
        public static bool IsRussian => string.IsNullOrEmpty(LanguageCode) || LanguageCode == "ru";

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
