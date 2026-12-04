# How Practice Mode works

This page lists every setting the extension changes, how the snapshot and restore work, and how to diagnose problems.

## Settings changed

Visual Studio 2026 keeps most options in **Unified Settings** (the new Tools > Options). Per-language editor options are also available through the classic text-manager API (`IVsTextManager4`, `LANGPREFERENCES3`).

### Unified Settings

| Setting key | Normal default | Practice Mode value | What it controls |
|---|---|---|---|
| `textEditor.codeCompletions.general.codeCompletionsInvocation` | `auto` | `manual` | Gray ghost-text from GitHub Copilot and IntelliCode |
| `textEditor.inlayHints.enable` | `whilePressingHotKey` | `never` | Inlay hints (parameter names, types) |
| `languages.csharp.intellisense.triggerCompletionOnTypingLetters` | `true` | `false` | C# completion list while typing |
| `languages.csharp.intellisense.triggerCompletionOnDeletion` | `false` | `false` | C# completion list after Backspace/Delete |
| `languages.csharp.intellisense.triggerCompletionInArgumentLists` | `true` | `false` | C# completion inside argument lists |
| `languages.basic.intellisense.triggerCompletionOnTypingLetters` | `true` | `false` | VB completion list while typing |
| `languages.basic.intellisense.triggerCompletionOnDeletion` | `false` | `false` | VB completion list after Backspace/Delete |
| `languages.<lang>.general.quickInfoOnHover` | `true` | `false` | Quick Info tooltips on hover, one key per language |

For Quick Info, `<lang>` is a lower-case language name (`csharp`, `basic`, `html`, `json`, `xml`, `typescript`, `css`, ...). The extension derives candidates from each registered language service and uses only keys VS confirms as registered. Languages with no matching key are skipped and logged.

The keys come from the `registration.json` files shipped with VS 2026 (18.12) under `Common7\IDE`. A future VS update could rename them; missing keys are skipped, never forced.

### Per-language text editor preferences

For every language service registered under `Languages\Language Services` in the VS configuration registry:

| Field (`LANGPREFERENCES3`) | Options page name | Practice Mode value |
|---|---|---|
| `fAutoListMembers` | Auto list members | `0` |
| `fAutoListParams` | Parameter information | `0` |

## Hint types (checkboxes in the Practice Mode drop-down)

Each setting belongs to one hint type. Only ticked types are touched; all are ticked by default.

| Drop-down item | Settings |
|---|---|
| Member list (auto list members) | `fAutoListMembers` of every language |
| Parameter information | `fAutoListParams` of every language |
| Quick Info tooltips | `languages.<lang>.general.quickInfoOnHover` |
| Inlay hints | `textEditor.inlayHints.enable` |
| AI ghost-text (Copilot / IntelliCode) | `textEditor.codeCompletions.general.codeCompletionsInvocation` |
| C# / VB completion triggers | `languages.csharp/basic.intellisense.trigger*` |

The choices are stored in `DisableHelpTipsUI_Options` (one boolean per type) and are never deleted by Practice Mode.

**Changing a hint type while Practice Mode is ON** applies immediately:

- Ticking it: its settings are saved into the snapshot (unless already saved) and switched off.
- Unticking it: its saved settings are restored with the same rules as below and removed from the snapshot.

## Snapshot and restore rules

**Turning Practice Mode ON**

1. If Practice Mode is already on, nothing happens. The existing snapshot is never overwritten.
2. Every setting in the hint types ticked in the drop-down is read. If a setting can't be read, it is skipped (and never changed).
3. The current value is saved to the user settings store, collection `DisableHelpTipsUI\Snapshot` (see [README](../README.md#where-the-saved-settings-are-stored) for the layout).
4. Settings that are not already off are switched off.
5. `DisableHelpTipsUI\PracticeModeActive` is set to `true`.

**Turning Practice Mode OFF**

For every saved setting, the saved value is written back (if the current value differs).

A saved value is deleted **only after it is really back in place**: per-language options right after the write, Unified Settings only after a successful commit. The click always switches hints back ON and deletes the `DisableHelpTipsUI` collection; if any read, write or commit failed, the status bar says how many and points to **Reset hints to Visual Studio defaults**.

Note: a setting that was already off when Practice Mode was turned on is saved as "off" and stays off afterwards.

**Reset hints to Visual Studio defaults** (Extensions > Hide Coding Hints) is the safety net: it switches every hint setting back to the Visual Studio default, including the "All languages" options (`languages.defaults.general.*`), and turns Practice Mode off, whatever state things are in.

Because the snapshot lives in the persistent settings store, a crash or restart while Practice Mode is on loses nothing: the grey bulb comes back and the next click restores your settings.

## Troubleshooting

**A hint still appears after turning Practice Mode on**

1. Close and reopen the file.
2. If it still appears, check the activity log:
   - Start VS once with `devenv /log`.
   - Open `%APPDATA%\Microsoft\VisualStudio\18.0_<id>\ActivityLog.xml`.
   - Search for `DisableHelpTipsUI`. Every failed read, write or commit is logged with the setting key and reason, as is every language with no Quick Info key.
3. Open an issue with the hint type, the language and the log lines.

**Known limitations**

- Copilot *next edit suggestions* have only an "eagerness" setting, no on/off. They may still appear even with ghost-text set to `manual`.
- C++ Quick Info may be skipped if VS uses a moniker the extension doesn't guess. It will show up in the activity log.
- The Unified Settings service is reached through its GUID (`e3684f31-344e-42ea-9047-b620fdc7ac25`). Its interop assembly is internal and not on NuGet.

**Undo everything manually**

If the extension is uninstalled while Practice Mode is on, your saved values stay in the settings store but nothing restores them. Either turn Practice Mode off before uninstalling, or re-enable the options by hand:

- Tools > Options > Text Editor > All Languages > General: *Auto list members*, *Parameter information*, *Quick Info*.
- Tools > Options > Text Editor > Code Completions: invocation back to automatic.
- Tools > Options > Text Editor > Inlay Hints: back to "while pressing hotkey" (default) or "always".
- Tools > Options > Text Editor > C# / Basic > IntelliSense: completion triggers.
