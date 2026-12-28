<h1>
  <a href="https://highlightactions.blame-dns.dev">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.svg">
      <img src="docs/logo.svg" width="320" alt="Highlight Actions">
    </picture>
  </a>
  <br>
  <sub><sup>for <a href="https://github.com/microsoft/PowerToys"><img src="docs/powertoys.png" height="22" align="absmiddle" alt="PowerToys icon"></a> <a href="https://github.com/microsoft/PowerToys">PowerToys</a></sup></sub>
</h1>

Highlight text in almost any Windows app, click the icon that appears, and run one of your [PowerToys](https://github.com/microsoft/PowerToys) [Advanced Paste](https://learn.microsoft.com/windows/powertoys/advanced-paste) actions on it. You can then replace the text or copy the result. It can also turn the text into JSON, Markdown, or a .txt or .html file without AI.

The [website](https://highlightactions.blame-dns.dev) has screenshots, setup steps and the privacy policy.

![Demo: a wordy email about a login outage is highlighted, "Make it concise" is chosen, and the shorter text replaces the original](docs/demo.gif)

The email and the answer are examples. The waiting time depends on your model.

PowerToys is a free, open source set of Windows tools from Microsoft, and Advanced Paste is [one of them](https://github.com/microsoft/PowerToys/tree/main/src/modules/AdvancedPaste). Highlight Actions is an independent project. Microsoft does not make or endorse it.

## What you need

- Windows 10 version 1809 or later, or Windows 11, on a 64-bit PC.
- [PowerToys](https://github.com/microsoft/PowerToys) with its Advanced Paste command-line tool. Microsoft has [install steps](https://learn.microsoft.com/windows/powertoys/install). This version was tested with PowerToys 0.103.
- For your own actions and custom prompts, an AI model in PowerToys Settings > Advanced Paste. The [formats](#non-ai-formats) work without one. The [Advanced Paste guide](https://learn.microsoft.com/windows/powertoys/advanced-paste) explains how to add one.

## Install

1. Download `HighlightActions-<version>-Setup.exe` from [Releases](../../releases).
2. Run it. It installs for your account only, needs no administrator rights and includes .NET.
3. Start **Highlight Actions**. On the first start, a welcome window shows whether it found PowerToys Advanced Paste and an AI model.

To uninstall, use Windows Settings > Apps. The uninstaller asks whether to remove your settings in `%APPDATA%\HighlightActions` and logs in `%LOCALAPPDATA%\HighlightActions`, and keeps both by default.

## Use

1. Drag over some text, double-click a word, or press Ctrl+A. An icon appears next to the pointer and fades after 2.5 seconds.
2. Click the icon. If you selected text with other keys, press Ctrl+Alt+Space instead.
3. Pick an action, or choose **Custom prompt…** and type an instruction.
4. Read the result and edit it if you want. Then click **Replace** or **Copy**.

The app stays in the notification area, next to the clock. Click its icon there to pause or resume. Right-click it to block the app you last used it in, to start with Windows, or to open **Settings**.

**History**, in the action list and in the right-click menu, keeps your last 20 results until you close the app. If an action fails, the window says what went wrong and what to check.

## Add an action

Highlight Actions shows the custom actions you save in PowerToys. To add one:

1. Close the PowerToys Settings window if it is open. It does not notice changes from other programs, and can undo them when it saves.
2. Open **Settings** in Highlight Actions and click **New action…** on the **Actions** tab.
3. Pick one of the eight examples, or enter your own name and prompt. Then click **Add**.

The website shows the [prompts of all eight examples](https://highlightactions.blame-dns.dev/actions). To change or delete an action, open PowerToys Settings > Advanced Paste.

## Non-AI formats

These are under **Paste as** at the bottom of the action list. They run on your PC and do not use an AI model.

| Item | What it does |
|---|---|
| **Paste as JSON** | Converts CSV, XML or INI text to JSON. Other text becomes a list of its lines. |
| **Paste as Markdown** | Converts formatted text, such as part of a web page, to Markdown. It keeps headings, links, lists and bold text. It also converts HTML code that you highlight. |
| **Paste as .txt file** | Puts a text file on the clipboard. |
| **Paste as .html file** | Puts an HTML file with the formatting on the clipboard. |

## Settings

![The Highlight Icon tab, with the icon choices and the color row](docs/settings.png)

You can choose the actions in the list and their order, the icon and its color, the hotkey and the blocked apps. The app keeps its settings in a file, which [docs/settings.md](docs/settings.md) describes.

## Privacy

- When you run an action or a custom prompt, PowerToys sends your text to the AI model you set up there. That model may be an online service. The app itself sends no telemetry.
- PowerToys accepts a custom prompt only on its command line, where other programs can read it. Do not put passwords in a prompt.
- In some programs the app copies your text with Ctrl+C and then restores your clipboard. Windows may keep that copy in clipboard history or sync it to your other devices.
- The log lists errors and failed actions, without your text or your prompt.

The [privacy policy](https://highlightactions.blame-dns.dev/privacy) has the details.

## Known limits

- The app cannot read or change text in programs that run as administrator, unless you also run it as administrator. Other programs could then use it to get administrator rights, so do this only when you need it.
- The icon and the hotkey do nothing during full-screen games and presentations.
- If a program takes longer than about 10 seconds to copy, the app may not restore your clipboard.
- **Replace** pastes plain text, so the replaced text loses its formatting.
- An .html file from **Paste as .html file** leaves out scripts and online pictures.
- Terminals, remote desktops and virtual machines are blocked by default, because Ctrl+C can stop a running command there. Terminals inside other programs, such as Visual Studio Code, are not blocked. If you use one, add that program to the blocked apps.

## Build from source

[CONTRIBUTING.md](CONTRIBUTING.md) explains how to build the app, run the tests and make the installer.

## License

[MIT](LICENSE). [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists the parts by others.
