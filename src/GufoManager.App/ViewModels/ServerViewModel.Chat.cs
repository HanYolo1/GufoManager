using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>A server card's test chat: a quick conversation with the server.</summary>
public sealed partial class ServerViewModel
{
    // ---- Test chat: a quick conversation with this server -------------------------------
    private readonly TestChat _chat = new();
    private CancellationTokenSource? _chatCancel;
    public ObservableCollection<ChatLine> ChatLines { get; } = new();
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SendChatCommand))] private string _chatInput = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SendChatCommand)), NotifyCanExecuteChangedFor(nameof(StopChatCommand))] private bool _chatBusy;
    [ObservableProperty] private string _chatStatus = "";

    private bool CanSendChat() => !ChatBusy && ChatInput.Trim().Length > 0 && State == ServerState.Running && IsText;

    [RelayCommand(CanExecute = nameof(CanSendChat))]
    private async Task SendChatAsync()
    {
        var text = ChatInput.Trim();
        ChatInput = "";
        ChatLines.Add(new ChatLine("You", text, ""));
        ChatBusy = true;
        ChatStatus = "Waiting for the answer...";
        _chatCancel = new CancellationTokenSource();
        _host.Usage.OwnBusy(Profile.Port);
        try
        {
            var model = ServedModel.Length > 0 ? ServedModel : await TestChat.ServedModelAsync(BaseUrl) ?? Profile.Model;
            var reply = await _chat.SendAsync(BaseUrl, model, text, ct: _chatCancel.Token);
            ChatLines.Add(new ChatLine(Profile.Kind == ServerKind.Llm ? ShortModel(model) : "Server",
                reply.Text.Length > 0 ? reply.Text : "(an empty answer)", reply.Describe(), reply.Reasoning));
            ChatStatus = "";
        }
        catch (OperationCanceledException) when (_chatCancel.IsCancellationRequested) { ChatStatus = "Stopped. (The server may finish the answer anyway.)"; }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            ChatStatus = "No answer: " + ErrorHints.Explain(e);
        }
        finally
        {
            _host.Usage.OwnDone(Profile.Port);
            ChatBusy = false;
            _chatCancel.Dispose();
            _chatCancel = null;
        }
    }

    private static string ShortModel(string m) => Path.GetFileNameWithoutExtension(m) is { Length: > 0 } n ? n : m;

    private bool CanStopChat() => ChatBusy;
    [RelayCommand(CanExecute = nameof(CanStopChat))] private void StopChat() => _chatCancel?.Cancel();

    [RelayCommand]
    private void NewChat()
    {
        _chatCancel?.Cancel();
        _chat.Messages.Clear();
        ChatLines.Clear();
        ChatStatus = "";
    }
}

/// <summary>One message in the test chat: who, the text, and a grey line (tokens and time) under a reply.</summary>
public sealed record ChatLine(string Who, string Text, string Detail, string? Reasoning = null)
{
    public bool HasDetail => Detail.Length > 0;
    public bool HasReasoning => Reasoning is { Length: > 0 };
}
