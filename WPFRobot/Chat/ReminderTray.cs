using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WPFRobot.Chat;

/// <summary>Maintains cancellable local reminders independently of chat visibility.</summary>
internal sealed class ReminderTray
{
    private readonly StackPanel cards;
    private readonly ScrollViewer tray;
    private readonly Func<UIElement, Border> createCard;
    private readonly Action<string, bool> finished;
    private readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly List<Reminder> active = [];

    /// <summary>Stores one active reminder and its associated controls.</summary>
    private sealed record Reminder(string Message, DateTimeOffset Due, TextBlock Countdown, Border Card);

    /// <summary>Connects the timer collection to its WPF cards and completion callback.</summary>
    public ReminderTray(StackPanel cards, ScrollViewer tray, Func<UIElement, Border> createCard,
        Action<string, bool> finished)
    {
        this.cards = cards;
        this.tray = tray;
        this.createCard = createCard;
        this.finished = finished;
        ticker.Tick += Tick;
    }

    /// <summary>Starts a local countdown and adds a card with a Cancel button.</summary>
    public ToolResult Start(int seconds, string message)
    {
        if (active.Count >= 8)
        {
            return new("failed", "Sunder already has eight active timers. Cancel one or wait for it to finish.");
        }

        var countdown = new TextBlock { FontWeight = FontWeights.SemiBold };
        var cancel = new Button { Content = "Cancel timer", Margin = new Thickness(8, 0, 0, 0) };
        var label = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        var details = new StackPanel();
        details.Children.Add(countdown);
        details.Children.Add(label);
        var row = new DockPanel();
        DockPanel.SetDock(cancel, Dock.Right);
        row.Children.Add(cancel);
        row.Children.Add(details);

        var reminder = new Reminder(message, DateTimeOffset.UtcNow.AddSeconds(seconds), countdown, createCard(row));
        cancel.Click += (_, _) => Finish(reminder, elapsed: false);
        active.Add(reminder);
        UpdateCountdown(reminder, TimeSpan.FromSeconds(seconds));
        cards.Children.Add(reminder.Card);
        tray.Visibility = Visibility.Visible;
        tray.ScrollToEnd();
        ticker.Start();
        return new("started", $"“{message}” is due in {seconds} {(seconds == 1 ? "second" : "seconds")}.");
    }

    /// <summary>Ends tracking when the application closes.</summary>
    public void Stop() => ticker.Stop();

    /// <summary>Refreshes remaining time and fires reminders whose deadlines have passed.</summary>
    private void Tick(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var reminder in active.ToArray())
        {
            var remaining = reminder.Due - now;
            if (remaining <= TimeSpan.Zero)
            {
                Finish(reminder, elapsed: true);
            }
            else
            {
                UpdateCountdown(reminder, remaining);
            }
        }
    }

    /// <summary>Displays the number of whole seconds still shown on the clock.</summary>
    private static void UpdateCountdown(Reminder reminder, TimeSpan remaining)
    {
        var seconds = Math.Ceiling(remaining.TotalSeconds);
        var formatted = $"{(int)(seconds / 3600):00}:{(int)(seconds / 60) % 60:00}:{(int)seconds % 60:00}";
        reminder.Countdown.Text = $"Timer · {formatted}";
    }

    /// <summary>Removes a timer once and reports whether it expired or was cancelled.</summary>
    private void Finish(Reminder reminder, bool elapsed)
    {
        if (!active.Remove(reminder))
        {
            return;
        }

        cards.Children.Remove(reminder.Card);
        if (active.Count == 0)
        {
            ticker.Stop();
            tray.Visibility = Visibility.Collapsed;
        }

        finished(reminder.Message, elapsed);
    }
}
