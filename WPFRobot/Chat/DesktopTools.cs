using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace WPFRobot.Chat;

/// <summary>Reports the outcome of a local desktop action to the model.</summary>
internal sealed record ToolResult(string Status, string Message);

/// <summary>Validates model arguments and runs the two supported desktop actions.</summary>
internal sealed class DesktopTools(
    Func<int, string, ToolResult> startTimer,
    Func<string, CancellationToken, Task<bool>> confirmOpen)
{
    private readonly Dictionary<string, ToolResult> callResults = [];
    private readonly Dictionary<(string Tool, string Value, int Seconds), ToolResult> actionResults = [];

    /// <summary>Starts a fresh set of results for a new user message.</summary>
    public void StartTurn()
    {
        callResults.Clear();
        actionResults.Clear();
    }

    /// <summary>Executes a validated function call once, even if a reply is retried.</summary>
    public async Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken token)
    {
        if (callResults.TryGetValue(call.Id, out var saved))
        {
            return saved;
        }

        ToolResult result;
        try
        {
            using var arguments = JsonDocument.Parse(call.Arguments);
            var args = arguments.RootElement;
            if (args.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException();
            }

            result = call.Name switch
            {
                "start_timer" => StartTimer(args, token),
                "open_app" => await OpenAppAsync(args.GetProperty("app").GetString(), token),
                _ => new("failed", "This tool is unavailable.")
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            result = new("failed", "The tool arguments were invalid.");
        }

        callResults.Add(call.Id, result);
        return result;
    }

    /// <summary>Checks the countdown duration and label before starting the timer.</summary>
    private ToolResult StartTimer(JsonElement args, CancellationToken token)
    {
        var duration = args.GetProperty("seconds");
        var message = args.GetProperty("message").GetString()?.Trim();
        if (duration.ValueKind != JsonValueKind.Number || !duration.TryGetInt32(out var seconds) ||
            seconds is < 1 or > 86400 || string.IsNullOrWhiteSpace(message) || message.Length > 160)
        {
            return new("failed", "Provide 1 to 86400 whole seconds and a reminder of 1 to 160 characters.");
        }

        var key = ("start_timer", message, seconds);
        if (!actionResults.TryGetValue(key, out var result))
        {
            result = token.IsCancellationRequested
                ? new("cancelled", "The reply was stopped.")
                : startTimer(seconds, message);
            actionResults.Add(key, result);
        }

        return result;
    }

    /// <summary>Asks for approval and launches a Windows app using its fixed identifier.</summary>
    private async Task<ToolResult> OpenAppAsync(string? app, CancellationToken token)
    {
        if (app is not ("notepad" or "calculator"))
        {
            return new("failed", "Supported apps are Notepad and Calculator.");
        }

        var key = ("open_app", app, 0);
        if (actionResults.TryGetValue(key, out var result))
        {
            return result;
        }

        var name = app == "notepad" ? "Notepad" : "Calculator";
        var executable = app == "notepad" ? "notepad.exe" : "calc.exe";
        try
        {
            token.ThrowIfCancellationRequested();
            var confirmed = await confirmOpen(name, token);
            token.ThrowIfCancellationRequested();
            if (!confirmed)
            {
                result = new("cancelled", $"The user cancelled opening {name}.");
            }
            else
            {
                var path = Path.Combine(Environment.SystemDirectory, executable);
                using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                result = new("opened", $"Windows accepted the request to open {name}.");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            result = new("cancelled", $"The user stopped the request to open {name}.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            result = new("failed", $"Windows could not open {name}.");
        }

        actionResults.Add(key, result);
        return result;
    }
}
