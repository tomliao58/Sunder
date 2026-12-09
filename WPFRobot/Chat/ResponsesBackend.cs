using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace WPFRobot.Chat;

/// <summary>Reads the OpenAI Responses API over HTTP and server-sent events.</summary>
internal sealed class ResponsesBackend(HttpClient http, string model, string apiKey) : IChatBackend
{
    private const string Instructions = """
        You are Sunder, a friendly desktop robot for a C# WPF course. Keep replies concise.
        If asked how to quit, explain that sending just "bye" or choosing "Exit Sunder" closes the app.
        Use Markdown for lists, inline code and fenced code blocks. Help in the user's language.
        Use desktop tools only when the user directly asks for an action. When the user requests a
        reminder, use start_timer with the duration in seconds and a short description. When the
        user requests Notepad or Calculator, use open_app. Report the result accurately. If a tool
        was cancelled or failed, do not try it again unless the user makes a new explicit request.
        """;

    private static readonly JsonElement ToolDefinitions = JsonDocument.Parse("""
        [
          {
            "type": "function",
            "name": "start_timer",
            "description": "Start a cancellable local countdown reminder.",
            "strict": true,
            "parameters": {
              "type": "object",
              "properties": {
                "seconds": { "type": "integer", "description": "Countdown duration from 1 to 86400 seconds." },
                "message": { "type": "string", "description": "The reminder text, up to 160 characters." }
              },
              "required": ["seconds", "message"],
              "additionalProperties": false
            }
          },
          {
            "type": "function",
            "name": "open_app",
            "description": "Ask the user for confirmation and open a supported Windows app.",
            "strict": true,
            "parameters": {
              "type": "object",
              "properties": { "app": { "type": "string", "enum": ["notepad", "calculator"] } },
              "required": ["app"],
              "additionalProperties": false
            }
          }
        ]
        """).RootElement;

    /// <summary>Sends the current session context and reads a single streamed response.</summary>
    public async Task<JsonElement[]> StreamAsync(
        IReadOnlyList<JsonElement> input, bool allowTools, Action<string> onText, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            model,
            instructions = Instructions,
            input,
            stream = true,
            store = false,
            include = new[] { "reasoning.encrypted_content" },
            tools = ToolDefinitions,
            tool_choice = allowTools ? "auto" : "none",
            parallel_tool_calls = false,
            max_output_tokens = 4096
        }), Encoding.UTF8, "application/json");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new ChatException(DescribeStatus(response.StatusCode));
            }

            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
            return await ReadEventsAsync(reader, onText, timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new ChatException("OpenAI took too long to reply. Try again.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            token.ThrowIfCancellationRequested();
            throw new ChatException("Sunder lost the connection to OpenAI. Check your connection and try again.");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ChatException("Sunder could not read the OpenAI response. Check the selected model and try again.");
        }
    }

    /// <summary>Dispatches text deltas and reads finalized output from the completion event.</summary>
    private static async Task<JsonElement[]> ReadEventsAsync(
        StreamReader reader, Action<string> onText, CancellationToken token)
    {
        var data = new StringBuilder();
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                var start = line.Length > 5 && line[5] == ' ' ? 6 : 5;
                data.Append(line.AsSpan(start)).Append('\n');
                continue;
            }

            if (line.Length != 0 || data.Length == 0)
            {
                continue;
            }

            if (data.ToString().Trim() == "[DONE]")
            {
                break;
            }

            using var json = JsonDocument.Parse(data.ToString());
            data.Clear();
            var message = json.RootElement;
            switch (message.GetProperty("type").GetString())
            {
                case "response.output_text.delta":
                case "response.refusal.delta":
                    onText(message.GetProperty("delta").GetString() ?? "");
                    break;
                case "response.completed":
                    // The final output includes finished calls and any reasoning items needed next turn.
                    return message.GetProperty("response").GetProperty("output")
                        .EnumerateArray().Select(item => item.Clone()).ToArray();
                case "response.incomplete":
                    throw new ChatException("OpenAI ended this reply early. Try a shorter request.");
                case "response.failed":
                case "error":
                    throw new ChatException("OpenAI reported an error while generating the reply. Try again.");
            }
        }

        throw new ChatException("The OpenAI stream ended before the reply was complete. Try again.");
    }

    /// <summary>Maps HTTP failures to actionable messages without exposing credentials.</summary>
    private static string DescribeStatus(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "OpenAI rejected the API key. Check OPENAI_API_KEY and restart Sunder.",
        HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
            "OpenAI could not access this model. Check your account and the model in appsettings.json.",
        HttpStatusCode.TooManyRequests => "OpenAI is rate-limiting this request or the account has reached its quota.",
        HttpStatusCode.BadRequest =>
            "OpenAI rejected the request. Check that the configured model supports Responses, streaming and function calling.",
        _ => $"OpenAI returned HTTP {(int)status}. Try again in a moment."
    };
}
