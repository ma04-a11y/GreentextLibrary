using System.Collections.Concurrent;
using System.ComponentModel;
using System.Formats.Tar;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using SharpCompress.Compressors.Xz;

namespace GreentextLibrary;

public enum EntryKind
{
    /// <summary>A plain .txt file.</summary>
    Text,
    /// <summary>A single xz-compressed text file, e.g. story.txt.xz.</summary>
    Xz,
    /// <summary>A .txt inside a .tar.xz archive.</summary>
    InArchive,
}

/// <summary>A bookmarked line. The text is kept so the bookmark can follow its line if the story is edited.</summary>
public sealed class Bookmark
{
    public int Line { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>One greentext in the library.</summary>
public sealed class Entry : INotifyPropertyChanged
{
    /// <summary>Identity of the entry. For archive members this is a virtual path: archive.tar.xz\inner\story.txt.</summary>
    public required string FullPath { get; init; }
    /// <summary>The actual file on disk (.txt, .xz, or the archive).</summary>
    public required string FilePath { get; init; }
    public EntryKind Kind { get; init; }
    /// <summary>What follows the title in the file name: ".txt", ".txt.xz", ".xz".</summary>
    public string FileSuffix { get; init; } = ".txt";
    public bool CanEditText => Kind == EntryKind.Text;
    public bool CanRename => Kind != EntryKind.InArchive;
    public required string RelativePath { get; init; }
    /// <summary>The title as it appears in the file name.</summary>
    public required string FileTitle { get; init; }

    string? _customTitle;
    /// <summary>
    /// A title saved in the library metadata, used when it differs from the file name
    /// (e.g. it contains characters Windows doesn't allow in file names, like &gt; or ?).
    /// </summary>
    public string? CustomTitle
    {
        get => _customTitle;
        set { _customTitle = value; Changed(nameof(CustomTitle)); Changed(nameof(Title)); }
    }
    public string Title => _customTitle ?? FileTitle;
    public required string Folder { get; init; }
    public required string Content { get; init; }
    public DateTime Modified { get; init; }
    public long Size { get; init; }
    public int LineCount { get; init; }
    public int GreenCount { get; init; }
    public string Preview { get; init; } = "";
    public bool PreviewIsGreen { get; init; }

    bool _favorite;
    public bool IsFavorite
    {
        get => _favorite;
        set { _favorite = value; Changed(nameof(IsFavorite)); Changed(nameof(FavoriteVisibility)); }
    }
    public Visibility FavoriteVisibility => _favorite ? Visibility.Visible : Visibility.Collapsed;

    List<string> _tags = new();
    public List<string> Tags
    {
        get => _tags;
        set { _tags = value; Changed(nameof(Tags)); Changed(nameof(TagsText)); Changed(nameof(Subtitle)); }
    }
    public string TagsText => string.Join(", ", _tags);

    string? _author;
    /// <summary>Custom poster name; null means "Anonymous".</summary>
    public string? Author
    {
        get => _author;
        set { _author = value; Changed(nameof(Author)); Changed(nameof(DisplayAuthor)); Changed(nameof(Subtitle)); }
    }
    public string DisplayAuthor => string.IsNullOrWhiteSpace(_author) ? "Anonymous" : _author;

    DateTime? _postDate;
    /// <summary>Custom post date; null means use the file's modified time.</summary>
    public DateTime? PostDate
    {
        get => _postDate;
        set { _postDate = value; Changed(nameof(PostDate)); Changed(nameof(Date)); Changed(nameof(Subtitle)); }
    }
    public DateTime Date => _postDate ?? Modified;

    /// <summary>Number of lines in the text, blank ones included.</summary>
    public int TotalLines { get; init; }

    int? _readLine;
    /// <summary>Line at the top of the reader when they stopped mid-story; null when not started or finished.</summary>
    public int? ReadLine
    {
        get => _readLine;
        set { _readLine = value; Changed(nameof(ReadLine)); Changed(nameof(InProgress)); Changed(nameof(Subtitle)); }
    }
    public bool InProgress => _readLine != null;

    List<Bookmark> _bookmarks = new();
    public List<Bookmark> Bookmarks
    {
        get => _bookmarks;
        set { _bookmarks = value; Changed(nameof(Bookmarks)); Changed(nameof(Subtitle)); }
    }

    DateTime? _lastRead;
    public DateTime? LastRead
    {
        get => _lastRead;
        set
        {
            _lastRead = value;
            Changed(nameof(LastRead)); Changed(nameof(IsUnread)); Changed(nameof(UnreadVisibility)); Changed(nameof(TitleWeight));
        }
    }
    public bool IsUnread => _lastRead == null;
    public Visibility UnreadVisibility => IsUnread ? Visibility.Visible : Visibility.Collapsed;
    public FontWeight TitleWeight => IsUnread ? FontWeights.Bold : FontWeights.SemiBold;

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (Folder.Length > 0) parts.Add(Folder);
            if (!string.IsNullOrWhiteSpace(_author)) parts.Add("by " + _author);
            parts.Add($"{LineCount} lines");
            if (Kind == EntryKind.Xz) parts.Add(".xz");
            if (_readLine is int line && TotalLines > 0)
                parts.Add($"read {Math.Clamp(100 * line / TotalLines, 1, 99)}%");
            if (_bookmarks.Count > 0) parts.Add($"⚑{_bookmarks.Count}");
            parts.Add(Date.ToString("yyyy-MM-dd"));
            if (_tags.Count > 0) parts.Add(string.Join(" ", _tags.Select(t => "#" + t)));
            return string.Join("  ·  ", parts);
        }
    }

    public bool Matches(string term) =>
        Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        Content.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        (_author?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
        _tags.Any(t => t.Contains(term, StringComparison.OrdinalIgnoreCase));

    public static Entry Create(string root, string fullPath, string filePath, EntryKind kind, string title, string suffix,
                               string text, DateTime modified, long size)
    {
        var lines = text.Split('\n');
        var nonEmpty = lines.Where(l => l.Trim().Length > 0).ToList();
        var first = nonEmpty.FirstOrDefault()?.Trim() ?? "";
        var rel = Path.GetRelativePath(root, fullPath);
        return new Entry
        {
            FullPath = fullPath,
            FilePath = filePath,
            Kind = kind,
            FileSuffix = suffix,
            RelativePath = rel,
            FileTitle = title,
            Folder = Path.GetDirectoryName(rel) ?? "",
            Content = text,
            TotalLines = lines.Length,
            Modified = modified,
            Size = size,
            LineCount = nonEmpty.Count,
            GreenCount = nonEmpty.Count(GreentextRenderer.IsGreen),
            Preview = first.Length > 140 ? first[..140] + "…" : first,
            PreviewIsGreen = GreentextRenderer.IsGreen(first),
        };
    }

    /// <summary>Used by screen readers and UI automation to name list items.</summary>
    public override string ToString() => Title;

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class LibraryScanner
{
    sealed record Item(string? InnerPath, byte[] Bytes, DateTime Modified);

    // Decompressing is slow-ish, so remember results until the .xz file changes.
    static readonly ConcurrentDictionary<string, (long Length, DateTime Written, List<Item> Items)> XzCache =
        new(StringComparer.OrdinalIgnoreCase);

    const long MaxDecompressedBytes = 512L * 1024 * 1024;

    public static bool IsXzFile(string path) =>
        path.EndsWith(".xz", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".txz", StringComparison.OrdinalIgnoreCase);

    public static bool IsLibraryFile(string path) =>
        path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || IsXzFile(path);

    public static readonly string[] WatchPatterns = { "*.txt", "*.xz", "*.txz" };

    /// <summary>Finds every greentext under root. Returns the files it couldn't read, too.</summary>
    public static (List<Entry> Entries, List<string> Failed) Scan(string root)
    {
        var list = new List<Entry>();
        var failed = new List<string>();
        if (!Directory.Exists(root)) return (list, failed);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var path in Directory.EnumerateFiles(root, "*", options))
        {
            try
            {
                if (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                {
                    var info = new FileInfo(path);
                    list.Add(Entry.Create(root, info.FullName, info.FullName, EntryKind.Text,
                        Path.GetFileNameWithoutExtension(path), ".txt",
                        TextLoader.Decode(File.ReadAllBytes(path)), info.LastWriteTime, info.Length));
                }
                else if (IsXzFile(path))
                {
                    AddXz(root, new FileInfo(path), list);
                }
            }
            catch
            {
                failed.Add(Path.GetRelativePath(root, path));
            }
        }
        return (list, failed);
    }

    static void AddXz(string root, FileInfo info, List<Entry> list)
    {
        var items = ReadXz(info);

        if (items.Count == 1 && items[0].InnerPath == null)
        {
            // One compressed text file: story.txt.xz or story.xz
            var name = info.Name;
            var suffix = name.EndsWith(".txt.xz", StringComparison.OrdinalIgnoreCase) ? ".txt.xz" : Path.GetExtension(name);
            list.Add(Entry.Create(root, info.FullName, info.FullName, EntryKind.Xz, name[..^suffix.Length], suffix,
                TextLoader.Decode(items[0].Bytes), info.LastWriteTime, items[0].Bytes.Length));
            return;
        }

        // A .tar.xz archive: every .txt inside becomes its own entry, shown under a folder named after the archive.
        foreach (var item in items)
        {
            if (item.InnerPath == null) continue;
            list.Add(Entry.Create(root, Path.Combine(info.FullName, item.InnerPath), info.FullName, EntryKind.InArchive,
                Path.GetFileNameWithoutExtension(item.InnerPath), ".txt",
                TextLoader.Decode(item.Bytes), item.Modified, item.Bytes.Length));
        }
    }

    static List<Item> ReadXz(FileInfo info)
    {
        if (XzCache.TryGetValue(info.FullName, out var cached) &&
            cached.Length == info.Length && cached.Written == info.LastWriteTimeUtc)
            return cached.Items;

        byte[] data;
        using (var file = File.OpenRead(info.FullName))
        using (var xz = new XZStream(file))
            data = ReadCapped(xz);

        var items = new List<Item>();
        bool tarName = info.Name.EndsWith(".tar.xz", StringComparison.OrdinalIgnoreCase) ||
                       info.Name.EndsWith(".txz", StringComparison.OrdinalIgnoreCase);
        if (tarName || LooksLikeTar(data))
        {
            using var reader = new TarReader(new MemoryStream(data));
            while (reader.GetNextEntry() is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream == null)
                    continue;
                var name = entry.Name.Replace('/', '\\');
                while (name.StartsWith(".\\")) name = name[2..];
                name = name.TrimStart('\\');
                if (!name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || name.Contains(':') ||
                    name.Split('\\').Contains(".."))
                    continue;
                using var ms = new MemoryStream();
                entry.DataStream.CopyTo(ms);
                var bytes = ms.ToArray();
                if (LooksLikeText(bytes)) items.Add(new Item(name, bytes, entry.ModificationTime.LocalDateTime));
            }
        }
        else if (LooksLikeText(data))
        {
            items.Add(new Item(null, data, info.LastWriteTime));
        }

        XzCache[info.FullName] = (info.Length, info.LastWriteTimeUtc, items);
        return items;
    }

    static byte[] ReadCapped(Stream s)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > MaxDecompressedBytes) throw new InvalidDataException("Decompressed data is too large.");
        }
        return ms.ToArray();
    }

    static bool LooksLikeTar(byte[] d) =>
        d.Length >= 512 && d[257] == 'u' && d[258] == 's' && d[259] == 't' && d[260] == 'a' && d[261] == 'r';

    /// <summary>Rejects binary files that happen to be compressed with xz.</summary>
    static bool LooksLikeText(byte[] d)
    {
        if (d.Length >= 2 && ((d[0] == 0xFF && d[1] == 0xFE) || (d[0] == 0xFE && d[1] == 0xFF))) return true;
        return Array.IndexOf(d, (byte)0, 0, Math.Min(d.Length, 8192)) < 0;
    }
}

/// <summary>Reads a .txt file whatever its encoding, and cleans up text saved from HTML.</summary>
public static class TextLoader
{
    static readonly Regex BreakTag = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex AnyTag = new(@"<[^>\n]+>", RegexOptions.Compiled);

    public static string Read(string path) => Decode(File.ReadAllBytes(path));

    public static string Decode(byte[] bytes)
    {
        string text;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        else
        {
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { text = Encoding.GetEncoding(1252).GetString(bytes); }
        }

        // Text copied out of page source has &gt; instead of > (and maybe <br> tags).
        if (text.Contains("&gt;") || text.Contains("&#62;"))
        {
            text = BreakTag.Replace(text, "\n");
            text = AnyTag.Replace(text, "");
            text = WebUtility.HtmlDecode(text);
        }

        return text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
    }
}

/// <summary>Favorites, tags and read-state, saved next to the files as .greentextlib.json.</summary>
public sealed class MetadataStore
{
    public const string FileName = ".greentextlib.json";

    public sealed class FileMeta
    {
        public bool Favorite { get; set; }
        public List<string> Tags { get; set; } = new();
        public DateTime? LastRead { get; set; }
        public string? Title { get; set; }
        public string? Author { get; set; }
        public DateTime? Date { get; set; }
        public int? ReadLine { get; set; }
        public List<Bookmark>? Bookmarks { get; set; }
    }

    sealed class FileModel
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, FileMeta> Files { get; set; } = new();
    }

    readonly string _path;
    readonly Dictionary<string, FileMeta> _items;

    MetadataStore(string root, Dictionary<string, FileMeta> items)
    {
        _path = Path.Combine(root, FileName);
        _items = new Dictionary<string, FileMeta>(items, StringComparer.OrdinalIgnoreCase);
    }

    public static MetadataStore Load(string root)
    {
        try
        {
            var path = Path.Combine(root, FileName);
            if (File.Exists(path))
            {
                var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path));
                if (model?.Files != null) return new MetadataStore(root, model.Files);
            }
        }
        catch { /* corrupt metadata: start empty */ }
        return new MetadataStore(root, new());
    }

    public void Apply(Entry e)
    {
        if (!_items.TryGetValue(e.RelativePath, out var m)) return;
        e.IsFavorite = m.Favorite;
        e.Tags = m.Tags.ToList();
        e.LastRead = m.LastRead;
        e.CustomTitle = m.Title;
        e.Author = m.Author;
        e.PostDate = m.Date;
        e.ReadLine = m.ReadLine is int r && r > 0 && r < e.TotalLines ? r : null;
        e.Bookmarks = m.Bookmarks?.Select(b => new Bookmark { Line = b.Line, Text = b.Text }).ToList() ?? new();
    }

    public void Update(Entry e)
    {
        _items[e.RelativePath] = new FileMeta
        {
            Favorite = e.IsFavorite, Tags = e.Tags.ToList(), LastRead = e.LastRead,
            Title = e.CustomTitle, Author = e.Author, Date = e.PostDate,
            ReadLine = e.ReadLine,
            Bookmarks = e.Bookmarks.Count == 0 ? null : e.Bookmarks.Select(b => new Bookmark { Line = b.Line, Text = b.Text }).ToList(),
        };
        Save();
    }

    /// <summary>Sets the display title for a file; null means "use the file name".</summary>
    public void SetTitle(string relative, string? title)
    {
        if (!_items.TryGetValue(relative, out var m))
        {
            if (title == null) return;
            _items[relative] = m = new FileMeta();
        }
        m.Title = title;
        Save();
    }

    /// <summary>
    /// Forgets files that are gone. Entries for files that exist but couldn't be read
    /// (listed in <paramref name="unreadable"/>, including whole archives) are kept.
    /// </summary>
    public int Prune(IEnumerable<string> present, IEnumerable<string> unreadable)
    {
        var keep = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);
        var failed = unreadable.ToList();
        var stale = _items.Keys
            .Where(k => !keep.Contains(k) &&
                        !failed.Any(f => k.Equals(f, StringComparison.OrdinalIgnoreCase) ||
                                         k.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        foreach (var k in stale) _items.Remove(k);
        if (stale.Count > 0) Save();
        return stale.Count;
    }

    /// <summary>Sets the poster name and post date for a file (by path relative to the library).</summary>
    public void SetPostInfo(string relative, string? author, DateTime? date)
    {
        if (!_items.TryGetValue(relative, out var m)) _items[relative] = m = new FileMeta();
        m.Author = string.IsNullOrWhiteSpace(author) ? null : author.Trim();
        m.Date = date;
        Save();
    }

    public void Rename(string oldRelative, string newRelative)
    {
        if (!_items.Remove(oldRelative, out var m)) return;
        _items[newRelative] = m;
        Save();
    }

    public void Remove(string relative)
    {
        if (_items.Remove(relative)) Save();
    }

    void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(new FileModel { Files = _items }, new JsonSerializerOptions { WriteIndented = true });
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _path, overwrite: true);
        }
        catch { /* read-only folder etc. */ }
    }
}

public static class FileNames
{
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in name.Trim()) sb.Append(invalid.Contains(c) ? '_' : c);
        var s = sb.ToString().Trim().TrimEnd('.', ' ');
        if (s.Length > 120) s = s[..120].TrimEnd('.', ' ');
        if (Reserved.Contains(s)) s = "_" + s;
        return s;
    }

    public static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var file = Path.GetFileName(path);
        // Keep double extensions together: "story (2).txt.xz", not "story.txt (2).xz".
        var ext = new[] { ".txt.xz", ".tar.xz" }.FirstOrDefault(s => file.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                  ?? Path.GetExtension(file);
        var name = file[..^ext.Length];
        for (int i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    public static bool IsInside(string path, string root)
    {
        var p = Path.GetFullPath(path);
        var r = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Guess a title from the text: first line that isn't just "be me".</summary>
    public static string SuggestTitle(string text)
    {
        var lines = text.Replace("\r", "").Split('\n')
            .Select(l => l.Trim().TrimStart('>').Trim())
            .Where(l => l.Length > 0)
            .ToList();
        var pick = lines.FirstOrDefault(l => !Regex.IsMatch(l, @"^be (me|you|anon)[.!]?$", RegexOptions.IgnoreCase))
                   ?? lines.FirstOrDefault();
        if (pick == null) return "Untitled greentext";
        return pick.Length > 60 ? pick[..60].TrimEnd() : pick;
    }

    /// <summary>A file name for a title: blocked characters become _, and it's never empty.</summary>
    public static string FileNameFor(string title)
    {
        var s = Sanitize(title);
        return s.Length == 0 ? "Untitled greentext" : s;
    }

    /// <summary>A display title typed by the user: one line, trimmed.</summary>
    public static string CleanTitle(string title) =>
        Regex.Replace(title, @"[\r\n\t]+", " ").Trim();
}

/// <summary>Orders "part 2" before "part 10", like Explorer does.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int StrCmpLogicalW(string a, string b);

    public int Compare(string? a, string? b) => StrCmpLogicalW(a ?? "", b ?? "");
}

public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    const uint FO_DELETE = 3;
    const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

    public static bool Send(string path)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted && !File.Exists(path);
    }
}
