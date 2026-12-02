using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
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
            return loadedLanguage;
        }

        public static void Serialize(Language lang, string pathToFile) {
            File.WriteAllText(pathToFile, JsonConvert.SerializeObject(lang, Formatting.Indented));
        }
    }

    public static class LocalizationManager {
        private static string _localFolderPath;
        private static string _fileEnding = ".json";
        private static Language _localDefault;
        private static Language _local;
        // Searches read the loaded dictionaries. Newly discovered keys are merged only into the export.
        private static readonly ConcurrentDictionary<string, byte> MissingKeys = new(StringComparer.Ordinal);
        internal static bool isEnabled = false;
        public static string FilePath { get; private set; }

        public static void Enable() {
            try {
                isEnabled = false;
                MissingKeys.Clear();
                _localFolderPath = Path.Combine(Mod.modEntry.Path, "Localization");
                FilePath = Path.Combine(_localFolderPath, "en");
                _localDefault = Import() ?? new Language();
                _local = null;
                Update();
                isEnabled = true;
            } catch (Exception ex) {
                Mod.Error("Could not load localization files!");
                Mod.Warn(ex.ToString());
            }
        }
        public static void Update() {
            var locale = Mod.ModKitSettings.uiCultureCode;
            FilePath = Path.Combine(_localFolderPath, locale);
            if (locale == "en") _local = null;
            else if (_local?.LanguageCode != locale) _local = Import();
        }

        public static string localize(this string key) => key.localize(null);

        internal static string localize(this string key, string? fallback) {
            if (!isEnabled || string.IsNullOrWhiteSpace(key)) return fallback ?? key;
            if (_local?.Strings.TryGetValue(key, out var selected) == true && !string.IsNullOrWhiteSpace(selected)) return selected;
            if (_localDefault.Strings.TryGetValue(key, out var english) && !string.IsNullOrWhiteSpace(english)) return english;
            if (fallback == null) MissingKeys.TryAdd(key, 0);
            return fallback ?? key;
        }

        // Only English-registered GUID fields can supply a missing native text.
        internal static string GetBlueprintTranslation(string key, Func<string, bool> usable) {
            if (!isEnabled || !_localDefault.Strings.TryGetValue(key, out var english) || english == key || !usable(english)) return null;
            return _local?.Strings.TryGetValue(key, out var selected) == true && selected != key && usable(selected)
                ? selected : english;
        }

        internal static string FormatLocalized(this string source, params object[] values) {
            try {
                return string.Format(source.localize(), values);
            } catch (FormatException) {
                return string.Format(source, values);
            }
        }

        public static Language Import(Action<Exception> onError = null) {
            try {
                if (File.Exists(FilePath + _fileEnding)) {
                    Language lang;
                    lang = Language.Deserialize(FilePath + _fileEnding);
                    return lang;
                } // If default is missing recreate empty default
                else if (Path.GetFileName(FilePath) == "en") {
                    Language lang = new();
                    lang.LanguageCode = "en";
                    lang.Version = Mod.modEntry.Version.ToString();
                    lang.Contributors = "The ToyBox Team";
                    lang.HomePage = "https://github.com/cabarius/ToyBox/";
                    Directory.CreateDirectory(_localFolderPath);
                    Language.Serialize(lang, FilePath + _fileEnding);
                    return lang;
                }
            } catch (Exception e) {
                if (onError != null) {
                    onError(e);
                } else {
                    Mod.Error(e.ToString());
                }
            }
            return null;
        }
        private static bool _cacheFiles = false;
        private static HashSet<string> _LanguageCache = new();
        public static HashSet<string> getLanguagesWithFile() {
            if (!_cacheFiles) {
                if (Directory.Exists(_localFolderPath)) {
                    foreach (var file in Directory.EnumerateFiles(_localFolderPath, "*.json"))
                        _LanguageCache.Add(Path.GetFileNameWithoutExtension(file));
                }
                _cacheFiles = true;
            }
            return _LanguageCache;
        }

        public static bool Export(Action<Exception> onError = null) {
            try {
                var locale = Mod.ModKitSettings.uiCultureCode;
                var source = locale == "en" ? _localDefault : _local;
                var toSerialize = new Language { Contributors = source?.Contributors };
                if (source != null) {
                    foreach (var pair in source.Strings) toSerialize.Strings.Add(pair.Key, pair.Value);
                }
                foreach (var key in _localDefault.Strings.Keys)
                    if (!toSerialize.Strings.ContainsKey(key)) toSerialize.Strings.Add(key, "");
                foreach (var key in MissingKeys.Keys)
                    if (!toSerialize.Strings.ContainsKey(key)) toSerialize.Strings.Add(key, locale == "en" ? key : "");
                Directory.CreateDirectory(_localFolderPath);
                toSerialize.LanguageCode = Mod.ModKitSettings.uiCultureCode;
                toSerialize.Version = Mod.modEntry.Version.ToString();
                if (string.IsNullOrEmpty(toSerialize.Contributors)) toSerialize.Contributors = "The ToyBox Team";
                toSerialize.HomePage = "https://github.com/cabarius/ToyBox/";
                Language.Serialize(toSerialize, FilePath + _fileEnding);
                _LanguageCache.Add(locale);
                return true;
            } catch (Exception e) {
                if (onError != null) {
                    onError(e);
                } else {
                    Mod.Error(e.ToString());
                }
            }
            return false;
        }
    }
}