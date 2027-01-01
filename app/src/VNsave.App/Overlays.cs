using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VNsave.App;

public sealed record Choice(string Label, string? Detail = null, bool Quiet = false);

// Questions are asked inside the window, one above the other when one leads to the next.
public sealed class Overlays(Grid host)
{
    private readonly List<Action> cancels = [];
    public bool Any => cancels.Count > 0;

    // Every open question gets its "do nothing" answer, newest first.
    public void CancelAll() { foreach (var cancel in Enumerable.Reverse(cancels).ToArray()) cancel(); }

    public async Task<T> ShowAsync<T>(Func<Action<T>, FrameworkElement> build, T cancelled)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = Keyboard.FocusedElement;
        void Cancel() => answer.TrySetResult(cancelled);
        var content = build(value => answer.TrySetResult(value));
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        var layer = new Border { Child = content, Padding = new(20) };
        layer.SetResourceReference(Border.BackgroundProperty, "Scrim");
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(layer, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(layer, KeyboardNavigationMode.Contained);
        layer.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Cancel(); } };
        host.Children.Add(layer);
        cancels.Add(Cancel);
        layer.UpdateLayout();
        // The content may have placed the focus itself.
        if (!layer.IsKeyboardFocusWithin) content.MoveFocus(new(FocusNavigationDirection.First));
        try { return await answer.Task; }
        finally
        {
            host.Children.Remove(layer);
            cancels.Remove(Cancel);
            if (before is UIElement { IsVisible: true } element) element.Focus();
        }
    }

    // The index of the chosen answer. Esc gives the cancel one.
    public Task<int> AskAsync(string title, string text, int cancel, params Choice[] choices) => ShowAsync<int>(close =>
    {
        var heading = new TextBlock { Text = title, FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, LineHeight = 36 };
        heading.SetResourceReference(TextBlock.FontFamilyProperty, "Heading");
        var body = new TextBox { Text = text, FontSize = 13.5, TextAlignment = TextAlignment.Center, Margin = new(0, 12, 0, 20), IsTabStop = false, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        body.SetResourceReference(FrameworkElement.StyleProperty, "Plain");
        body.Foreground = new SolidColorBrush(Color.FromRgb(0xE4, 0xE2, 0xEA));
        TextBlock.SetLineHeight(body, 22);
        var panel = new StackPanel { Width = 580, Children = { heading, body } };
        for (int i = 0; i < choices.Length; i++)
        {
            var (choice, index) = (choices[i], i);
            var lines = new StackPanel { Children = { new TextBlock { Text = choice.Label, FontSize = choice.Quiet ? 13.5 : 15, FontWeight = choice.Quiet ? FontWeights.Normal : FontWeights.Bold, TextWrapping = TextWrapping.Wrap } } };
            if (choice.Detail is not null) lines.Children.Add(new TextBlock { Text = choice.Detail, FontSize = 12, Opacity = .82, Margin = new(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap, LineHeight = 18 });
            var button = new Button { Content = lines };
            button.SetResourceReference(FrameworkElement.StyleProperty, choice.Quiet ? "QuietOption" : "Option");
            System.Windows.Automation.AutomationProperties.SetName(button, choice.Label);
            button.MouseEnter += (_, _) => button.Focus();
            button.Click += (_, _) => close(index);
            panel.Children.Add(button);
            if (i == 0) button.Loaded += (_, _) => button.Focus();
        }
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }, cancel);
}
