using System.Text.Json;

namespace WPFRobot.Chat;

/// <summary>Streams display text and returns complete Responses items in order.</summary>
internal interface IChatBackend
{
    /// <summary>Produces one response from the supplied conversation and tool results.</summary>
    Task<JsonElement[]> StreamAsync(
        IReadOnlyList<JsonElement> input, bool allowTools, Action<string> onText, CancellationToken token);
}

/// <summary>Describes a finished function call and the ID needed to answer it.</summary>
internal sealed record ToolCall(string Id, string Name, string Arguments);

/// <summary>Reports a chat error that can be displayed directly in the panel.</summary>
internal sealed class ChatException(string message) : Exception(message);

/// <summary>Keeps one conversation and connects the model to the local desktop tools.</summary>
internal sealed class ChatSession(IChatBackend backend, DesktopTools tools)
{
    private readonly List<JsonElement> history = [];
    private bool toolResultsRecorded;

    /// <summary>Gets whether the last message can resume from the current conversation history.</summary>
    public bool CanRetry { get; private set; }

    /// <summary>Streams a user turn, including round trips for any requested desktop actions.</summary>
    /// <param name="message">The new user message, or null to retry the last reply.</param>
    /// <param name="onText">Receives incremental plain-text fragments on the caller's context.</param>
    /// <param name="token">Stops streaming or cancels an outstanding approval.</param>
    public async Task ReplyAsync(string? message, Action<string> onText, CancellationToken token)
    {
        if (message is not null)
        {
            history.Add(JsonSerializer.SerializeToElement(new { role = "user", content = message }));
            tools.StartTurn();
            toolResultsRecorded = false;
        }
        else if (!CanRetry)
        {
            return;
        }

        CanRetry = true;
        var allowTools = message is not null || !toolResultsRecorded;
        var hasText = false;
        for (var round = 0; round < 8; round++)
        {
            token.ThrowIfCancellationRequested();
            var firstDelta = true;
            var output = await backend.StreamAsync(history, allowTools, delta =>
            {
                if (firstDelta && hasText)
                {
                    onText("\n\n");
                }

                firstDelta = false;
                hasText = true;
                onText(delta);
            }, token);
            var calls = output.Where(item => item.GetProperty("type").GetString() == "function_call")
                .Select(item => new ToolCall(
                    item.GetProperty("call_id").GetString()!,
                    item.GetProperty("name").GetString()!,
                    item.GetProperty("arguments").GetString()!))
                .DistinctBy(call => call.Id)
                .ToArray();

            if (calls.Length == 0)
            {
                history.AddRange(output);
                CanRetry = false;
                return;
            }

            if (!allowTools)
            {
                throw new ChatException("Ask Sunder again if you want to start another action.");
            }

            var results = new List<JsonElement>(calls.Length);
            foreach (var call in calls)
            {
                var result = await tools.ExecuteAsync(call, token);
                results.Add(JsonSerializer.SerializeToElement(new
                {
                    type = "function_call_output",
                    call_id = call.Id,
                    output = JsonSerializer.Serialize(result)
                }));
            }

            // Checkpoint the complete call/result pair before contacting the model again.
            history.AddRange(output);
            history.AddRange(results);
            toolResultsRecorded = true;
        }

        throw new ChatException("Sunder reached the tool limit for this reply.");
    }
}
