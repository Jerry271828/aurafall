# Features: Mac, Android and Windows

What each version can do, and whether a Mac feature is settled enough to copy to Windows. Based on the code in `main` on 28 December 2026 in the early morning (the Mac app in `Sources/Aurafall`, the Android app in `Android/Jarvis`) and on this branch for Windows. What the Mac got later that day (pressing what a step brings up, "Okay, let me see", a sentence heard by both Mac and phone) isn't in here yet.

The whole repository is only a few days old: its history starts on 24 December 2026. "Settled" here means a feature has been changed rarely since it came in, has tests, and isn't marked new or experimental in the [guide](../docs/guide.md). Nothing in this project is settled in the usual sense yet.

**Android** is a companion: it talks to a Mac and does nothing on the phone itself. "Through the Mac" means the phone can use the feature because the Mac does it.

**Windows** states: *Built* (in the code, tested on GitHub's Windows machines, never on a real PC), *Different* (built, but works another way on purpose), *Not built*.

## The bar and asking

| Feature | Mac | Android | Windows | Copy to Windows? |
|---|---|---|---|---|
| Bar with a shortcut, typed questions, streamed answers | Yes (⌃Space) | Typing to the Mac | Built (Ctrl+Space, changeable) | Done |
| Uses the user's own signed-in Claude Code, with Jarvis's tools only | Yes | Through the Mac | Built | Done |
| Clear message when Claude Code is missing, signed out, offline or out of usage | Yes | Shows the Mac's message | Built | Done |
| Small pill while idle that grows with its text | Yes, new (27 Dec) | No | Not built | Later: changed the day it came in |
| Bar placement left, middle, right | Yes | No | Built (in settings) | Done |
| Other AIs (DeepSeek, Kimi, Ollama…) through Claude Code | Yes, marked new and less tested | Through the Mac | Built; keys in Windows' Credential Manager | Done |
| Instant simple commands without the AI ("scroll down", "open Cursor") | Yes | Through the Mac | Not built | Maybe: 21 changes in 4 days; depends on app names of the Mac |
| Repeating a fixed request without Claude | Yes | Through the Mac | Built; what needs a yes is still refused | Done |
| Starts opening apps while the user still talks | Yes, new (27 Dec) | Through the Mac | Not built | No: needs voice first |
| Begins with the steps while Claude still writes, and gives the reply along with them | Yes | Through the Mac | Built | Done |
| Tab for yes, sounds when it listens, names of coding tools heard right | Yes | — | Built | Done |
| Memory and custom instructions | Yes | Through the Mac | Built | Done |
| Changing its own settings by name, after one yes | Yes, new (27 Dec) | Through the Mac | Built | Done |
| Backup and import of settings | Yes, new (27 Dec) | No | Built; reads the Mac's files too, as far as the settings are the same | Done |
| Teach (examples of good replies), reply length learning | Yes, new (26–27 Dec) | Through the Mac | Built, with reply length and learning from reactions | Done |

## Seeing and acting

| Feature | Mac | Android | Windows | Copy to Windows? |
|---|---|---|---|---|
| Screenshot of the screen in use, several screens, scaling | Yes | Through the Mac | Built | Done |
| Leaves its own windows out of pictures | Yes | — | Built | Done |
| Hides password apps | Yes | — | Built (1Password, Bitwarden, KeePass, Windows sign-in prompts…) | Done |
| Reads windows through the accessibility tree | Yes (AX) | — | Built (UI Automation) | Done |
| Click, drag, scroll, type, keys, open and arrange apps | Yes | Through the Mac | Built | Done |
| Typing checked by reading the text box back | Yes (since 27 Dec) | — | Built, and also pastes once if the text came out garbled | Done |
| Browser control: address, tabs, back, read the page | Yes | — | Built (basic: no JavaScript, no closing tabs) | Done for now |
| Points at where to click, with an arrow | Yes | — | Built | Done |
| Background coding jobs (up to four Claude Code or Codex) | Yes | Through the Mac | **Different:** Claude Code only, no Codex | Codex later: untested on Windows |
| Works other AI apps (ChatGPT, Claude, Claude Code in a terminal) | Yes | Through the Mac | Partly: it can type into them, with no special support | Later |
| Sentient OS | Yes, experimental | — | Not built | No: experimental, Mac only |

## Safety

| Feature | Mac | Android | Windows | Copy to Windows? |
|---|---|---|---|---|
| Stop with Esc Esc, "stop", or by taking the mouse or keyboard | Yes | Stop button | Built | Done |
| Asks before sending, buying, deleting | Yes: a countdown that **goes ahead after 4 s** unless cancelled | Yes, waits for a clear yes | **Different:** no answer means no, after 2 minutes | Keep Windows' way: the handoff asked for it |
| Risky buttons, keys and commands refused in code, not only by Claude | Not found: Claude is told to call confirm_action | — | Built (Risk.cs), and checked again in the safety review | Done |
| Windows run as administrator | — | — | Built: says the user has to do that part | Done |
| Nothing private in a log | Logs app and reason, never text | — | Built: no log at all | Done |

## Voice

| Feature | Mac | Android | Windows | Copy to Windows? |
|---|---|---|---|---|
| Hold to talk, speech recognised on the computer | Yes (Apple's speech, then Cohere Transcribe) | Records, the Mac recognises | Built: hold right Ctrl (or F8/F9/F10/Pause), English, Moonshine Base via sherpa-onnx, off by default, 290 MB after a yes | Done (English only) |
| Spoken replies with a voice on the computer | Yes (Kokoro) | Plays the Mac's audio | Built: Windows' own voices, or Kokoro after a download of 360 MB; off by default | Done (English) |
| Reads a reply sentence by sentence while the rest is being made | Yes | Yes | Built | Done |
| Talking over a reply stops it | Yes, new (27 Dec) | — | Not built | Later |
| Speech speed 0.5× to 2× | Yes, new (27 Dec) | Yes | Built | Done |
| "Hi Jarvis" / "Bye Jarvis" by name | Yes, off by default | Yes, Android 2.3 | Not built | No: still changing, and the handoff says not now |
| Listens only to you (voice filter) | Yes | — | Not built | No: needs voice first |
| Mandarin speech and voice | Yes, new (27 Dec) | Yes | Not built | No: the handoff says not now |
| Unlock by voice | Yes, new, tried on one Mac | Through the Mac | Not built | No: the handoff says not now, and Windows has no safe way to type a password on the lock screen |

## Phone

| Feature | Mac | Android | Windows | Copy to Windows? |
|---|---|---|---|---|
| Sends the last answer to one phone | Yes | Yes | Built | Done |
| Pairing with a one-time code | Yes | Yes | Built, 127.0.0.1 only, off by default | Done |
| Text requests, state, events, confirm, stop (docs/ecosystem.md) | Yes | Yes | Built, with recordings (English), spoken replies and alerts; no screen | Done |
| Through Tailscale | Yes | Yes | Not built | No: the handoff says don't set up Tailscale |
| Without Tailscale (iroh) | Yes, new (27 Dec) | Yes, 2.2 | Not built | No: new, and needs a native library |
| Live view of the screen on the phone | Yes, new | Yes | Not built | No: the handoff says not now |
| Headset button on a locked phone | — | Yes | — | Only through the Mac's protocol |

## Running on its own

| Feature | Mac | Android | Windows | Copy to Windows? |
|---|---|---|---|---|
| Start with the computer | Yes | — | Built (setting) | Done |
| Stay awake for a while, away mode with the lid closed | Yes, new (26–27 Dec) | Through the Mac | **Partly:** stays awake for a time; nothing with the lid closed, which is up to the laptop | Lid: no |
| Scheduled tasks and their number shortcuts | Yes, new (27 Dec) | Through the Mac | **Partly:** set times, app windows and folders; no browser tab in the background, no ChatGPT or Codex usage, no pictures of windows that don't tell their text | Done as far as Windows lets |
| Chat alerts for AI chats | Yes, new (27 Dec) | Through the Mac | Not built | No: the handoff says not now; depends on each app's window |
| Live view (OpenAI realtime advice) | Yes, optional extra | — | Built | Done |

## Installing

| | Mac | Android | Windows |
|---|---|---|---|
| How | Build with Xcode (`scripts/install.sh`) | Build with Gradle, or the APK | Per-user installer, no administrator rights |
| Signed | With your own certificate if you have one | Debug key | **Not signed**: Windows warns |
| Tried on real hardware | Yes | Yes (one phone) | **No** |
