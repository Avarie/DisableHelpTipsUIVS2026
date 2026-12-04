# Hide Coding Hints

**Practice coding without help.** One click hides the editor hints in every language. The next click puts **your own settings** back exactly as they were.

Good for interview preparation, exams, katas and whiteboard practice: write the code from memory, then switch the help back on.

![Hide Coding Hints](Resources/PreviewImage.png)

## How to use

On the **Standard toolbar** there is **one bulb button**. The same switch and the list of hints to hide are in the main menu: **Extensions > Hide Coding Hints**.

| Toolbar bulb | State | Click to |
|---|---|---|
| Yellow bulb | Practice Mode **OFF**: hints are visible | hide the hints |
| Grey bulb | Practice Mode **ON**: hints are hidden | bring your hints back |

Hover over the bulb, or open the Extensions menu, to see the current state. The status bar shows what was changed, for example *"Practice mode ON: hints hidden (42 settings changed)."*

## Choose what gets hidden

Open **Extensions > Hide Coding Hints**. Ticked items are hidden by Practice Mode, unticked items are never touched. All are ticked by default, and your choice is remembered.

- **Member list (auto list members)**: the completion list that pops up while you type
- **Parameter information**: the pop-up with a method's parameters after you type `(`
- **Quick Info tooltips**: the tooltip shown when you hover over a symbol
- **Inlay hints**: grey parameter names and types inside your code
- **AI ghost-text (Copilot / IntelliCode)**: grey suggested code, switched to *manual*
- **C# / VB completion triggers**: extra settings that open completion while typing, after deleting and in argument lists

If you change a tick while Practice Mode is **ON**, the change applies straight away.

## Your settings are safe

- The current value of every setting is **saved before anything is changed**.
- Turning Practice Mode **OFF** puts back exactly what was saved.
- Every click switches. If a setting cannot be restored, the status bar says so; use Reset (below) to switch everything back on.
- **Extensions > Hide Coding Hints > Reset hints to Visual Studio defaults** switches every hint back on, whatever happened.
- The saved values **survive a restart or crash** of Visual Studio.

> **Tip:** turn Practice Mode **OFF** before uninstalling, otherwise your hints stay hidden until you switch them back on in Tools > Options.

## What is not touched

- **Ctrl+Space** still opens completion when you ask for it.
- Error squiggles, the light bulb / Quick Actions menu and Copilot Chat work as usual.

## Good to know

- No restart needed. If a hint still shows in a file that was already open, close and reopen it.
- Copilot *next edit suggestions* have no on/off setting, so they may still appear.
- Built for **Visual Studio 2026**. Also installs on Visual Studio 2022, where only the settings that version has are changed.
