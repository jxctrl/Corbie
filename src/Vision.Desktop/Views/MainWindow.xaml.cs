using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;

using Vision.Desktop.Localization;
using Vision.Desktop.ViewModels;

namespace Vision.Desktop.Views;

public partial class MainWindow : Window
{
    private const double MaximizedInset = 4;

    private readonly MainViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;

        if (_viewModel.StartMinimized)
            WindowState = WindowState.Minimized;

        ApplyLanguage();
        Loc.LanguageChanged += ApplyLanguage;

        StateChanged += (_, _) => UpdateMaximizedState();
        // The global hotkey needs the window handle; the handle exists from SourceInitialized on.
        SourceInitialized += (_, _) => _viewModel.AttachWindow(this);
        Loaded += (_, _) => _viewModel.Start();
        Closed += (_, _) =>
        {
            Loc.LanguageChanged -= ApplyLanguage;
            _viewModel.Dispose();
        };
    }

    private void ApplyLanguage()
    {
        Language = XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag);
        UpdateMaximizedState();
    }

    private void UpdateMaximizedState()
    {
        bool maximized = WindowState == WindowState.Maximized;
        var frame = SystemParameters.WindowResizeBorderThickness;

        RootBorder.Margin = maximized
            ? new Thickness(frame.Left + MaximizedInset, frame.Top + MaximizedInset, frame.Right + MaximizedInset, frame.Bottom + MaximizedInset)
            : new Thickness(0);
        RootBorder.BorderThickness = new Thickness(maximized ? 0 : 1);

        MaximizeButton.Content = maximized ? "" : "";
        MaximizeButton.ToolTip = Loc.T(maximized ? "Window.Restore" : "Window.Maximize");
    }

    /// <summary>The hotkey box records the next key combination pressed in it as the new global hotkey.</summary>
    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };

        e.Handled = true;
        if (key is Key.Tab or Key.Escape) { Keyboard.ClearFocus(); return; }
        _viewModel.TeleportTriggers.CaptureHotkey(key, Keyboard.Modifiers);
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximize(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
}
