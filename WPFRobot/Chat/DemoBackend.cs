using System.Text.Json;
using System.Text.RegularExpressions;

namespace WPFRobot.Chat;

/// <summary>Plays scripted conversations using the same response items as the online backend.</summary>
internal sealed class DemoBackend : IChatBackend
{
    internal const string MarkdownPrompt = "Show me a C# example.";
    internal const string TimerPrompt = "Sunder, remind me to check the build in ten seconds.";
    internal const string NotepadPrompt = "Open Notepad.";
    internal const string CalculatorPrompt = "Open Calculator.";

    /// <summary>Streams a sample reply or produces a local function call for a preset prompt.</summary>
    public async Task<JsonElement[]> StreamAsync(
        IReadOnlyList<JsonElement> input, bool allowTools, Action<string> onText, CancellationToken token)
    {
        await Task.Delay(450, token);
        var last = input[^1];
        string reply;
        if (last.TryGetProperty("type", out var type) && type.GetString() == "function_call_output")
        {
            var result = JsonSerializer.Deserialize<ToolResult>(last.GetProperty("output").GetString()!)!;
            reply = result.Status == "started"
                ? $"**Timer started.** {result.Message} You can close this panel while it counts down."
                : result.Message;
        }
        else
        {
            var prompt = last.GetProperty("content").GetString()!.TrimEnd('.', '!', '?');
            switch (prompt.ToLowerInvariant())
            {
                case "sunder, remind me to check the build in ten seconds" when allowTools:
                    return [Call("start_timer", new { seconds = 10, message = "Check the build" })];
                case "open notepad" when allowTools:
                    return [Call("open_app", new { app = "notepad" })];
                case "open calculator" when allowTools:
                    return [Call("open_app", new { app = "calculator" })];
                case "show me a c# example":
                    reply = """
                        Here’s a quick C# example that prints a greeting.

                        - Change the value of `name` to personalize it.
                        - Select **Copy** to take the snippet into your editor.

                        ```csharp
                        var name = "Sunder";
                        Console.WriteLine($"Hello, {name}!");
                        ```
                        """;
                    break;
                default:
                    reply = "I’m running **Demo Mode**. Try **C# example**, **10-second timer**, " +
                        "**Notepad**, or **Calculator** above the input box.";
                    break;
            }
        }

        foreach (Match chunk in Regex.Matches(reply, @"\S+\s*"))
        {
            await Task.Delay(32, token);
            onText(chunk.Value);
        }

        return [JsonSerializer.SerializeToElement(new { type = "message", role = "assistant" })];
    }

    /// <summary>Creates a function call with a unique ID and JSON-encoded arguments.</summary>
    private static JsonElement Call(string name, object args) => JsonSerializer.SerializeToElement(new
    {
        type = "function_call",
        call_id = $"demo_{Guid.NewGuid():N}",
        name,
        arguments = JsonSerializer.Serialize(args)
    });
}
