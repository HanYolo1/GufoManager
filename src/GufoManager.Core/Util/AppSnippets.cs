namespace GufoManager.Core.Util;

/// <summary>
/// Ready-to-paste connection settings for the apps on the Connect apps page. Only formats whose
/// shape is known are written as config (Continue's config.yaml, environment variables); for apps
/// set up in a dialog (VS Code, Hermes) the values are listed in the order the dialog asks.
/// </summary>
public static class AppSnippets
{
    public const string ApiKey = "none";

    /// <summary>VS Code: Chat: Manage Language Models → Custom Endpoint asks for these.</summary>
    public static string VsCode(string baseUrl, string model) =>
        $"Base URL: {baseUrl}\r\nModel: {model}\r\nAPI key: {ApiKey}\r\nTool calling: on";

    /// <summary>Hermes: "hermes model" → Custom endpoint asks for the URL, then lists the models.</summary>
    public static string Hermes(string baseUrl, string model) =>
        $"Endpoint URL: {baseUrl}\r\nModel: {model}\r\nAPI key: {ApiKey}";

    /// <summary>A model entry for Continue's config.yaml (under "models:").</summary>
    public static string Continue(string baseUrl, string model) =>
        "models:\r\n" +
        $"  - name: {model} (Gufo)\r\n" +
        "    provider: openai\r\n" +
        $"    model: {model}\r\n" +
        $"    apiBase: {baseUrl}\r\n" +
        $"    apiKey: {ApiKey}\r\n" +
        "    roles:\r\n" +
        "      - chat\r\n" +
        "      - edit\r\n" +
        "      - apply\r\n" +
        "    capabilities:\r\n" +
        "      - tool_use";

    /// <summary>The usual OpenAI-compatible environment variables, as PowerShell lines.</summary>
    public static string EnvironmentVariables(string baseUrl, string model) =>
        $"$env:OPENAI_BASE_URL = \"{baseUrl}\"\r\n$env:OPENAI_API_KEY = \"{ApiKey}\"\r\n$env:OPENAI_MODEL = \"{model}\"";
}
