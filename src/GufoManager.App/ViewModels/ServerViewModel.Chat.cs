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
        _blind = null;
        BlindVoteOpen = false;
        _chat.Messages.Clear();
        ChatLines.Clear();
        ChatStatus = "";
    }

    // ---- Side-by-side compare: one prompt to this server and another running text server --------
    /// <summary>Set by the main window: the running text servers (this one included; it is left out here).</summary>
    public Func<IReadOnlyList<CompareTarget>>? CompareSources { get; set; }
    [ObservableProperty] private List<CompareTarget> _compareTargets = new();
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CompareChatCommand))] private CompareTarget? _compareWith;
    public bool CanCompare => CompareTargets.Count > 0;
    partial void OnCompareTargetsChanged(List<CompareTarget> value) => OnPropertyChanged(nameof(CanCompare));
    partial void OnChatInputChanged(string value) => CompareChatCommand.NotifyCanExecuteChanged();
    partial void OnChatBusyChanged(bool value) => CompareChatCommand.NotifyCanExecuteChanged();

    /// <summary>The other running text servers; called on the poll, so the list changes only when they do.</summary>
    public void RefreshCompareTargets()
    {
        var now = (CompareSources?.Invoke() ?? Array.Empty<CompareTarget>()).Where(t => t.Port != Profile.Port).ToList();
        if (now.SequenceEqual(CompareTargets)) return;
        CompareTargets = now;
        CompareWith = now.FirstOrDefault(t => t.Port == CompareWith?.Port) ?? now.FirstOrDefault();
        CompareChatCommand.NotifyCanExecuteChanged();
    }

    private bool CanCompareChat() => CanSendChat() && CompareWith is not null;

    // ---- 0.54.0: blind A/B: the answers as "A" and "B", who and how fast hidden until a vote ----
    /// <summary>Compare blind: answers shown as A and B in a random order, names and speed hidden until you pick one.</summary>
    [ObservableProperty] private bool _blindCompare;
    [ObservableProperty] private bool _blindVoteOpen;
    private readonly BlindTally _blindTally = new();
    /// <summary>The waiting vote: the two placeholder lines and the named answers they stand for (A first).</summary>
    private (ChatLine LineA, ChatLine LineB, ChatLine A, ChatLine B, string NameA, string NameB)? _blind;

    [RelayCommand]
    private void VoteBlind(string? choice)
    {
        if (_blind is not { } b) return;
        _blindTally.Vote(choice ?? "same", b.NameA, b.NameB);
        Reveal();
        var picked = choice switch { "A" => $"You picked A: {b.NameA}.", "B" => $"You picked B: {b.NameB}.", _ => "You found them about the same." };
        ChatStatus = $"{picked} {_blindTally.Summary()}";
    }

    /// <summary>Puts the names and numbers back on the two answers ("A: Coding (qwen4...)").</summary>
    private void Reveal()
    {
        if (_blind is not { } b) return;
        _blind = null;
        BlindVoteOpen = false;
        int ia = ChatLines.IndexOf(b.LineA), ib = ChatLines.IndexOf(b.LineB);
        if (ia >= 0) ChatLines[ia] = b.A with { Who = "A: " + b.A.Who };
        if (ib >= 0) ChatLines[ib] = b.B with { Who = "B: " + b.B.Who };
    }

    /// <summary>
    /// Sends the message to both servers at the same time, as a one-off question (not part of the chat so far), and
    /// shows both answers with their tokens, time and tokens/s.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCompareChat))]
    private async Task CompareChatAsync()
    {
        if (CompareWith is not { } other) return;
        var self = new CompareTarget(Profile.Name, BaseUrl, ServedModel.Length > 0 ? ServedModel : "", Profile.Port);
        var text = ChatInput.Trim();
        ChatInput = "";
        Reveal();   // an earlier blind pair nobody voted on is shown, not counted
        bool blind = BlindCompare;
        ChatLines.Add(new ChatLine("You, to both", text, "A one-off question: neither server sees the chat so far" +
                                                         (blind ? ". Blind: the answers come back as A and B" : "")));
        ChatBusy = true;
        ChatStatus = $"Waiting for {self.Name} and {other.Name}...";
        _chatCancel = new CancellationTokenSource();
        var ct = _chatCancel.Token;
        _host.Usage.OwnBusy(self.Port);
        _host.Usage.OwnBusy(other.Port);
        try
        {
            var answers = await Task.WhenAll(AskOnceAsync(self, text, ct), AskOnceAsync(other, text, ct));
            // B2: an answer that failed would give away which server it was: show both as usual, no vote.
            if (blind && answers.Any(a => a.Text.StartsWith("No answer: ", StringComparison.Ordinal)))
            {
                foreach (var a in answers) ChatLines.Add(a);
                ChatStatus = "One server didn't answer, so this round isn't blind and isn't counted.";
            }
            else if (blind)
            {
                bool selfFirst = BlindTally.FirstIsA();
                var (a, b) = selfFirst ? (answers[0], answers[1]) : (answers[1], answers[0]);
                var (nameA, nameB) = selfFirst ? (self.Name, other.Name) : (other.Name, self.Name);
                // Both arrive together (WhenAll) and without tokens or time, so nothing but the text gives them away.
                var lineA = new ChatLine("Answer A", a.Text, "", a.Reasoning);
                var lineB = new ChatLine("Answer B", b.Text, "", b.Reasoning);
                ChatLines.Add(lineA);
                ChatLines.Add(lineB);
                _blind = (lineA, lineB, a, b, nameA, nameB);
                BlindVoteOpen = true;
                ChatStatus = "Which answer is better? Pick one to see who gave which.";
            }
            else
            {
                foreach (var a in answers) ChatLines.Add(a);
                ChatStatus = "";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { ChatStatus = "Stopped. (The servers may finish their answers anyway.)"; }
        finally
        {
            _host.Usage.OwnDone(self.Port);
            _host.Usage.OwnDone(other.Port);
            ChatBusy = false;
            _chatCancel.Dispose();
            _chatCancel = null;
        }
    }

    private static async Task<ChatLine> AskOnceAsync(CompareTarget t, string text, CancellationToken ct)
    {
        try
        {
            // Asked each time: a card shows a model name, the server wants the id it serves.
            var model = await TestChat.ServedModelAsync(t.BaseUrl, ct) ?? t.Model;
            var reply = await new TestChat().SendAsync(t.BaseUrl, model, text, ct: ct);
            return new ChatLine($"{t.Name} ({ShortModel(model)})", reply.Text.Length > 0 ? reply.Text : "(an empty answer)", reply.Describe(), reply.Reasoning);
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or System.Text.Json.JsonException
                                  || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return new ChatLine(t.Name, "No answer: " + ErrorHints.Explain(e), "");
        }
    }
}

/// <summary>A running text server the test chat can compare with: its name, address, model and port.</summary>
public sealed record CompareTarget(string Name, string BaseUrl, string Model, int Port)
{
    public override string ToString() => Model.Length > 0 ? $"{Name} ({Path.GetFileNameWithoutExtension(Model)})" : Name;
}

/// <summary>One message in the test chat: who, the text, and a grey line (tokens and time) under a reply.</summary>
public sealed record ChatLine(string Who, string Text, string Detail, string? Reasoning = null)
{
    public bool HasDetail => Detail.Length > 0;
    public bool HasReasoning => Reasoning is { Length: > 0 };
}
