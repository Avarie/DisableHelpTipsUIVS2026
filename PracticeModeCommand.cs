using System;
using System.ComponentModel.Design;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.CommandBars;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace DisableHelpTipsUIVS2026
{
    /// <summary>
    /// ONE switch on the Standard toolbar, declared in VSCommandTable.vsct, with two faces in the same place:
    ///   yellow bulb (HintsOnId)  = hints ENABLED  -> click disables them
    ///   grey bulb   (HintsOffId) = hints DISABLED -> click enables them
    /// Toolbar: SyncToolbar keeps exactly one face visible (VS ignores DynamicVisibility on main toolbars).
    /// Menu: BeforeQueryStatus shows exactly one face. Every click flips the state.
    /// </summary>
    internal sealed class PracticeModeCommand
    {
        public static readonly Guid CommandSet = new Guid("c7e9a1b3-5d7f-4a2c-9e4b-6f8a0c2e4d6b");
        public const int HintsOnId = 0x0160;        // yellow bulb, visible while hints are enabled
        public const int HintsOffId = 0x0161;       // grey bulb,   visible while hints are disabled
        public const int ResetId = 0x0130;
        public const int FirstCategoryId = 0x0200;  // + (int)HintCategory

        // Bulbs that older versions added to the Standard toolbar at runtime; removed once at startup.
        private static readonly int[] LegacyBulbIds = { 0x0100, 0x0101, 0x0110, 0x0120, 0x0121, 0x0140, 0x0141, 0x0150, 0x0151 };

        private readonly HintSettings _settings;

        private PracticeModeCommand(HintSettings settings) => _settings = settings;

        public static async Task InitializeAsync(AsyncPackage package)
        {
            var settings = await HintSettings.CreateAsync(package);
            await package.JoinableTaskFactory.SwitchToMainThreadAsync();

            if (!(await package.GetServiceAsync(typeof(IMenuCommandService)) is OleMenuCommandService commandService))
                return;

            var instance = new PracticeModeCommand(settings);

            var hintsOn = new OleMenuCommand(instance.Toggle, new CommandID(CommandSet, HintsOnId));
            hintsOn.BeforeQueryStatus += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var c = (OleMenuCommand)s;
                c.Visible = !settings.IsPracticeModeActive;
                c.Enabled = true;
            };
            commandService.AddCommand(hintsOn);

            var hintsOff = new OleMenuCommand(instance.Toggle, new CommandID(CommandSet, HintsOffId));
            hintsOff.BeforeQueryStatus += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var c = (OleMenuCommand)s;
                c.Visible = settings.IsPracticeModeActive;
                c.Enabled = true;
            };
            commandService.AddCommand(hintsOff);

            commandService.AddCommand(new OleMenuCommand(
                (s, e) => { ThreadHelper.ThrowIfNotOnUIThread(); instance.Run(() => settings.ResetToDefaults()); },
                new CommandID(CommandSet, ResetId)));

            foreach (HintCategory category in Enum.GetValues(typeof(HintCategory)))
            {
                var cat = category;
                var item = new OleMenuCommand((s, e) => instance.ToggleCategory(cat), new CommandID(CommandSet, FirstCategoryId + (int)cat));
                item.BeforeQueryStatus += (s, e) => { ThreadHelper.ThrowIfNotOnUIThread(); ((OleMenuCommand)s).Checked = settings.IsCategoryIncluded(cat); };
                commandService.AddCommand(item);
            }

            RemoveLegacyBulbs();
            instance.SyncToolbar();
        }

        private void Toggle(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Run(() => _settings.IsPracticeModeActive ? _settings.DisablePracticeMode() : _settings.EnablePracticeMode());
        }

        private void ToggleCategory(HintCategory category)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Run(() => _settings.SetCategoryIncluded(category, !_settings.IsCategoryIncluded(category)));
        }

        private void Run(Func<string> action)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string message;
            try { message = action(); }
            catch (Exception ex)
            {
                ActivityLog.TryLogError("DisableHelpTipsUI", ex.ToString());
                message = "Hide Coding Hints failed: " + ex.Message;
            }
            if (Package.GetGlobalService(typeof(SVsStatusbar)) is IVsStatusbar statusBar)
                statusBar.SetText(message);
            SyncToolbar();
        }

        /// <summary>
        /// Show exactly ONE bulb on the Standard toolbar: yellow while hints are enabled, grey while disabled.
        /// VS ignores DynamicVisibility on main toolbars, so the two .vsct buttons are shown/hidden through
        /// CommandBarControl.Visible. Nothing is ever added to or deleted from the toolbar.
        /// </summary>
        private void SyncToolbar()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (Package.GetGlobalService(typeof(SVsUIShell)) is IVsUIShell shell)
                    shell.UpdateCommandUI(1);   // menu faces (menus do honour DynamicVisibility)

                if (!(Package.GetGlobalService(typeof(SDTE)) is DTE2 dte)) return;
                CommandBar bar = ((CommandBars)dte.CommandBars)["Standard"];
                bool hintsOn = !_settings.IsPracticeModeActive;
                CommandBarControl show = null, hide = null;
                for (int i = 1; i <= bar.Controls.Count; i++)
                {
                    CommandBarControl control = bar.Controls[i];
                    string guid; int id;
                    try { dte.Commands.CommandInfo(control, out guid, out id); }
                    catch { continue; }
                    if (!Guid.TryParse(guid, out Guid g) || g != CommandSet) continue;
                    if (id == (hintsOn ? HintsOnId : HintsOffId)) show = control;
                    else if (id == (hintsOn ? HintsOffId : HintsOnId)) hide = control;
                }
                if (show != null && !show.Visible) show.Visible = true;     // show first: never zero bulbs
                if (show != null && hide != null && hide.Visible) hide.Visible = false;
            }
            catch (Exception ex)
            {
                ActivityLog.TryLogError("DisableHelpTipsUI", "SyncToolbar: " + ex);
            }
        }

        /// <summary>
        /// Older versions added bulbs to the Standard toolbar at runtime (DTE). Those are saved in the user's
        /// toolbar customization; delete them so only the bulb declared in the .vsct remains.
        /// </summary>
        private static void RemoveLegacyBulbs()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (!(Package.GetGlobalService(typeof(SDTE)) is DTE2 dte)) return;
                CommandBar bar = ((CommandBars)dte.CommandBars)["Standard"];
                for (int i = bar.Controls.Count; i >= 1; i--)
                {
                    CommandBarControl control = bar.Controls[i];
                    string guid; int id;
                    try { dte.Commands.CommandInfo(control, out guid, out id); }
                    catch { continue; }
                    if (Guid.TryParse(guid, out Guid g) && g == CommandSet && Array.IndexOf(LegacyBulbIds, id) >= 0)
                        control.Delete();
                }
            }
            catch (Exception ex)
            {
                ActivityLog.TryLogError("DisableHelpTipsUI", "RemoveLegacyBulbs: " + ex);
            }
        }
    }
}
