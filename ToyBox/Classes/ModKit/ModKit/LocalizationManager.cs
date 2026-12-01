using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Collections.Concurrent;
using System.Linq;

namespace ModKit {
    public class Language {
        public string LanguageCode { get; set; }

        public string Version { get; set; }

        public string Contributors { get; set; }

        public string HomePage { get; set; }

        public SortedDictionary<string, string> Strings { get; set; } = new(StringComparer.Ordinal);

        public static Language Deserialize(string pathToFile) {
            Language loadedLanguage;
            using (StreamReader file = File.OpenText(pathToFile)) {
                loadedLanguage = JsonConvert.DeserializeObject<Language>(file.ReadToEnd());
            }
            if (loadedLanguage != null) loadedLanguage.Strings ??= new();
            return loadedLanguage;
        }

        public static void Serialize(Language lang, string pathToFile) {
            var temporary = pathToFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, JsonConvert.SerializeObject(lang, Formatting.Indented));
                if (File.Exists(pathToFile)) File.Replace(temporary, pathToFile, null);
                else File.Move(temporary, pathToFile);
            } finally {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }

    public static class LocalizationManager {
        private sealed class Catalog {
            internal readonly string Locale;
            internal readonly string Contributors;
            internal readonly Dictionary<string, string> Selected;
            internal readonly Dictionary<string, string> English;
            internal readonly bool HasFile;

            internal Catalog(string locale, Language source, Catalog english = null) {
                Locale = locale;
                Contributors = source?.Contributors;
                HasFile = source != null;
                Selected = HasFile ? new(source.Strings, StringComparer.Ordinal) : english?.English ?? new(StringComparer.Ordinal);
                English = english?.English ?? Selected;
            }
        }

        // The UI publishes one complete pair of read-only lookup tables to search workers.
        private static volatile Catalog _catalog;
        private static Catalog _english;
        private static HashSet<string> _availableLocales;
        private static string _localFolderPath;
        private static readonly ConcurrentDictionary<string, byte> MissingKeys = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<(string format, int arity), bool> ValidFormats = new();
        internal static bool isEnabled => _catalog != null;
        public static string FilePath { get; private set; }

        public static void Enable() {
            try {
                _localFolderPath = Path.Combine(Mod.modEntry.Path, "Localization");
                _availableLocales = null;
                MissingKeys.Clear();
                _english = LoadCatalog("en");
                _catalog = LoadCatalog(Mod.ModKitSettings.uiCultureCode, _english);
            } catch (Exception ex) {
                _catalog = null;
                Mod.Error("Could not load localization files!");
                Mod.Warn(ex.ToString());
            }
        }

        private static Catalog LoadCatalog(string locale, Catalog english = null) {
            FilePath = Path.Combine(_localFolderPath, locale);
            return locale == "en" && english != null ? english : new Catalog(locale, Import(), english);
        }

        public static void Update() {
            var current = _catalog;
            var locale = Mod.ModKitSettings.uiCultureCode;
            if (current != null && (current.Locale != locale || !current.HasFile))
                _catalog = LoadCatalog(locale, _english);
        }

        public static string localize(this string key) => key.localize(null);

        internal static string localize(this string key, string? fallback) {
            var catalog = _catalog;
            if (catalog == null || string.IsNullOrWhiteSpace(key)) return fallback ?? key;
            if (catalog.Selected.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
            if (catalog.Selected != catalog.English && catalog.English.TryGetValue(key, out value) &&
                !string.IsNullOrWhiteSpace(value)) return value;
            if (fallback == null) MissingKeys.TryAdd(key, 0);
            return fallback ?? key;
        }

        // English registers the supported fields. A locale-only key must not create a new blueprint fallback.
        internal static string GetBlueprintTranslation(string key, Func<string, bool> usable) {
            var catalog = _catalog;
            if (catalog == null || !catalog.English.TryGetValue(key, out var english) || english == key || !usable(english)) return null;
            if (catalog.Selected != catalog.English && catalog.Selected.TryGetValue(key, out var selected) &&
                selected != key && usable(selected)) return selected;
            return english;
        }

        internal static string FormatLocalized(this string source, params object[] values) {
            var catalog = _catalog;
            if (catalog != null) {
                bool selected = catalog.Selected.TryGetValue(source, out var format);
                if (selected && TryFormat(format, values, out var text)) return text;
                if (catalog.Selected != catalog.English && catalog.English.TryGetValue(source, out format)) {
                    if (TryFormat(format, values, out text)) return text;
                } else if (!selected) {
                    MissingKeys.TryAdd(source, 0);
                }
            }
            return string.Format(source, values);
        }

        private static bool TryFormat(string format, object[] values, out string text) {
            text = null;
            if (string.IsNullOrWhiteSpace(format)) return false;
            if (!ValidFormats.GetOrAdd((format, values.Length), key => {
                try {
                    var markers = Enumerable.Range(0, key.arity).Select(i => $"\u001f{i}\u001f").ToArray();
                    var sample = string.Format(key.format, markers);
                    return markers.All(sample.Contains);
                } catch (FormatException) { return false; }
            })) return false;
            try {
                text = string.Format(format, values);
                return true;
            } catch (FormatException) { return false; }
        }

        public static Language Import(Action<Exception> onError = null) {
            try {
                var path = FilePath + ".json";
                if (File.Exists(path)) return Language.Deserialize(path);
                if (Path.GetFileName(FilePath) == "en") {
                    var language = new Language { LanguageCode = "en", Version = Mod.modEntry.Version.ToString(),
                        Contributors = "The ToyBox Team", HomePage = "https://github.com/cabarius/ToyBox/" };
                    Directory.CreateDirectory(_localFolderPath);
                    Language.Serialize(language, path);
                    return language;
                }
            } catch (Exception e) {
                if (onError != null) onError(e); else Mod.Error(e.ToString());
            }
            return null;
        }

        public static HashSet<string> getLanguagesWithFile() {
            _availableLocales ??= Directory.Exists(_localFolderPath)
                ? new HashSet<string>(Directory.EnumerateFiles(_localFolderPath, "*.json").Select(Path.GetFileNameWithoutExtension))
                : new HashSet<string>();
            return new HashSet<string>(_availableLocales);
        }

        public static bool Export(Action<Exception> onError = null) {
            var catalog = _catalog;
            if (catalog == null) return false;
            try {
                var exported = new Language { LanguageCode = catalog.Locale, Version = Mod.modEntry.Version.ToString(),
                    Contributors = string.IsNullOrEmpty(catalog.Contributors) ? "The ToyBox Team" : catalog.Contributors,
                    HomePage = "https://github.com/cabarius/ToyBox/" };
                if (catalog.HasFile)
                    foreach (var pair in catalog.Selected) exported.Strings[pair.Key] = pair.Value;
                foreach (var key in catalog.English.Keys)
                    if (!exported.Strings.ContainsKey(key)) exported.Strings.Add(key, "");
                foreach (var key in MissingKeys.Keys)
                    if (!exported.Strings.ContainsKey(key)) exported.Strings.Add(key, catalog.Locale == "en" ? key : "");
                Directory.CreateDirectory(_localFolderPath);
                Language.Serialize(exported, Path.Combine(_localFolderPath, catalog.Locale + ".json"));
                _availableLocales = null;
                return true;
            } catch (Exception e) {
                if (onError != null) onError(e); else Mod.Error(e.ToString());
                return false;
            }
        }
    }
}
