using System.Windows;
using System.Windows.Threading;
using Jarvis.Core;
using Jarvis.Speech;

namespace Jarvis.App;

/// Puts the parts together.
internal sealed class Host : IDisposable
{
    private readonly Application app;
    private readonly SettingsStore settings;
    private readonly Session session = new();
    private readonly Gate gate = new();
    private readonly McpServer server = new();
    private readonly Takeover takeover;
    private readonly string? data;
    private Agent? agent;
    private string? lastAnswer;
    private BarWindow? bar;
    private Tray? tray;
    private Hotkey? hotkey;
    private Watch? watch;
    private SettingsWindow? window;
    private ModelStore? models;
    private Microphone? microphone;
    private HoldToTalk? talk;
    private Recognizer? speech;
    private Task? loading;
    private ReplyVoice? voice;
    private SpokenReplies? replies;
    private PhoneServer? phone;
    private Routines? routines;
    private AgentJobs? jobs;
    private LiveGuide? live;
    private ReactionLog? reactions;
    private Scheduler? tasks;
    private ShortcutBook? shortcuts;
    private StayAwake? awake;
    private readonly DispatcherTimer waiting = new() { Interval = TimeSpan.FromSeconds(2) };
    private Pointer? pointer;
    private readonly Sounds sounds = new();
    private readonly IKeyStore keys;
    private bool isOver;

    public Host(Application app, string? data)
    {
        (this.app, this.data) = (app, data);
        keys = data is null ? new Credentials() : new KeysInMemory();   // tests leave the user's keys alone
        settings = new(data);
        takeover = new(gate);
    }

    /// `isQuiet`: started by Windows, so nobody has asked for the bar yet.
    public void Start(bool isQuiet)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        // A mistake in Jarvis must never leave it acting unwatched, nor take it away without a word.
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            agent?.Stop();
            session.Reply = $"Something went wrong inside Jarvis ({e.Exception.GetType().Name}), so I stopped. You can ask again.";
        };
        var local = data ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jarvis");
        var work = Path.Combine(local, "work");
        models = new(Path.Combine(local, "models"));
        bar = new(session) { Place = settings.Now.BarPlace };
        watch = new(takeover);
        var machine = new WindowsMachine { StepAside = bar.StepAside, ReleaseKeyboard = bar.GiveBackKeyboard };
        var tools = new Tools(machine, session, settings, takeover) { CanNoticeUser = watch.Works, IsFromPhone = () => phone?.IsPhonesTurn == true };
        agent = new(session, settings, server, gate, work) { Prompt = () => Core.Prompt.Text, Look = tools.Look, Keys = keys };
        routines = new(settings.Folder);
        agent.Use(tools, routines, () => machine.Front()?.App, () => phone?.IsPhonesTurn == true);
        agent.Told += takeover.Disarm;
        jobs = new(settings, keys, Path.Combine(local, "jobs"));
        jobs.Changed += () => bar.Show(jobs);
        jobs.Ended += job => Announce(job.Ending, job.Phone);
        tools.Jobs = jobs;
        tools.Phone = () => phone?.AskingPhone;
        agent.News = jobs.News;
        pointer = new() { IsBusy = () => session.IsWorking || session.IsSpeaking, Now = async e => await machine.Now(e, CancellationToken.None) };
        tools.Point = pointer.Show;
        watch.Clicked += at => app.Dispatcher.BeginInvoke(() => pointer.Clicked(at));
        watch.Scrolled += () => app.Dispatcher.BeginInvoke(pointer.Scrolled);
        announcing.Tick += (_, _) => AnnounceNext();
        reactions = new(settings, keys, settings.Folder);
        tools.Reactions = reactions;
        agent.Learned = () => (reactions.Instructions, reactions.Version);
        agent.KnowsBetter = reactions.KnowsBetter;
        agent.Repeated += reactions.Repeated;
        agent.Extra = text =>
        {
            var length = reactions.Length.Choose(text);
            reactions.WillReply(length);
            return ReplyLength.Note(length);
        };
        agent.Told += () => reactions.Finished(isOk: true);
        agent.Finished += () => reactions.Finished(session.Phase.Kind != PhaseKind.Error);
        awake = new(settings, on => Power.Hold("mode", on), Power.Now);
        awake.Changed += bar.ShowAside;
        awake.Ended += why => Announce(why);
        bar.Aside = () => awake.Label;
        tasks = new(settings, new()
        {
            Look = place => LookAt(machine, place),
            Ask = (question, instructions) => ClaudeRun.Ask(question, isSmall: true, Path.Combine(local, "ask"), settings.Now, keys, CancellationToken.None, TimeSpan.FromSeconds(60), instructions),
            IsLocked = () => Power.IsLocked,
            IsFree = () => !session.IsWorking && !session.IsListening && !session.IsSpeaking && !agent.IsBusy && announcements.Count == 0,
            IsUserBusy = () => !takeover.IsQuietFor(Scheduler.HandsOff),
            Announce = Announce,
            HoldAwake = on => Power.Hold("tasks", on),
            Power = Power.Now,
            Perform = Perform,
            StopWork = Stop,
        }, settings.Folder)
        {
            Confirm = async (question, pass) => { takeover.Disarm(); bar.Open(toType: false); return await session.Confirm(question, pass); },
            Phone = () => phone?.AskingPhone,
        };
        shortcuts = new(settings, tasks);
        (tools.Tasks, tools.Shortcuts, tools.Awake) = (tasks, shortcuts, awake);
        waiting.Tick += (_, _) => { awake.Look(); _ = tasks.Step(); };
        waiting.Start();
        server.List = () => ToolCatalog.List(reactions.Tools);
        // The tools belong to the thread of the bar, and each call to the request that is under way when it comes in.
        server.Call = (name, arguments, key, id) => app.Dispatcher.InvokeAsync(() => server.IsCurrent(key) ? tools.Call(name, arguments, agent.Pass, id) : throw new StoppedException()).Task.Unwrap();
        server.Start();
        agent.Finished += () => takeover.IsWorking = false;
        takeover.Taken += isStop => app.Dispatcher.BeginInvoke(() =>
        {
            talk?.Cancel();
            replies?.Stop();
            if (!agent.IsBusy && !session.IsWorking) return;
            if (isStop) jobs.CancelAll();   // Esc Esc means everything, like "stop"
            agent.Stop();
            session.Reply = isStop ? "Stopped." : "You took over, so I stopped.";
            bar.Open(toType: false);
        });
        microphone = new();
        talk = new(session, microphone, () => speech);
        talk.Heard += text => { phone?.AskedAtPc(); Ask(text); };
        talk.Listens += isOn => { if (settings.Now.ListeningSounds) sounds.Chime(isOn); };
        watch.Tab += () => app.Dispatcher.BeginInvoke(() => { if (session.Confirmation is { } asked) session.Decide(asked.Id, true); });
        session.Changed += () => watch.TabIsYes = session.Confirmation is not null;
        watch.Talk += happened => app.Dispatcher.BeginInvoke(() =>
        {
            switch (happened)
            {
                case Watch.TalkKeyEvent.Down: replies?.Stop(); bar.Open(toType: false); talk.Pressed(); break;
                case Watch.TalkKeyEvent.Up: _ = talk.Released(); break;
                default: talk.OtherKey(); break;
            }
        });
        ApplyTalk(settings.Now);
        voice = new(Say);
        voice.Speaking += _ => app.Dispatcher.BeginInvoke(() => session.IsSpeaking = voice.IsSpeaking);
        replies = new(voice, settings);
        agent.Answered += reply => { if (reply.Length > 0 && session.Phase.Kind != PhaseKind.Error) lastAnswer = reply; };
        agent.Answered += reply => { if (phone?.IsPhonesTurn != true) replies.Answered(reply); };   // a phone's answer is for the phone
        session.Changed += () => phone?.Publish(session);
        ApplyPhone(settings.Now);
        // Esc anywhere silences a voice at once; a second one stops the rest as before.
        watch.Escaped += () => app.Dispatcher.BeginInvoke(() => replies.Stop());
        live = new(session, machine.Capture) { IsLocked = () => Power.IsLocked };
        bar.Asked += text => { session.Heard = ""; phone?.AskedAtPc(); if (LiveGuide.Question(text) is { } question) _ = WatchLive(question); else Ask(text); };
        bar.Stopped += Stop;
        bar.WantsSettings += OpenSettings;
        tray = new(OpenBar, OpenSettings, Stop, app.Shutdown);
        SettingsFile.Voices = Voices;
        hotkey = new();
        hotkey.Pressed += () => { bar.Toggle(); agent.WarmUp(); };
        if (hotkey.Set(settings.Now.Shortcut) is { } problem) tray.Tell("The shortcut doesn't work", problem);
        settings.Changed += (before, now) =>
        {
            bar.Place = now.BarPlace;
            if (before.StartsWithWindows != now.StartsWithWindows && data is null) Startup.Set(now.StartsWithWindows);
            if (before.Shortcut != now.Shortcut && hotkey.Set(now.Shortcut) is { } taken) tray?.Tell("The shortcut doesn't work", taken);
            if (before.HoldToTalk != now.HoldToTalk || before.TalkKey != now.TalkKey) ApplyTalk(now);
            if (!now.SpeaksReplies) replies?.Stop();
            if (before.Voice != now.Voice && !Jarvis.Speech.NaturalVoice.Is(now.Voice) || before.SpeaksReplies && !now.SpeaksReplies) LetNaturalVoiceGo();
            if (before.PhoneLink != now.PhoneLink) { ApplyPhone(now); ApplyTalk(now); }
        };
        if (isQuiet) return;
        OpenBar();
        _ = Greet();
    }

    /// Says at once if something is missing, instead of with the first request.
    private async Task Greet()
    {
        var state = await Task.Run(() => ClaudeCode.Check(ClaudeCode.Find(settings.Now.ClaudePath)));
        if (state is ClaudeCode.State.SignedOut && settings.Now.Provider != Provider.Claude) state = ClaudeCode.State.Ready;   // another service has a key of its own
        if (session.IsWorking || session.Reply.Length > 0) return;
        session.Reply = state switch
        {
            ClaudeCode.State.Missing => ClaudeCode.Missing,
            ClaudeCode.State.SignedOut => ClaudeCode.SignedOut,
            _ when !settings.Now.HasSeenWelcome => $"Hi! Press {KeyCombo.Parse(settings.Now.Shortcut)} any time and ask me something.",
            _ => "",
        };
        if (state is ClaudeCode.State.Ready) settings.Change(s => s with { HasSeenWelcome = true });
    }

    /// Stop, from the bar or the icon: also what is being said or understood.
    private void Stop()
    {
        if (session.IsWorking) jobs?.CancelAll();   // stopping in the middle of something means everything
        pointer?.Clear();
        talk?.Cancel();
        replies?.Stop();
        agent?.Stop();
    }

    /// "/live Where is the export button?", typed at the PC and nowhere else.
    private async Task WatchLive(string question)
    {
        if (session.IsWorking || agent!.IsBusy) { session.Reply = "Let Jarvis finish first, or press Esc twice, then ask again."; return; }
        replies?.Stop();
        pointer?.Clear();
        takeover.Forget();
        takeover.IsWorking = true;   // so Esc Esc ends it
        var pass = gate.Pass;
        try { await live!.Run(question, pass); }
        finally { if (!agent.IsBusy) takeover.IsWorking = false; }
    }

    // MARK: What the user scheduled

    /// The text of an app's windows, also those behind others, or the names of the files in a folder.
    private static async Task<string> LookAt(WindowsMachine machine, string place)
    {
        if (ConditionCheck.IsFolder(place)) return await Task.Run(() => ConditionCheck.Listing(place, TimeZoneInfo.Local));
        if (PasswordApps.Has(place)) throw new ToolException(PasswordApps.Refusal);
        var windows = machine.Windows().Where(w => !PasswordApps.Has(w.App) && (Scheduler.IsApp(w.App, place) || w.Title.EndsWith(place, StringComparison.CurrentCultureIgnoreCase))).Take(4).ToList();
        if (windows.Count == 0) throw new ToolException($"{place} isn't open.");
        var texts = new List<string>();
        foreach (var w in windows) texts.Add($"Window “{w.Title}”:\n{await machine.ReadText(w, TimeSpan.FromSeconds(4), CancellationToken.None)}");
        var all = string.Join("\n\n", texts);
        return all.Length - windows.Sum(w => w.Title.Length + 12) >= ConditionCheck.TooLittle ? all : throw new ToolException($"The window of {place} doesn't tell what is in it.");
    }

    /// Does what was scheduled, like a request, and says how it went.
    private async Task<(ScheduledTask.States, string?)> Perform(ScheduledTask task, string note)
    {
        string? answer = null;
        var over = new TaskCompletionSource();
        void Answered(string words) => answer = words;
        void Finished() => over.TrySetResult();
        phone?.AskedAtPc();
        pointer?.Clear();
        session.Heard = "";
        takeover.Forget();
        takeover.IsWorking = true;
        bar?.Open(toType: false);
        agent!.Answered += Answered;
        agent.Finished += Finished;
        try
        {
            await agent.Send(task.Action, note);
            if (await Task.WhenAny(over.Task, Task.Delay(TimeSpan.FromMinutes(25))) != over.Task) { agent.Stop(); return (ScheduledTask.States.Failed, session.Reply = "It took too long, so I stopped it."); }
            return session.Phase.Kind == PhaseKind.Error ? (ScheduledTask.States.Failed, answer) : answer is null ? (ScheduledTask.States.Stopped, "You stopped it.") : (ScheduledTask.States.Done, answer);
        }
        finally { agent.Answered -= Answered; agent.Finished -= Finished; }
    }

    /// Only the number of a shortcut was said or typed.
    private async Task StartShortcut(int number, string? from)
    {
        var pass = gate.Pass;
        session.Reply = "";
        session.Phase = Phase.Acting($"Shortcut {number}");
        takeover.IsWorking = true;
        string told;
        try { told = await shortcuts!.Start(number, from, pass); }
        catch (Exception e) when (e is StoppedException or OperationCanceledException) { return; }
        finally { if (agent?.IsBusy != true) { session.Phase = Phase.Idle; takeover.IsWorking = false; } }
        if (pass.IsCancellationRequested) return;
        session.Reply = told;
        replies?.Answered(told);
    }

    /// "Keep my PC awake for two hours".
    private string KeepAwake(StayAwakeRequest wish) => wish.Kind switch
    {
        StayAwakeRequest.Kinds.Off => awake!.Stop(),
        StayAwakeRequest.Kinds.More => awake!.More(wish.Minutes ?? 30),
        StayAwakeRequest.Kinds.Lid => "On Windows I can't keep a laptop running with its lid closed: that is up to the laptop. I can keep it awake while it is open. Say, for example, keep my PC awake for two hours.",
        _ => awake!.Start(wish.HasNoLimit ? 0 : wish.Minutes ?? settings.Now.AwakeMinutes),
    };

    // MARK: What ended by itself

    private readonly Queue<string> announcements = new();
    private readonly DispatcherTimer announcing = new() { Interval = TimeSpan.FromSeconds(1) };

    /// Told as soon as nothing else is going on: never into a request, a question or an answer.
    private void Announce(string words, string? to = null)
    {
        if (to is not null && phone?.Alert(words, to) == true) return;   // whoever started it hears it, where they are
        announcements.Enqueue(words);
        announcing.Start();
    }

    private void AnnounceNext()
    {
        if (announcements.Count == 0) { announcing.Stop(); return; }
        if (session.IsWorking || session.IsSpeaking || session.IsListening || agent?.IsBusy == true) return;
        var words = announcements.Dequeue();
        session.Reply = words;
        bar?.Open(toType: false);
        replies?.Answered(words);
    }

    /// Phones may connect only while the user has switched it on, and only on 127.0.0.1.
    private void ApplyPhone(Settings now)
    {
        phone?.Dispose();
        phone = null;
        if (!now.PhoneLink) return;
        var made = new PhoneServer(settings, SynchronizationContext.Current!)
        {
            Say = FromPhone,
            Stop = Stop,
            Decide = (id, yes) =>
            {
                if (session.Confirmation?.Id != id) return false;
                session.Decide(id, yes);
                return true;
            },
        };
        made.Voice = Say;
        made.Unpack = Sounds.Unpack;
        made.Hear = speech is { } ears ? ears.Recognize : null;
        try { made.Start(); }
        catch (ToolException e) { made.Dispose(); tray?.Tell("Phones can't connect", e.Message); return; }
        phone = made;
        phone.Publish(session);
    }

    /// What a phone typed. Its status for the phone: stopped, nothing or accepted.
    private string FromPhone(string text)
    {
        if (text.Length == 0) return "nothing";
        if (Words.IsStop(text)) { Stop(); return "stopped"; }
        Ask(text);
        return "accepted";
    }

    /// A new code for pairing a phone, or null while phones may not connect.
    private string? NewPhoneCode() => phone?.NewCode();

    // MARK: The voice

    private Jarvis.Speech.NaturalVoice? natural;
    private readonly Lock naturalGuard = new();

    /// One sentence in the voice the user chose. The natural voice is loaded the first time it is needed; without its files Windows' own reads.
    private (float[], int) Say(string sentence, CancellationToken stop)
    {
        var now = settings.Now;
        if (Jarvis.Speech.NaturalVoice.Is(now.Voice))
            lock (naturalGuard)
            {
                if (!isOver) natural ??= Jarvis.Speech.NaturalVoice.Load(models!);
                stop.ThrowIfCancellationRequested();
                if (natural is { } voice && !isOver) return (voice.Say(sentence, now.Voice, now.SpeechSpeed), voice.Rate);
            }
        return WindowsVoice.Say(sentence, Jarvis.Speech.NaturalVoice.Is(now.Voice) ? "" : now.Voice, now.SpeechSpeed, stop);
    }

    /// Before the files of a model are deleted: nothing may hold them open.
    private void LetModelsGo()
    {
        talk?.Cancel();
        replies?.Stop();
        if (phone is not null) phone.Hear = null;
        speech?.Dispose();
        speech = null;
        lock (naturalGuard) { natural?.Dispose(); natural = null; }
    }

    /// Frees its memory, and its files, once nobody needs it.
    private void LetNaturalVoiceGo() => Task.Run(() => { lock (naturalGuard) { natural?.Dispose(); natural = null; } });

    /// Listens for the key only while talking is on, and has the model ready by then. Off: the model leaves memory, and the key goes to apps again.
    private void ApplyTalk(Settings now)
    {
        // Also for what phones record.
        bool isOn = (now.HoldToTalk || now.PhoneLink) && models!.Has(SpeechModel.English);
        watch!.TalkKey = isOn && now.HoldToTalk ? TalkKeys.Code(now.TalkKey) ?? 0 : 0;
        watch.KeepsTalkKey = TalkKeys.IsKeptFromApps(now.TalkKey);
        if (!isOn)
        {
            talk?.Cancel();
            if (phone is not null) phone.Hear = null;
            speech?.Dispose();
            speech = null;
            return;
        }
        if (!now.HoldToTalk) talk?.Cancel();
        if (speech is not null || loading is not null) return;
        loading = Load();
        async Task Load()
        {
            Recognizer? loaded = null;
            try { loaded = await Task.Run(() => Recognizer.Load(models!, SpeechModel.English)); }
            catch (Exception e) when (e is not OutOfMemoryException) { tray?.Tell("Talking doesn't work", $"The speech model couldn't be loaded ({e.GetType().Name}). Remove it in the settings and download it again."); }
            loading = null;
            if (isOver || !settings.Now.HoldToTalk && !settings.Now.PhoneLink) { loaded?.Dispose(); return; }
            speech = loaded;
            if (phone is not null) phone.Hear = loaded is null ? null : loaded.Recognize;
        }
    }

    /// Those that come with Windows. Asked for once: it takes a moment.
    private IReadOnlyList<(string, string)>? voices;
    private IReadOnlyList<(string Id, string Name)> Voices()
    {
        IReadOnlyList<string> own = [];
        if (voices is null) try { own = WindowsVoice.Names(); } catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException) { }
        var all = voices ??= [("", "Windows' default"), .. own.Select(v => (v, v))];
        return models!.Has(SpeechModel.Kokoro) ? [.. all, .. Jarvis.Speech.NaturalVoice.Voices.Select(v => (v.Id, v.Name))] : all;
    }

    public void OpenBar()
    {
        bar?.Open(toType: true);
        agent?.WarmUp();
    }

    private void OpenSettings()
    {
        if (window is null)
        {
            window = new(settings, new() { Models = models!, TryShortcut = TryShortcut, NewPhoneCode = NewPhoneCode, GiveLastAnswer = to => { if (lastAnswer is not { } last || phone is null) return false; phone.Give(last, to); return true; }, MayStartWithWindows = data is null, Routines = routines, Keys = keys, KeyChanged = () => agent?.StartAfresh(), LetModelsGo = LetModelsGo, ModelsChanged = () => ApplyTalk(settings.Now), Reactions = reactions, Tasks = tasks, Shortcuts = shortcuts, Awake = awake, Live = live, AskClaude = question => ClaudeRun.Ask(question, isSmall: false, Path.Combine(data ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jarvis"), "ask"), settings.Now, keys, CancellationToken.None) });
            window.Closed += (_, _) => window = null;
            window.Show();
        }
        window.Activate();
    }

    /// Takes a new shortcut, or keeps the old one and says why.
    private string? TryShortcut(string text)
    {
        if (hotkey!.Set(text) is not { } problem) return null;
        hotkey.Set(settings.Now.Shortcut);
        return problem;
    }

    private void Ask(string text)
    {
        bool isStop = Words.IsStop(text);
        // What answers a question isn't a judgement.
        var told = session.IsUsersTurn && !isStop ? null : reactions!.Hear(text, phone?.IsPhonesTurn == true ? "phone" : null, session.Reply, isStop, session.IsWorking);
        if (isStop) { Stop(); return; }   // also when something waits for an answer
        replies?.Stop();
        if (session.TakeAnswer(text)) return;
        if (told is not null) { session.Reply = told; replies?.Answered(told); return; }   // "perfect" needs no Claude
        if (!session.IsWorking && agent?.IsBusy != true)
        {
            // A number can also answer what Claude just asked.
            if (TaskShortcut.NumberIn(text) is { } number && (shortcuts!.With(number) is not null || !session.Reply.TrimEnd().EndsWith('?'))) { _ = StartShortcut(number, phone?.AskingPhone); return; }
            if (StayAwakeRequest.Parse(text) is { } wish) { session.Reply = KeepAwake(wish); replies?.Answered(session.Reply); return; }
        }
        reactions!.Asked(text);
        pointer?.Clear();
        takeover.Forget();
        if (agent!.IsBusy) agent.Stop();
        takeover.IsWorking = true;
        _ = agent.Send(text);
    }

    public void Dispose()
    {
        if (isOver) return;
        isOver = true;
        announcing.Stop();
        waiting.Stop();
        Power.Hold("mode", false);
        Power.Hold("tasks", false);
        jobs?.Dispose();
        pointer?.Dispose();
        agent?.Dispose();
        talk?.Cancel();
        microphone?.Dispose();
        speech?.Dispose();
        voice?.Dispose();
        lock (naturalGuard) natural?.Dispose();
        sounds.Dispose();
        phone?.Dispose();
        watch?.Dispose();
        server.Dispose();
        hotkey?.Dispose();
        tray?.Dispose();
    }
}
