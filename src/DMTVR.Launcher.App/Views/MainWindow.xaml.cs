using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using DMTVR.Launcher.App.ViewModels;

namespace DMTVR.Launcher.App.Views;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.PropertyChanged += OnVmChanged;
        StateChanged += (_, _) =>
        {
            MaxIcon.Data = (System.Windows.Media.Geometry)FindResource(WindowState == WindowState.Maximized ? "CapRestore" : "CapMaximize");
            // A maximised borderless window overhangs the screen by the resize border: pad it back in.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        };
        // Controller / Steam Deck navigation: the open overlay is the layer the pad moves around in.
        var pad = new Services.GamepadNavigator(this,
            () => vm.ShowInstallOffer ? InstallOfferLayer : vm.IsInstallPanelOpen ? InstallPanelLayer : vm.IsSettingsOpen ? SettingsPanel : Root,
            back: () =>
            {
                if (vm.IsSettingsOpen) vm.CloseSettingsCommand.Execute(null);
                else if (vm.IsInstallPanelOpen) vm.CloseInstallPanelCommand.Execute(null);
            },
            menu: () =>
            {
                if (vm.IsSettingsOpen) vm.CloseSettingsCommand.Execute(null);
                else if (!vm.ShowInstallOffer && !vm.IsInstallPanelOpen) vm.OpenSettingsCommand.Execute(null);
            });
        Pad = pad;
        pad.Failed += ex => vm.LogPadFailure(ex);
        Loaded += (_, _) => { PrimaryButton.Focus(); pad.Start(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && vm.IsSettingsOpen) { vm.CloseSettingsCommand.Execute(null); e.Handled = true; }
        };
    }

    public Services.GamepadNavigator Pad { get; }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsSettingsOpen) or nameof(MainViewModel.IsInstallPanelOpen) or nameof(MainViewModel.ShowInstallOffer)
            && DataContext is MainViewModel { IsSettingsOpen: false, IsInstallPanelOpen: false, ShowInstallOffer: false })
        {
            // Back on the main screen: focus (and the controller ring) returns to the big button.
            Dispatcher.BeginInvoke(() => PrimaryButton.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        if (e.PropertyName != nameof(MainViewModel.IsSettingsOpen) || DataContext is not MainViewModel { IsSettingsOpen: true }) return;
        var slide = new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        SettingsSlide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, slide);
        SettingsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    void Scrim_MouseDown(object sender, MouseButtonEventArgs e) => ((MainViewModel)DataContext).CloseSettingsCommand.Execute(null);
    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
