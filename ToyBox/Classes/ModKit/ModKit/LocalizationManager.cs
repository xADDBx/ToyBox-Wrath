using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Linq;

namespace ModKit {
    public class Language {
        public string LanguageCode { get; set; }

        public string Version { get; set; }

        public string Contributors { get; set; }

        public string HomePage { get; set; }

        public SortedDictionary<string, string> Strings { get; set; }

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
        private static readonly object Sync = new();
        private static readonly Dictionary<(string format, int arity), bool> ValidFormats = new();
        private static int _version;
        internal static int Version => Volatile.Read(ref _version);
        private static string _localFolderPath;
        private static string _fileEnding = ".json";
        private static Language _localDefault;
        private static Language _local;
        private static bool IsDefault;
        private static string _activeLocale;
        internal static bool isEnabled = false;
        public static string FilePath { get; private set; }

        public static void Enable() {
            lock (Sync) {
                try {
                    _activeLocale = null;
                    _cacheFiles = false;
                    _LanguageCache.Clear();
                    _localFolderPath = Path.Combine(Mod.modEntry.Path, "Localization") + Path.DirectorySeparatorChar;
                    FilePath = _localFolderPath + "en";
                    _localDefault = Import() ?? new Language { Strings = new() };
                    isEnabled = true;
                    Update();
                } catch (Exception ex) {
                    isEnabled = false;
                    Interlocked.Increment(ref _version);
                    Mod.Error("Could not load localization files!");
                    Mod.Warn(ex.ToString());
                }
            }
        }
        public static void Update() {
            lock (Sync) {
                var locale = Mod.ModKitSettings.uiCultureCode;
                if (locale == _activeLocale && (locale == "en" || _local != null)) return;
                _activeLocale = locale;
                FilePath = _localFolderPath + locale;
                _local = locale == "en" ? null : Import();
                IsDefault = _local == null;
                ValidFormats.Clear();
                Interlocked.Increment(ref _version);
            }
        }

        public static string localize(this string key) => key.localize(null);

        // A source caption is available for data-driven keys. Only ordinary UI misses need an export entry.
        internal static string localize(this string key, string? fallback) {
            if (string.IsNullOrWhiteSpace(key)) return fallback ?? key;
            lock (Sync) {
                if (!isEnabled) return fallback ?? key;
                if (!IsDefault && _local?.Strings is { } active) {
                    if (active.TryGetValue(key, out var translation)) {
                        if (!string.IsNullOrWhiteSpace(translation)) return translation;
                    } else if (fallback == null) {
                        active.Add(key, "");
                        Mod.Debug($"Unlocalized Key: '{key.Orange().Bold()}' in current locale: " + key);
                    }
                }
                if (_localDefault?.Strings is { } english) {
                    if (english.TryGetValue(key, out var translation)) {
                        if (!string.IsNullOrWhiteSpace(translation)) return translation;
                    } else if (fallback == null) {
                        english.Add(key, key);
                        Mod.Warn($"Unlocalized Key: '{key.Orange().Bold()}' in default locale");
                    }
                }
                return fallback ?? key;
            }
        }

        // Only English-registered, reviewed fields may opt in to sparse blueprint translations.
        internal static string GetBlueprintTranslation(string key, Func<string, bool> usable) {
            lock (Sync) {
                if (!isEnabled || _localDefault?.Strings == null ||
                    !_localDefault.Strings.TryGetValue(key, out var english) || english == key || !usable(english)) return null;
                if (!IsDefault && _local?.Strings != null && _local.Strings.TryGetValue(key, out var value) && value != key && usable(value)) return value;
                return english;
            }
        }

        internal static string FormatLocalized(this string source, params object[] values) {
            lock (Sync) {
                if (isEnabled && !IsDefault && _local?.Strings != null && _local.Strings.TryGetValue(source, out var local) &&
                    TryFormat(local, values, out var text)) return text;
                if (isEnabled && _localDefault?.Strings != null && _localDefault.Strings.TryGetValue(source, out var english) &&
                    TryFormat(english, values, out var fallback)) return fallback;
            }
            return string.Format(source, values);
        }

        private static bool TryFormat(string format, object[] values, out string text) {
            text = null;
            if (string.IsNullOrWhiteSpace(format)) return false;
            var key = (format, values.Length);
            if (!ValidFormats.TryGetValue(key, out var valid)) {
                try {
                    var markers = Enumerable.Range(0, values.Length).Select(i => $"\u001f{i}\u001f").ToArray();
                    var sample = string.Format(format, markers);
                    valid = markers.All(sample.Contains);
                } catch (FormatException) { valid = false; }
                ValidFormats[key] = valid;
            }
            if (!valid) return false;
            try {
                text = string.Format(format, values);
                return true;
            } catch (FormatException) {
                return false;
            }
        }
        public static Language Import(Action<Exception> onError = null) {
            lock (Sync) {
                try {
                    if (File.Exists(FilePath + _fileEnding)) {
                        return Language.Deserialize(FilePath + _fileEnding);
                    }
                    if (Path.GetFileName(FilePath) == "en") {
                        Language lang = new();
                        lang.Strings = new();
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
        }
        private static bool _cacheFiles = false;
        private static HashSet<string> _LanguageCache = new();
        public static HashSet<string> getLanguagesWithFile() {
            lock (Sync) {
                if (!_cacheFiles) {
                    if (Directory.Exists(_localFolderPath)) {
                        foreach (var path in Directory.EnumerateFiles(_localFolderPath, "*.json"))
                            _LanguageCache.Add(Path.GetFileNameWithoutExtension(path));
                    }
                    _cacheFiles = true;
                }
                return new HashSet<string>(_LanguageCache);
            }
        }

        public static bool Export(Action<Exception> onError = null) {
            lock (Sync) {
                try {
                    if (!Directory.Exists(_localFolderPath)) {
                        Directory.CreateDirectory(_localFolderPath);
                    }
                    var toSerialize = _activeLocale == "en" ? _localDefault : _local;
                    if (toSerialize == null) {
                        toSerialize = new();
                        toSerialize.Strings = new();
                        foreach (var k in _localDefault.Strings.Keys) {
                            toSerialize.Strings.Add(k, "");
                        }
                    } else {
                        var notToSerialize = _activeLocale == "en" ? _local : _localDefault;
                        if (notToSerialize != null) {
                            foreach (var k in notToSerialize.Strings.Keys) {
                                if (!toSerialize.Strings.ContainsKey(k)) {
                                    toSerialize.Strings.Add(k, "");
                                }
                            }
                        }
                    }
                    toSerialize.LanguageCode = _activeLocale;
                    toSerialize.Version = Mod.modEntry.Version.ToString();
                    if (string.IsNullOrEmpty(toSerialize.Contributors)) toSerialize.Contributors = "The ToyBox Team";
                    toSerialize.HomePage = "https://github.com/cabarius/ToyBox/";
                    Language.Serialize(toSerialize, FilePath + _fileEnding);
                    _LanguageCache.Add(toSerialize.LanguageCode);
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
}