using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace GreentextLibrary;

/// <summary>Write or paste a greentext, set its author and date, with a live preview.</summary>
public partial class EditorWindow : Window
{
    const string BadDateHint = "Can't read that date. Try 12/01/26(Tue)23:42:44 or 2026-12-01 23:42";

    readonly string DefaultHint = "Lines starting with > turn green.  >>12345678 becomes a quote link.  Ctrl+S saves.";
    readonly DispatcherTimer _previewTimer;

    public string ResultTitle { get; private set; } = "";
    public string ResultText { get; private set; } = "";
    /// <summary>Null when the author is left as Anonymous.</summary>
    public string? ResultAuthor { get; private set; }
    public DateTime ResultDate { get; private set; }

    /// <param name="readOnlyReason">When set, the text can't be edited and this explains why.</param>
    public EditorWindow(string windowTitle, string title, string text, string? author, DateTime date,
                        string? readOnlyReason = null, bool titleEditable = true)
    {
        if (readOnlyReason != null) DefaultHint = readOnlyReason;
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); UpdatePreview(); };

        InitializeComponent();
        Title = windowTitle;
        TitleBox.Text = title;
        AuthorBox.Text = author ?? "";
        DateBox.Text = GreentextRenderer.FormatDate(date);
        BodyBox.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        BodyBox.IsReadOnly = readOnlyReason != null;
        if (BodyBox.IsReadOnly) BodyBox.SetResourceReference(TextBox.BackgroundProperty, "PageBg");
        TitleBox.IsReadOnly = !titleEditable;
        if (!titleEditable) TitleBox.SetResourceReference(TextBox.BackgroundProperty, "PageBg");
        HintText.Text = DefaultHint;

        SourceInitialized += (_, _) => Themes.ApplyTitleBar(this);
        Loaded += (_, _) =>
        {
            UpdatePreview();
            if (string.IsNullOrWhiteSpace(BodyBox.Text)) BodyBox.Focus();
            else if (TitleBox.IsReadOnly) AuthorBox.Focus();
            else { TitleBox.Focus(); TitleBox.SelectAll(); }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Save_Click(this, e);
                e.Handled = true;
            }
        };
    }

    string AuthorText => AuthorBox.Text.Replace("\r", " ").Replace("\n", " ").Trim();

    void UpdatePreview()
    {
        bool dateOk = GreentextRenderer.TryParseDate(DateBox.Text, out var date);
        HintText.Text = dateOk ? DefaultHint : BadDateHint;
        HintText.SetResourceReference(TextBlock.ForegroundProperty, dateOk ? "MutedFg" : "QuoteFg");

        var dateText = dateOk ? GreentextRenderer.FormatDate(date) : DateBox.Text.Trim();
        var header = new PostHeader(AuthorText.Length == 0 ? "Anonymous" : AuthorText, dateText);

        var text = BodyBox.Text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        var posts = GreentextRenderer.SplitIntoPosts(text);
        PostCountText.Text = $"{text.Length:N0} characters  ·  {posts.Count} post{(posts.Count == 1 ? "" : "s")}";
        PostCountText.ToolTip = "4chan allows " + GreentextRenderer.PostCharacterLimit.ToString("N0") +
            " characters per post, so longer stories are split between lines.\nPost sizes: " +
            string.Join(", ", posts.Select(p => p.Length.ToString("N0")));
        Preview.Document = GreentextRenderer.Build(text, Settings.Current.FontSize, Array.Empty<string>(), header).Document;
    }

    void BodyBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    void Meta_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (AuthorPlaceholder != null)
            AuthorPlaceholder.Visibility = AuthorBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    void Now_Click(object sender, RoutedEventArgs e) => DateBox.Text = GreentextRenderer.FormatDate(DateTime.Now);

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var body = BodyBox.Text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        if (body.Trim().Length == 0)
        {
            MessageBox.Show(this, "There's no text to save.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            BodyBox.Focus();
            return;
        }
        var title = FileNames.CleanTitle(TitleBox.Text);
        if (title.Length == 0)
        {
            MessageBox.Show(this, "Give it a title first.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            TitleBox.Focus();
            return;
        }
        if (!GreentextRenderer.TryParseDate(DateBox.Text, out var date))
        {
            MessageBox.Show(this, BadDateHint + ".", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            DateBox.Focus();
            DateBox.SelectAll();
            return;
        }

        var author = AuthorText;
        ResultTitle = title;
        ResultText = body.Replace("\n", "\r\n") + "\r\n";
        ResultAuthor = author.Length == 0 || author.Equals("Anonymous", StringComparison.OrdinalIgnoreCase) ? null : author;
        ResultDate = date;
        DialogResult = true;
    }
}
