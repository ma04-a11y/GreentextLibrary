using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GreentextLibrary;

public partial class MainWindow : Window
{
    static readonly string[] SortNames = { "Title A–Z", "Newest first", "Oldest first", "Longest first", "Shortest first", "Recently read" };
    static readonly string[] FilterNames = { "All", "Favorites", "Unread", "In progress", "Bookmarked" };
    const string AllFolders = "All folders";
    const string TopLevel = "Top level only";

    readonly Settings _settings = Settings.Current;
    MetadataStore _meta;
    readonly List<Entry> _all = new();
    List<Entry> _view = new();
    Entry? _current;
    string _renderKey = "";
    FileSystemWatcher? _watcher;
    readonly DispatcherTimer _reloadTimer;
    readonly DispatcherTimer _searchTimer;
    readonly Random _rng = new();
    int _loadGeneration;
    bool _initializing = true;
    bool _rebuildingFolders;
    readonly DispatcherTimer _positionTimer;

    string Root => _settings.LibraryPath;

    public MainWindow()
    {
        InitializeComponent();
        _meta = MetadataStore.Load(Root);

        _reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _reloadTimer.Tick += async (_, _) => { _reloadTimer.Stop(); await ReloadAsync(); };
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            ApplyFilter(_current?.FullPath);
            // If what's open doesn't match the search, jump to the first match.
            if (EntryList.SelectedItem == null && _view.Count > 0 && SearchBox.Text.Trim().Length > 0)
                EntryList.SelectedIndex = 0;
            else if (_current != null) ShowEntry(_current);
        };

        SortBox.ItemsSource = SortNames;
        SortBox.SelectedIndex = Math.Clamp(_settings.SortIndex, 0, SortNames.Length - 1);
        FilterBox.ItemsSource = FilterNames;
        FilterBox.SelectedIndex = Math.Clamp(_settings.FilterIndex, 0, FilterNames.Length - 1);
        ThemeBox.ItemsSource = Themes.Names;
        ThemeBox.SelectedItem = Themes.Current;
        FolderBox.ItemsSource = new[] { AllFolders };
        FolderBox.SelectedIndex = 0;

        RestoreWindowBounds();

        // Save the reading spot shortly after they stop scrolling.
        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _positionTimer.Tick += (_, _) => { _positionTimer.Stop(); SaveReadingPosition(); };
        Reader.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, args) =>
        {
            if (_restoringPosition || args.VerticalChange == 0) return;
            _positionTimer.Stop();
            _positionTimer.Start();
        }));

        SourceInitialized += (_, _) => Themes.ApplyTitleBar(this);
        Loaded += async (_, _) =>
        {
            EnsureLibrary();
            StartWatcher();
            _initializing = false;
            await ReloadAsync(_settings.LastOpened, selectFirstIfNone: true);
        };
    }

    // ───────────────────────── Loading ─────────────────────────

    void EnsureLibrary()
    {
        if (Directory.Exists(Root)) return;
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, "Welcome to your greentext library.txt"), WelcomeText, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't create library folder: " + ex.Message;
        }
    }

    const string WelcomeText =
"""
>be you
>have a pile of greentexts saved as .txt files
>they're scattered all over Downloads
>open Greentext Library
>drag the .txt files (or whole folders) onto the window
>they get copied into the library folder
>every line starting with > turns green
>>12345678 quote links get colored too
>search looks inside every story, not just the title
>star the good ones, tag them, hit Random when bored
>copy one from a thread and press Ctrl+N to save it straight from the clipboard
>mfw it's actually comfy

This is just a sample file. Delete it whenever (right-click it in the list).
""";

    async Task ReloadAsync(string? selectPath = null, bool selectFirstIfNone = false)
    {
        var gen = ++_loadGeneration;
        var root = Root;
        StatusText.Text = "Scanning library…";
        LibraryPathText.Text = root;

        List<Entry> entries;
        List<string> failed;
        try
        {
            (entries, failed) = await Task.Run(() => LibraryScanner.Scan(root));
        }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't read library: " + ex.Message;
            return;
        }
        if (gen != _loadGeneration) return; // a newer reload started meanwhile

        // Forget favorites/tags/titles of files that are gone. Skipped when nothing was found at all,
        // so a missing or unplugged library folder can't wipe the metadata.
        if (Directory.Exists(root) && entries.Count > 0)
            _meta.Prune(entries.Select(x => x.RelativePath), failed);

        foreach (var e in entries) _meta.Apply(e);
        _all.Clear();
        _all.AddRange(entries);
        RebuildFolders();

        if (_current != null)
        {
            var still = Find(_all, _current.FullPath);
            if (still == null) ClearReader();
            else _current = still;
        }

        ApplyFilter(selectPath ?? _current?.FullPath);

        if (EntryList.SelectedItem == null)
        {
            var wanted = selectPath == null ? null : Find(_all, selectPath);
            if (wanted != null) ShowEntry(wanted);
            else if (_current == null && selectFirstIfNone && _view.Count > 0) EntryList.SelectedIndex = 0;
            else if (_current != null) ShowEntry(_current);
        }

        StatusText.Text = _all.Count == 0
            ? "Library is empty. Drag .txt files onto the window or click Import…"
            : $"{_all.Count} greentext{(_all.Count == 1 ? "" : "s")} in library";
        if (failed.Count > 0)
            StatusText.Text += $"  ·  {failed.Count} file{(failed.Count == 1 ? "" : "s")} couldn't be read (hover for names)";
        StatusText.ToolTip = failed.Count > 0 ? string.Join("\n", failed) : null;
    }

    static Entry? Find(IEnumerable<Entry> list, string path) =>
        list.FirstOrDefault(e => e.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));

    void RebuildFolders()
    {
        var folders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in _all)
        {
            var f = e.Folder;
            while (!string.IsNullOrEmpty(f))
            {
                folders.Add(f);
                f = Path.GetDirectoryName(f);
            }
        }

        var items = new List<string> { AllFolders };
        if (folders.Count > 0 && _all.Any(e => e.Folder.Length == 0)) items.Add(TopLevel);
        items.AddRange(folders.OrderBy(f => f, NaturalComparer.Instance));

        var previous = FolderBox.SelectedItem as string;
        _rebuildingFolders = true;
        FolderBox.ItemsSource = items;
        FolderBox.SelectedItem = previous != null && items.Contains(previous) ? previous : AllFolders;
        _rebuildingFolders = false;
        FolderBox.Visibility = folders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void StartWatcher()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!Directory.Exists(Root)) return;
        try
        {
            var w = new FileSystemWatcher(Root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            foreach (var pattern in LibraryScanner.WatchPatterns) w.Filters.Add(pattern);
            FileSystemEventHandler changed = (_, _) => Dispatcher.BeginInvoke(() => { _reloadTimer.Stop(); _reloadTimer.Start(); });
            w.Created += changed;
            w.Changed += changed;
            w.Deleted += changed;
            w.Renamed += (s, e) => changed(s, e);
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
        catch { /* network drive etc: F5 still works */ }
    }

    // ───────────────────────── Filtering ─────────────────────────

    static readonly Regex SearchToken = new("\"([^\"]+)\"|(\\S+)", RegexOptions.Compiled);

    List<string> SearchTerms() =>
        SearchToken.Matches(SearchBox.Text)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .Where(t => t.Length > 0)
            .ToList();

    List<string> HighlightTerms() =>
        SearchTerms().Where(t => !t.StartsWith("tag:", StringComparison.OrdinalIgnoreCase)).ToList();

    void ApplyFilter(string? keepPath)
    {
        IEnumerable<Entry> q = _all;

        q = FilterBox.SelectedIndex switch
        {
            1 => q.Where(e => e.IsFavorite),
            3 => q.Where(e => e.InProgress),
            4 => q.Where(e => e.Bookmarks.Count > 0),
            2 => q.Where(e => e.IsUnread),
            _ => q,
        };

        if (FolderBox.SelectedItem is string folder && folder != AllFolders)
        {
            q = folder == TopLevel
                ? q.Where(e => e.Folder.Length == 0)
                : q.Where(e => e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
                               e.Folder.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase));
        }

        foreach (var term in SearchTerms())
        {
            if (term.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
            {
                var tag = term[4..];
                q = q.Where(e => e.Tags.Any(t => t.Contains(tag, StringComparison.OrdinalIgnoreCase)));
            }
            else
            {
                q = q.Where(e => e.Matches(term));
            }
        }

        q = SortBox.SelectedIndex switch
        {
            1 => q.OrderByDescending(e => e.Date),
            2 => q.OrderBy(e => e.Date),
            3 => q.OrderByDescending(e => e.Content.Length),
            4 => q.OrderBy(e => e.Content.Length),
            5 => q.OrderByDescending(e => e.LastRead ?? DateTime.MinValue).ThenBy(e => e.Title, NaturalComparer.Instance),
            _ => q.OrderBy(e => e.Title, NaturalComparer.Instance),
        };

        _view = q.ToList();
        EntryList.ItemsSource = _view;

        var keep = keepPath == null ? null : Find(_view, keepPath);
        EntryList.SelectedItem = keep;
        if (keep != null) EntryList.ScrollIntoView(keep);

        UpdateCounts();
    }

    void UpdateCounts()
    {
        int unread = _all.Count(e => e.IsUnread), favs = _all.Count(e => e.IsFavorite);
        var shown = _view.Count == _all.Count ? $"{_all.Count} greentexts" : $"{_view.Count} of {_all.Count} shown";
        CountText.Text = $"{shown}  ·  {unread} unread  ·  {favs} ★";
    }

    // ───────────────────────── Reader ─────────────────────────

    void ShowEntry(Entry e)
    {
        bool switched = _current == null || !_current.FullPath.Equals(e.FullPath, StringComparison.OrdinalIgnoreCase);
        if (switched && _current != null) SaveReadingPosition(); // remember where they stopped in the old one
        _current = e;

        var highlights = HighlightTerms();
        var highlightKey = string.Join("\u0001", highlights);
        var marks = ResolveBookmarks(e);
        var key = $"{e.FullPath}\0{e.Content}\0{highlightKey}\0{e.DisplayAuthor}\0{e.Date.Ticks}\0{string.Join(",", marks.Order())}";
        if (key != _renderKey)
        {
            // Where to land after rendering: a new search hit, else the saved spot (new story), else stay put.
            int? stayAt = switched ? null : TopVisibleLine();
            bool newSearch = highlightKey != _renderedHighlights;
            _renderKey = key;
            _renderedHighlights = highlightKey;

            var header = new PostHeader(e.DisplayAuthor, GreentextRenderer.FormatDate(e.Date));
            var rendered = GreentextRenderer.Build(e.Content, _settings.FontSize, highlights, header, marks);
            _positionTimer.Stop();
            _restoringPosition = true;
            Reader.Document = rendered.Document;
            _lineSpans = rendered.Lines;

            var hit = switched || newSearch ? rendered.FirstHit : null;
            int? target = switched ? e.ReadLine : stayAt;
            RunAfterLayout(() =>
            {
                if (hit != null) hit.BringIntoView();
                else if (target is int line) ScrollToLine(line);
            });
            if (switched && hit == null && e.ReadLine is int resume)
                StatusText.Text = $"Picked up where you left off: line {resume + 1} of {e.TotalLines}";
        }

        EmptyState.Visibility = Visibility.Collapsed;
        ReaderPanel.Visibility = Visibility.Visible;
        UpdateHeader();

        if (switched)
        {
            e.LastRead = DateTime.Now;
            _meta.Update(e);
            _settings.LastOpened = e.FullPath;
            UpdateCounts();
        }
    }

    void UpdateHeader()
    {
        if (_current is not { } e) return;
        TitleText.Text = e.Title;
        TitleText.ToolTip = e.FullPath;
        FavButton.Content = e.IsFavorite ? "★ Favorited" : "☆ Favorite";
        if (!TagsBox.IsKeyboardFocusWithin) TagsBox.Text = e.TagsText;
        int pct = e.LineCount == 0 ? 0 : (int)Math.Round(100.0 * e.GreenCount / e.LineCount);
        var where = e.Kind switch
        {
            EntryKind.Xz => "  ·  xz",
            EntryKind.InArchive => $"  ·  in {Path.GetFileName(e.FilePath)}",
            _ => "",
        };
        int posts = GreentextRenderer.SplitIntoPosts(e.Content).Count;
        StatsText.Text = $"{posts} post{(posts == 1 ? "" : "s")}  ·  {e.LineCount} lines  ·  {pct}% green  ·  {FormatSize(e.Size)}{where}";
        StatsText.ToolTip = $"Split at 4chan's {GreentextRenderer.PostCharacterLimit:N0}-character post limit";
        BookmarksButton.Content = e.Bookmarks.Count == 0 ? "⚑ Bookmarks" : $"⚑ Bookmarks ({e.Bookmarks.Count})";
    }

    void ClearReader()
    {
        _current = null;
        _renderKey = "";
        _renderedHighlights = "";
        _positionTimer.Stop();
        Reader.Document = null;
        _lineSpans = new Dictionary<int, Span>();
        ReaderPanel.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Visible;
    }

    static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / 1048576.0:0.#} MB";

    void Zoom(double delta)
    {
        var line = TopVisibleLine();
        _settings.FontSize = delta == 0 ? 15 : Math.Clamp(_settings.FontSize + delta, 10, 40);
        if (Reader.Document != null)
        {
            _restoringPosition = true;
            Reader.Document.FontSize = _settings.FontSize;
            RunAfterLayout(() => { if (line is int l) ScrollToLine(l); });
        }
        StatusText.Text = $"Text size {_settings.FontSize}";
    }

    // ───────────────────────── Reading position & bookmarks ─────────────────────────

    IReadOnlyDictionary<int, Span> _lineSpans = new Dictionary<int, Span>();
    string _renderedHighlights = "";
    bool _restoringPosition;
    ScrollViewer? _readerScroll;

    ScrollViewer? ReaderScroll => _readerScroll ??= FindDescendant<ScrollViewer>(Reader);

    static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (FindDescendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>Runs an action once the reader has laid out, ignoring the scrolling it causes.</summary>
    void RunAfterLayout(Action action)
    {
        _restoringPosition = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            try { action(); }
            finally { Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _restoringPosition = false); }
        });
    }

    /// <summary>The first line (original line number) visible at the top of the reader.</summary>
    int? TopVisibleLine()
    {
        if (ReaderScroll == null || _lineSpans.Count == 0) return null;
        int? last = null;
        foreach (var (line, span) in _lineSpans)
        {
            var rect = span.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty) continue;
            // At least half the line showing counts. This matches ScrollToLine, so save → restore → save is stable.
            if (rect.Top >= -rect.Height / 2) return line;
            last = line;
        }
        return last;
    }

    /// <summary>Scrolls so the given line (or the next one that exists) sits at the top of the reader.</summary>
    void ScrollToLine(int line)
    {
        if (ReaderScroll is not { } sv) return;
        var span = _lineSpans.Where(kv => kv.Key >= line).Select(kv => kv.Value).FirstOrDefault()
                   ?? _lineSpans.Values.LastOrDefault();
        if (span == null) return;
        var rect = span.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        if (rect.IsEmpty) { span.BringIntoView(); return; }
        sv.ScrollToVerticalOffset(Math.Max(0, sv.VerticalOffset + rect.Top - 6));
    }

    /// <summary>Remembers the line at the top of the reader. Reaching the end (or the top) clears it.</summary>
    void SaveReadingPosition()
    {
        if (_current is not { } e || _restoringPosition || Reader.Document == null || ReaderScroll is not { } sv) return;
        int? line = null;
        bool atEnd = sv.ScrollableHeight <= 1 || sv.VerticalOffset >= sv.ScrollableHeight - 2;
        if (!atEnd && sv.VerticalOffset > 2) line = TopVisibleLine();
        if (line == 0) line = null;
        if (line == e.ReadLine) return;
        e.ReadLine = line;
        _meta.Update(e);
    }

    /// <summary>
    /// Current line numbers of the story's bookmarks. If the text was edited and a bookmarked line moved,
    /// the bookmark follows the line with the same text.
    /// </summary>
    HashSet<int> ResolveBookmarks(Entry e)
    {
        var set = new HashSet<int>();
        if (e.Bookmarks.Count == 0) return set;
        var lines = e.Content.Split('\n');
        bool changed = false;
        foreach (var b in e.Bookmarks)
        {
            var text = b.Text.Trim();
            if (b.Line < lines.Length && lines[b.Line].Trim() == text) { set.Add(b.Line); continue; }
            int best = -1;
            if (text.Length > 0)
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Trim() == text && (best < 0 || Math.Abs(i - b.Line) < Math.Abs(best - b.Line))) best = i;
            b.Line = best >= 0 ? best : Math.Clamp(b.Line, 0, lines.Length - 1);
            b.Text = lines[b.Line];
            set.Add(b.Line);
            changed = true;
        }
        if (changed)
        {
            e.Bookmarks = e.Bookmarks.GroupBy(b => b.Line).Select(g => g.First()).OrderBy(b => b.Line).ToList();
            _meta.Update(e);
        }
        return set;
    }

    void ToggleBookmark(int line)
    {
        if (_current is not { } e) return;
        var lines = e.Content.Split('\n');
        if (line < 0 || line >= lines.Length) return;
        var existing = e.Bookmarks.FirstOrDefault(b => b.Line == line);
        var list = e.Bookmarks.ToList();
        if (existing != null) list.Remove(existing);
        else list.Add(new Bookmark { Line = line, Text = lines[line] });
        e.Bookmarks = list.OrderBy(b => b.Line).ToList();
        _meta.Update(e);
        ShowEntry(e); // re-render with the flag, staying at the same spot
        StatusText.Text = existing != null ? $"Removed the bookmark on line {line + 1}" : $"Bookmarked line {line + 1}";
        if (FilterBox.SelectedIndex == 4) ApplyFilter(e.FullPath);
    }

    /// <summary>Ctrl+B: bookmark (or un-bookmark) the first non-blank line at the top of the reader.</summary>
    void BookmarkTopLine()
    {
        if (_current is not { } e || TopVisibleLine() is not int top) return;
        var lines = e.Content.Split('\n');
        int line = top;
        while (line < lines.Length - 1 && lines[line].Trim().Length == 0) line++;
        ToggleBookmark(line);
    }

    static string Preview(string text, int max = 48)
    {
        var t = text.Trim();
        return t.Length > max ? t[..max] + "…" : t;
    }

    void Reader_ContextMenuOpening(object sender, ContextMenuEventArgs args)
    {
        var menu = Reader.ContextMenu!;
        menu.Items.Clear();
        var line = GreentextRenderer.LineOf(args.OriginalSource) ?? GreentextRenderer.LineOf(Mouse.DirectlyOver);
        if (_current is { } e && line is int l)
        {
            bool marked = e.Bookmarks.Any(b => b.Line == l);
            var mi = new MenuItem { Header = marked ? $"Remove bookmark from line {l + 1}" : $"Bookmark line {l + 1}" };
            mi.Click += (_, _) => ToggleBookmark(l);
            menu.Items.Add(mi);
        }
        else
        {
            menu.Items.Add(new MenuItem { Header = "Right-click a line to bookmark it", IsEnabled = false });
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Copy", Command = ApplicationCommands.Copy, CommandTarget = Reader });
        menu.Items.Add(new MenuItem { Header = "Select all", Command = ApplicationCommands.SelectAll, CommandTarget = Reader });
    }

    void Bookmarks_Click(object sender, RoutedEventArgs args)
    {
        if (_current is not { } e) return;
        var button = (Button)sender;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

        var add = new MenuItem { Header = "Bookmark the line at the top of the view", InputGestureText = "Ctrl+B" };
        add.Click += (_, _) => BookmarkTopLine();
        menu.Items.Add(add);
        menu.Items.Add(new Separator());

        var lines = e.Content.Split('\n');
        if (e.Bookmarks.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No bookmarks yet. Right-click a line to add one.", IsEnabled = false });
        foreach (var b in e.Bookmarks)
        {
            var target = b.Line;
            var mi = new MenuItem { Header = $"Line {target + 1}:  {Preview(target < lines.Length ? lines[target] : b.Text)}" };
            mi.Click += (_, _) => ScrollToLine(target);
            menu.Items.Add(mi);
        }

        menu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "Remove all bookmarks", IsEnabled = e.Bookmarks.Count > 0 };
        clear.Click += (_, _) =>
        {
            e.Bookmarks = new();
            _meta.Update(e);
            ShowEntry(e);
            StatusText.Text = "Bookmarks removed";
            if (FilterBox.SelectedIndex == 4) ApplyFilter(e.FullPath);
        };
        menu.Items.Add(clear);
        menu.IsOpen = true;
    }

    // ───────────────────────── Actions ─────────────────────────

    void ToggleFavorite()
    {
        if (_current is not { } e) return;
        e.IsFavorite = !e.IsFavorite;
        _meta.Update(e);
        UpdateHeader();
        UpdateCounts();
        if (FilterBox.SelectedIndex == 1) ApplyFilter(e.FullPath);
    }

    void CommitTags()
    {
        if (_current is not { } e) return;
        var tags = TagsBox.Text.Split(',', ';')
            .Select(t => t.Trim().TrimStart('#').Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tags.SequenceEqual(e.Tags)) return;
        e.Tags = tags;
        _meta.Update(e);
        TagsBox.Text = e.TagsText;
        StatusText.Text = tags.Count == 0 ? "Tags cleared" : "Tags saved";
    }

    void CopyCurrent()
    {
        if (_current is not { } e) return;
        try
        {
            Clipboard.SetText(e.Content.Replace("\n", "\r\n"));
            StatusText.Text = "Copied to clipboard";
        }
        catch (Exception ex) { StatusText.Text = "Couldn't copy: " + ex.Message; }
    }

    void OpenExternal()
    {
        if (_current is not { } e) return;
        try
        {
            var path = e.FilePath;
            if (e.Kind != EntryKind.Text)
            {
                // Compressed: hand the editor an uncompressed copy in the temp folder.
                var dir = Path.Combine(Path.GetTempPath(), "GreentextLibrary");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, FileNames.FileNameFor(e.Title) + ".txt");
                File.WriteAllText(path, e.Content.Replace("\n", "\r\n"), new UTF8Encoding(false));
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError("Couldn't open the file", ex); }
    }

    void ShowInExplorer()
    {
        if (_current is not { } e) return;
        try { Process.Start("explorer.exe", $"/select,\"{e.FilePath}\""); }
        catch (Exception ex) { ShowError("Couldn't open Explorer", ex); }
    }

    void RandomPick()
    {
        var pool = _view.Count > 0 ? _view : _all;
        if (pool.Count == 0) return;
        Entry pick;
        do pick = pool[_rng.Next(pool.Count)];
        while (pool.Count > 1 && pick == _current);

        if (_view.Contains(pick))
        {
            EntryList.SelectedItem = pick;
            EntryList.ScrollIntoView(pick);
        }
        else ShowEntry(pick);
    }

    /// <summary>
    /// Gives an entry a new title. The file is renamed to a safe version of it (blocked characters become _);
    /// if that differs from the title, the real title is kept in the library metadata.
    /// Stories inside archives only get the metadata title. Returns the entry's new path.
    /// </summary>
    string ApplyTitle(Entry e, string title)
    {
        var path = e.FullPath;
        var fileTitle = e.FileTitle;
        if (e.CanRename)
        {
            var name = FileNames.FileNameFor(title);
            if (name != e.FileTitle)
            {
                var dest = Path.Combine(Path.GetDirectoryName(e.FilePath)!, name + e.FileSuffix);
                if (!FileNames.SamePath(dest, e.FilePath)) dest = FileNames.Unique(dest);
                File.Move(e.FilePath, dest);
                _meta.Rename(e.RelativePath, Path.GetRelativePath(Root, dest));
                path = dest;
                fileTitle = Path.GetFileName(dest)[..^e.FileSuffix.Length];
            }
        }
        _meta.SetTitle(Path.GetRelativePath(Root, path), title == fileTitle ? null : title);
        return path;
    }

    async void RenameCurrent()
    {
        if (_current is not { } e) return;
        var prompt = e.Kind == EntryKind.InArchive
            ? $"New title (the file inside {Path.GetFileName(e.FilePath)} keeps its name):"
            : "New title:";
        var input = InputDialog.Ask(this, "Rename greentext", prompt, e.Title);
        if (input == null) return;
        var title = FileNames.CleanTitle(input);
        if (title.Length == 0 || title == e.Title) return;
        try
        {
            var path = ApplyTitle(e, title);
            _renderKey = "";
            await ReloadAsync(path);
        }
        catch (Exception ex) { ShowError("Couldn't rename", ex); }
    }

    async void DeleteCurrent()
    {
        if (_current is not { } e) return;
        if (e.Kind == EntryKind.InArchive)
        {
            MessageBox.Show(this, $"\"{e.Title}\" is inside {Path.GetFileName(e.FilePath)}. To remove it, delete or repack that archive.",
                "Delete greentext", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, $"Move \"{e.Title}\" to the Recycle Bin?", "Delete greentext",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        int idx = _view.FindIndex(x => x.FullPath.Equals(e.FullPath, StringComparison.OrdinalIgnoreCase));
        string? next = null;
        if (idx >= 0 && _view.Count > 1) next = _view[idx + 1 < _view.Count ? idx + 1 : idx - 1].FullPath;

        if (!RecycleBin.Send(e.FilePath))
        {
            MessageBox.Show(this, "Windows couldn't move the file to the Recycle Bin.", "Delete greentext",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _meta.Remove(e.RelativePath);
        ClearReader();
        await ReloadAsync(next);
        StatusText.Text = $"Moved \"{e.Title}\" to the Recycle Bin";
    }

    async void EditCurrent()
    {
        if (_current is not { } e) return;
        string? readOnlyReason = e.Kind switch
        {
            EntryKind.Xz => "This story is xz-compressed, so its text is read-only here. Title, author and date can still change.",
            EntryKind.InArchive => $"This story is inside {Path.GetFileName(e.FilePath)}, so its text is read-only here. Title, author and date can still change.",
            _ => null,
        };
        var dlg = new EditorWindow("Edit greentext", e.Title, e.Content, e.Author, e.Date, readOnlyReason) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var path = e.FullPath;
            // Only touch the file when the text changed, so its modified time stays put.
            if (e.CanEditText && dlg.ResultText.Replace("\r\n", "\n").TrimEnd() != e.Content)
                File.WriteAllText(e.FilePath, dlg.ResultText, new UTF8Encoding(false));
            if (dlg.ResultTitle != e.Title) path = ApplyTitle(e, dlg.ResultTitle);
            _meta.SetPostInfo(Path.GetRelativePath(Root, path), dlg.ResultAuthor, dlg.ResultDate);
            _renderKey = "";
            await ReloadAsync(path);
            StatusText.Text = "Saved";
        }
        catch (Exception ex) { ShowError("Couldn't save", ex); }
    }

    async void CreateNew(string? initialText = null)
    {
        string text = initialText ?? "";
        if (initialText == null)
        {
            try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); } catch { /* clipboard busy */ }
        }

        var dlg = new EditorWindow("New greentext", FileNames.SuggestTitle(text), text, null, DateTime.Now) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        try
        {
            EnsureLibrary();
            var path = FileNames.Unique(Path.Combine(Root, FileNames.FileNameFor(dlg.ResultTitle) + ".txt"));
            File.WriteAllText(path, dlg.ResultText, new UTF8Encoding(false));
            var rel = Path.GetRelativePath(Root, path);
            var fileTitle = Path.GetFileNameWithoutExtension(path);
            _meta.SetTitle(rel, dlg.ResultTitle == fileTitle ? null : dlg.ResultTitle);
            _meta.SetPostInfo(rel, dlg.ResultAuthor, dlg.ResultDate);
            await ReloadAsync(path);
            StatusText.Text = $"Saved \"{dlg.ResultTitle}\"";
        }
        catch (Exception ex) { ShowError("Couldn't save", ex); }
    }

    async Task ImportAsync(IEnumerable<string> paths)
    {
        EnsureLibrary();
        StatusText.Text = "Importing…";
        var root = Root;
        var list = paths.ToList();
        var (imported, skipped, last) = await Task.Run(() => CopyIntoLibrary(list, root));
        await ReloadAsync(last);
        StatusText.Text = imported == 0
            ? $"Nothing new imported{(skipped > 0 ? $" ({skipped} skipped: duplicates, not .txt/.xz, or already in the library)" : "")}"
            : $"Imported {imported} greentext{(imported == 1 ? "" : "s")}{(skipped > 0 ? $", skipped {skipped}" : "")}";
    }

    static (int imported, int skipped, string? last) CopyIntoLibrary(List<string> paths, string root)
    {
        int imported = 0, skipped = 0;
        string? last = null;

        void CopyOne(string src, string dest)
        {
            try
            {
                if (FileNames.IsInside(src, root)) { skipped++; return; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (File.Exists(dest) && File.ReadAllBytes(dest).AsSpan().SequenceEqual(File.ReadAllBytes(src)))
                {
                    skipped++; // exact duplicate already imported
                    return;
                }
                dest = FileNames.Unique(dest);
                File.Copy(src, dest);
                last = dest;
                imported++;
            }
            catch { skipped++; }
        }

        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                var dirName = new DirectoryInfo(p).Name;
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                foreach (var f in Directory.EnumerateFiles(p, "*", options).Where(LibraryScanner.IsLibraryFile))
                    CopyOne(f, Path.Combine(root, dirName, Path.GetRelativePath(p, f)));
            }
            else if (File.Exists(p) && LibraryScanner.IsLibraryFile(p))
            {
                CopyOne(p, Path.Combine(root, Path.GetFileName(p)));
            }
            else skipped++;
        }
        return (imported, skipped, last);
    }

    void FillEntryMenu(ItemsControl menu)
    {
        menu.Items.Clear();
        void Add(string header, string? gesture, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        var kind = _current?.Kind ?? EntryKind.Text;
        Add(_current?.IsFavorite == true ? "Remove from favorites" : "Add to favorites", "Ctrl+D", ToggleFavorite);
        Add(kind == EntryKind.Text ? "Edit text, author, date…" : "Edit title, author, date…", "Ctrl+E", EditCurrent);
        Add("Rename…", "F2", RenameCurrent);
        Add("Copy text", null, CopyCurrent);
        menu.Items.Add(new Separator());
        Add(kind == EntryKind.Text ? "Open in default text editor" : "Open a copy in default text editor", null, OpenExternal);
        Add(kind == EntryKind.InArchive ? "Show archive in Explorer" : "Show in Explorer", null, ShowInExplorer);
        menu.Items.Add(new Separator());
        Add("Move to Recycle Bin", "Del", DeleteCurrent, kind != EntryKind.InArchive);
    }

    void ShowError(string what, Exception ex) =>
        MessageBox.Show(this, $"{what}.\n\n{ex.Message}", "Greentext Library", MessageBoxButton.OK, MessageBoxImage.Warning);

    // ───────────────────────── Event handlers ─────────────────────────

    void EntryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntryList.SelectedItem is Entry entry) ShowEntry(entry);
    }

    void EntryList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_current == null || EntryList.SelectedItem == null) { e.Handled = true; return; }
        FillEntryMenu(EntryList.ContextMenu);
    }

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = SearchBox.Text.Length == 0;
        SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (_initializing) return;
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _rebuildingFolders) return;
        _settings.SortIndex = SortBox.SelectedIndex;
        _settings.FilterIndex = FilterBox.SelectedIndex;
        ApplyFilter(_current?.FullPath);
    }

    void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || ThemeBox.SelectedItem is not string name) return;
        Themes.Apply(name);
        _settings.Theme = name;
    }

    void TagsBox_TextChanged(object sender, TextChangedEventArgs e) =>
        TagsPlaceholder.Visibility = TagsBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    void TagsBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTags();
            Reader.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            TagsBox.Text = _current?.TagsText ?? "";
            Reader.Focus();
            e.Handled = true;
        }
    }

    void TagsBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitTags();

    void Reader_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        Zoom(e.Delta > 0 ? 1 : -1);
        e.Handled = true;
    }

    void Fav_Click(object sender, RoutedEventArgs e) => ToggleFavorite();
    void Edit_Click(object sender, RoutedEventArgs e) => EditCurrent();
    void Rename_Click(object sender, RoutedEventArgs e) => RenameCurrent();
    void Copy_Click(object sender, RoutedEventArgs e) => CopyCurrent();
    void Random_Click(object sender, RoutedEventArgs e) => RandomPick();
    void PasteNew_Click(object sender, RoutedEventArgs e) => CreateNew();
    void ZoomIn_Click(object sender, RoutedEventArgs e) => Zoom(1);
    void ZoomOut_Click(object sender, RoutedEventArgs e) => Zoom(-1);

    void More_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        FillEntryMenu(menu);
        menu.IsOpen = true;
    }

    async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import greentexts",
            Filter = "Greentexts (*.txt, *.xz, *.tar.xz)|*.txt;*.xz;*.txz|All files (*.*)|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) == true) await ImportAsync(dlg.FileNames);
    }

    async void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Choose your greentext library folder",
            InitialDirectory = Directory.Exists(Root) ? Root : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;

        SaveReadingPosition(); // into the old library's metadata, before switching
        _settings.LibraryPath = dlg.FolderName;
        _settings.LastOpened = null;
        _settings.Save();
        _meta = MetadataStore.Load(Root);
        ClearReader();
        _rebuildingFolders = true;
        FolderBox.SelectedIndex = 0;
        _rebuildingFolders = false;
        StartWatcher();
        await ReloadAsync(selectFirstIfNone: true);
    }

    void LibraryPath_Click(object sender, MouseButtonEventArgs e)
    {
        try { if (Directory.Exists(Root)) Process.Start("explorer.exe", $"\"{Root}\""); }
        catch { /* ignore */ }
    }

    // Files/folders dropped anywhere on the window → import.
    void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        await ImportAsync(files);
    }

    // Plain text dragged from a browser (and not dropped into a text box) → new greentext.
    void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || !e.Data.GetDataPresent(DataFormats.UnicodeText)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Handled || e.Data.GetData(DataFormats.UnicodeText) is not string text || text.Trim().Length == 0) return;
        e.Handled = true;
        Dispatcher.BeginInvoke(() => CreateNew(text));
    }

    async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool handled = true;

        if (ctrl && key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); }
        else if (ctrl && key == Key.R) RandomPick();
        else if (ctrl && key == Key.N) CreateNew();
        else if (ctrl && key == Key.O) Import_Click(this, e);
        else if (ctrl && key == Key.D) ToggleFavorite();
        else if (ctrl && key == Key.E) EditCurrent();
        else if (ctrl && key == Key.B) BookmarkTopLine();
        else if (ctrl && key is Key.OemPlus or Key.Add) Zoom(1);
        else if (ctrl && key is Key.OemMinus or Key.Subtract) Zoom(-1);
        else if (ctrl && key is Key.D0 or Key.NumPad0) Zoom(0);
        else if (key == Key.F5) await ReloadAsync();
        else if (key == Key.F2 && !TagsBox.IsKeyboardFocusWithin) RenameCurrent();
        else if (key == Key.Delete && EntryList.IsKeyboardFocusWithin) DeleteCurrent();
        else if (key == Key.Escape && SearchBox.IsKeyboardFocusWithin && SearchBox.Text.Length > 0) SearchBox.Clear();
        else handled = false;

        if (handled) e.Handled = true;
    }

    // ───────────────────────── Window state ─────────────────────────

    void RestoreWindowBounds()
    {
        Width = Math.Max(MinWidth, _settings.Width);
        Height = Math.Max(MinHeight, _settings.Height);
        if (_settings.Left is double left && _settings.Top is double top &&
            left >= SystemParameters.VirtualScreenLeft - 50 &&
            top >= SystemParameters.VirtualScreenTop - 10 &&
            left + 200 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
            top + 100 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (_settings.Maximized) WindowState = WindowState.Maximized;
        ListColumn.Width = new GridLength(Math.Clamp(_settings.ListWidth, 230, 900));
    }

    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        CommitTags();
        _positionTimer.Stop();
        SaveReadingPosition();
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _settings.Left = bounds.Left;
        _settings.Top = bounds.Top;
        _settings.Width = bounds.Width;
        _settings.Height = bounds.Height;
        _settings.Maximized = WindowState == WindowState.Maximized;
        _settings.ListWidth = ListColumn.ActualWidth;
        _settings.Save();
        _watcher?.Dispose();
    }
}
