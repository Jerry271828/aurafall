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

- Answers questions about what is on your screen.
- Clicks, types, scrolls, opens and arranges apps, uses the terminal and the browser.
- Reads the text it typed back, and puts it right if something is missing. If typing doesn't work, it pastes the text once and gives you your clipboard back.

## You stay in control

- Press <kbd>Esc</kbd> twice, move the mouse or type, and it stops at once.
- Before it sends, buys or deletes something, it asks. No answer means no.
- It never types passwords. Password apps are blacked out in its pictures.
- When you ask something, a picture of your screen goes to Claude, so close what is private first.
- It can't use windows that run as administrator. Windows doesn't allow that, and it is better so.

It can still make mistakes. The buttons it needs a yes for are known by their names, so an unusual one may slip through.

## Not there yet

Voice, the phone apps, scheduled tasks and chat alerts.

## Development

| Folder | |
|---|---|
| `Jarvis.Core` | Everything that needs no Windows: Claude Code, tools, safety rules. Its tests also run on a Mac |
| `Jarvis.App` | The bar, the settings, and the real screen, mouse, keyboard and windows |
| `Jarvis.Tests`, `Jarvis.WindowsTests` | Tests; the second kind moves the mouse and needs a Windows desktop nobody is using |
| `FakeClaude`, `TestApp` | A pretend Claude Code and a test window |
| `Installer` | The installer, for [Inno Setup](https://jrsoftware.org/isinfo.php) |

```
dotnet test Windows/Jarvis.Tests
dotnet run --project Windows/Jarvis.App
```

With `JARVIS_REAL_CLAUDE=1` a test also asks the real Claude Code, which uses a little of your plan.
