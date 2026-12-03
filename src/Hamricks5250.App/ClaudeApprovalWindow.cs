using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Hamricks5250.App;

/// <summary>
/// "Claude wants to type or press a key." Shows exactly what will happen and waits for Allow.
/// Modal, so nothing in the terminal can change while you decide. Deny is the default button, so a stray Enter says no.
/// </summary>
internal sealed class ClaudeApprovalWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBlock _countdown = new() { Foreground = Theme.TextMuted, FontSize = 12, Margin = new Thickness(0, 10, 0, 0) };
    private int _left;
    private bool _allowed;

    public static Task<bool> Ask(Window owner, string description, int seconds, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>();
        owner.Dispatcher.InvokeAsync(() =>
        {
            var w = new ClaudeApprovalWindow(description, seconds);
            if (owner.IsVisible && owner.WindowState != WindowState.Minimized) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            using var reg = ct.Register(() => w.Dispatcher.InvokeAsync(() => { if (w.IsVisible) w.Close(); }));
            w.ShowDialog();
            tcs.TrySetResult(w._allowed && !ct.IsCancellationRequested);
        });
        return tcs.Task;
    }

    private ClaudeApprovalWindow(string description, int seconds)
    {
        Title = "Ham 5250 - Claude request";
        Icon = Theme.AppIcon();
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = true;
        FontFamily = Theme.UiFont;
        FontSize = 13;
        Background = Brushes.White;
        _left = seconds;

        var root = new DockPanel();

        var header = new Border
        {
            Background = Brushes.White, Padding = new Thickness(20, 14, 20, 14),
            BorderBrush = Theme.Brand, BorderThickness = new Thickness(0, 4, 0, 1),
        };
        header.Child = new TextBlock
        {
            Text = "Claude wants to use your 5250 session", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextDark,
        };
        var line = new Border { BorderBrush = Theme.ChromeBorder, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
        DockPanel.SetDock(line, Dock.Top);
        root.Children.Add(line);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var deny = new Button { Content = "_Deny", Style = Theme.SecondaryButton(), IsDefault = true, IsCancel = true, MinWidth = 90 };
        var allow = new Button { Content = "_Allow", Style = Theme.PrimaryButton(), Margin = new Thickness(8, 0, 0, 0), MinWidth = 90 };
        deny.Click += (_, _) => { _allowed = false; Close(); };
        allow.Click += (_, _) => { _allowed = true; Close(); };
        buttons.Children.Add(deny);
        buttons.Children.Add(allow);

        var body = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
        body.Children.Add(new TextBlock
        {
            Text = "Only click Allow if you asked Claude to do this. It will happen in the session you have open.",
            TextWrapping = TextWrapping.Wrap, Foreground = Theme.TextDark,
        });
        body.Children.Add(new Border
        {
            Background = Theme.Chrome, BorderBrush = Theme.ChromeBorder, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0),
            Child = new TextBlock
            {
                Text = description.TrimEnd(), FontFamily = Theme.TerminalFont, FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap, Foreground = Theme.TextDark,
            },
        });
        body.Children.Add(_countdown);
        body.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;

        UpdateCountdown();
        _timer.Tick += (_, _) =>
        {
            if (--_left <= 0) { _allowed = false; Close(); return; }
            UpdateCountdown();
        };
        Loaded += (_, _) => { _timer.Start(); Activate(); deny.Focus(); };
        Closed += (_, _) => _timer.Stop();
    }

    private void UpdateCountdown() =>
        _countdown.Text = $"Denied automatically in {_left} seconds. Every request is recorded in the Claude connector log.";
}
