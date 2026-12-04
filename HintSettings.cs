using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.Settings;
using Microsoft.VisualStudio.TextManager.Interop;
using US = Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace DisableHelpTipsUIVS2026
{
    /// <summary>Service id of the VS Unified Settings manager (lives in an internal interop assembly that is not on NuGet).</summary>
    [Guid("e3684f31-344e-42ea-9047-b620fdc7ac25")]
    internal interface SVsUnifiedSettingsManager { }

    /// <summary>Groups of hints the user can include in / exclude from Practice Mode.</summary>
    internal enum HintCategory
    {
        MemberList,
        ParameterInfo,
        QuickInfo,
        InlayHints,
        AiCompletions,
        CompletionTriggers,
    }

    /// <summary>
    /// Saves, disables and restores "helping hint" settings
    /// (completion pop-ups, parameter info, Quick Info tooltips, inlay hints, AI ghost-text).
    /// Rules: before switching a setting off we save its CURRENT value; on restore we put the saved value back.
    /// A saved value is deleted ONLY after it is really back in place, so a failed read/write/commit never loses it:
    /// Practice Mode then stays ON and the next click retries. ResetToDefaults is the safety net for any other state.
    /// </summary>
    internal sealed class HintSettings
    {
        // Snapshot (deleted when Practice Mode ends).
        private const string Root = "DisableHelpTipsUI";
        private const string SnapshotCollection = Root + "\\Snapshot";
        private const string ActiveProperty = "PracticeModeActive";
        // User choices (kept forever, separate from the snapshot).
        private const string OptionsCollection = "DisableHelpTipsUI_Options";

        private const string QuickInfoSuffix = ".general.quickInfoOnHover";

        /// <summary>Fixed Unified Settings keys, their category, the value that means "no hints" and the VS default.</summary>
        private static readonly (string Key, HintCategory Category, object OffValue, object DefaultValue)[] UnifiedSpecs =
        {
            // Gray ghost-text completions (GitHub Copilot + IntelliCode): "auto" -> "manual" (only on explicit request).
            ("textEditor.codeCompletions.general.codeCompletionsInvocation", HintCategory.AiCompletions, "manual", "auto"),
            // Inlay hints for all languages: "always" | "whilePressingHotKey" | "never".
            ("textEditor.inlayHints.enable", HintCategory.InlayHints, "never", "whilePressingHotKey"),
            // C# / VB Roslyn completion triggers (on top of the generic "Auto list members").
            ("languages.csharp.intellisense.triggerCompletionOnTypingLetters", HintCategory.CompletionTriggers, false, true),
            ("languages.csharp.intellisense.triggerCompletionOnDeletion", HintCategory.CompletionTriggers, false, false),
            ("languages.csharp.intellisense.triggerCompletionInArgumentLists", HintCategory.CompletionTriggers, false, true),
            ("languages.basic.intellisense.triggerCompletionOnTypingLetters", HintCategory.CompletionTriggers, false, true),
            ("languages.basic.intellisense.triggerCompletionOnDeletion", HintCategory.CompletionTriggers, false, false),
        };

        /// <summary>
        /// "All languages" keys that VS 2026 writes when the per-language editor options are changed.
        /// Only used by <see cref="ResetToDefaults"/> (a missing key is simply skipped).
        /// </summary>
        private static readonly (string Key, HintCategory Category, object DefaultValue)[] AllLanguagesDefaults =
        {
            ("languages.defaults.general.showCompletionOnTyping.autoListMembers", HintCategory.MemberList, true),
            ("languages.defaults.general.showCompletionOnTyping.parameterInfo", HintCategory.ParameterInfo, true),
            ("languages.defaults.general.quickInfoOnHover", HintCategory.QuickInfo, true),
        };

        private readonly WritableSettingsStore _store;
        private readonly US.ISettingsManager _unified;   // may be null (older VS)
        private readonly IVsTextManager4 _textManager;   // may be null

        private HintSettings(WritableSettingsStore store, US.ISettingsManager unified, IVsTextManager4 textManager)
        {
            _store = store;
            _unified = unified;
            _textManager = textManager;
        }

        public static async System.Threading.Tasks.Task<HintSettings> CreateAsync(AsyncPackage package)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync();
            var store = new ShellSettingsManager(package).GetWritableSettingsStore(SettingsScope.UserSettings);

            US.ISettingsManager unified = null;
            try { unified = await package.GetServiceAsync(typeof(SVsUnifiedSettingsManager)) as US.ISettingsManager; }
            catch (Exception ex) { Log("Unified settings manager unavailable: " + ex.Message); }

            var textManager = await package.GetServiceAsync(typeof(SVsTextManager)) as IVsTextManager4;
            return new HintSettings(store, unified, textManager);
        }

        // ======================= public API =======================

        public bool IsPracticeModeActive
        {
            get
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return _store.CollectionExists(Root) && _store.GetBoolean(Root, ActiveProperty, false);
            }
        }

        /// <summary>Is this category switched off by Practice Mode? (default: yes, all of them)</summary>
        public bool IsCategoryIncluded(HintCategory category)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return !_store.CollectionExists(OptionsCollection) || _store.GetBoolean(OptionsCollection, category.ToString(), true);
        }

        /// <summary>
        /// Include / exclude a category. If Practice Mode is ON, the change is applied right away:
        /// including saves + disables that category, excluding restores it.
        /// </summary>
        public string SetCategoryIncluded(HintCategory category, bool included)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_store.CollectionExists(OptionsCollection))
                _store.CreateCollection(OptionsCollection);
            _store.SetBoolean(OptionsCollection, category.ToString(), included);

            string name = DisplayName(category);
            if (!IsPracticeModeActive)
                return $"{name}: will {(included ? "" : "NOT ")}be hidden in Practice Mode.";

            var stats = new Stats();
            using (var session = new Session(this))
            {
                if (included) DisableCategories(session, c => c == category, stats);
                else RestoreSnapshot(session, c => c == category, stats);
            }
            return included
                ? $"{name}: hidden now ({stats.Changed} settings changed{stats.FailedText})."
                : $"{name}: restored now ({stats.Restored} settings restored{stats.FailedText}).";
        }

        /// <summary>Save current values of the included categories, then switch them off.</summary>
        public string EnablePracticeMode()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (IsPracticeModeActive)
                return "Hints are already OFF.";   // never overwrite the original snapshot

            if (_store.CollectionExists(Root))
                _store.DeleteCollection(Root);
            _store.CreateCollection(SnapshotCollection);

            var stats = new Stats();
            using (var session = new Session(this))
                DisableCategories(session, IsCategoryIncluded, stats);

            _store.SetBoolean(Root, ActiveProperty, true);
            return $"Hints OFF: hints hidden ({stats.Changed} settings changed{stats.FailedText}).";
        }

        /// <summary>
        /// Put back exactly what was saved. A saved value is removed only after it was really written back;
        /// if anything fails, the rest stays saved and Practice Mode stays ON, so the next click retries.
        /// </summary>
        public string DisablePracticeMode()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!IsPracticeModeActive)
                return "Hints are already ON.";

            var stats = new Stats();
            using (var session = new Session(this))
                RestoreSnapshot(session, _ => true, stats);

            // Every click flips the state: hints are now ON, whatever could not be restored.
            _store.DeleteCollection(Root);
            if (stats.Failed > 0)
                return $"Hints ON: {stats.Restored} settings restored, {stats.Failed} could not be restored " +
                       "(use Extensions > Hide Coding Hints > Reset hints to Visual Studio defaults; see ActivityLog).";
            return $"Hints ON: your settings are restored ({stats.Restored} settings restored).";
        }

        /// <summary>
        /// Safety net: switch every hint setting back to the Visual Studio default (on) and forget Practice Mode,
        /// whatever state the settings are in.
        /// </summary>
        public string ResetToDefaults()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var stats = new Stats();
            using (var session = new Session(this))
            {
                foreach (var item in DiscoverItems(session, _ => true))
                {
                    if (item.TryRead(session, out object current) && Equals(current, item.DefaultValue))
                        continue;
                    if (item.Write(session, item.DefaultValue)) stats.Restored++; else stats.Failed++;
                }
                if (session.Writer != null)
                {
                    foreach (var (key, category, value) in AllLanguagesDefaults)
                    {
                        var item = new UnifiedItem(key, category, false, value);
                        if (item.TryRead(session, out object current) && !Equals(current, value) && item.Write(session, value))
                            stats.Restored++;
                    }
                }
                if (!session.Commit()) stats.Failed++;
            }

            if (_store.CollectionExists(Root))
                _store.DeleteCollection(Root);
            return $"Hints reset to Visual Studio defaults ({stats.Restored} settings changed{stats.FailedText}). Practice mode is OFF.";
        }

        public static string DisplayName(HintCategory category)
        {
            switch (category)
            {
                case HintCategory.MemberList: return "Member list (auto list members)";
                case HintCategory.ParameterInfo: return "Parameter information";
                case HintCategory.QuickInfo: return "Quick Info tooltips";
                case HintCategory.InlayHints: return "Inlay hints";
                case HintCategory.AiCompletions: return "AI ghost-text (Copilot / IntelliCode)";
                case HintCategory.CompletionTriggers: return "C# / VB completion triggers";
                default: return category.ToString();
            }
        }

        // ======================= core =======================

        private void DisableCategories(Session session, Func<HintCategory, bool> include, Stats stats)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (var item in DiscoverItems(session, include))
            {
                if (_store.PropertyExists(SnapshotCollection, item.Id))
                    continue;                                   // already saved & handled
                if (!item.TryRead(session, out object current))
                    continue;                                   // not available -> skip, never force
                _store.SetString(SnapshotCollection, item.Id, Encode(current));
                if (Equals(current, item.OffValue))
                    continue;                                   // already off -> nothing to change
                if (item.Write(session, item.OffValue)) stats.Changed++; else stats.Failed++;
            }
        }

        /// <summary>
        /// Write the saved values back. A snapshot entry is deleted ONLY when its value is back in place:
        /// immediately for per-language options, after a successful commit for Unified Settings.
        /// Entries that could not be read, written or committed stay in the snapshot (counted as Failed).
        /// </summary>
        private void RestoreSnapshot(Session session, Func<HintCategory, bool> include, Stats stats)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_store.CollectionExists(SnapshotCollection))
                return;

            var done = new List<string>();          // back in place (or nothing to do)
            var pendingCommit = new List<string>(); // queued in the Unified Settings writer
            foreach (string id in new List<string>(_store.GetPropertyNames(SnapshotCollection)))
            {
                var item = HintItem.FromId(id);
                if (item == null) { done.Add(id); continue; }   // unknown entry -> just drop it
                if (!include(item.Category))
                    continue;
                object saved = Decode(_store.GetString(SnapshotCollection, id));
                if (saved == null) { done.Add(id); continue; }

                if (!item.TryRead(session, out object current)) { stats.Failed++; continue; }   // keep, retry later
                if (Equals(current, saved)) { done.Add(id); continue; }                          // already right

                if (!item.Write(session, saved)) { stats.Failed++; continue; }                   // keep, retry later
                stats.Restored++;
                if (item is UnifiedItem) pendingCommit.Add(id); else done.Add(id);
            }

            if (pendingCommit.Count > 0)
            {
                if (session.Commit()) done.AddRange(pendingCommit);
                else { stats.Failed += pendingCommit.Count; stats.Restored -= pendingCommit.Count; }
            }

            foreach (string id in done)
                _store.DeleteProperty(SnapshotCollection, id);
        }

        /// <summary>All settings for the given categories that exist in this VS.</summary>
        private IEnumerable<HintItem> DiscoverItems(Session session, Func<HintCategory, bool> include)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var items = new List<HintItem>();

            if (_unified != null)
            {
                foreach (var (key, category, off, def) in UnifiedSpecs)
                    if (include(category)) items.Add(new UnifiedItem(key, category, off, def));
            }

            bool lists = include(HintCategory.MemberList) || include(HintCategory.ParameterInfo);
            bool quickInfo = include(HintCategory.QuickInfo) && _unified != null;
            if (!lists && !quickInfo)
                return items;

            var seenQuickInfo = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, guid) in EnumerateLanguages())
            {
                if (include(HintCategory.MemberList)) items.Add(new LangItem(guid, members: true));
                if (include(HintCategory.ParameterInfo)) items.Add(new LangItem(guid, members: false));
                if (quickInfo)
                {
                    string key = FindQuickInfoKey(session.Reader, name);
                    if (key == null) Log($"Quick Info: no unified setting found for language '{name}' (skipped).");
                    else if (seenQuickInfo.Add(key)) items.Add(new UnifiedItem(key, HintCategory.QuickInfo, false, true));
                }
            }
            return items;
        }

        /// <summary>
        /// "Show Quick Info tooltips on hover" exists per language as languages.&lt;moniker&gt;.general.quickInfoOnHover.
        /// Monikers are lower-case language names (csharp, basic, html, json, ...); only keys VS confirms are used.
        /// </summary>
        private static string FindQuickInfoKey(US.ISettingsReader reader, string languageName)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string lower = languageName.ToLowerInvariant();
            var candidates = new List<string> { lower, new string(Array.FindAll(lower.ToCharArray(), char.IsLetterOrDigit)) };
            if (lower == "c/c++") candidates.Add("cpp");

            foreach (string moniker in candidates)
            {
                if (moniker.Length == 0) continue;
                string key = "languages." + moniker + QuickInfoSuffix;
                try
                {
                    if (reader.GetValue<bool>(key, US.SettingReadOptions.RequireRegistration).Outcome == US.SettingRetrievalOutcome.Success)
                        return key;
                }
                catch (Exception) { /* not registered under this moniker */ }
            }
            return null;
        }

        /// <summary>All registered language services (C#, C++, VB, F#, TypeScript, JSON, XML, HTML, ...).</summary>
        private static List<(string Name, Guid Guid)> EnumerateLanguages()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var result = new List<(string, Guid)>();
            var seen = new HashSet<Guid>();
            try
            {
                using (var root = VSRegistry.RegistryRoot(__VsLocalRegistryType.RegType_Configuration))
                using (var services = root?.OpenSubKey("Languages\\Language Services"))
                {
                    if (services == null) return result;
                    foreach (string name in services.GetSubKeyNames())
                    {
                        using (var key = services.OpenSubKey(name))
                        {
                            if (key?.GetValue(null) is string g && Guid.TryParse(g, out Guid guid) && seen.Add(guid))
                                result.Add((name, guid));
                        }
                    }
                }
            }
            catch (Exception ex) { Log("Enumerating languages failed: " + ex.Message); }
            return result;
        }

        // ======================= value encoding =======================

        private static string Encode(object value)
        {
            switch (value)
            {
                case bool b: return "b:" + (b ? "true" : "false");
                case uint n: return "n:" + n.ToString(CultureInfo.InvariantCulture);
                default: return "s:" + value;
            }
        }

        private static object Decode(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length < 2 || text[1] != ':') return null;
            string body = text.Substring(2);
            switch (text[0])
            {
                case 'b': return body == "true";
                case 'n': return uint.TryParse(body, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint n) ? (object)n : null;
                case 's': return body;
                default: return null;
            }
        }

        private static void Log(string message)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ActivityLog.TryLogWarning(Root, message);
        }

        // ======================= helper types =======================

        private sealed class Stats
        {
            public int Changed, Restored, Failed;
            public string FailedText => Failed > 0 ? $", {Failed} failed - see ActivityLog" : "";
        }

        /// <summary>One operation: shared Unified Settings reader/writer, committed once at the end.</summary>
        private sealed class Session : IDisposable
        {
            public readonly HintSettings Owner;
            public readonly US.ISettingsReader Reader;
            public readonly US.ISettingsWriter Writer;

            public Session(HintSettings owner)
            {
                Owner = owner;
                if (owner._unified != null)
                {
                    Reader = owner._unified.GetReader();
                    Writer = owner._unified.GetWriter(Root);
                }
            }

            private bool _committed;
            private bool _commitOk;

            /// <summary>Commit queued Unified Settings changes once. True if they are really saved (or nothing was queued).</summary>
            public bool Commit()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_committed) return _commitOk;
                _committed = true;
                if (Writer == null) return _commitOk = true;
                try
                {
                    var result = Writer.RequestCommit("Practice mode");
                    _commitOk = result.Outcome == US.SettingCommitOutcome.Success || result.Outcome == US.SettingCommitOutcome.NoChangesQueued;
                    if (!_commitOk) Log($"Commit: {result.Outcome} {result.Message}");
                }
                catch (Exception ex) { Log($"Commit threw: {ex.Message}"); _commitOk = false; }
                return _commitOk;
            }

            public void Dispose() => Commit();
        }

        /// <summary>A single setting that Practice Mode can save, switch off and restore.</summary>
        private abstract class HintItem
        {
            public abstract string Id { get; }
            public abstract HintCategory Category { get; }
            public abstract object OffValue { get; }
            public abstract object DefaultValue { get; }
            public abstract bool TryRead(Session session, out object value);
            public abstract bool Write(Session session, object value);

            /// <summary>Rebuild an item from its snapshot id ("u:key", "lm:{guid}", "lp:{guid}").</summary>
            public static HintItem FromId(string id)
            {
                if (id.StartsWith("u:", StringComparison.Ordinal))
                {
                    string key = id.Substring(2);
                    foreach (var (k, category, off, def) in UnifiedSpecs)
                        if (k == key) return new UnifiedItem(k, category, off, def);
                    if (key.StartsWith("languages.", StringComparison.Ordinal) && key.EndsWith(QuickInfoSuffix, StringComparison.Ordinal))
                        return new UnifiedItem(key, HintCategory.QuickInfo, false, true);
                    return null;
                }
                bool members = id.StartsWith("lm:", StringComparison.Ordinal);
                if ((members || id.StartsWith("lp:", StringComparison.Ordinal)) && Guid.TryParse(id.Substring(3), out Guid guid))
                    return new LangItem(guid, members);
                return null;
            }
        }

        private sealed class UnifiedItem : HintItem
        {
            private readonly string _key;
            private readonly HintCategory _category;
            private readonly object _off;
            private readonly object _default;

            public UnifiedItem(string key, HintCategory category, object off, object def) { _key = key; _category = category; _off = off; _default = def; }

            public override string Id => "u:" + _key;
            public override HintCategory Category => _category;
            public override object OffValue => _off;
            public override object DefaultValue => _default;

            public override bool TryRead(Session session, out object value)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                value = null;
                if (session.Reader == null) return false;
                try
                {
                    if (_off is bool)
                    {
                        var r = session.Reader.GetValue<bool>(_key, US.SettingReadOptions.NoRequirements);
                        if (r.Outcome != US.SettingRetrievalOutcome.Success) { Log($"Read {_key}: {r.Outcome} {r.Message}"); return false; }
                        value = r.Value;
                    }
                    else
                    {
                        var r = session.Reader.GetValue<string>(_key, US.SettingReadOptions.NoRequirements);
                        if (r.Outcome != US.SettingRetrievalOutcome.Success) { Log($"Read {_key}: {r.Outcome} {r.Message}"); return false; }
                        value = r.Value;
                    }
                    return value != null;
                }
                catch (Exception ex) { Log($"Read {_key} threw: {ex.Message}"); return false; }
            }

            public override bool Write(Session session, object value)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (session.Writer == null) return false;
                try
                {
                    var result = value is bool b ? session.Writer.EnqueueChange(_key, b) : session.Writer.EnqueueChange(_key, (string)value);
                    bool ok = result.Outcome == US.SettingChangeOutcome.PendingCommit
                           || result.Outcome == US.SettingChangeOutcome.PendingCommitWithoutValidation;
                    if (!ok) Log($"Write {_key}={value}: {result.Outcome} {result.Message}");
                    return ok;
                }
                catch (Exception ex) { Log($"Write {_key} threw: {ex.Message}"); return false; }
            }
        }

        /// <summary>Per-language "Auto list members" (members=true) or "Parameter information" (members=false).</summary>
        private sealed class LangItem : HintItem
        {
            private readonly Guid _language;
            private readonly bool _members;

            public LangItem(Guid language, bool members) { _language = language; _members = members; }

            public override string Id => (_members ? "lm:" : "lp:") + _language.ToString("B");
            public override HintCategory Category => _members ? HintCategory.MemberList : HintCategory.ParameterInfo;
            public override object OffValue => 0u;
            public override object DefaultValue => 1u;

            private bool TryGet(Session session, out LANGPREFERENCES3 prefs)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                prefs = default;
                var tm = session.Owner._textManager;
                if (tm == null) return false;
                var arr = new LANGPREFERENCES3[1];
                arr[0].guidLang = _language;
                if (ErrorHandler.Failed(tm.GetUserPreferences4(null, arr, null))) return false;
                prefs = arr[0];
                return true;
            }

            public override bool TryRead(Session session, out object value)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                value = null;
                if (!TryGet(session, out var prefs)) return false;
                value = _members ? prefs.fAutoListMembers : prefs.fAutoListParams;
                return true;
            }

            public override bool Write(Session session, object value)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (!TryGet(session, out var prefs)) return false;
                if (_members) prefs.fAutoListMembers = (uint)value; else prefs.fAutoListParams = (uint)value;
                int hr = session.Owner._textManager.SetUserPreferences4(null, new[] { prefs }, null);
                if (ErrorHandler.Failed(hr)) Log($"SetUserPreferences4 {_language:B} failed: 0x{hr:X8}");
                return ErrorHandler.Succeeded(hr);
            }
        }
    }
}
