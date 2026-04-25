using System.IO;
using System.Windows;
using MediaLibraryManager.Models;
using MediaLibraryManager.Services;
using MediaLibraryManager.ViewModels;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace MediaLibraryManager;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly SettingsService _settings;

    public MainWindow(MainViewModel viewModel, SettingsService settings)
    {
        InitializeComponent();
        _vm = viewModel;
        _settings = settings;
        DataContext = viewModel;

        // Restore saved window position/size, or fall back to CenterScreen
        RestoreWindowBounds();
    }

    private void RestoreWindowBounds()
    {
        var left   = _settings.Get("WindowLeft");
        var top    = _settings.Get("WindowTop");
        var width  = _settings.Get("WindowWidth");
        var height = _settings.Get("WindowHeight");
        var state  = _settings.Get("WindowState");

        if (double.TryParse(left,   out var l) &&
            double.TryParse(top,    out var t) &&
            double.TryParse(width,  out var w) &&
            double.TryParse(height, out var h) &&
            w >= MinWidth && h >= MinHeight)
        {
            // Verify the saved position is still on a visible screen
            var area = System.Windows.Forms.Screen.GetWorkingArea(
                new System.Drawing.Rectangle((int)l, (int)t, (int)w, (int)h));
            if (l >= area.Left - w + 50 && l <= area.Right - 50 &&
                t >= area.Top  && t <= area.Bottom - 50)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left   = l;
                Top    = t;
                Width  = w;
                Height = h;
                if (state == "Maximized")
                    WindowState = WindowState.Maximized;
                return;
            }
        }

        // No valid saved bounds — center on primary screen
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private void SaveWindowBounds()
    {
        // Save the restored (non-maximized) size and the maximized flag separately
        // so we can return to the right size when un-maximizing.
        _settings.Set("WindowState", WindowState == WindowState.Maximized ? "Maximized" : "Normal");
        if (WindowState == WindowState.Normal)
        {
            _settings.Set("WindowLeft",   Left.ToString("F0"));
            _settings.Set("WindowTop",    Top.ToString("F0"));
            _settings.Set("WindowWidth",  Width.ToString("F0"));
            _settings.Set("WindowHeight", Height.ToString("F0"));
        }
    }

    // ── Minimize / tray behaviour ─────────────────────────────────────────────

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _vm.MinimizeToTray)
            Hide();
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        // Always persist current bounds (harmless to save even when hiding to tray)
        SaveWindowBounds();

        if (_vm.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
        }
    }

    // ── Settings ──────────────────────────────────────────────────────────────

    private void BrowseVlc_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new WpfOpenFileDialog
        {
            Title = "Select the VLC executable",
            Filter = "VLC Player|vlc.exe|All executables|*.exe",
            InitialDirectory = Path.GetDirectoryName(_vm.VlcPath)
                               ?? @"C:\Program Files\VideoLAN\VLC"
        };
        if (dialog.ShowDialog() == true)
            _vm.VlcPath = dialog.FileName;
    }

    // ── Music playlist helpers ────────────────────────────────────────────────

    private async void PlaySelectedMusic_Click(object sender, RoutedEventArgs e)
    {
        var selected = MusicGrid.SelectedItems.Cast<MediaFile>().ToList();
        await _vm.PlaySelectedAsync(selected, shuffle: false);
    }

    private async void ShuffleSelectedMusic_Click(object sender, RoutedEventArgs e)
    {
        var selected = MusicGrid.SelectedItems.Cast<MediaFile>().ToList();
        await _vm.PlaySelectedAsync(selected, shuffle: true);
    }

    // ── Video playlist helpers ────────────────────────────────────────────────

    private async void PlaySelectedVideo_Click(object sender, RoutedEventArgs e)
    {
        var selected = VideoGrid.SelectedItems.Cast<MediaFile>().ToList();
        await _vm.PlaySelectedAsync(selected, shuffle: false);
    }

    private async void ShuffleSelectedVideo_Click(object sender, RoutedEventArgs e)
    {
        var selected = VideoGrid.SelectedItems.Cast<MediaFile>().ToList();
        await _vm.PlaySelectedAsync(selected, shuffle: true);
    }
}
