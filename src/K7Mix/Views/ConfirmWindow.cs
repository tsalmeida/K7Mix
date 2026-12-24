using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace K7Mix.Views;

/// <summary>
/// A question with two answers, in the app's own look, after Skenographos's. Enter says yes;
/// Escape, or closing the window, says no.
/// </summary>
internal sealed class ConfirmWindow : Window
{
    private ConfirmWindow(string question, string yes, string no)
    {
        Title = "K7 Mix";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var accept = Answer(yes, "lime", true);
        accept.IsDefault = true;
        var refuse = Answer(no, "orange", false);
        refuse.IsCancel = true;
        var page = new Border
        {
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 18,
                Children =
                {
                    new TextBlock { Text = question, FontSize = 16, TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { refuse, accept },
                    },
                },
            },
        };
        page.Classes.Add("page");
        Content = page;
        Opened += (_, _) => accept.Focus();
    }

    private Button Answer(string text, string hue, bool answer)
    {
        var button = new Button { Content = text };
        button.Classes.Add("pill");
        button.Classes.Add(hue);
        button.Click += (_, _) => Close(answer);
        return button;
    }

    public static async Task<bool> AskAsync(Window owner, string question, string yes, string no) =>
        await new ConfirmWindow(question, yes, no).ShowDialog<bool?>(owner) == true;
}
