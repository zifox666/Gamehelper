namespace Atlas2
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using GameHelper.Localization;
    using Newtonsoft.Json;

    // Display text for atlas nodes in the UI language. Core hands Atlas2 English map and content names;
    // they stay the matching keys (map groups, search, routing) and only the drawn text is localized:
    //   map names  -> json/maps.json "translates"        (shared with Atlas, keyed by map id)
    //   content    -> plugin dictionary "atlas2.content.<English template>" first, then
    //                 json/mapcontent.json "translates"  (shared with Atlas, keyed by English name)
    // Content strings carry numbers ("2 Atlas Point", "30% Delirious"); a miss on the exact text is
    // retried with the first number replaced by {0}, which is how the templates are keyed.
    public sealed partial class Atlas2
    {
        private const string ContentKeyPrefix = "atlas2.content.";

        private static readonly Dictionary<string, Dictionary<string, string>> MapNameTranslates =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Dictionary<string, string>> ContentNameTranslates =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> contentTextCache = new(StringComparer.Ordinal);
        private OverlayLanguage contentTextCacheLang = (OverlayLanguage)(-1);

        private static readonly Regex DebugSuffix = new(@"^(.*?)( \[0x[0-9A-Fa-f]+\])$", RegexOptions.Compiled);
        private static readonly Regex FirstNumber = new(@"\d+", RegexOptions.Compiled);

        private sealed class MapTranslateEntry
        {
            [JsonProperty("translates")]
            public Dictionary<string, string> Translates { get; set; }
        }

        private sealed class ContentTranslateEntry
        {
            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("translates")]
            public Dictionary<string, ContentTranslateText> Translates { get; set; }
        }

        private sealed class ContentTranslateText
        {
            [JsonProperty("name")]
            public string Name { get; set; }
        }

        // maps.json / mapcontent.json language token for the overlay language (same table as Atlas:
        // the data has no simplified Chinese, so it uses the traditional names).
        private static string DataLanguageToken() => OverlayLocalization.CurrentLanguage switch
        {
            OverlayLanguage.Russian => "russian",
            OverlayLanguage.French => "french",
            OverlayLanguage.German => "german",
            OverlayLanguage.SpanishSpain => "spanish",
            OverlayLanguage.Japanese => "japanese",
            OverlayLanguage.Korean => "korean",
            OverlayLanguage.PortugueseBrazil => "portuguese",
            OverlayLanguage.Thai => "thai",
            OverlayLanguage.ChineseTraditional => "traditional chinese",
            OverlayLanguage.ChineseSimplified => "traditional chinese",
            _ => "english",
        };

        private void LoadTextTranslations()
        {
            MapNameTranslates.Clear();
            ContentNameTranslates.Clear();
            this.contentTextCache.Clear();

            try
            {
                var mapsPath = Path.Join(DllDirectory, "json", "maps.json");
                if (File.Exists(mapsPath))
                {
                    var maps = JsonConvert.DeserializeObject<Dictionary<string, MapTranslateEntry>>(File.ReadAllText(mapsPath));
                    if (maps != null)
                        foreach (var kv in maps)
                            if (kv.Value?.Translates is { Count: > 0 } t)
                                MapNameTranslates[kv.Key] = t;
                }
            }
            catch
            {
                MapNameTranslates.Clear();
            }

            try
            {
                var contentPath = Path.Join(DllDirectory, "json", "mapcontent.json");
                if (File.Exists(contentPath))
                {
                    var contents = JsonConvert.DeserializeObject<Dictionary<string, ContentTranslateEntry>>(File.ReadAllText(contentPath));
                    if (contents != null)
                    {
                        foreach (var entry in contents.Values)
                        {
                            if (string.IsNullOrWhiteSpace(entry?.Name) || entry.Translates is not { Count: > 0 })
                                continue;
                            var byLang = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            foreach (var t in entry.Translates)
                                if (!string.IsNullOrWhiteSpace(t.Value?.Name))
                                    byLang[t.Key] = t.Value.Name;
                            ContentNameTranslates[entry.Name] = byLang;
                        }
                    }
                }
            }
            catch
            {
                ContentNameTranslates.Clear();
            }
        }

        private static string LocalizeMapName(string mapId, string englishName)
        {
            if (string.IsNullOrWhiteSpace(mapId) || !MapNameTranslates.TryGetValue(mapId, out var byLang))
                return englishName;
            return byLang.TryGetValue(DataLanguageToken(), out var name) && !string.IsNullOrWhiteSpace(name)
                ? NormalizeName(name)
                : englishName;
        }

        private List<string> LocalizeContentList(List<string> contents)
        {
            var result = new List<string>(contents.Count);
            foreach (var c in contents)
                result.Add(this.LocalizeContent(c));
            return result;
        }

        private string LocalizeContent(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            var lang = OverlayLocalization.CurrentLanguage;
            if (lang != this.contentTextCacheLang)
            {
                this.contentTextCache.Clear();
                this.contentTextCacheLang = lang;
            }

            if (this.contentTextCache.TryGetValue(text, out var cached))
                return cached;

            string result;
            var debug = DebugSuffix.Match(text);
            if (debug.Success)
            {
                result = this.LocalizeContentCore(debug.Groups[1].Value) + debug.Groups[2].Value;
            }
            else
            {
                result = this.LocalizeContentCore(text);
            }

            this.contentTextCache[text] = result;
            return result;
        }

        private string LocalizeContentCore(string text)
        {
            if (this.TryContentText(text, out var exact))
                return exact;

            var number = FirstNumber.Match(text);
            if (number.Success)
            {
                var template = text[..number.Index] + "{0}" + text[(number.Index + number.Length)..];
                if (this.TryContentText(template, out var localized))
                    return localized.Replace("{0}", number.Value, StringComparison.Ordinal);
            }

            return text;
        }

        private bool TryContentText(string english, out string localized)
        {
            localized = this.PluginText.T(ContentKeyPrefix + english, string.Empty);
            if (!string.IsNullOrEmpty(localized))
                return true;

            if (ContentNameTranslates.TryGetValue(english, out var byLang)
                && byLang.TryGetValue(DataLanguageToken(), out var name) && !string.IsNullOrWhiteSpace(name))
            {
                localized = name;
                return true;
            }

            localized = null;
            return false;
        }
    }
}
