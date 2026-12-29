# Jarvis for Windows

A small bar for Windows 11 that sees your screen and does things for you. It is the Windows version of the Mac app in this repository, written anew in C#, and uses your own [Claude Code](https://claude.com/claude-code).

**Early version.** It is tested on GitHub's Windows machines, not yet on many real PCs.

## Install

1. Install [Claude Code](https://code.claude.com/docs/en/setup), open it once and sign in.
2. Run `Jarvis-Setup-x64.exe`, or `Jarvis-Setup-arm64.exe` on a PC with a Snapdragon processor. It needs no administrator rights.
3. Press <kbd>Ctrl</kbd> <kbd>Space</kbd> and ask.

The installer isn't signed yet, so Windows warns about an app it doesn't know. Only go on if you built it yourself or trust where you got it.

If <kbd>Ctrl</kbd> <kbd>Space</kbd> switches your input method, choose another shortcut in Jarvis's settings: click the logo in the bar.

## What it does

- Answers questions about what is on your screen, and shows you where: ask "where do I click to export this?" and it draws around the place, with an arrow and a few words.
- Clicks, types, scrolls, opens and arranges apps, uses the terminal and the browser. It begins while Claude is still writing the rest, and repeats a request it has done before with the same steps without asking Claude.
- Reads the text it typed back, and puts it right if something is missing. If typing doesn't work, it pastes the text once and gives you your clipboard back.
- **Works later:** "when report.pdf has finished downloading, open it", "at eleven tonight, run the tests". You confirm once; it does only what you agreed to. Tasks you use often get a number from 10 to 99: say or type just "27".
- **Codes in the background:** up to four Claude Code jobs at once, each in its own project folder, only after your yes.
- **Keeps the PC awake:** "keep my PC awake for two hours".
- **Learns how you like it:** Teach, "too long", "no, I meant Chrome". What you say about replies is kept encrypted on this PC, only if you switch it on.
- **Changes its own settings** when you ask, after one yes, and saves or reads them as a file, also one from Jarvis on a Mac.
- **Hold a key to talk** (English), if you switch it on: hold the right Ctrl key, talk, let go. Your voice is understood on the PC by [Moonshine Base](https://huggingface.co/UsefulSensors/moonshine) (MIT) through [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache-2.0); the model, about 290 MB, is downloaded only after you say yes.
- **Reads answers aloud**, if you switch it on, with a voice of Windows or a natural one, [Kokoro](https://huggingface.co/hexgrad/Kokoro-82M) (Apache-2.0, about 360 MB, downloaded only after you say yes), at half to twice the speed. Esc, Stop or talking makes it quiet at once.
- **Phones:** pairing with a code, spoken and typed requests, spoken answers, yes and no, stop, and a word when a background job ends, as in [the phone protocol](../docs/ecosystem.md). Off at first, and only on 127.0.0.1: a phone reaches it only through a connection you set up yourself that keeps that address, such as `adb reverse tcp:47615 tcp:47615` over USB. Tailscale isn't supported yet.
- **Other AIs** through Claude Code: DeepSeek, Kimi, or an address of your own, such as Ollama on this PC. Their keys are kept in Windows' Credential Manager.
- **Live view:** `/live Where is the export button?` shows OpenAI your screen for 15 seconds, with your own key, for advice only.

## You stay in control

- Press <kbd>Esc</kbd> twice, move the mouse or type, and it stops at once.
- Before it sends, buys or deletes something, it asks. No answer means no.
- It never types passwords. Password apps are blacked out in its pictures.
- When you ask something, a picture of your screen goes to Claude, or to the other AI you chose, so close what is private first.
- While a question waits, <kbd>Tab</kbd> says yes, unless you are just typing.
- A scheduled task sends a message only if exactly the agreed words are in the field and the title of the window names the chat. Anything you didn't agree to is left out. Claude's small model checks conditions, which uses a little of your plan.
- Staying awake leaves the PC unlocked, as Jarvis can't use a locked one.
- It can't use windows that run as administrator. Windows doesn't allow that, and it is better so.

It can still make mistakes. The buttons it needs a yes for are known by their names, so an unusual one may slip through.

## Not there yet

"Hey Jarvis", Mandarin speech, voice unlock, the live screen on a phone, Tailscale, chat alerts, and Codex in the background. Scheduled tasks can't look into a browser tab in the background or at ChatGPT's usage limit. See [FEATURES.md](FEATURES.md) for everything, and [TESTING.md](TESTING.md) for trying it on a PC.

If you uninstall Jarvis, keys of other AIs stay in Windows' Credential Manager under "Jarvis: …" unless you remove them in the settings first.

## Development

| Folder | |
|---|---|
| `Jarvis.Core` | Everything that needs no Windows: Claude Code, tools, safety rules, the phone protocol. Its tests also run on a Mac |
| `Jarvis.Speech` | Speech recognition and the natural voice with sherpa-onnx; its tests run where `JARVIS_SPEECH_MODELS` points to the models |
| `Jarvis.App` | The bar, the settings, and the real screen, mouse, keyboard and windows |
| `Jarvis.Tests`, `Jarvis.WindowsTests` | Tests; the second kind moves the mouse and needs a Windows desktop nobody is using |
| `FakeClaude`, `TestApp` | A pretend Claude Code and a test window |
| `Installer` | The installer, for [Inno Setup](https://jrsoftware.org/isinfo.php) |

```
dotnet test Windows/Jarvis.Tests
dotnet run --project Windows/Jarvis.App
```

With `JARVIS_REAL_CLAUDE=1` a test also asks the real Claude Code, which uses a little of your plan.
