using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WPFRobot.Chat;

namespace WPFRobot;

/// <summary>Connects the WPF chat controls to the current conversation.</summary>
public partial class MainWindow
{
    private const string InputHint = "Enter to send · Shift+Enter for a new line";
    private readonly TextBlock greeting = new() { TextWrapping = TextWrapping.Wrap };
    private readonly string welcome;
    private CancellationTokenSource? greetingTyping;
    private CancellationTokenSource? currentReply;
    private ContentControl? lastReply;
    private bool greeted;
    private bool closing;
    private bool followTranscript = true;

    /// <summary>Types the welcome message once when the panel first opens.</summary>
    private async Task TypeGreetingAsync()
    {
        if (greeted)
        {
            return;
        }

        greeted = true;
        using var typing = new CancellationTokenSource();
        greetingTyping = typing;
        try
        {
            for (var count = 1; count <= welcome.Length; count++)
            {
                greeting.Text = welcome[..count];
                await Task.Delay(40, typing.Token);
            }
        }
        catch (OperationCanceledException) when (typing.IsCancellationRequested)
        {
            if (!closing)
            {
                greeting.Text = welcome;
            }
        }
        finally
        {
            greetingTyping = null;
        }
    }

    /// <summary>Sends a new message or stops the active reply.</summary>
    private async void SendClicked(object sender, RoutedEventArgs e)
    {
        if (currentReply is not null)
        {
            currentReply.Cancel();
            return;
        }

        await SendPromptAsync(PromptBox.Text);
    }

    /// <summary>Submits Enter and leaves Shift+Enter available for line breaks.</summary>
    private async void PromptKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            await SendPromptAsync(PromptBox.Text);
        }
    }

    /// <summary>Submits the example associated with the clicked demo button.</summary>
    private async void DemoClicked(object sender, RoutedEventArgs e)
    {
        var prompt = (((Button)sender).Content as string) switch
        {
            "C# example" => DemoBackend.MarkdownPrompt,
            "10-second timer" => DemoBackend.TimerPrompt,
            "Notepad" => DemoBackend.NotepadPrompt,
            "Calculator" => DemoBackend.CalculatorPrompt,
            _ => ""
        };
        await SendPromptAsync(prompt);
    }

    /// <summary>Retries an interrupted reply using the conversation's existing tool results.</summary>
    private async void RetryClicked(object sender, RoutedEventArgs e) => await RunReplyAsync(null);

    /// <summary>Records a user message and starts the corresponding assistant reply.</summary>
    private async Task SendPromptAsync(string text)
    {
        text = text.Trim();
        if (text.Equals("bye", StringComparison.OrdinalIgnoreCase))
        {
            Close();
            return;
        }

        if (currentReply is not null || text.Length == 0)
        {
            return;
        }

        greetingTyping?.Cancel();
        PromptBox.Clear();
        AddMessage("You", new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        lastReply = null;
        await RunReplyAsync(text);
    }

    /// <summary>Displays streamed plain text and renders Markdown after the reply succeeds.</summary>
    private async Task RunReplyAsync(string? text)
    {
        if (currentReply is not null)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        currentReply = stop;
        followTranscript = true;
        SendButton.Content = "Stop";
        RetryButton.Visibility = Visibility.Collapsed;
        DemoPrompts.IsEnabled = false;
        StatusText.Text = "Sunder is thinking…";
        SetWaiting(true);
        TranscriptScroll.ScrollToEnd();
        var live = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var accumulated = new StringBuilder();
        if (lastReply is not null)
        {
            lastReply.Content = live;
        }

        try
        {
            await session.ReplyAsync(text, delta =>
            {
                lastReply ??= AddMessage("Sunder", live);
                accumulated.Append(delta);
                live.Text = accumulated.ToString();
                StatusText.Text = "Sunder is replying…";
            }, stop.Token);
            lastReply ??= AddMessage("Sunder", live);
            lastReply.Content = accumulated.Length > 0
                ? MarkdownView.Render(accumulated.ToString())
                : new TextBlock { Text = "Sunder returned an empty reply.", TextWrapping = TextWrapping.Wrap };
            StatusText.Text = InputHint;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            StatusText.Text = "Reply stopped.";
        }
        catch (ChatException ex)
        {
            StatusText.Text = ex.Message;
        }
        finally
        {
            currentReply = null;
            if (!closing)
            {
                SetWaiting(false);
                SendButton.Content = "Send";
                DemoPrompts.IsEnabled = true;
                RetryButton.Visibility = session.CanRetry ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    /// <summary>Creates an in-panel card and waits for the user's app-launch decision.</summary>
    private async Task<bool> ConfirmOpenAsync(string app, CancellationToken token)
    {
        var choice = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirm = new Button
        {
            Content = $"Open {app}",
            Style = (Style)FindResource("PrimaryButton"),
            Margin = new Thickness(0, 0, 6, 0)
        };
        var cancel = new Button { Content = "Cancel" };
        confirm.Click += (_, _) => choice.TrySetResult(true);
        cancel.Click += (_, _) => choice.TrySetResult(false);
        AutomationProperties.SetName(cancel, "Cancel app launch");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = $"Sunder wants to open {app}.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        content.Children.Add(buttons);
        ApprovalCard.Content = CreateCard(content);
        StatusText.Text = "Waiting for your confirmation…";
        SetWaiting(false);
        try
        {
            return await choice.Task.WaitAsync(token);
        }
        finally
        {
            ApprovalCard.Content = null;
            if (!closing && !token.IsCancellationRequested)
            {
                StatusText.Text = "Sunder is thinking…";
                SetWaiting(true);
            }
        }
    }

    /// <summary>Appends a role and message body to the conversation.</summary>
    private ContentControl AddMessage(string author, UIElement content)
    {
        var section = new StackPanel();
        section.Children.Add(new TextBlock
        {
            Text = author,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource(author == "Sunder" ? "Accent" : "Muted"),
            Margin = new Thickness(0, 0, 0, 5)
        });
        var body = new ContentControl { Content = content, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        section.Children.Add(body);
        Transcript.Children.Add(CreateCard(section));
        return body;
    }

    /// <summary>Appends an introductory or local reminder message.</summary>
    private void AddSystemMessage(string text)
    {
        Transcript.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(2, 2, 2, 12)
        });
    }

    /// <summary>Wraps a chat message or tool action in a matching card.</summary>
    private Border CreateCard(UIElement content) => new()
    {
        Child = content,
        Background = (Brush)FindResource("Surface"),
        CornerRadius = new CornerRadius(9),
        Padding = new Thickness(11, 8, 11, 9),
        Margin = new Thickness(0, 0, 0, 8)
    };

    /// <summary>Follows the latest reply while the reader stays near the end of the conversation.</summary>
    private void TranscriptScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != TranscriptScroll)
        {
            return;
        }

        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
        {
            if (followTranscript)
            {
                TranscriptScroll.ScrollToEnd();
            }
        }
        else
        {
            followTranscript = TranscriptScroll.ScrollableHeight - e.VerticalOffset < 16;
        }
    }
}
