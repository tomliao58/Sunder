# Sunder

![Sunder raises its hand, salutes, and returns to its standing pose after a double-click](docs/sunder-salute.gif)

Sunder is a floating Windows desktop robot based on the bot from [Learn C# Basics by Building Your Own Bot (ChatGPT enabled)](https://www.udemy.com/course/learn-csharp-basics-by-building-your-own-bot/).

The original course project used .NET 6 and the OpenAI Chat Completions API. This repository contains the refactored version for .NET 10 WPF, which uses the OpenAI Responses API through `HttpClient` and `System.Text.Json`.

Click the floating character to open chat, watch a reply stream in, set a local reminder, or open a Windows app with your approval.

## Run on Windows

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (10.0.103 or later within the .NET 10 feature bands). From the repository root, run:

```powershell
dotnet build WPFRobot.slnx
dotnet run --project WPFRobot/WPFRobot.csproj -- --demo
```

Open `WPFRobot.slnx` in Visual Studio with the .NET desktop development workload, or open this folder with the [VS Code C# extension](https://code.visualstudio.com/docs/languages/csharp) and choose **Sunder (Demo Mode)** in Run and Debug.

### Try Demo Mode

With no API key configured, Sunder opens in **Demo Mode** automatically. The `--demo` flag forces offline mode even when a key is set. Drag Sunder to move it, or double-click to watch it raise its hand, salute, and return to its standing pose.

- Click Sunder or use **Show Chat** and **Hide Chat** in its right-click menu. The greeting types itself out when you open chat for the first time.
- Drag either marked corner on the panel’s outer edge to resize chat. The panel remembers its size until Sunder exits.
- Use **Pinned** in the chat header or **Always on top** in the right-click menu to toggle pinning.
- Send `bye` by itself or choose **Exit Sunder** in the right-click menu to close the app. Sunder handles `bye` locally.

1. Choose **C# example** to see streamed text turn into Markdown with an inline code sample, a list, and a fenced block with **Copy**. Select **Stop** while text is arriving to cancel generation.
2. Choose **10-second timer**, or type “Sunder, remind me to check the build in ten seconds.” Hide chat and watch for the light and reminder beside Sunder. Start another timer and use **Cancel timer** to try cancellation.
3. Choose **Notepad** or **Calculator** to try the confirmation card. Choose **Cancel** to decline or the **Open** button to launch the named app.

### Use your OpenAI API key

Create an API key in your [OpenAI API account](https://platform.openai.com/api-keys). In PowerShell 7, enter it at the masked prompt and launch Sunder from the same terminal:

```powershell
$env:OPENAI_API_KEY = Read-Host 'OpenAI API key' -MaskInput
dotnet run --project WPFRobot/WPFRobot.csproj
```

Keep your key in the process environment. The only setting in `appsettings.json` is `model`. Change it to a model your OpenAI project can access that supports Responses, streaming, and function calling. In a ZIP release, edit `appsettings.json` beside `WPFRobot.exe`. Restart Sunder to apply changes. For debugging, launch your editor from the terminal where you set the key.

Each API request sends the current conversation to OpenAI with `store: false`. Sunder keeps messages and tool results in memory until exit. Demo Mode uses a scripted reply and the same local timer and app approval path.

## Teach it in an hour

| Time | Walkthrough |
| --- | --- |
| 0–10 min | Run Demo Mode and try chat, Markdown, and Stop. |
| 10–30 min | Follow [ResponsesBackend.cs](WPFRobot/Chat/ResponsesBackend.cs) from the JSON POST to the text deltas and completed response. |
| 30–50 min | Follow [ChatSession.cs](WPFRobot/Chat/ChatSession.cs) and [DesktopTools.cs](WPFRobot/Chat/DesktopTools.cs) from a `function_call` through validation and local execution to `function_call_output` with the original `call_id`. |
| 50–60 min | Compare the timer’s immediate “started” result with its later local alert. Confirm and cancel an app launch and inspect the different replies. |

When a reply stops after a tool round, **Retry reply** continues from the recorded results with tool calling disabled for that retry. To request a new action, send a new message. See the [OpenAI streaming guide](https://developers.openai.com/api/docs/guides/streaming-responses) and [function calling guide](https://developers.openai.com/api/docs/guides/function-calling).

## Package Windows releases

From the repository root, run the PowerShell script to create both self-contained ZIPs:

```powershell
.\scripts\Publish-Windows.ps1
# Or build just one architecture
.\scripts\Publish-Windows.ps1 -Runtime win-arm64
```

The output is `artifacts/Sunder-win-x64.zip` and `artifacts/Sunder-win-arm64.zip`. Extract the ZIP for your PC and run `Sunder/WPFRobot.exe` inside it. The bundled .NET Desktop Runtime lets the app run without a separate .NET installation. Launch with `--demo` to force Demo Mode.

## Artwork and third-party notices

The Sunder character images and app icon were generated with ChatGPT or Codex. The salute GIF was recorded from the running app.

Sunder uses Markdig to parse Markdown. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for the license notice included with the Windows ZIPs.
