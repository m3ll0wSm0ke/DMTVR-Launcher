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
            MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
            // A maximised borderless window overhangs the screen by the resize border: pad it back in.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && vm.IsSettingsOpen) { vm.CloseSettingsCommand.Execute(null); e.Handled = true; }
        };
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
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
