using System.Windows.Automation;
using Jarvis.App;
using Jarvis.Core;

namespace Jarvis.WindowsTests;

public sealed class BarTests
{
    [Fact] public void AsksAndAnswers() => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        using var jarvis = new RunningJarvis();
        var bar = await jarvis.Bar();
        await jarvis.Ask("say Hello from the other side");
        await Desk.Until(() => jarvis.Reply(bar) == "Hello from the other side", "the answer is shown");
        // The shortcut works from another app and gives the bar the keyboard again.
        await jarvis.Ask("say And again");
        await Desk.Until(() => jarvis.Reply(bar) == "And again", "the second answer is shown");
    });

    [Fact] public void OpensOverTheStartMenu() => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        using var jarvis = new RunningJarvis();
        var bar = await jarvis.Bar();
        await Task.Delay(1500);
        Desk.Tap(0x5B);
        await Desk.Until(() => OpenWindows.Front()?.App is "SearchHost" or "StartMenuExperienceHost", () => "the Start menu is open. In front is " + OpenWindows.Front()?.App);
        await jarvis.Ask("say Over the menu");
        await Desk.Until(() => jarvis.Reply(bar) == "Over the menu", "the answer is shown");
    });

    [Fact] public void TheCursorIsInTheFieldAtOnce() => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        var bar = new BarWindow(new Session());
        for (int i = 0; i < 2; i++)
        {
            bar.Toggle();
            await Desk.Until(() => System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox { IsReadOnly: false } && Native.ProcessOf(Native.GetForegroundWindow()) == Environment.ProcessId,
                () => $"the cursor is in the field. In front is {OpenWindows.Front()?.App}");
            await Task.Delay(300);
            bar.Toggle();
            Assert.False(bar.IsVisible);
        }
        bar.Close();
    });

    [Fact] public void WorksWithTheKeyboardAlone() => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        var folder = Directory.CreateTempSubdirectory("jarvis-settings-").FullName;
        var bar = new BarWindow(new Session());
        SettingsWindow? settings = null;
        bar.WantsSettings += () => { settings = new SettingsWindow(new SettingsStore(folder), new() { Models = new(folder) }); settings.Show(); settings.Activate(); };
        bar.Toggle();
        await Desk.Until(() => Native.ProcessOf(Native.GetForegroundWindow()) == Environment.ProcessId && bar.IsKeyboardFocusWithin, "the bar has the keyboard");
        Desk.Tap(0x11, 0xBC);   // Ctrl and the comma key
        await Desk.Until(() => settings is { IsVisible: true, IsActive: true }, "Ctrl+, opens the settings");
        await Task.Delay(500);
        Desk.Tap(0x1B);
        await Desk.Until(() => settings is { IsVisible: false }, "Esc closes them");
        bar.Close();
        Directory.Delete(folder, true);
    });

    /// The key held to talk, as the watch on the keyboard sees it. Keys from keybd_event count as the user's.
    [Fact] public void NoticesTheKeyHeldToTalk() => Desk.Run(async () =>
    {
        var takeover = new Takeover(new Gate());
        using var watch = new Watch(takeover);
        var seen = new List<Watch.TalkKeyEvent>();
        watch.Talk += e => { lock (seen) seen.Add(e); };
        Desk.Keys((0x78, true), (0x78, false));   // F9 while talking is off
        await Task.Delay(300);
        Assert.Empty(seen);

        (watch.TalkKey, watch.KeepsTalkKey) = (0x78, true);
        Desk.Keys((0x78, true), (0x78, true), (0x78, true));   // held: Windows repeats it
        await Task.Delay(200);
        Desk.Keys((0x78, false));
        await Desk.Until(() => { lock (seen) return seen.Count == 2; }, "F9 down and up");
        Assert.Equal([Watch.TalkKeyEvent.Down, Watch.TalkKeyEvent.Up], seen);

        seen.Clear();
        Desk.Keys((0x78, true), (0x41, true), (0x41, false), (0x78, false));   // F9 with A: not talking
        await Desk.Until(() => { lock (seen) return seen.Count == 3; }, "down, other, up");
        Assert.Equal([Watch.TalkKeyEvent.Down, Watch.TalkKeyEvent.Other, Watch.TalkKeyEvent.Up], seen);
    });

    /// Tab gives the yes that is waiting, but not to somebody who is typing, and otherwise it belongs to the app in front.
    [Fact] public void TabGivesTheYesThatWaits() => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        // Windows asks the newer watch first, so this one only sees what the other lets through to apps.
        using var apps = new Watch(new Takeover(new Gate())) { TalkKey = 0x09 };
        int passed = 0, yes = 0;
        apps.Talk += e => { if (e == Watch.TalkKeyEvent.Down) Interlocked.Increment(ref passed); };
        using var watch = new Watch(new Takeover(new Gate()));
        watch.Tab += () => Interlocked.Increment(ref yes);
        Desk.Tap(0x09);
        await Desk.Until(() => passed == 1, "without a question, apps get Tab");
        Assert.Equal(0, yes);

        watch.TabIsYes = true;
        Desk.Tap(0x41);
        Desk.Tap(0x09);   // right after a letter: somebody is typing
        await Desk.Until(() => passed == 2, "whoever types keeps Tab");
        Assert.Equal(0, yes);
        await Task.Delay(1700);
        Desk.Tap(0x09);
        await Desk.Until(() => yes == 1, "Tab is a yes");
        await Task.Delay(300);
        Assert.Equal(2, passed);
    });

    /// Plays as speakers do, in real time, and counts what it played. These machines may have no speakers.
    private sealed class Speakers : NAudio.Wave.IWavePlayer
    {
        private NAudio.Wave.IWaveProvider? source;
        private volatile bool isOn;
        public long Played;
        public float Volume { get; set; } = 1;
        public NAudio.Wave.PlaybackState PlaybackState => isOn ? NAudio.Wave.PlaybackState.Playing : NAudio.Wave.PlaybackState.Stopped;
        public NAudio.Wave.WaveFormat OutputWaveFormat => source!.WaveFormat;
        public event EventHandler<NAudio.Wave.StoppedEventArgs>? PlaybackStopped;
        public void Init(NAudio.Wave.IWaveProvider waveProvider) => source = waveProvider;
        public void Play()
        {
            isOn = true;
            new Thread(() =>
            {
                var format = source!.WaveFormat;
                var buffer = new byte[format.AverageBytesPerSecond / 20 / format.BlockAlign * format.BlockAlign];   // whole samples, as speakers take them
                while (isOn && source.Read(buffer, 0, buffer.Length) is > 0 and var n) { Interlocked.Add(ref Played, n); Thread.Sleep(50); }
                isOn = false;
                PlaybackStopped?.Invoke(this, new(null));
            }) { IsBackground = true }.Start();
        }
        public void Stop() => isOn = false;
        public void Pause() => isOn = false;
        public void Dispose() => isOn = false;
    }

    [Fact] public void AVoiceIsQuietAtOnce() => Desk.Run(async () =>
    {
        Assert.NotEmpty(WindowsVoice.Names());
        var speakers = new Speakers();
        var said = new List<string>();
        using var voice = new ReplyVoice((text, stop) => { lock (said) said.Add(text); return WindowsVoice.Say(text, "", 1, stop); }, () => speakers);
        voice.Speak(string.Concat(Enumerable.Repeat("This is a long answer that goes on for a while. ", 8)));
        await Desk.Until(() => Interlocked.Read(ref speakers.Played) > 0, "it speaks", seconds: 10);
        Assert.True(voice.IsSpeaking);
        var asked = Environment.TickCount64;
        voice.Stop();
        Assert.False(voice.IsSpeaking);
        await Task.Delay(100);   // one piece may be on its way
        long after = Interlocked.Read(ref speakers.Played);
        await Task.Delay(500);
        Assert.Equal(after, Interlocked.Read(ref speakers.Played));
        Assert.True(Environment.TickCount64 - asked < 700);
        Assert.All(said, s => Assert.Equal("This is a long answer that goes on for a while.", s));   // sentence by sentence

        // Stopped while the sound is still being made: nothing is played at all.
        var others = new Speakers();
        using var second = new ReplyVoice((text, stop) => { Thread.Sleep(300); return WindowsVoice.Say(text, "", 1, stop); }, () => others);
        second.Speak("Hello there.");
        second.Stop();
        await Task.Delay(1500);
        Assert.Equal(0, Interlocked.Read(ref others.Played));
        Assert.False(second.IsSpeaking);

        // Left alone, it reads all of it and then says that it is done.
        var last = new Speakers();
        using var third = new ReplyVoice((_, _) => (new float[8000], 16000), () => last);
        bool isDone = false;
        third.Speaking += on => isDone = !on;
        third.Speak("One sentence here. Another sentence there.");
        await Desk.Until(() => isDone, "it is done");
        Assert.Equal(2 * 16000, Interlocked.Read(ref last.Played));
    });

    /// What the Android app records, made here by Windows itself.
    [Fact] public void UnpacksWhatAPhoneRecorded()
    {
        var tone = Enumerable.Range(0, 2 * 48000).Select(i => 0.5f * MathF.Sin(2 * MathF.PI * 440 * i / 48000)).ToArray();
        var file = Path.Combine(Path.GetTempPath(), $"jarvis-test-{Guid.NewGuid():N}.aac");
        NAudio.MediaFoundation.MediaFoundationApi.Startup();
        NAudio.Wave.MediaFoundationEncoder.EncodeToAac(new NAudio.Wave.RawSourceWaveStream(new MemoryStream(Wave.ToPcm16(tone)), new NAudio.Wave.WaveFormat(48000, 16, 1)), file, 96000);
        var bytes = File.ReadAllBytes(file);
        File.Delete(file);
        Assert.Equal(0xFF, bytes[0]);   // ADTS, as the protocol says
        var sound = Sounds.Unpack(bytes);
        Assert.NotNull(sound);
        Assert.InRange(sound.Length, 1.8 * Wave.Rate, 2.3 * Wave.Rate);
        Assert.InRange(Wave.Peak(sound), 0.3f, 0.7f);
        Assert.Null(Sounds.Unpack([1, 2, 3, 4]));
        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "jarvis-*.aac"));   // nothing of it stays
    }

    [Fact] public void WindowsVoiceKeepsTheSpeed()
    {
        const string text = "The quick brown fox jumps over the lazy dog and runs into the forest.";
        double Length(double speed) { var (sound, rate) = WindowsVoice.Say(text, "", speed, default); return (double)sound.Length / rate; }
        double normal = Length(1);
        Assert.InRange(normal / Length(2), 1.6, 2.5);
        Assert.InRange(normal / Length(0.5), 0.4, 0.65);
    }

    [Fact] public void EscIsNoticedAnywhere() => Desk.Run(async () =>
    {
        using var watch = new Watch(new Takeover(new Gate()));
        int escaped = 0;
        watch.Escaped += () => Interlocked.Increment(ref escaped);
        Desk.Keys((0x1B, true), (0x1B, false));
        await Desk.Until(() => escaped == 1, "Esc is noticed");
    });

    /// Drawn over everything, but clicks go through, it stays out of Claude's pictures, and it goes once the user did what was shown.
    [Fact] public void PointsAtThings() => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        using var window = new TestWindow();
        await window.Ready();
        using var pointer = new Pointer();
        var front = Native.GetForegroundWindow();
        var frame = Native.FrameOf(front);
        var target = new ScreenRect(frame.X + 60, frame.Y + 80, 120, 30);
        pointer.Show(new(target, "1. Click here to save your work"));
        pointer.Show(new(new(target.X, target.Y + 140, 90, 24), "购物清单在这里") { Shape = PointedOut.Shapes.Circle });
        await Task.Delay(700);
        Assert.Equal(front, Native.GetForegroundWindow());
        Assert.Equal(front, Native.GetAncestor(Native.WindowFromPoint(new() { X = target.Center.X, Y = target.Center.Y }), 2));
        Desk.Draw(System.Windows.PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).OfType<Pointer.Layer>().Single(), "pointing");
        pointer.Clicked(target.Center);
        Assert.Equal(1, pointer.Count);
        pointer.Scrolled();
        Assert.Equal(0, pointer.Count);
    });

    [Fact] public void TasksLookAndWork() => Desk.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("jarvis-tasks-").FullName;
        var store = new SettingsStore(folder);
        var tasks = new Scheduler(store, new() { Look = _ => Task.FromResult("report.pdf.crdownload") }, folder) { Confirm = (_, _) => Task.FromResult(true) };
        var book = new ShortcutBook(store, tasks);
        book.Save(new() { Number = 27, When = WhenKind.At, Hour = 23, Action = "run the tests", GiveUpMinutes = 60 });
        await tasks.Schedule((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""{"condition": "the download is finished", "look_in": "C:\\Windows", "then": "open it", "check_minutes": 5, "give_up_minutes": 120}""")!, default);
        var window = new TasksWindow(tasks, book);
        window.Show();
        await Task.Delay(400);
        Desk.Draw(window, "tasks");
        void Press(string text) => Desk.Find<System.Windows.Controls.Button>(window).First(b => (b.Content as string) == text).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Press("New shortcut…");
        await Task.Delay(300);
        Desk.Draw(window, "tasks-edit");
        System.Windows.Controls.TextBox Field(string name) => Desk.Find<System.Windows.Controls.TextBox>(window).First(f => AutomationProperties.GetName(f) == name);
        (Field("What has to be true").Text, Field("Where to look").Text, Field("What to do then").Text) = ("the build is green", "msedge", "tell me");
        Press("Save");
        Assert.Equal(("the build is green", 5, 120), (book.With(10)!.Condition, book.With(10)!.Every, book.With(10)!.GiveUpMinutes));
        Press("Cancel it");
        Assert.Empty(tasks.Open);
        window.Close();
        Directory.Delete(folder, true);
    });

    /// As Windows itself lists what keeps it awake. That list needs administrator rights, which these machines have.
    [Fact] public void KeepsThePcAwakeOnlyWhileAsked() => Desk.Run(async () =>
    {
        static string Requests()
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powercfg", "/requests") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            return p.StandardOutput.ReadToEnd();
        }
        var own = Path.GetFileName(Environment.ProcessPath!);
        Assert.DoesNotContain(own, Requests());
        Power.Hold("a", true);
        Power.Hold("b", true);
        Assert.Contains(own, Requests());
        Power.Hold("a", false);
        Assert.Contains(own, Requests());
        Power.Hold("b", false);
        Assert.DoesNotContain(own, Requests());
        var (percent, _) = Power.Now();
        Assert.True(percent is null or >= 0 and <= 100);
        Assert.False(Power.IsLocked);
        await Task.CompletedTask;
    });

    [Fact] public void TeachLooksAndWorks() => Desk.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("jarvis-teach-").FullName;
        var store = new SettingsStore(folder);
        store.Change(s => s with { LearnsFromReactions = true, TriesLengths = true, Taught = Situation.All.Take(12).Aggregate(Taught.Nothing, (t, x) => t.Answered(x, x.Choices[1])) with { Guide = "Short and plain.", Fit = new(1, 2, 2) } });
        var log = new ReactionLog(store, new KeysInMemory(), folder);
        log.Hear("open the browser", null, "", false, false);
        log.Finished(true);
        log.Hear("No, I meant Chrome", null, "Edge is open.", false, false);
        log.Learn(new() { ["kind"] = "correction", ["lesson"] = "“The browser” means Chrome", ["only_feedback"] = true });
        var window = new TeachWindow(store, log, _ => throw new ToolException("Not now."));
        window.Show();
        window.Activate();
        await Task.Delay(500);
        Desk.Draw(window, "teach");
        ((System.Windows.Controls.ScrollViewer)window.Content).ScrollToEnd();
        await Task.Delay(300);
        Desk.Draw(window, "teach-end");
        // The keyboard is enough: go on, then 1 to 3.
        var go = Desk.Find<System.Windows.Controls.Button>(window).First(b => (b.Content as string) == "Go on");
        go.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(300);
        Desk.Draw(window, "teach-practice");
        await Desk.Until(() => window.IsActive, "the window has the keyboard");
        Desk.Tap(0x32);
        await Desk.Until(() => store.Now.Taught.Lessons.All.Count == 13, "2 picks the second answer");
        Assert.Equal(Situation.With(13)!.Choices[1], store.Now.Taught.Lessons.All[^1].Wanted);
        window.Close();
    });

    [Fact] public void ShowsBackgroundJobs() => Desk.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("jarvis-jobs-").FullName;
        var store = new SettingsStore(folder);
        store.Change(s => s with { ClaudePath = Desk.Fake });
        var session = new Session();
        var bar = new BarWindow(session);
        using var jobs = new AgentJobs(store, new KeysInMemory(), folder);
        jobs.Changed += () => bar.Show(jobs);
        bar.Open(toType: false);
        jobs.Start([new(0, "sleep 30000", null, "Fix the login bug"), new(0, "answer The answer is 42", null, "A question")], null);
        await Desk.Until(() => jobs.All.Count(j => j.State == AgentJob.States.Done) == 1, "the question is answered");
        await Task.Delay(300);
        Desk.Draw(bar, "bar-jobs");
        bar.Close();
    });

    [Fact] public void KeysAreKeptByWindows()
    {
        var keys = new Credentials("Jarvis test: ");
        var account = "ai-service https://example.com/" + Guid.NewGuid();
        Assert.Null(keys.Read(account));
        try
        {
            keys.Save(account, "a key with ünusual 字");
            Assert.Equal("a key with ünusual 字", keys.Read(account));
            keys.Save(account, "another");
            Assert.Equal("another", new Credentials("Jarvis test: ").Read(account));
        }
        finally { keys.Save(account, null); }
        Assert.Null(keys.Read(account));
    }

    [Fact] public void AnImportIsShownFirst() => Desk.Run(async () =>
    {
        var file = SettingsFile.Export(new Settings { BarPlace = BarPlace.Left, Provider = Provider.DeepSeek, Instructions = "Call me Sam." }, SettingsFile.Parts.Select(p => p.Part).ToHashSet(), DateTimeOffset.Now);
        var window = new ImportWindow("test.json", SettingsFile.Read(System.Text.Encoding.UTF8.GetBytes(file), new()));
        window.Show();
        await Task.Delay(500);
        Desk.Draw(window, "settings-import");
        window.Close();
    });

    [Fact] public void SaysWhatIsMissing() => Desk.Run(async () =>
    {
        using var jarvis = new RunningJarvis(claude: @"C:\nowhere\claude.exe");
        var bar = await jarvis.Bar();
        await Desk.Until(() => jarvis.Reply(bar) == ClaudeCode.Missing, "it says that Claude Code is missing");
    });

    [Fact] public void OnlyOneRuns() => Desk.Run(async () =>
    {
        using var jarvis = new RunningJarvis();
        await jarvis.Bar();
        using var second = jarvis.Start();
        Assert.True(second.WaitForExit(15000));
        Assert.False(jarvis.Process.HasExited);
    });

    [Fact] public void SettingsLookAndWork() => Desk.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("jarvis-settings-").FullName;
        var store = new SettingsStore(folder);
        store.Change(s => s with { ClaudePath = Desk.Fake, Provider = Provider.Other, Instructions = "Call me Sam.", Memory = "- Uses Edge" });
        var window = new SettingsWindow(store, new() { Models = new(folder) });
        window.Show();
        await Task.Delay(2500);
        var pages = (System.Windows.Controls.ScrollViewer)window.Content;
        for (int page = 0; page <= (int)(pages.ScrollableHeight / pages.ViewportHeight) + 1; page++)
        {
            pages.ScrollToVerticalOffset(page * pages.ViewportHeight);
            await Task.Delay(200);
            Desk.Draw(window, "settings-" + page);
        }
        window.Close();
        Assert.Equal("Call me Sam.", store.Now.Instructions);
        Directory.Delete(folder, true);
    });

    [Fact] public void Looks() => Desk.Run(async () =>
    {
        var session = new Session();
        var bar = new BarWindow(session);
        bar.Open(toType: false);
        await Task.Delay(300);
        Desk.Draw(bar, "bar-ready");
        session.Reply = "I opened your notes and added the shopping list: milk, bread and two kinds of cheese. 购物清单已经写好了。";
        session.Phase = Phase.Acting("Opening Notepad");
        await Task.Delay(200);
        Desk.Draw(bar, "bar-working");
        var asking = session.Confirm("Send the email “Lunch on Friday” to Sam", default);
        await Task.Delay(200);
        Desk.Draw(bar, "bar-question");
        session.Settle();
        Assert.False(await asking);
        session.Reply = ClaudeCode.SignedOut;
        session.Phase = new(PhaseKind.Error, ClaudeCode.SignedOut);
        await Task.Delay(200);
        Desk.Draw(bar, "bar-problem");
        bar.Close();
    });
}
