# Settings file

The app stores its settings in `%APPDATA%\HighlightActions\settings.json`. You can change most of them in the **Settings** window. After you edit the file by hand, open **Settings** or restart the app to load the changes.

| Setting | Meaning |
|---|---|
| `Paused` | `true` hides the icon. The hotkey still works. |
| `Hotkey` | For example `Ctrl+Alt+Space`. Leave it empty to turn the hotkey off. |
| `ShowAfterSelectAll` | Show the icon after Ctrl+A. |
| `IconStyle` | `Sparkle`, `Wand`, `Pencil`, `Bolt`, or `Picture` for your own picture. |
| `IconImage` | The file name or path of your picture. |
| `IconColor` | The color of a built-in icon, such as `#8B5CF6`. Leave it empty to use the Windows accent color. |
| `IconVisibleMs` | How long the icon stays, in milliseconds. The default is 2500, and the range is 500 to 30,000. |
| `TimeoutSeconds` | How long to wait for the model, in seconds. The default is 300, and the range is 5 to 3600. |
| `MaxCharacters` | The longest selection to send, in characters. The default is 100,000, and the range is 100 to 16,000,000. |
| `HiddenActions` | What the action list leaves out: the IDs of PowerToys actions, or `prompt`, `json`, `markdown`, `txt` and `html`. |
| `KeepHistory` | `true` remembers the last 20 results until the app closes. |
| `ActionOrder` | The IDs of PowerToys actions in the order you chose. Leave it empty to use the PowerToys order. |
| `ExcludedApps` | Process names of blocked apps. |
| `AdvancedPasteCliPath` | The full path of the PowerToys tool. You need it only if the app cannot find PowerToys. |

There are two ways to turn off an action on the **Actions** tab. Clear its box to hide it in this app only. To turn it off in Advanced Paste too, select it and click **Turn off in PowerToys**. It stays in the list, so you can turn it on again. Close the PowerToys Settings window first.

**New action…** and **Turn off in PowerToys** change the settings file of Advanced Paste. Before each change, the app copies that file to `%LOCALAPPDATA%\HighlightActions\advanced-paste-settings.bak`.

For a silent uninstall that also removes your settings and logs, pass `/PURGEDATA` to the uninstaller.
