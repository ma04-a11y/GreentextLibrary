using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace GreentextLibrary;

/// <summary>Name and date for the "Anonymous 12/01/26(Tue)23:42:44 No.1" line above each post.</summary>
public sealed record PostHeader(string Name, string Date);

/// <summary>
/// Turns plain text into a styled post: lines starting with ">" are greentext,
/// ">>12345678" and ">>>/board/" are quote links.
/// </summary>
public static class GreentextRenderer
{
    static readonly Regex QuoteLink = new(@">>>/[A-Za-z0-9]+/\S*|>>\d+", RegexOptions.Compiled);
    static readonly Regex QuoteLinkAtStart = new(@"^(?:>>>/[A-Za-z0-9]+/\S*|>>\d+)", RegexOptions.Compiled);

    public static bool IsGreen(string line)
    {
        var t = line.TrimStart();
        return t.StartsWith('>') && !QuoteLinkAtStart.IsMatch(t);
    }

    /// <summary>A rendered story.</summary>
    /// <param name="Lines">The element holding each original line (0-based line number of the text), in order.</param>
    public sealed record Rendered(FlowDocument Document, TextElement? FirstHit, IReadOnlyDictionary<int, Span> Lines);

    public static Rendered Build(string text, double fontSize, IReadOnlyList<string> highlights, PostHeader? header,
                                 IReadOnlySet<int>? bookmarks = null)
    {
        TextElement? firstHit = null;
        var lineSpans = new Dictionary<int, Span>();
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(18, 16, 18, 28),
            FontFamily = new FontFamily("Arial"),
            FontSize = fontSize,
            TextAlignment = TextAlignment.Left,
        };
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "PageBg");
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "TextFg");

        // Long stories become a chain of posts, like they'd have to be posted on 4chan.
        var posts = SplitIntoPostLines(text);
        for (int p = 0; p < posts.Count; p++)
        {
            var post = new Section
            {
                Padding = new Thickness(14, 10, 18, 14),
                BorderThickness = new Thickness(0, 0, 1, 1),
                Margin = new Thickness(0, p == 0 ? 0 : 10, 0, 0),
            };
            post.SetResourceReference(Block.BackgroundProperty, "PostBg");
            post.SetResourceReference(Block.BorderBrushProperty, "PostBorder");

            if (header != null)
            {
                var hp = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
                var name = new Run(header.Name) { FontWeight = FontWeights.Bold };
                name.SetResourceReference(TextElement.ForegroundProperty, "NameFg");
                hp.Inlines.Add(name);
                if (header.Date.Length > 0) hp.Inlines.Add(new Run("  " + header.Date));
                hp.Inlines.Add(new Run($"  No.{p + 1}"));
                post.Blocks.Add(hp);
            }

            var body = new Paragraph { Margin = new Thickness(0) };
            var lines = posts[p];
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) body.Inlines.Add(new LineBreak());
                // Each line gets its own span, tagged with its line number, so it can be found,
                // scrolled to, and bookmarked.
                var (lineNo, lineText) = lines[i];
                var lineSpan = new Span { Tag = lineNo };
                if (bookmarks?.Contains(lineNo) == true)
                {
                    lineSpan.SetResourceReference(TextElement.BackgroundProperty, "BookmarkBg");
                    var flag = new Run("⚑ ");
                    flag.SetResourceReference(TextElement.ForegroundProperty, "StarFg");
                    lineSpan.Inlines.Add(flag);
                }
                body.Inlines.Add(lineSpan);
                AddLine(lineSpan.Inlines, lineText, highlights, ref firstHit);
                lineSpans.TryAdd(lineNo, lineSpan);
            }
            post.Blocks.Add(body);
            doc.Blocks.Add(post);
        }
        return new Rendered(doc, firstHit, lineSpans);
    }

    /// <summary>Finds the line number of the text element (or its nearest line ancestor), if any.</summary>
    public static int? LineOf(object? element)
    {
        var d = element as DependencyObject;
        while (d != null)
        {
            if (d is Span { Tag: int line }) return line;
            d = d is FrameworkContentElement fce ? fce.Parent : null;
        }
        return null;
    }

    /// <summary>4chan's maximum comment length, in characters.</summary>
    public const int PostCharacterLimit = 2000;

    /// <summary>
    /// Splits text into posts of at most <paramref name="limit"/> characters, breaking between lines.
    /// Only a single line longer than the limit gets cut, at the last space that fits.
    /// Blank lines at the start or end of a post are dropped.
    /// </summary>
    public static List<string> SplitIntoPosts(string text, int limit = PostCharacterLimit) =>
        SplitIntoPostLines(text, limit).Select(p => string.Join("\n", p.Select(l => l.Text))).ToList();

    /// <summary>Same as <see cref="SplitIntoPosts"/>, but keeps each line's original line number.</summary>
    public static List<List<(int Line, string Text)>> SplitIntoPostLines(string text, int limit = PostCharacterLimit)
    {
        var posts = new List<List<(int Line, string Text)>>();
        var current = new List<(int Line, string Text)>();
        int currentLength = 0; // characters, counting one per line break

        void Flush()
        {
            while (current.Count > 0 && current[^1].Text.Length == 0) current.RemoveAt(current.Count - 1);
            if (current.Count > 0) posts.Add(current);
            current = new();
            currentLength = 0;
        }

        void Append(int lineNo, string line)
        {
            if (current.Count == 0 && line.Length == 0) return; // no blank lines at the top of a post
            int needed = current.Count == 0 ? line.Length : currentLength + 1 + line.Length;
            if (needed > limit)
            {
                Flush();
                if (line.Length == 0) return;
                needed = line.Length;
            }
            current.Add((lineNo, line));
            currentLength = needed;
        }

        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            while (line.Length > limit)
            {
                int cut = line.LastIndexOf(' ', limit - 1);
                if (cut <= 0) cut = limit;
                var piece = line[..cut].TrimEnd();
                Flush();
                if (piece.Length > 0) posts.Add(new() { (i, piece) });
                line = line[cut..].TrimStart();
            }
            Append(i, line);
        }
        Flush();

        if (posts.Count == 0) posts.Add(new());
        return posts;
    }

    static void AddLine(InlineCollection target, string line, IReadOnlyList<string> highlights, ref TextElement? firstHit)
    {
        if (line.Length == 0) return;

        InlineCollection inlines = target;
        if (IsGreen(line))
        {
            var green = new Span();
            green.SetResourceReference(TextElement.ForegroundProperty, "GreenFg");
            target.Add(green);
            inlines = green.Inlines;
        }

        int pos = 0;
        foreach (Match m in QuoteLink.Matches(line))
        {
            if (m.Index > pos) AddText(inlines, line[pos..m.Index], highlights, ref firstHit);
            var link = new Span { TextDecorations = TextDecorations.Underline };
            link.SetResourceReference(TextElement.ForegroundProperty, "QuoteFg");
            AddText(link.Inlines, m.Value, highlights, ref firstHit);
            inlines.Add(link);
            pos = m.Index + m.Length;
        }
        if (pos < line.Length) AddText(inlines, line[pos..], highlights, ref firstHit);
    }

    /// <summary>Adds text, wrapping any search matches in a highlighted run.</summary>
    static void AddText(InlineCollection target, string s, IReadOnlyList<string> highlights, ref TextElement? firstHit)
    {
        if (highlights.Count == 0)
        {
            target.Add(new Run(s));
            return;
        }

        int pos = 0;
        while (pos < s.Length)
        {
            int best = -1, bestLen = 0;
            foreach (var h in highlights)
            {
                int idx = s.IndexOf(h, pos, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0 && (best < 0 || idx < best || (idx == best && h.Length > bestLen)))
                {
                    best = idx;
                    bestLen = h.Length;
                }
            }
            if (best < 0) break;
            if (best > pos) target.Add(new Run(s[pos..best]));
            var hit = new Run(s.Substring(best, bestLen));
            hit.SetResourceReference(TextElement.BackgroundProperty, "HighlightBg");
            hit.SetResourceReference(TextElement.ForegroundProperty, "HighlightFg");
            target.Add(hit);
            firstHit ??= hit;
            pos = best + bestLen;
        }
        if (pos < s.Length) target.Add(new Run(s[pos..]));
    }

    /// <summary>4chan-style date, e.g. 12/01/26(Tue)23:42:44, regardless of the PC's language.</summary>
    public static string FormatDate(DateTime d) =>
        d.ToString("MM'/'dd'/'yy'('ddd')'HH':'mm':'ss", CultureInfo.InvariantCulture);

    static readonly Regex DayName = new(@"\(\s*[A-Za-z]{2,9}\s*\)", RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    static readonly string[] DateFormats =
    {
        "MM/dd/yy HH:mm:ss", "MM/dd/yy HH:mm", "MM/dd/yy",
        "MM/dd/yyyy HH:mm:ss", "MM/dd/yyyy HH:mm", "MM/dd/yyyy",
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss",
    };

    /// <summary>Reads a date typed by the user: 4chan style, ISO, or the PC's own format.</summary>
    public static bool TryParseDate(string text, out DateTime date)
    {
        // "(Tue)" is decoration; drop it so a wrong weekday doesn't block parsing.
        var s = Spaces.Replace(DayName.Replace(text, " "), " ").Trim();
        if (s.Length == 0) { date = default; return false; }
        return DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date)
            || DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out date)
            || DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date);
    }

}
