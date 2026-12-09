using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using WPFRobot.Chat;

namespace WPFRobot;

/// <summary>Starts Sunder in API mode or the offline demonstration.</summary>
public partial class App : Application
{
    private readonly HttpClient http = new();

    /// <summary>Loads the model setting and selects the chat backend for this session.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY")?.Trim();
        var requestedDemo = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
        IChatBackend backend = new DemoBackend();
        var mode = "Demo Mode";
        string? startupNotice = null;

        if (!requestedDemo && !string.IsNullOrEmpty(key))
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
                using var settings = JsonDocument.Parse(File.ReadAllText(path));
                if (settings.RootElement.ValueKind != JsonValueKind.Object ||
                    !settings.RootElement.TryGetProperty("model", out var value) ||
                    value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
                {
                    throw new JsonException("Set a model ID in appsettings.json.");
                }

                var model = value.GetString()!.Trim();
                backend = new ResponsesBackend(http, model, key);
                mode = $"OpenAI · {model}";
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                startupNotice = "Check the model setting in appsettings.json, then restart to use OpenAI.";
            }
        }

        MainWindow = new MainWindow(backend, mode, startupNotice);
        MainWindow.Show();
    }

    /// <summary>Releases the HTTP client when Sunder exits.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        http.Dispose();
        base.OnExit(e);
    }
}
