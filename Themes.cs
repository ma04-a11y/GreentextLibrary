using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace GreentextLibrary;

/// <summary>Color schemes, swapped at runtime by replacing brushes in the app resources.</summary>
public static class Themes
{
    public static readonly string[] Names = { "Blue", "Tan", "Dark" };

    public static string Current { get; private set; } = "Blue";
    public static bool CurrentIsDark => Current == "Dark";

    static readonly Dictionary<string, Dictionary<string, string>> Palettes = new()
    {
        ["Blue"] = new()
        {
            ["PageBg"] = "#EEF2FF", ["PanelBg"] = "#D1D5EE", ["PostBg"] = "#D6DAF0", ["PostBorder"] = "#B7C5D9",
            ["TextFg"] = "#000000", ["MutedFg"] = "#5C6378", ["GreenFg"] = "#789922", ["QuoteFg"] = "#DD0000",
            ["SubjectFg"] = "#0F0C5D", ["NameFg"] = "#117743", ["AccentFg"] = "#34345C",
            ["HighlightBg"] = "#FFE45C", ["HighlightFg"] = "#000000",
            ["ItemHoverBg"] = "#E0E5F7", ["ItemSelectedBg"] = "#C9D1EE",
            ["ControlBg"] = "#FFFFFF", ["ControlBorder"] = "#A9B5CF", ["ButtonBg"] = "#E4E8F7", ["ButtonHoverBg"] = "#F4F6FD",
            ["ScrollThumb"] = "#B7C5D9", ["StarFg"] = "#E0A800", ["BookmarkBg"] = "#EFE3B4",
        },
        ["Tan"] = new()
        {
            ["PageBg"] = "#FFFFEE", ["PanelBg"] = "#F0E0D6", ["PostBg"] = "#F0E0D6", ["PostBorder"] = "#D9BFB7",
            ["TextFg"] = "#800000", ["MutedFg"] = "#8C5F52", ["GreenFg"] = "#789922", ["QuoteFg"] = "#000080",
            ["SubjectFg"] = "#CC1105", ["NameFg"] = "#117743", ["AccentFg"] = "#800000",
            ["HighlightBg"] = "#FFE45C", ["HighlightFg"] = "#000000",
            ["ItemHoverBg"] = "#F7EDE5", ["ItemSelectedBg"] = "#EBD3C6",
            ["ControlBg"] = "#FFFFFF", ["ControlBorder"] = "#D9BFB7", ["ButtonBg"] = "#F0E0D6", ["ButtonHoverBg"] = "#F8EEE8",
            ["ScrollThumb"] = "#D9BFB7", ["StarFg"] = "#D99A00", ["BookmarkBg"] = "#F6DFA4",
        },
        ["Dark"] = new()
        {
            ["PageBg"] = "#1D1F21", ["PanelBg"] = "#25272A", ["PostBg"] = "#282A2E", ["PostBorder"] = "#3A3D42",
            ["TextFg"] = "#C5C8C6", ["MutedFg"] = "#8B9095", ["GreenFg"] = "#B5BD68", ["QuoteFg"] = "#5F89AC",
            ["SubjectFg"] = "#B294BB", ["NameFg"] = "#C5C8C6", ["AccentFg"] = "#81A2BE",
            ["HighlightBg"] = "#8A7420", ["HighlightFg"] = "#FFFFFF",
            ["ItemHoverBg"] = "#2A2D31", ["ItemSelectedBg"] = "#34383D",
            ["ControlBg"] = "#1D1F21", ["ControlBorder"] = "#44484E", ["ButtonBg"] = "#303338", ["ButtonHoverBg"] = "#3A3E44",
            ["ScrollThumb"] = "#4A4E55", ["StarFg"] = "#F0C040", ["BookmarkBg"] = "#47401F",
        },
    };

    public static void Apply(string name)
    {
        if (!Palettes.ContainsKey(name)) name = "Blue";
        Current = name;
        var resources = Application.Current.Resources;
        foreach (var (key, hex) in Palettes[name])
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            resources[key] = brush;
        }
        foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Dark title bar on Windows 10 20H1+ / Windows 11 when the dark theme is active.</summary>
    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int dark = CurrentIsDark ? 1 : 0;
        try
        {
            DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            // Windows 10 only repaints the frame when told to.
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            if (window.IsActive)
            {
                SendMessage(handle, WM_NCACTIVATE, IntPtr.Zero, IntPtr.Zero);
                SendMessage(handle, WM_NCACTIVATE, new IntPtr(1), IntPtr.Zero);
            }
        }
        catch { /* older Windows */ }
    }

    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
    const int WM_NCACTIVATE = 0x86;

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
