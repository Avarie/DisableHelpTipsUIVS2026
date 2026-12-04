# Hide Coding Hints — Practice Mode for Visual Studio 2026

One click to hide automatic coding hints in Visual Studio, one click to get your exact settings back. A small **Hints** menu lets you choose which hints are hidden.

Made for people who want to practice coding (katas, interview prep, learning a language) without IntelliSense, Copilot or inlay hints doing the work for them.

> **Status:** builds cleanly; not yet verified end-to-end inside VS 2026. Please report anything that does not switch (see [Troubleshooting](docs/HOW-IT-WORKS.md#troubleshooting)).

## What it hides

All of these are hidden by default. Untick any of them in the **Hints** menu to leave them alone.

| Hint | Scope |
|---|---|
| Member list pop-up (Auto list members) | every installed language |
| Parameter information pop-up | every installed language |
| Quick Info tooltips on hover | every language that has the setting |
| Inlay hints (parameter names, types) | all languages |
| Gray ghost-text suggestions (GitHub Copilot + IntelliCode) | all languages |
| C# / VB completion triggers (on typing, deletion, in argument lists) | C#, Visual Basic |

Not touched: error squiggles, the light bulb / Quick Actions menu, Copilot Chat. You can still ask for completion manually with **Ctrl+Space**.

## Your settings are safe

- Before switching anything off, the extension **saves your current values**.
- Turning Practice Mode off restores **exactly** what you had. A hint that was already disabled stays disabled.
- If you change a setting by hand while Practice Mode is on, your change is kept.
- The saved snapshot survives restarts and crashes. Clicking "on" twice never overwrites it.

Details: [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md).

## Where the saved settings are stored

The snapshot goes into Visual Studio's own **user settings store**, not into your project or the main Windows registry.

**File on disk** (VS private registry hive, one per VS instance):

```
%LOCALAPPDATA%\Microsoft\VisualStudio\18.0_<instanceId>\privateregistry.bin
```

`<instanceId>` is a short hex id unique to your VS installation, for example `18.0_95cb3519`. The Experimental Instance (F5 debugging) uses its own folder with an `Exp` suffix, so it keeps a separate snapshot.

**Key inside that hive:** `Software\Microsoft\VisualStudio\18.0_<instanceId>\DisableHelpTipsUI`

```
DisableHelpTipsUI
├─ PracticeModeActive = 1                                  whether Practice Mode is on
└─ Snapshot\                                               your values saved before switching off
    ├─ u:textEditor.inlayHints.enable = "s:whilePressingHotKey"
    ├─ u:languages.csharp.general.quickInfoOnHover = "b:true"
    ├─ lm:{694dd9b6-b865-4c5b-ad85-86356e9c88dc} = "n:1"     member list for one language
    ├─ lp:{694dd9b6-b865-4c5b-ad85-86356e9c88dc} = "n:1"     parameter info for one language
    └─ ...
```

Name prefix: `u:` = Unified Settings key, `lm:` / `lp:` = member list / parameter info of the language with that GUID.
Value prefix: `s:` = text, `b:` = true/false, `n:` = number.

Your **hint-type choices** (the checkboxes in the switch's drop-down) are kept separately (never deleted) under `Software\Microsoft\VisualStudio\18.0_<instanceId>\DisableHelpTipsUI_Options`, one true/false value per hint type (`MemberList`, `ParameterInfo`, `QuickInfo`, `InlayHints`, `AiCompletions`, `CompletionTriggers`).

**Lifetime**

- Created when Practice Mode is turned on (only if it was off).
- Deleted completely when Practice Mode is turned off and your settings are restored.
- Kept across restarts and crashes, so the next click can still restore your settings.
- **Not** removed when you uninstall the extension. Turn Practice Mode off before uninstalling.

**Viewing it**

1. Close all Visual Studio instances (the file is locked while VS runs).
2. Run `regedit`, select `HKEY_USERS`, then **File > Load Hive...** and pick `privateregistry.bin`. Give it any name.
3. Browse to `<name>\Software\Microsoft\VisualStudio\18.0_<instanceId>\DisableHelpTipsUI`.
4. Select the loaded hive and choose **File > Unload Hive** before starting VS again.

## Install

1. Close Visual Studio.
2. Double-click `DisableHelpTipsUIVS2026.vsix` (from a release, or build it — see below).
3. Start Visual Studio.

Requires Visual Studio 2026 (18.x). It also installs on Visual Studio 2022 (17.x), but the newer settings (Quick Info per language, ghost-text, inlay hints) are only switched where VS provides them.

## Use

On the Standard toolbar there is **one** bulb button. The same switch and the hint checkboxes are in the main menu **Extensions > Hide Coding Hints**. Click the bulb to switch; hover it to see the current state.

| Part | What it does |
|---|---|
| ![lit bulb] yellow bulb | Practice Mode is **OFF** (hints visible). Click to switch **ON**: saves the ticked settings, then hides them |
| ![off bulb] grey bulb | Practice Mode is **ON** (hints hidden). Click to switch **OFF**: restores exactly what was saved |
| **Extensions > Hide Coding Hints** | The same switch plus one checkbox per hint type: exactly which settings it hides and restores |

- Ticked = hidden by Practice Mode. Your choices are remembered.
- Changing a checkbox while Practice Mode is on applies right away: ticking hides that hint now (after saving it), unticking restores it now.
- The status bar shows what was changed, e.g. `Practice mode ON: hints hidden (42 settings changed).`
- No restart should be needed. If a hint still shows in an already open file, close and reopen that file.

## Build

The **Visual Studio extension development** workload is optional for building; the NuGet package `Microsoft.VSSDK.BuildTools` provides the build tooling.

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" `
    DisableHelpTipsUIVS2026.csproj -restore -p:Configuration=Release -p:DeployExtension=false
```

Output: `bin\Release\DisableHelpTipsUIVS2026.vsix`.

To debug with F5 (Experimental Instance), install the **Visual Studio extension development** workload and open the project in VS.

## Project layout

| File | Purpose |
|---|---|
| `DisableHelpTipsPackage.cs` | Package entry point; loads in the background at startup so the switch shows the right state |
| `PracticeModeCommand.cs` | Practice Mode ON/OFF switch, hint-type check items, status-bar messages |
| `HintSettings.cs` | Snapshot / disable / restore logic, per hint category |
| `VSCommandTable.vsct` | Toolbar bulb, Extensions > Hide Coding Hints submenu (switch + hint checkboxes) |
| `Resources\PracticeIcons.png` | 16x16 toolbar icons: lit bulb and powered-off bulb |
| `Resources\ExtensionIcon.png`, `Resources\PreviewImage.png` | Extension Manager icon (128x128) and preview (200x200) |
| `source.extension.vsixmanifest` | Extension metadata and supported VS versions; `Description` is the plain text shown for a locally installed VSIX |
| `ReleaseNotes.txt` | Detailed guide, opened from the "Release Notes" link in the Extension Manager |
| `overview.md`, `publishManifest.json` | Formatted Marketplace page (headings, table, image) and publish settings, used only when publishing to the Visual Studio Marketplace |
| `docs/HOW-IT-WORKS.md` | Exact settings changed, restore rules, troubleshooting |

## License

[MIT](LICENSE)

[lit bulb]: Resources/bulb-on.png
[off bulb]: Resources/bulb-off.png
