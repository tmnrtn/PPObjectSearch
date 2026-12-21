using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace PPObjectSearch.Core;

/// <summary>
/// A button that copies a value - "Copy error" beside a failed read - and says beside itself that
/// it did, or why it could not. Set <c>Text</c> on the button to the value it copies.
/// </summary>
public static class CopyButton
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(CopyButton), new PropertyMetadata(null, OnChanged));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    private static readonly TimeSpan NoticeTime = TimeSpan.FromSeconds(1.2);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase button) return;

        button.Click -= OnClick;
        button.Click += OnClick;
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ButtonBase button || CopyOnClick.ValueToCopy(GetText(button)) is not { } value) return;

        var copied = ClipboardText.TryCopy(value, out var failure);
        var notice = new ToolTip
        {
            Content = CopyOnClick.Notice(value, copied, failure),
            PlacementTarget = button,
            Placement = PlacementMode.Bottom,
            IsOpen = true
        };
        var timer = new DispatcherTimer { Interval = NoticeTime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            notice.IsOpen = false;
        };
        timer.Start();
    }
}
