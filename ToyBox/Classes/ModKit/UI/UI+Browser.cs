using ModKit.Utility;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ToyBox;
using UnityEngine;

namespace ModKit {

    public static partial class UI {
        public class Browser {
            public enum sortDirection {
                Ascending = 1,
                Descending = -1
            };

            private static readonly Dictionary<object, object> ShowDetails = new();
            public static void ClearDetails() => ShowDetails.Clear();
            public static bool DetailToggle(string? title, object key, object? target = null, int width = 600) {
                var changed = false;
                if (target == null) target = key;
                var expanded = ShowDetails.ContainsKey(key);
                if (DisclosureToggle(title, ref expanded, width)) {
                    changed = true;
                    ShowDetails.Clear();
                    if (expanded) {
                        ShowDetails[key] = target;
                    }
                }
                return changed;
            }
            public static bool OnDetailGUI(object key, Action<object> onDetailGUI) {

                ShowDetails.TryGetValue(key, out var target);
                if (target != null) {
                    onDetailGUI(target);
                    return true;
                } else {
                    return false;
                }
            }
        }
        public class Browser<Definition, Item> : Browser {
            // Simple browser that displays a searchable collection of items along with a collection of available definitions.
            // It provides a toggle to show the definitions mixed in with the items. 
            // By default it shows just the title but you can provide an optional RowUI to show more complex row UI including buttons to add and remove items and so forth. This will be layed out after the title
            // You an also provide UI that renders children below the row
            public ModKitSettings Settings => Mod.ModKitSettings;
            private IEnumerable<Definition> _pagedResults = new List<Definition>();
            // Each worker writes only to its own request. Layout is the only publisher of pages and groups.
            private sealed class Request<T> {
                internal volatile bool Cancelled;
                internal Task<T> Work;
            }
            private Request<List<Definition>> _search;
            private Request<Dictionary<string, List<Definition>>> _collation;
            private ConcurrentQueue<(Definition item, IComparable[] keys)> _pending;
            private List<(Definition item, IComparable[] keys)> _preview;
            private Func<Definition, IComparable[]> _sortKeys;
            private int _localeVersion = -1;
            public IEnumerable<Definition> filteredDefinitions = new List<Definition>();
            public IEnumerable<Definition> tempFilteredDefinitions;
            public Dictionary<string, List<Definition>> collatedDefinitions = new();
            private Dictionary<Definition, Item> _currentDict;
            public string prevCollationKey;
            public string collationKey;
            private string _searchText = "";
            public string SearchText => _searchText;
            public sortDirection SortDirection = sortDirection.Ascending;
            public bool doCollation = false;
            public bool SearchAsYouType;
            public bool ShowAll;
            public bool DisplayShowAllGUI = true;
            public bool IsDetailBrowser;
            public bool _doCopyToEnd = false;
            public bool _finishedCopyToEnd = false;

            public int SearchLimit {
                get => IsDetailBrowser ? Settings.browserDetailSearchLimit : Settings.browserSearchLimit;
                set {
                    var oldValue = SearchLimit;
                    if (IsDetailBrowser)
                        Settings.browserDetailSearchLimit = value;
                    else
                        Settings.browserSearchLimit = value;
                    if (value != oldValue) ModKitSettings.Save();
                }
            }
            private int _pageCount;
            private int _matchCount;
            private int _currentPage = 1;
            public bool searchQueryChanged = true;
            public void ResetSearch() {
                searchQueryChanged = true;
                ReloadData();
            }
            public bool needsReloadData = true;
            internal bool _needsRedoCollation = true;
            internal bool _collationFinished = false;
            public void RedoCollation() {
                _needsRedoCollation = true;
                _collationFinished = false;
                if (_collation != null) _collation.Cancelled = true;
                ResetSearch();
            }
            public void ReloadData() {
                needsReloadData = true;
                if (_search != null) _search.Cancelled = true;
            }
            private bool _updatePages = false;
            public bool isCollating = false;
            public bool isSearching = false;
            public bool startedLoadingAvailable = false;
            public bool availableIsStatic { get; private set; }
            public bool useCustomNotRowGUI;
            private List<Definition> _availableCache;
            public void OnShowGUI() => RedoCollation();
            public Browser(bool searchAsYouType, bool availableIsStatic = false, bool isDetailBrowser = false, bool useCustomNotRowGUI = false) {
                SearchAsYouType = searchAsYouType;
                this.availableIsStatic = availableIsStatic;
                IsDetailBrowser = isDetailBrowser;
                this.useCustomNotRowGUI = useCustomNotRowGUI;
                Mod.NotifyOnShowGUI += OnShowGUI;
            }

            public void OnGUI(
                IEnumerable<Item> current,
                Func<IEnumerable<Definition>> available,    // Func because available may be slow
                Func<Item, Definition> definition,
                Func<Definition, string?> searchKey,
                Func<Definition, IComparable?[]> sortKeys,
                Action? onHeaderGUI = null,
                Action<Definition, Item>? onRowGUI = null,
                Action<Definition, Item>? onDetailGUI = null,
                int indent = 50,
                bool showDiv = true,
                bool search = true,
                float titleMinWidth = 100,
                float titleMaxWidth = 300,
                string searchTextPassedFromParent = "",
                bool showItemDiv = false,
                Func<Definition, IEnumerable<string>> collator = null,
                Action<List<Definition>, Dictionary<Definition, Item>> customNotRowGUI = null
                ) {
                current ??= new List<Item>();
                if (collationKey != prevCollationKey) {
                    prevCollationKey = collationKey;
                    ResetSearch();
                }
                if (!search && _searchText != (searchTextPassedFromParent ?? "")) {
                    _searchText = searchTextPassedFromParent ?? "";
                    ResetSearch();
                }
                List<Definition> definitions = Update(current, available, search, searchKey, sortKeys, definition, collator);
                if (search || SearchLimit < _matchCount) {
                    if (search) {
                        using (HorizontalScope()) {
                            indent.space();
                            ActionTextField(ref _searchText, "searchText", (text) => {
                                if (!SearchAsYouType) return;
                                ResetSearch();
                            }, ResetSearch, MinWidth(320), AutoWidth());
                            25.space();
                            Label("Limit".localize(), ExpandWidth(false));
                            var searchLimit = SearchLimit;
                            ActionIntTextField(ref searchLimit, "Search Limit", (i) => { _updatePages = true; }, () => { _updatePages = true; }, width(175));
                            if (searchLimit > 1000) { searchLimit = 1000; }
                            SearchLimit = searchLimit;
                            25.space();
                            if (DisplayShowAllGUI) {
                                if (DisclosureToggle("Show All".localize().Orange().Bold(), ref ShowAll)) {
                                    startedLoadingAvailable |= ShowAll;
                                    RedoCollation();
                                }
                                25.space();
                            }
                            if (isCollating) {
                                Label("Collating...".localize().Cyan().Bold(), AutoWidth());
                                25.space();
                            } else if (_doCopyToEnd) {
                                Label("Copying...".localize().Cyan().Bold(), AutoWidth());
                                25.space();
                            }
                        }
                    }
                    using (HorizontalScope()) {
                        if (search) {
                            space(indent);
                            ActionButton("Search".localize(), ResetSearch, AutoWidth());
                        }
                        space(25);
                        if (_matchCount > 0 || _searchText.Length > 0) {
                            string? matchesText = "Matches: ".localize().Green().Bold() + $"{_matchCount}".Orange().Bold();
                            if (_matchCount > SearchLimit) { matchesText += " => ".Cyan() + $"{SearchLimit}".Cyan().Bold(); }

                            Label(matchesText, ExpandWidth(false));
                        }
                        if (_matchCount > SearchLimit) {
                            string? pageLabel = "Page: ".localize().Orange() + _currentPage.ToString().Cyan() + " / " + _pageCount.ToString().Cyan();
                            25.space();
                            Label(pageLabel, ExpandWidth(false));
                            ActionButton("-", () => {
                                if (_currentPage >= 1) {
                                    if (_currentPage == 1) {
                                        _currentPage = _pageCount;
                                    } else {
                                        _currentPage -= 1;
                                    }
                                    _updatePages = true;
                                }
                            }, AutoWidth());
                            ActionButton("+", () => {
                                if (_currentPage > _pageCount) return;
                                if (_currentPage == _pageCount) {
                                    _currentPage = 1;
                                } else {
                                    _currentPage += 1;
                                }
                                _updatePages = true;
                            }, AutoWidth());
                        }
                    }
                }
                if (showDiv)
                    Div(indent);
                if (onHeaderGUI != null) {
                    using (HorizontalScope(AutoWidth())) {
                        space(indent);
                        onHeaderGUI();
                    }
                }
                if (useCustomNotRowGUI) {
                    customNotRowGUI(definitions, _currentDict);
                } else {
                    foreach (var def in definitions) {
                        if (showItemDiv) {
                            Div(indent);
                        }
                        _currentDict.TryGetValue(def, out var item);
                        if (onRowGUI != null) {
                            using (HorizontalScope(AutoWidth())) {
                                space(indent);
                                onRowGUI(def, item);
                            }
                        }
                        onDetailGUI?.Invoke(def, item);
                    }
                }
            }

            private List<Definition> Update(
                IEnumerable<Item> current,
                Func<IEnumerable<Definition>> available,
                bool search,
                Func<Definition, string?> searchKey,
                Func<Definition, IComparable?[]> sortKeys,
                Func<Item, Definition> definition,
                Func<Definition, IEnumerable<string>> collator
                ) {
                if (Event.current.type != EventType.Layout) return _pagedResults.ToList();
                if (_localeVersion != LocalizationManager.Version) {
                    _localeVersion = LocalizationManager.Version;
                    RedoCollation();
                }
                if (startedLoadingAvailable) {
                    _availableCache = available()?.ToList();
                    if (_availableCache?.Count > 0) {
                        startedLoadingAvailable = false;
                        if (!availableIsStatic) _availableCache = null;
                        RedoCollation();
                    }
                }
                IEnumerable<Definition> Source() {
                    if (!ShowAll || startedLoadingAvailable) return _currentDict.Keys;
                    if (availableIsStatic) return _availableCache ??= available()?.ToList() ?? new();
                    return available()?.ToList() ?? new List<Definition>();
                }
                _sortKeys = sortKeys;
                bool groupResults = doCollation && collator != null;
                if (!groupResults && _collation != null) {
                    _collation.Cancelled = true;
                    _collation = null;
                    isCollating = false;
                    _needsRedoCollation = true;
                }
                if (_needsRedoCollation && groupResults) {
                    _currentDict = current.ToDictionaryIgnoringDuplicates(definition, c => c);
                    StartCollation(Source(), collator, sortKeys, background: true);
                }
                if (_collation?.Work?.IsCompleted == true && !_collation.Cancelled) {
                    collatedDefinitions = _collation.Work.GetAwaiter().GetResult();
                    _collation = null;
                    isCollating = false;
                    _collationFinished = true;
                }
                if (_search != null && !_search.Cancelled) {
                    if (_search.Work.IsCompleted) {
                        filteredDefinitions = _search.Work.GetAwaiter().GetResult();
                        tempFilteredDefinitions = filteredDefinitions;
                        _search = null;
                        _pending = null;
                        _preview = null;
                        isSearching = false;
                        searchQueryChanged = false;
                        _updatePages = true;
                    } else if (searchQueryChanged && _pending.TryDequeue(out var row)) {
                        do { _preview.Add(row); } while (_pending.TryDequeue(out row));
                        filteredDefinitions = OrderedItems(_preview, SortDirection);
                        _updatePages = true;
                    }
                }
                // A pending refresh can run after the current result is published.
                // ReloadData and ResetSearch cancel a request that must no longer be shown.
                if (needsReloadData && (_search == null || _search.Cancelled)) {
                    if (!groupResults || _collationFinished) {
                        _currentDict = current.ToDictionaryIgnoringDuplicates(definition, c => c);
                        var definitions = groupResults && collationKey != null &&
                            !string.Equals(collationKey, "All", StringComparison.OrdinalIgnoreCase) &&
                            collatedDefinitions.TryGetValue(collationKey, out var group) ? group : Source();
                        StartSearch(_searchText, definitions, searchKey, search, background: true);
                    } else if (searchQueryChanged && _matchCount > 0) {
                        filteredDefinitions = new List<Definition>();
                        _updatePages = true;
                    }
                }
                if (_updatePages) {
                    _matchCount = filteredDefinitions.Count();
                    UpdatePageCount();
                    UpdatePaginatedResults();
                    _updatePages = false;
                }
                return _pagedResults.ToList();
            }

            private static IComparable[] ReadSortKeys(Definition item, Func<Definition, IComparable[]> sortKeys) {
                try { return sortKeys?.Invoke(item) ?? Array.Empty<IComparable>(); }
                catch (Exception ex) {
                    Mod.Error($"Error reading sort keys for {typeof(Definition).Name}: {ex}");
                    return Array.Empty<IComparable>();
                }
            }

            private static int CompareKeys(IComparable[] left, IComparable[] right) {
                for (int i = 0; i < Math.Min(left.Length, right.Length); i++) {
                    var x = left[i];
                    var y = right[i];
                    int comparison = x == null ? (y == null ? 0 : -1) : y == null ? 1 : x.CompareTo(y);
                    if (comparison != 0) return comparison;
                }
                return left.Length.CompareTo(right.Length);
            }

            private static List<Definition> OrderedItems(List<(Definition item, IComparable[] keys)> rows, sortDirection direction) {
                var comparer = Comparer<IComparable[]>.Create(CompareKeys);
                var ordered = direction == sortDirection.Descending
                    ? rows.OrderByDescending(row => row.keys, comparer)
                    : rows.OrderBy(row => row.keys, comparer);
                return ordered.Select(row => row.item).ToList();
            }

            public void CopyToEnd(IEnumerable<Definition> filteredDefinitions, Queue<Definition> cachedSearchResults, Comparer<Definition> comparer) {
                tempFilteredDefinitions = filteredDefinitions.Concat(cachedSearchResults);
                if ((_collation?.Cancelled ?? false) || (_search?.Cancelled ?? false))
                    tempFilteredDefinitions = new List<Definition>();
                _finishedCopyToEnd = true;
            }

            public void UpdateSearchResults(string searchTextParam, IEnumerable<Definition> definitions, Func<Definition, string>? searchKey, bool search)
                => StartSearch(searchTextParam, definitions, searchKey, search, background: false);

            private void StartSearch(string text, IEnumerable<Definition> definitions, Func<Definition, string?> searchKey, bool search, bool background) {
                if (_search != null) _search.Cancelled = true;
                var request = _search = new();
                var pending = _pending = new();
                _preview = new();
                var direction = SortDirection;
                var keys = _sortKeys;
                bool preview = searchQueryChanged;
                if (preview) {
                    filteredDefinitions = new List<Definition>();
                    _updatePages = true;
                }
                needsReloadData = false;
                isSearching = true;

                List<Definition> Find() {
                    var matches = new List<(Definition item, IComparable[] keys)>();
                    try {
                        var terms = search && !string.IsNullOrEmpty(text)
                            ? text.ToLower().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
                        foreach (var item in definitions ?? Enumerable.Empty<Definition>()) {
                            if (request.Cancelled) return new();
                            if (terms.Length > 0 && !item.GetType().ToString().Contains(text)) {
                                string label;
                                try { label = searchKey?.Invoke(item)?.ToLower(); }
                                catch (Exception ex) {
                                    Mod.Error($"Error reading search text for {typeof(Definition).Name}: {ex}");
                                    continue;
                                }
                                if (label == null || !terms.All(term => label.Matches(term))) continue;
                            }
                            var row = (item, ReadSortKeys(item, keys));
                            matches.Add(row);
                            if (preview && terms.Length > 0) pending.Enqueue(row);
                        }
                        return request.Cancelled ? new() : OrderedItems(matches, direction);
                    } catch (Exception ex) {
                        if (!request.Cancelled) Mod.Error($"Error searching definitions: {ex}");
                        return new();
                    }
                }
                request.Work = background ? Task.Run(Find) : Task.FromResult(Find());
            }

            public void Collate(IEnumerable<Definition> definitions, Func<Definition, IEnumerable<string>> collator, Func<Definition, IComparable[]> sortKeys)
                => StartCollation(definitions, collator, sortKeys, background: false);

            private void StartCollation(IEnumerable<Definition> definitions, Func<Definition, IEnumerable<string>> collator,
                Func<Definition, IComparable[]> sortKeys, bool background) {
                if (_collation != null) _collation.Cancelled = true;
                var request = _collation = new();
                var direction = SortDirection;
                _needsRedoCollation = false;
                _collationFinished = false;
                isCollating = true;

                Dictionary<string, List<Definition>> Group() {
                    var groups = new Dictionary<string, List<(Definition item, IComparable[] keys)>>();
                    try {
                        foreach (var item in definitions ?? Enumerable.Empty<Definition>()) {
                            if (request.Cancelled) return new();
                            try {
                                var row = (item, ReadSortKeys(item, sortKeys));
                                foreach (var key in collator(item).Distinct()) {
                                    if (!groups.TryGetValue(key, out var members)) groups[key] = members = new();
                                    members.Add(row);
                                }
                            } catch (Exception ex) {
                                Mod.Error($"Error collating definition {item}: {ex}");
                            }
                        }
                        return request.Cancelled ? new() : groups.ToDictionary(pair => pair.Key, pair => OrderedItems(pair.Value, direction));
                    } catch (Exception ex) {
                        if (!request.Cancelled) Mod.Error($"Error sorting groups: {ex}");
                        return new();
                    }
                }
                request.Work = background ? Task.Run(Group) : Task.FromResult(Group());
                if (!background) {
                    collatedDefinitions = request.Work.Result;
                    _collation = null;
                    isCollating = false;
                    _collationFinished = true;
                }
            }
            public void UpdatePageCount() {
                if (SearchLimit > 0) {
                    _pageCount = (int)Math.Ceiling((double)_matchCount / SearchLimit);
                    _currentPage = Math.Min(_currentPage, _pageCount);
                    _currentPage = Math.Max(1, _currentPage);
                } else {
                    _pageCount = 1;
                    _currentPage = 1;
                }
            }
            public void UpdatePaginatedResults() {
                var limit = SearchLimit;
                var count = _matchCount;
                var offset = Math.Min(count, (_currentPage - 1) * limit);
                limit = Math.Min(limit, Math.Max(count, count - limit));
                Mod.Trace($"{_currentPage} / {_pageCount} count: {count} => offset: {offset} limit: {limit} ");
                _pagedResults = filteredDefinitions.Skip(offset).Take(limit).ToArray();
            }
        }
    }
}