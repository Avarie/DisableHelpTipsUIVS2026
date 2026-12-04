using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Task = System.Threading.Tasks.Task;

namespace DisableHelpTipsUIVS2026
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [InstalledProductRegistration("Hide Coding Hints", "One-click Practice Mode: hides IntelliSense pop-ups, Quick Info, inlay hints and AI ghost-text, then restores your exact settings.", "1.0.13")]
    // Bump the version whenever VSCommandTable.vsct changes, so VS drops its cached copy of the old menus.
    [ProvideMenuResource("Menus.ctmenu", 13)]
    // Load in the background at startup so the toolbar switch shows the correct ON/OFF state immediately.
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string, PackageAutoLoadFlags.BackgroundLoad)]
    [Guid(PackageGuidString)]
    public sealed class DisableHelpTipsPackage : AsyncPackage
    {
        public const string PackageGuidString = "a3c5e7f9-1b2d-4e6f-8a0c-2d4f6a8b0c1e";

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await PracticeModeCommand.InitializeAsync(this);
        }
    }
}
