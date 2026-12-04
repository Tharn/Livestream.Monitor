using System;
using System.Collections.Generic;
using System.Linq;

namespace Livestream.Monitor.Core
{
    /// <summary>A stream language: the English name shown to the user and the code sent to the provider.</summary>
    public sealed record StreamLanguage(string Code, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// The languages a Twitch broadcaster can choose for a stream. Twitch has no endpoint that lists them, so they are
    /// kept here.
    /// </summary>
    public static class StreamLanguages
    {
        /// <summary>The entry that means no language filter.</summary>
        public const string AllLanguagesName = "All languages";

        public static IReadOnlyList<StreamLanguage> All { get; } = Array.AsReadOnly(new[]
        {
            new StreamLanguage("asl", "American Sign Language"),
            new StreamLanguage("ar", "Arabic"),
            new StreamLanguage("bg", "Bulgarian"),
            new StreamLanguage("ca", "Catalan"),
            new StreamLanguage("zh", "Chinese"),
            new StreamLanguage("zh-hk", "Chinese (Hong Kong)"),
            new StreamLanguage("cs", "Czech"),
            new StreamLanguage("da", "Danish"),
            new StreamLanguage("nl", "Dutch"),
            new StreamLanguage("en", "English"),
            new StreamLanguage("fi", "Finnish"),
            new StreamLanguage("fr", "French"),
            new StreamLanguage("de", "German"),
            new StreamLanguage("el", "Greek"),
            new StreamLanguage("hi", "Hindi"),
            new StreamLanguage("hu", "Hungarian"),
            new StreamLanguage("id", "Indonesian"),
            new StreamLanguage("it", "Italian"),
            new StreamLanguage("ja", "Japanese"),
            new StreamLanguage("ko", "Korean"),
            new StreamLanguage("ms", "Malay"),
            new StreamLanguage("no", "Norwegian"),
            new StreamLanguage("pl", "Polish"),
            new StreamLanguage("pt", "Portuguese"),
            new StreamLanguage("ro", "Romanian"),
            new StreamLanguage("ru", "Russian"),
            new StreamLanguage("sk", "Slovak"),
            new StreamLanguage("es", "Spanish"),
            new StreamLanguage("sv", "Swedish"),
            new StreamLanguage("tl", "Tagalog"),
            new StreamLanguage("th", "Thai"),
            new StreamLanguage("tr", "Turkish"),
            new StreamLanguage("uk", "Ukrainian"),
            new StreamLanguage("vi", "Vietnamese"),
            new StreamLanguage("other", "Other"),
        });

        /// <summary>The names offered in the language box: "All languages" first, then every language.</summary>
        public static IReadOnlyList<string> Names { get; } =
            Array.AsReadOnly(new[] { AllLanguagesName }.Concat(All.Select(x => x.Name)).ToArray());

        /// <summary>The language with this exact name, ignoring case, or null.</summary>
        public static StreamLanguage FindByName(string name) =>
            string.IsNullOrWhiteSpace(name)
                ? null
                : All.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>The language with this code, ignoring case, or null.</summary>
        public static StreamLanguage FindByCode(string code) =>
            string.IsNullOrWhiteSpace(code)
                ? null
                : All.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));

        /// <summary>The name shown for a saved code: "All languages" for no filter or a code no longer known.</summary>
        public static string NameOf(string code) => FindByCode(code)?.Name ?? AllLanguagesName;

        /// <summary>
        /// Reads what the user typed: true with the code (null for all languages) when the text is empty, "All
        /// languages" or a language name; false while it is anything else, such as a partly typed name.
        /// </summary>
        public static bool TryParse(string text, out string code)
        {
            code = null;
            if (string.IsNullOrWhiteSpace(text) || string.Equals(text.Trim(), AllLanguagesName, StringComparison.OrdinalIgnoreCase))
                return true;

            code = FindByName(text)?.Code;
            return code != null;
        }
    }
}
