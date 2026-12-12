using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public class CPHInline
{
    // =========================================================================
    // PROJECT & UPDATE CONSTANTS
    // =========================================================================
    private const string ScriptVersion = "1.0.0-dev";
    private const string DefaultUpdateChannel = "dev";
    private const string GitHubRepoOwner = "neoshadow02";
    private const string GitHubRepoName = "sbot_plugin_center";
    private const string GitHubRepoUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName;
    private const string GitHubPublicReposUrl = "https://api.github.com/users/" + GitHubRepoOwner + "/repos?type=public&per_page=100";
    private const string GitHubCatalogRawTemplate = "https://raw.githubusercontent.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/{0}/plugins.json";
    private const string GitHubLatestReleaseTemplate = "https://api.github.com/repos/" + GitHubRepoOwner + "/{0}/releases/latest";
    private const string GitHubDevCommitTemplate = "https://api.github.com/repos/" + GitHubRepoOwner + "/{0}/commits/dev";
    private const string GitHubRawFileTemplate = "https://raw.githubusercontent.com/" + GitHubRepoOwner + "/{0}/{1}/{2}";
    private const string GitHubDevCommitsListUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/commits?sha=dev&per_page=15";
    private const string GitHubReleasesListUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases?per_page=10";
    private const string GitHubDevCommitsWebUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/commits/dev";
    private const string GitHubReleasesWebUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases";
    private const string GitHubReleaseUrlPrefix = "https://github.com/" + GitHubRepoOwner + "/";

    private const bool RequireSha256Verification = true;
    private const string Sha256SumsFileName = "SHA256SUMS";
    private const int MaxSha256SumsBytes = 64 * 1024;
    private const int MaxReleaseJsonBytes = 512 * 1024;
    private const int MaxCatalogJsonBytes = 512 * 1024;
    private const int MaxImportDownloadBytes = 2 * 1024 * 1024;
    private const int MaxImportDecompressedBytes = 4 * 1024 * 1024;

    private const string LogTag = "[PluginCenter]";
    private const string PluginsRootFolderName = "plugins";
    private const string PluginUpdatesFolderName = "updates";
    private const string PluginDataFolderName = "data";
    private const string PluginBackupsFolderName = "backups";
    private const string PluginSettingsFileName = "settings.json";
    private const string CatalogCacheFileName = "catalog_cache.json";
    private const string PluginReadmeLinkFileName = "readme.lnk";
    private const string PluginReadmeUrlFallbackFileName = "readme.url";
    private const string GitHubTokenFileName = "github_token.txt";
    private const string GitHubTokenEnvVar = "SBOT_PLUGIN_CENTER_GITHUB_TOKEN";
    private const string SecretDpapiPrefix = "dpapi:";

    private const int MaxSettingsBackups = 10;
    private const int UpdateCheckIntervalHours = 24;
    private const int ManualUpdateCooldownSeconds = 15;
    private const int HttpTimeoutMs = 10000;
    private const int DownloadTimeoutMs = 15000;
    private const int MaxChatMessageLength = 490;

    // Global variable keys
    private const string VarLanguage = "PLUGINCENTER_language";
    private const string VarScriptVersion = "PLUGINCENTER_script_version";
    private const string VarUpdateChannel = "PLUGINCENTER_update_channel";
    private const string VarInstalledDevSha = "PLUGINCENTER_installed_dev_sha";
    private const string VarLatestDevSha = "PLUGINCENTER_latest_dev_sha";
    private const string VarLatestVersion = "PLUGINCENTER_latest_version";
    private const string VarUpdateAvailable = "PLUGINCENTER_update_available";
    private const string VarLastUpdateCheckIso = "PLUGINCENTER_last_update_check_iso";
    private const string VarLastManualUpdateIso = "PLUGINCENTER_last_manual_update_iso";
    private const string VarDefaultInstallChannel = "PLUGINCENTER_default_install_channel";

    private static readonly object StateLock = new object();
    private static readonly object SettingsLock = new object();
    private static readonly object UiLock = new object();
    private static readonly object CacheLock = new object();

    private static Window ActiveSettingsWindow = null;
    private static PluginCenterSettings CachedSettings = null;
    private static DateTime CachedSettingsWriteUtc = DateTime.MinValue;
    private static DateTime CachedPublicReposUtc = DateTime.MinValue;
    private static HashSet<string> CachedPublicRepos = null;
    private static Dictionary<string, RemoteCheckCacheEntry> RemoteStatusCache = new Dictionary<string, RemoteCheckCacheEntry>(StringComparer.OrdinalIgnoreCase);

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly Regex StrictRepoNameRegex = new Regex(@"^[A-Za-z0-9._-]{2,80}$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictTagNameRegex = new Regex(@"^[vV]?\d+\.\d+(?:\.\d+){0,2}(?:-[0-9A-Za-z.-]+)?$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictCleanVersionRegex = new Regex(@"^\d+\.\d+(?:\.\d+){0,2}$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictShaRegex = new Regex(@"^[0-9a-fA-F]{7,64}$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictFolderRegex = new Regex(@"^(?:\d+\.\d+(?:\.\d+){0,2}|dev-[0-9a-f]{7,12})$", RegexOptions.Compiled, RegexTimeout);

    private static readonly string[] MessageKeys = new string[]
    {
        "pcMsgUpdateAvailable",
        "pcMsgUpdateUpToDate",
        "pcMsgUpdateCheckFailed",
        "pcMsgUpdateDenied",
        "pcMsgUpdateDownloadSuccess",
        "pcMsgUpdateDownloadFileOnly",
        "pcMsgUpdateDownloadFailed",
        "pcMsgUpdateDownloadDenied"
    };

    // =========================================================================
    // DATA MODELS
    // =========================================================================
    private class PluginCenterSettings
    {
        public int SchemaVersion { get; set; } = 1;
        public string DefaultInstallChannel { get; set; } = "stable";
        public bool AutoCloseOnImportCopy { get; set; } = true;
        public int CatalogCacheMinutes { get; set; } = 15;
        public string UpdateChannel { get; set; } = DefaultUpdateChannel;
        public bool CheckForUpdates { get; set; } = true;
        public bool UpdateNotifyChat { get; set; } = true;
        public bool DebugMode { get; set; } = false;
        public string Language { get; set; } = "de";
        public Dictionary<string, string> CustomMessages { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public PluginCenterSettings()
        {
            SchemaVersion = 1;
            DefaultInstallChannel = "stable";
            AutoCloseOnImportCopy = true;
            CatalogCacheMinutes = 15;
            UpdateChannel = DefaultUpdateChannel;
            CheckForUpdates = true;
            UpdateNotifyChat = true;
            DebugMode = false;
            Language = "de";
            CustomMessages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public static PluginCenterSettings CreateDefaults()
        {
            var s = new PluginCenterSettings();
            s.Normalize();
            return s;
        }

        public PluginCenterSettings Clone()
        {
            string json = JsonConvert.SerializeObject(this);
            PluginCenterSettings copy = JsonConvert.DeserializeObject<PluginCenterSettings>(json) ?? CreateDefaults();
            copy.Normalize();
            return copy;
        }

        public void Normalize()
        {
            SchemaVersion = 1;
            DefaultInstallChannel = string.Equals((DefaultInstallChannel ?? "").Trim(), "dev", StringComparison.OrdinalIgnoreCase) ? "dev" : "stable";
            if (CatalogCacheMinutes < 1) CatalogCacheMinutes = 1;
            if (CatalogCacheMinutes > 120) CatalogCacheMinutes = 120;
            UpdateChannel = string.Equals((UpdateChannel ?? "").Trim(), "stable", StringComparison.OrdinalIgnoreCase) ? "stable" : "dev";
            Language = string.IsNullOrWhiteSpace(Language) ? "de" : Language.Trim().ToLowerInvariant();
            if (CustomMessages == null)
                CustomMessages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            else
                CustomMessages = new Dictionary<string, string>(CustomMessages, StringComparer.OrdinalIgnoreCase);
        }
    }

    private class PluginCatalogFile
    {
        public int SchemaVersion { get; set; } = 1;
        public string Owner { get; set; } = GitHubRepoOwner;
        public List<PluginCatalogEntry> Plugins { get; set; } = new List<PluginCatalogEntry>();
    }

    private class PluginCatalogEntry
    {
        public string Repo { get; set; } = "";
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "🧩";
        public string Category { get; set; } = "Utilities";
        public string Description { get; set; } = "";
        public string OpenGuiAction { get; set; } = "";
        public string ScriptVersionVar { get; set; } = "";
        public string UpdateChannelVar { get; set; } = "";
        public string InstalledDevShaVar { get; set; } = "";
        public string LanguageVar { get; set; } = "";
        public bool HasOverlay { get; set; } = false;
        public string MinStreamerBotVersion { get; set; } = "1.0.7";
        public List<string> Tags { get; set; } = new List<string>();
    }

    private class PluginRuntimeItem
    {
        public PluginCatalogEntry Entry { get; set; }
        public bool IsInstalled { get; set; }
        public bool HasSettingsFile { get; set; }
        public string InstalledVersion { get; set; } = "";
        public string InstalledDevSha { get; set; } = "";
        public string ActiveChannel { get; set; } = "stable";
        public string LocalPluginDir { get; set; } = "";
        public string RemoteVersion { get; set; } = "";
        public string RemoteSha { get; set; } = "";
        public string RemoteDate { get; set; } = "";
        public string RemoteTagOrRef { get; set; } = "";
        public string RemoteReleaseUrl { get; set; } = "";
        public bool RemoteChecked { get; set; }
        public bool UpdateAvailable { get; set; }
        public string RemoteError { get; set; } = "";
    }

    private class RemoteCheckCacheEntry
    {
        public DateTime CheckedUtc { get; set; }
        public string Channel { get; set; }
        public string RemoteVersion { get; set; }
        public string RemoteSha { get; set; }
        public string RemoteDate { get; set; }
        public string TagOrRef { get; set; }
        public string ReleaseUrl { get; set; }
        public string ErrorMessage { get; set; }
    }

    private class PackageDownloadResult
    {
        public bool Success { get; set; }
        public bool UpToDate { get; set; }
        public bool CopiedToClipboard { get; set; }
        public string RepoName { get; set; } = "";
        public string Channel { get; set; } = "";
        public string FileName { get; set; } = "";
        public string DisplayVersion { get; set; } = "";
        public string FilePath { get; set; } = "";
        public string PayloadText { get; set; } = "";
        public string ReleaseUrl { get; set; } = "";
        public string ErrorMessage { get; set; } = "";
    }

    private class BatchLanguageApplyResult
    {
        public string TargetLanguage { get; set; } = "";
        public bool Rejected { get; set; }
        public string RejectReason { get; set; } = "";
        public List<string> UpdatedPlugins { get; set; } = new List<string>();
        public List<string> SkippedPlugins { get; set; } = new List<string>();
        public List<string> FailedPlugins { get; set; } = new List<string>();
    }

    private class PluginVarDescriptor
    {
        public string Key { get; set; }
        public string Category { get; set; }
        public string Type { get; set; }
        public string DefaultValue { get; set; }
        public string Description { get; set; }
        public bool Persisted { get; set; }
    }

    // =========================================================================
    // PUBLIC ENTRY POINTS (STREAMER.BOT ACTIONS)
    // =========================================================================
    public bool Execute()
    {
        return StartupUpdateCheck();
    }

    public bool StartupUpdateCheck()
    {
        try
        {
            EnsurePluginDirectoryAndReadmeLink();
            PluginCenterSettings s = GetLoadedSettings();
            ApplySettingsToRuntimeGlobals(s);
            TryRunScheduledUpdateCheck(GetStoredLanguageFast());
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} Error in StartupUpdateCheck: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    public bool OpenSettingsGui()
    {
        try
        {
            EnsurePluginDirectoryAndReadmeLink();
            PluginCenterSettings s = GetLoadedSettings();
            ApplySettingsToRuntimeGlobals(s);

            lock (UiLock)
            {
                if (ActiveSettingsWindow != null)
                {
                    Window existing = ActiveSettingsWindow;
                    try
                    {
                        existing.Dispatcher.Invoke(new Action(delegate
                        {
                            if (existing.WindowState == WindowState.Minimized)
                                existing.WindowState = WindowState.Normal;
                            existing.Activate();
                            existing.Topmost = true;
                            existing.Topmost = false;
                            existing.Focus();
                        }));
                    }
                    catch { }
                    return true;
                }
            }

            Thread t = new Thread(RunSettingsGuiThread);
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} Could not open Settings GUI: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    public bool CheckForUpdate()
    {
        string lang = GetStoredLanguageFast();
        try
        {
            if (!IsBroadcasterOrEditorTest(out string user))
            {
                SafeSendMessage(Msg("pcMsgUpdateDenied", lang).Replace("%user%", user));
                return true;
            }
            if (!CheckManualUpdateCooldown())
                return true;

            PluginCenterSettings s = GetLoadedSettings();
            string rawInput = GetArgString("rawInput");
            string channel = s.UpdateChannel;
            if (rawInput.IndexOf("stable", StringComparison.OrdinalIgnoreCase) >= 0) channel = "stable";
            else if (rawInput.IndexOf("dev", StringComparison.OrdinalIgnoreCase) >= 0) channel = "dev";

            PluginRuntimeItem self = BuildSelfRuntimeItem(s, channel);
            CheckPluginRemoteStatus(self, channel, forceRefresh: true, cacheMinutes: 1);

            if (!string.IsNullOrEmpty(self.RemoteError))
            {
                SafeSendMessage(Msg("pcMsgUpdateCheckFailed", lang).Replace("%error%", self.RemoteError));
                return true;
            }

            CPH.SetGlobalVar(VarLatestVersion, self.RemoteVersion ?? "", true);
            CPH.SetGlobalVar(VarUpdateAvailable, self.UpdateAvailable, true);
            if (channel == "dev" && !string.IsNullOrEmpty(self.RemoteSha))
                CPH.SetGlobalVar(VarLatestDevSha, self.RemoteSha, true);
            CPH.SetGlobalVar(VarLastUpdateCheckIso, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), true);

            string key = self.UpdateAvailable ? "pcMsgUpdateAvailable" : "pcMsgUpdateUpToDate";
            SafeSendMessage(Msg(key, lang)
                .Replace("%currentVersion%", ScriptVersion)
                .Replace("%latestVersion%", self.RemoteVersion ?? "")
                .Replace("%url%", self.RemoteReleaseUrl ?? GitHubRepoUrl));
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} CheckForUpdate failed: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    public bool DownloadUpdate()
    {
        string lang = GetStoredLanguageFast();
        try
        {
            if (!IsBroadcasterOrEditorTest(out string user))
            {
                SafeSendMessage(Msg("pcMsgUpdateDownloadDenied", lang).Replace("%user%", user));
                return true;
            }
            if (!CheckManualUpdateCooldown())
                return true;

            PluginCenterSettings s = GetLoadedSettings();
            string rawInput = GetArgString("rawInput");
            bool force = rawInput.IndexOf("force", StringComparison.OrdinalIgnoreCase) >= 0;
            bool fullImport = rawInput.IndexOf("full", StringComparison.OrdinalIgnoreCase) >= 0;
            bool rollback = rawInput.IndexOf("rollback", StringComparison.OrdinalIgnoreCase) >= 0;
            string channel = rollback ? "stable" : s.UpdateChannel;
            if (rawInput.IndexOf("stable", StringComparison.OrdinalIgnoreCase) >= 0) channel = "stable";
            else if (rawInput.IndexOf("dev", StringComparison.OrdinalIgnoreCase) >= 0) channel = "dev";

            PluginRuntimeItem self = BuildSelfRuntimeItem(s, channel);
            PackageDownloadResult res = DownloadPluginPackage(self.Entry, channel, fullImport, force || rollback, self);
            if (!res.Success)
            {
                SafeSendMessage(Msg("pcMsgUpdateDownloadFailed", lang).Replace("%error%", res.ErrorMessage ?? "Unbekannter Fehler"));
                return true;
            }
            if (res.UpToDate)
            {
                SafeSendMessage(Msg("pcMsgUpdateUpToDate", lang)
                    .Replace("%currentVersion%", ScriptVersion)
                    .Replace("%latestVersion%", res.DisplayVersion ?? ScriptVersion));
                return true;
            }

            bool copied = TryCopyTextToClipboardSta(res.PayloadText);
            string msgKey = copied ? "pcMsgUpdateDownloadSuccess" : "pcMsgUpdateDownloadFileOnly";
            SafeSendMessage(Msg(msgKey, lang)
                .Replace("%latestVersion%", res.DisplayVersion ?? "")
                .Replace("%filePath%", FormatChatSafePath(res.FilePath)));
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} DownloadUpdate failed: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    // =========================================================================
    // PUBLIC CATALOG & LOCAL PLUGIN DETECTION ENGINE
    // =========================================================================
    private static List<PluginCatalogEntry> CreateBuiltInFallbackCatalog()
    {
        return new List<PluginCatalogEntry>
        {
            new PluginCatalogEntry { Repo = "sbot_plugin_center", Name = "Plugin Center", Icon = "🧩", Category = "System & Management", Description = "Zentraler Plugin-Manager & Installer für alle öffentlichen sbot_*-Plugins inkl. Update-Prüfung und Stable/Dev-Switch.", OpenGuiAction = "[Plugin Center] - Settings GUI - Open GUI", ScriptVersionVar = "PLUGINCENTER_script_version", UpdateChannelVar = "PLUGINCENTER_update_channel", InstalledDevShaVar = "PLUGINCENTER_installed_dev_sha", LanguageVar = "PLUGINCENTER_language", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "system", "installer", "updater" } },
            new PluginCatalogEntry { Repo = "sbot_rewardmenu", Name = "Reward Menu Controller", Icon = "🎛️", Category = "Twitch Rewards", Description = "Verschachtelbare Kanalpunkte-Submenüs, Live-Simulator und ID-erhaltendes Umbenennen (01_ / Zero-Width).", OpenGuiAction = "[Reward Menu] - Settings GUI - Open GUI", ScriptVersionVar = "REWARDMENU_script_version", UpdateChannelVar = "REWARDMENU_update_channel", InstalledDevShaVar = "REWARDMENU_installed_dev_sha", LanguageVar = "REWARDMENU_language", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "twitch", "rewards", "menu" } },
            new PluginCatalogEntry { Repo = "sbot_overlay_zelda", Name = "Zelda Overlay Suite", Icon = "🛡️", Category = "Overlays & Visuals", Description = "Interaktives Zelda-Overlay (Ocarina, Wind Waker, HUD, Startscreen, Credits, Subathon & Giveaway-Widget).", OpenGuiAction = "[Zelda Overlay] - Settings GUI - Open GUI", ScriptVersionVar = "OVERLAY_script_version", UpdateChannelVar = "OVERLAY_update_channel", InstalledDevShaVar = "OVERLAY_installed_dev_sha", LanguageVar = "OVERLAY_overlayLanguage", HasOverlay = true, MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "overlay", "zelda", "hud" } },
            new PluginCatalogEntry { Repo = "sbot_subathon", Name = "Subathon Timer", Icon = "⏱️", Category = "Stream Events", Description = "Flexibler Subathon-Countdown-Timer mit Event-Zeitgutschrift/-abzug, Caps, Pause und Settings-GUI.", OpenGuiAction = "[Subathon] - Settings GUI - Open GUI", ScriptVersionVar = "SUBATHON_script_version", UpdateChannelVar = "SUBATHON_update_channel", InstalledDevShaVar = "SUBATHON_installed_dev_sha", LanguageVar = "SUBATHON_subathonLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "subathon", "timer", "events" } },
            new PluginCatalogEntry { Repo = "sbot_giveaway", Name = "Giveaway Manager", Icon = "🎁", Category = "Community & Games", Description = "Komplettes Giveaway-System mit Ticket-Multiplikatoren, Sub-Bonus, Ausschlusslisten und Auslosung.", OpenGuiAction = "[Giveaway] - Settings GUI - Open GUI", ScriptVersionVar = "GIVEAWAY_script_version", UpdateChannelVar = "GIVEAWAY_giveawayUpdateChannel", InstalledDevShaVar = "GIVEAWAY_installed_dev_sha", LanguageVar = "GIVEAWAY_giveawayLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "giveaway", "raffle" } },
            new PluginCatalogEntry { Repo = "sbot_bankheist", Name = "Bankheist Minigame", Icon = "💰", Category = "Community & Games", Description = "Interaktives Chat-Minigame (Banküberfall) mit Gruppen-Chancen, Cooldowns und Rängen.", OpenGuiAction = "[Bankheist] - Settings GUI - Open GUI", ScriptVersionVar = "heist_script_version", UpdateChannelVar = "heist_update_channel", InstalledDevShaVar = "heist_installed_dev_sha", LanguageVar = "heistLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "minigame", "chat" } },
            new PluginCatalogEntry { Repo = "sbot_multirank", Name = "MultiRank & Punkte-System", Icon = "🏆", Category = "Community & Games", Description = "Mehrere unabhängige Rang- und Punktesysteme mit Leaderboards und MixItUp-Migration.", OpenGuiAction = "[Multirank] - Settings GUI - Open GUI", ScriptVersionVar = "MULTIRANK_script_version", UpdateChannelVar = "MULTIRANK_updateChannel", InstalledDevShaVar = "MULTIRANK_installed_dev_sha", LanguageVar = "MULTIRANK_multirankLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "ranks", "points", "leaderboard" } },
            new PluginCatalogEntry { Repo = "sbot_ai_chat", Name = "AI Chat Assistant", Icon = "🤖", Category = "Chat & Automation", Description = "KI-gestützter Chat-Assistent mit Persönlichkeiten, Cooldowns, Filtern und sicherer API-Key-Verwaltung.", OpenGuiAction = "[AI Chat] - Settings GUI - Open GUI", ScriptVersionVar = "AICHAT_script_version", UpdateChannelVar = "AICHAT_aiChatUpdateChannel", InstalledDevShaVar = "AICHAT_installed_dev_sha", LanguageVar = "AICHAT_aiChatLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "ai", "chat" } },
            new PluginCatalogEntry { Repo = "sbot_counter", Name = "Universal Counter", Icon = "🔢", Category = "Utilities", Description = "Beliebig viele benutzerdefinierte Stream-Zähler (Tode, Siege, Wins) inkl. OBS-Textdatei-Export.", OpenGuiAction = "[Counter] - Settings GUI - Open GUI", ScriptVersionVar = "SBOT_COUNTER_script_version", UpdateChannelVar = "SBOT_COUNTER_counterUpdateChannel", InstalledDevShaVar = "SBOT_COUNTER_installed_dev_sha", LanguageVar = "SBOT_COUNTER_counterLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "counter", "obs" } },
            new PluginCatalogEntry { Repo = "sbot_stringreplace", Name = "String Replace & Filter", Icon = "✂️", Category = "Utilities", Description = "Regelbasierte Textersetzung und Wörterbuch-Filter für TTS, Overlays und Chat-Nachrichten.", OpenGuiAction = "[String Replace] - Settings GUI - Open GUI", ScriptVersionVar = "STRREPLACE_script_version", UpdateChannelVar = "STRREPLACE_strReplaceUpdateChannel", InstalledDevShaVar = "STRREPLACE_installed_dev_sha", LanguageVar = "STRREPLACE_strReplaceLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "filter", "tts" } },
            new PluginCatalogEntry { Repo = "sbot_excel_key_manager", Name = "Excel Key Manager", Icon = "🔑", Category = "Utilities", Description = "Verwaltet Game-Keys aus Excel/CSV-Tabellen und versendet gewonnene Keys automatisch per Whisper.", OpenGuiAction = "[Excel Key Manager] - Settings GUI - Open GUI", ScriptVersionVar = "SBOT_EXCEL_script_version", UpdateChannelVar = "SBOT_EXCEL_excelUpdateChannel", InstalledDevShaVar = "SBOT_EXCEL_installed_dev_sha", LanguageVar = "SBOT_EXCEL_excelLanguage", MinStreamerBotVersion = "1.0.7", Tags = new List<string> { "keys", "excel", "whisper" } }
        };
    }

    // Strict Public-Only filter: intentionally queries GitHub WITHOUT Authorization header
    // and additionally verifies private == false on every item!
    private HashSet<string> FetchPublicRepoNames(bool forceRefresh, int cacheMinutes, out string error)
    {
        error = "";
        lock (CacheLock)
        {
            if (!forceRefresh && CachedPublicRepos != null &&
                (DateTime.UtcNow - CachedPublicReposUtc).TotalMinutes < Math.Max(1, cacheMinutes))
            {
                return new HashSet<string>(CachedPublicRepos, StringComparer.OrdinalIgnoreCase);
            }
        }

        try
        {
            string body = HttpGetStringStrict(GitHubPublicReposUrl, MaxCatalogJsonBytes, HttpTimeoutMs, includeAuthToken: false);
            JArray arr = JArray.Parse(body);
            var publicSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JToken tok in arr)
            {
                bool isPrivate = tok["private"] != null && tok["private"].Value<bool>();
                string name = tok["name"] != null ? tok["name"].Value<string>() : "";
                if (!isPrivate && !string.IsNullOrWhiteSpace(name) && StrictRepoNameRegex.IsMatch(name.Trim()))
                    publicSet.Add(name.Trim());
            }

            lock (CacheLock)
            {
                CachedPublicRepos = new HashSet<string>(publicSet, StringComparer.OrdinalIgnoreCase);
                CachedPublicReposUtc = DateTime.UtcNow;
            }
            return publicSet;
        }
        catch (Exception ex)
        {
            error = SanitizeLogText(ex.Message);
            CPH.LogWarn($"{LogTag} Public repo query failed: {error}");
            lock (CacheLock)
            {
                if (CachedPublicRepos != null)
                    return new HashSet<string>(CachedPublicRepos, StringComparer.OrdinalIgnoreCase);
            }
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static List<PluginCatalogEntry> FilterCatalogByPublicRepos(List<PluginCatalogEntry> catalog, HashSet<string> publicRepos)
    {
        var result = new List<PluginCatalogEntry>();
        if (catalog == null || publicRepos == null || publicRepos.Count == 0)
            return result;

        for (int i = 0; i < catalog.Count; i++)
        {
            PluginCatalogEntry e = catalog[i];
            if (e == null || string.IsNullOrWhiteSpace(e.Repo)) continue;
            if (publicRepos.Contains(e.Repo.Trim()))
                result.Add(e);
        }
        return result;
    }

    private List<PluginCatalogEntry> LoadCatalogEntriesRaw(string channel, bool forceRemote, out string sourceNote)
    {
        sourceNote = "Fallback";
        string branchRef = string.Equals(channel, "dev", StringComparison.OrdinalIgnoreCase) ? "dev" : "main";
        string cachePath = Path.Combine(GetPluginDataDir(GitHubRepoName), CatalogCacheFileName);

        // 1. Try remote plugins.json from GitHub
        if (forceRemote || !File.Exists(cachePath) || (DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath)).TotalMinutes >= 15)
        {
            string[] tryRefs = branchRef == "dev" ? new string[] { "dev", "main" } : new string[] { "main", "dev" };
            for (int ri = 0; ri < tryRefs.Length; ri++)
            {
                try
                {
                    string url = string.Format(CultureInfo.InvariantCulture, GitHubCatalogRawTemplate, tryRefs[ri]);
                    string json = HttpGetStringStrict(url, MaxCatalogJsonBytes, HttpTimeoutMs, includeAuthToken: false);
                    PluginCatalogFile parsed = JsonConvert.DeserializeObject<PluginCatalogFile>(json);
                    if (parsed != null && parsed.Plugins != null && parsed.Plugins.Count > 0)
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(cachePath));
                            AtomicWriteUtf8(cachePath, json);
                        }
                        catch { }
                        sourceNote = "GitHub (" + tryRefs[ri] + ")";
                        return parsed.Plugins;
                    }
                }
                catch { }
            }
        }

        // 2. Try local cache
        try
        {
            if (File.Exists(cachePath))
            {
                string cachedJson = File.ReadAllText(cachePath, Encoding.UTF8);
                PluginCatalogFile parsed = JsonConvert.DeserializeObject<PluginCatalogFile>(cachedJson);
                if (parsed != null && parsed.Plugins != null && parsed.Plugins.Count > 0)
                {
                    sourceNote = "Lokaler Cache";
                    return parsed.Plugins;
                }
            }
        }
        catch { }

        // 3. Built-in fallback
        return CreateBuiltInFallbackCatalog();
    }

    private List<PluginRuntimeItem> LoadPublicPluginCatalogWithLocalState(PluginCenterSettings s, bool forceRefresh, out string catalogStatus)
    {
        int cacheMin = s != null ? s.CatalogCacheMinutes : 15;
        string chan = s != null ? s.UpdateChannel : DefaultUpdateChannel;
        List<PluginCatalogEntry> rawEntries = LoadCatalogEntriesRaw(chan, forceRefresh, out string srcNote);
        HashSet<string> publicRepos = FetchPublicRepoNames(forceRefresh, cacheMin, out string pubErr);

        List<PluginCatalogEntry> visibleEntries = FilterCatalogByPublicRepos(rawEntries, publicRepos);
        var items = new List<PluginRuntimeItem>(visibleEntries.Count);
        for (int i = 0; i < visibleEntries.Count; i++)
            items.Add(InspectLocalPluginState(visibleEntries[i], s != null ? s.DefaultInstallChannel : "stable"));

        if (!string.IsNullOrEmpty(pubErr))
            catalogStatus = "⚠️ Public-Check fehlgeschlagen (" + pubErr + ") • " + items.Count + " Public-Plugins";
        else
            catalogStatus = "Katalog: " + srcNote + " • " + items.Count + " öffentliche Plugins (von " + rawEntries.Count + " gelisteten)";
        return items;
    }

    private PluginRuntimeItem BuildSelfRuntimeItem(PluginCenterSettings s, string channelOverride)
    {
        var selfEntry = new PluginCatalogEntry
        {
            Repo = GitHubRepoName,
            Name = "Plugin Center",
            Icon = "🧩",
            Category = "System & Management",
            OpenGuiAction = "[Plugin Center] - Settings GUI - Open GUI",
            ScriptVersionVar = VarScriptVersion,
            UpdateChannelVar = VarUpdateChannel,
            InstalledDevShaVar = VarInstalledDevSha
        };
        PluginRuntimeItem item = InspectLocalPluginState(selfEntry, s != null ? s.UpdateChannel : DefaultUpdateChannel);
        item.IsInstalled = true;
        item.InstalledVersion = ScriptVersion;
        if (!string.IsNullOrWhiteSpace(channelOverride))
            item.ActiveChannel = NormalizeChannel(channelOverride);
        return item;
    }

    private PluginRuntimeItem InspectLocalPluginState(PluginCatalogEntry entry, string defaultChannel)
    {
        string repo = entry != null ? (entry.Repo ?? "").Trim() : "";
        string pluginDir = GetPluginBaseDir(repo);
        string settingsPath = Path.Combine(GetPluginDataDir(repo), PluginSettingsFileName);

        var item = new PluginRuntimeItem
        {
            Entry = entry,
            LocalPluginDir = pluginDir,
            ActiveChannel = NormalizeChannel(defaultChannel)
        };

        bool isSelf = string.Equals(repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase);
        if (isSelf)
        {
            item.IsInstalled = true;
            item.InstalledVersion = ScriptVersion;
        }

        // 1. Check settings.json on disk
        try
        {
            if (File.Exists(settingsPath))
            {
                item.HasSettingsFile = true;
                item.IsInstalled = true;
                string json = File.ReadAllText(settingsPath, Encoding.UTF8);
                JObject obj = JObject.Parse(json);
                JToken chTok = obj["UpdateChannel"];
                if (chTok != null && !string.IsNullOrWhiteSpace(chTok.ToString()))
                    item.ActiveChannel = NormalizeChannel(chTok.ToString());
            }
            else if (Directory.Exists(pluginDir))
            {
                item.IsInstalled = true;
            }
        }
        catch { }

        // 2. Check Streamer.bot Global Variables
        try
        {
            if (!string.IsNullOrWhiteSpace(entry.ScriptVersionVar))
            {
                string gv = GetGlobalStringRaw(entry.ScriptVersionVar);
                if (!string.IsNullOrWhiteSpace(gv))
                {
                    item.InstalledVersion = gv.Trim();
                    item.IsInstalled = true;
                }
            }
            if (!string.IsNullOrWhiteSpace(entry.UpdateChannelVar))
            {
                string gc = GetGlobalStringRaw(entry.UpdateChannelVar);
                if (!string.IsNullOrWhiteSpace(gc))
                    item.ActiveChannel = NormalizeChannel(gc);
            }
            if (!string.IsNullOrWhiteSpace(entry.InstalledDevShaVar))
            {
                string gsha = GetGlobalStringRaw(entry.InstalledDevShaVar);
                if (!string.IsNullOrWhiteSpace(gsha))
                    item.InstalledDevSha = gsha.Trim();
            }
            if (string.IsNullOrWhiteSpace(item.InstalledDevSha))
            {
                string updDir = GetPluginUpdatesDir(repo);
                if (Directory.Exists(updDir))
                {
                    string latestDevDir = null;
                    DateTime latestWrite = DateTime.MinValue;
                    string[] dirs = Directory.GetDirectories(updDir, "dev-*");
                    for (int di = 0; di < dirs.Length; di++)
                    {
                        DateTime wt = Directory.GetLastWriteTimeUtc(dirs[di]);
                        if (wt > latestWrite) { latestWrite = wt; latestDevDir = Path.GetFileName(dirs[di]); }
                    }
                    if (!string.IsNullOrEmpty(latestDevDir) && latestDevDir.Length > 4)
                        item.InstalledDevSha = latestDevDir.Substring(4);
                }
            }
        }
        catch { }

        return item;
    }

    private void CheckPluginRemoteStatus(PluginRuntimeItem item, string channel, bool forceRefresh, int cacheMinutes)
    {
        if (item == null || item.Entry == null || string.IsNullOrWhiteSpace(item.Entry.Repo))
            return;

        string repo = item.Entry.Repo.Trim();
        string normChan = NormalizeChannel(channel);
        string cacheKey = repo + "|" + normChan;

        RemoteCheckCacheEntry cached = null;
        if (!forceRefresh)
        {
            lock (CacheLock)
            {
                if (RemoteStatusCache.TryGetValue(cacheKey, out RemoteCheckCacheEntry found) &&
                    (DateTime.UtcNow - found.CheckedUtc).TotalMinutes < Math.Max(1, cacheMinutes))
                {
                    cached = found;
                }
            }
        }

        if (cached != null)
        {
            ApplyRemoteCacheToItem(item, cached);
            return;
        }

        var fresh = new RemoteCheckCacheEntry
        {
            CheckedUtc = DateTime.UtcNow,
            Channel = normChan,
            ReleaseUrl = "https://github.com/" + GitHubRepoOwner + "/" + repo
        };

        try
        {
            if (normChan == "dev")
            {
                string url = string.Format(CultureInfo.InvariantCulture, GitHubDevCommitTemplate, repo);
                string body = HttpGetStringStrict(url, MaxReleaseJsonBytes, HttpTimeoutMs, includeAuthToken: true);
                JObject obj = JObject.Parse(body);
                string sha = obj["sha"] != null ? obj["sha"].Value<string>() : "";
                if (string.IsNullOrWhiteSpace(sha) || !StrictShaRegex.IsMatch(sha))
                    throw new Exception("Ungültige Dev-Commit-SHA von GitHub.");
                string shortSha = sha.Substring(0, Math.Min(7, sha.Length)).ToLowerInvariant();
                string commitDate = "";
                if (obj["commit"] != null && obj["commit"]["author"] != null && obj["commit"]["author"]["date"] != null)
                {
                    string rawDate = obj["commit"]["author"]["date"].Value<string>() ?? "";
                    if (DateTime.TryParse(rawDate, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime dt))
                        commitDate = dt.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
                }
                fresh.RemoteSha = sha;
                fresh.RemoteDate = commitDate;
                fresh.TagOrRef = sha;
                fresh.RemoteVersion = "Commit " + shortSha + (string.IsNullOrEmpty(commitDate) ? "" : (" (" + commitDate + ")"));
                fresh.ReleaseUrl = "https://github.com/" + GitHubRepoOwner + "/" + repo + "/tree/dev";
            }
            else
            {
                string url = string.Format(CultureInfo.InvariantCulture, GitHubLatestReleaseTemplate, repo);
                string body = HttpGetStringStrict(url, MaxReleaseJsonBytes, HttpTimeoutMs, includeAuthToken: true);
                JObject obj = JObject.Parse(body);
                string tag = obj["tag_name"] != null ? obj["tag_name"].Value<string>() : "";
                if (string.IsNullOrWhiteSpace(tag) || !StrictTagNameRegex.IsMatch(tag.Trim()))
                    throw new Exception("Kein gültiges Stable-Release gefunden.");
                fresh.TagOrRef = tag.Trim();
                fresh.RemoteVersion = "v" + CleanVersionString(tag.Trim());
                string htmlUrl = obj["html_url"] != null ? obj["html_url"].Value<string>() : "";
                fresh.ReleaseUrl = ValidateReleaseUrl(htmlUrl, repo);
            }
        }
        catch (WebException wex)
        {
            HttpWebResponse hresp = wex.Response as HttpWebResponse;
            if (hresp != null && (int)hresp.StatusCode == 404 && normChan == "stable")
                fresh.ErrorMessage = "Noch kein Stable-Release veröffentlicht (auf DEV wechseln)";
            else
                fresh.ErrorMessage = SanitizeLogText(wex.Message);
        }
        catch (Exception ex)
        {
            fresh.ErrorMessage = SanitizeLogText(ex.Message);
        }

        lock (CacheLock)
        {
            RemoteStatusCache[cacheKey] = fresh;
        }
        ApplyRemoteCacheToItem(item, fresh);
    }

    private static void ApplyRemoteCacheToItem(PluginRuntimeItem item, RemoteCheckCacheEntry c)
    {
        item.RemoteChecked = true;
        item.RemoteVersion = c.RemoteVersion ?? "";
        item.RemoteSha = c.RemoteSha ?? "";
        item.RemoteDate = c.RemoteDate ?? "";
        item.RemoteTagOrRef = c.TagOrRef ?? "";
        item.RemoteReleaseUrl = c.ReleaseUrl ?? "";
        item.RemoteError = c.ErrorMessage ?? "";
        item.UpdateAvailable = false;

        if (!string.IsNullOrEmpty(item.RemoteError) || !item.IsInstalled)
            return;

        if (string.Equals(c.Channel, "dev", StringComparison.OrdinalIgnoreCase))
        {
            string localSha = (item.InstalledDevSha ?? "").Trim();
            string remoteShort = !string.IsNullOrEmpty(c.RemoteSha) ? c.RemoteSha.Substring(0, Math.Min(7, c.RemoteSha.Length)) : "";
            if (string.IsNullOrEmpty(localSha) || !localSha.StartsWith(remoteShort, StringComparison.OrdinalIgnoreCase))
                item.UpdateAvailable = true;
        }
        else
        {
            string localVer = CleanVersionString(item.InstalledVersion);
            string remoteVer = CleanVersionString(c.RemoteVersion);
            bool localIsDev = (item.InstalledVersion ?? "").IndexOf("-dev", StringComparison.OrdinalIgnoreCase) >= 0;
            if (localIsDev)
                item.UpdateAvailable = true;
            else if (CompareSemanticVersions(remoteVer, localVer) > 0)
                item.UpdateAvailable = true;
        }
    }

    // =========================================================================
    // CHANNEL SWITCHER & SHA-256 VERIFIED PACKAGE DOWNLOADER
    // =========================================================================
    private static string FormatInstalledVersionDisplay(PluginRuntimeItem item)
    {
        if (item == null || !item.IsInstalled) return "(nicht installiert)";
        string baseVer = string.IsNullOrWhiteSpace(item.InstalledVersion)
            ? "installiert"
            : (item.InstalledVersion.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? item.InstalledVersion : ("v" + item.InstalledVersion));
        if (string.Equals(item.ActiveChannel, "dev", StringComparison.OrdinalIgnoreCase))
        {
            string sha = (item.InstalledDevSha ?? "").Trim();
            string shortSha = sha.Length >= 7 ? sha.Substring(0, 7).ToLowerInvariant() : (sha.Length > 0 ? sha.ToLowerInvariant() : "unbekannt");
            return baseVer + " • Commit " + shortSha;
        }
        return baseVer;
    }

    private static string FormatRemoteVersionDisplay(PluginRuntimeItem item)
    {
        if (item == null || !item.RemoteChecked) return "(nicht geprüft)";
        if (!string.IsNullOrEmpty(item.RemoteError)) return "⚠️ " + item.RemoteError;
        if (string.Equals(item.ActiveChannel, "dev", StringComparison.OrdinalIgnoreCase))
        {
            string sha = (item.RemoteSha ?? "").Trim();
            string shortSha = sha.Length >= 7 ? sha.Substring(0, 7).ToLowerInvariant() : sha.ToLowerInvariant();
            string datePart = string.IsNullOrEmpty(item.RemoteDate) ? "" : (" (" + item.RemoteDate + ")");
            string verPrefix = !string.IsNullOrWhiteSpace(item.InstalledVersion) && item.InstalledVersion.IndexOf("-dev", StringComparison.OrdinalIgnoreCase) >= 0
                ? ((item.InstalledVersion.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? item.InstalledVersion : ("v" + item.InstalledVersion)) + " • ")
                : "DEV • ";
            return verPrefix + "Commit " + shortSha + datePart;
        }
        return item.RemoteVersion ?? "";
    }

    private bool SwitchPluginChannel(PluginCatalogEntry entry, string targetChannel, out string statusMessage)
    {
        statusMessage = "";
        if (entry == null || string.IsNullOrWhiteSpace(entry.Repo) || !StrictRepoNameRegex.IsMatch(entry.Repo.Trim()))
        {
            statusMessage = "Ungültiger Plugin-Name.";
            return false;
        }

        string repo = entry.Repo.Trim();
        string normChan = NormalizeChannel(targetChannel);
        string dataDir = GetPluginDataDir(repo);
        string settingsPath = Path.Combine(dataDir, PluginSettingsFileName);
        string backupsDir = Path.Combine(dataDir, PluginBackupsFolderName);

        try
        {
            // 1. Update plugin settings.json atomically (with backup) if present
            if (File.Exists(settingsPath))
            {
                Directory.CreateDirectory(backupsDir);
                string bakName = "settings_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".json";
                try { File.Copy(settingsPath, Path.Combine(backupsDir, bakName), true); } catch { }

                string raw = File.ReadAllText(settingsPath, Encoding.UTF8);
                JObject obj = JObject.Parse(raw);
                obj["UpdateChannel"] = normChan;
                AtomicWriteUtf8(settingsPath, obj.ToString(Formatting.Indented));
            }

            // 2. Update plugin Global Variable
            if (!string.IsNullOrWhiteSpace(entry.UpdateChannelVar))
                CPH.SetGlobalVar(entry.UpdateChannelVar, normChan, true);

            // 3. Invalidate cached remote status for this plugin
            lock (CacheLock)
            {
                RemoteStatusCache.Remove(repo + "|stable");
                RemoteStatusCache.Remove(repo + "|dev");
            }

            statusMessage = "Kanal für '" + entry.Name + "' auf " + normChan.ToUpperInvariant() + " umgestellt.";
            CPH.LogInfo($"{LogTag} Switched channel for {repo} -> {normChan}");
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = "Kanal-Wechsel fehlgeschlagen: " + SanitizeLogText(ex.Message);
            CPH.LogError($"{LogTag} SwitchPluginChannel({repo}) error: {statusMessage}");
            return false;
        }
    }

    private static bool IsStandardBroadcastLanguage(string lang, out string normalized)
    {
        normalized = (lang ?? "").Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "de":
            case "en":
            case "es":
            case "fr":
            case "pt-br":
            case "tr":
            case "nl":
            case "pl":
                return true;
            default:
                return false;
        }
    }

    private static string ResolveKnownLanguageVar(string repo, string entryLangVar)
    {
        if (!string.IsNullOrWhiteSpace(entryLangVar)) return entryLangVar.Trim();
        if (string.IsNullOrWhiteSpace(repo)) return "";
        List<PluginCatalogEntry> fallback = CreateBuiltInFallbackCatalog();
        for (int i = 0; i < fallback.Count; i++)
        {
            if (string.Equals(fallback[i].Repo, repo.Trim(), StringComparison.OrdinalIgnoreCase))
                return fallback[i].LanguageVar ?? "";
        }
        return "";
    }

    private List<PluginCatalogEntry> CollectInstalledPluginTargetsForLanguageSync(IList<PluginRuntimeItem> knownItems)
    {
        var byRepo = new Dictionary<string, PluginCatalogEntry>(StringComparer.OrdinalIgnoreCase);

        // 1. Add known installed catalog items
        if (knownItems != null)
        {
            for (int i = 0; i < knownItems.Count; i++)
            {
                PluginRuntimeItem it = knownItems[i];
                if (it == null || it.Entry == null || !it.IsInstalled) continue;
                string repo = (it.Entry.Repo ?? "").Trim();
                if (string.IsNullOrEmpty(repo) || !StrictRepoNameRegex.IsMatch(repo)) continue;
                if (!byRepo.ContainsKey(repo))
                    byRepo[repo] = it.Entry;
            }
        }

        // 2. Fallback scan: built-in catalog entries installed locally (e.g. if catalog was filtered or not yet loaded)
        List<PluginCatalogEntry> builtIn = CreateBuiltInFallbackCatalog();
        for (int i = 0; i < builtIn.Count; i++)
        {
            PluginCatalogEntry b = builtIn[i];
            if (byRepo.ContainsKey(b.Repo)) continue;
            PluginRuntimeItem inspected = InspectLocalPluginState(b, "stable");
            if (inspected.IsInstalled)
                byRepo[b.Repo] = b;
        }

        // 3. Disk scan: any additional local plugins\sbot_*\data\settings.json
        try
        {
            string pluginsRoot = Path.Combine(GetStreamerBotRootDir(), PluginsRootFolderName);
            if (Directory.Exists(pluginsRoot))
            {
                string[] dirs = Directory.GetDirectories(pluginsRoot, "sbot_*");
                for (int i = 0; i < dirs.Length; i++)
                {
                    string repo = Path.GetFileName(dirs[i]);
                    if (string.IsNullOrWhiteSpace(repo) || !StrictRepoNameRegex.IsMatch(repo)) continue;
                    if (byRepo.ContainsKey(repo)) continue;
                    string sp = Path.Combine(GetPluginDataDir(repo), PluginSettingsFileName);
                    if (File.Exists(sp))
                    {
                        byRepo[repo] = new PluginCatalogEntry
                        {
                            Repo = repo,
                            Name = repo,
                            LanguageVar = ResolveKnownLanguageVar(repo, "")
                        };
                    }
                }
            }
        }
        catch { }

        var list = new List<PluginCatalogEntry>(byRepo.Values);
        list.Sort(delegate(PluginCatalogEntry a, PluginCatalogEntry b)
        {
            return string.Compare(a.Name ?? a.Repo, b.Name ?? b.Repo, StringComparison.OrdinalIgnoreCase);
        });
        return list;
    }

    private BatchLanguageApplyResult ApplyLanguageToAllInstalledPlugins(string targetLanguage, IList<PluginRuntimeItem> knownItems, PluginCenterSettings selfWorkingSettings)
    {
        var result = new BatchLanguageApplyResult();
        if (!IsStandardBroadcastLanguage(targetLanguage, out string normLang))
        {
            result.Rejected = true;
            result.RejectReason = "Bitte eine der 8 Standardsprachen (de, en, es, fr, pt-br, tr, nl, pl) auswählen — 'custom' gilt nur für Plugin Center.";
            return result;
        }
        result.TargetLanguage = normLang;

        List<PluginCatalogEntry> targets = CollectInstalledPluginTargetsForLanguageSync(knownItems);
        for (int i = 0; i < targets.Count; i++)
        {
            PluginCatalogEntry entry = targets[i];
            string repo = (entry.Repo ?? "").Trim();
            string displayName = string.IsNullOrWhiteSpace(entry.Name) ? repo : entry.Name;

            if (string.Equals(repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    PluginCenterSettings s = selfWorkingSettings != null ? selfWorkingSettings : GetLoadedSettings();
                    s.Language = normLang;
                    SaveSettingsWithBackup(s, createBackup: true);
                    result.UpdatedPlugins.Add(displayName);
                }
                catch (Exception ex)
                {
                    result.FailedPlugins.Add(displayName + " (" + SanitizeLogText(ex.Message) + ")");
                }
                continue;
            }

            string dataDir = GetPluginDataDir(repo);
            string settingsPath = Path.Combine(dataDir, PluginSettingsFileName);
            string backupsDir = GetPluginBackupsDir(repo);
            string langVar = ResolveKnownLanguageVar(repo, entry.LanguageVar);

            bool touched = false;
            try
            {
                if (File.Exists(settingsPath))
                {
                    Directory.CreateDirectory(backupsDir);
                    string bakName = "settings_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".json";
                    try
                    {
                        File.Copy(settingsPath, Path.Combine(backupsDir, bakName), true);
                        string[] baks = Directory.GetFiles(backupsDir, "settings_*.json");
                        Array.Sort(baks, StringComparer.OrdinalIgnoreCase);
                        for (int bi = 0; bi < baks.Length - MaxSettingsBackups; bi++)
                            try { File.Delete(baks[bi]); } catch { }
                    }
                    catch { }

                    string raw = File.ReadAllText(settingsPath, Encoding.UTF8);
                    JObject obj = JObject.Parse(raw);
                    obj["Language"] = normLang;
                    AtomicWriteUtf8(settingsPath, obj.ToString(Formatting.Indented));
                    touched = true;
                }

                if (!string.IsNullOrWhiteSpace(langVar))
                {
                    CPH.SetGlobalVar(langVar, normLang, true);
                    touched = true;
                }

                if (touched)
                {
                    result.UpdatedPlugins.Add(displayName);
                    CPH.LogInfo($"{LogTag} Language synced for {repo} -> {normLang}");
                }
                else
                {
                    result.SkippedPlugins.Add(displayName);
                }
            }
            catch (Exception ex)
            {
                string err = SanitizeLogText(ex.Message);
                result.FailedPlugins.Add(displayName + " (" + err + ")");
                CPH.LogError($"{LogTag} ApplyLanguage({repo}) failed: {err}");
            }
        }

        return result;
    }

    private PackageDownloadResult DownloadPluginPackage(PluginCatalogEntry entry, string channel, bool fullImport, bool forceDownload, PluginRuntimeItem state)
    {
        string repo = entry != null ? (entry.Repo ?? "").Trim() : "";
        string normChan = NormalizeChannel(channel);
        string fileName = fullImport ? "import.sb" : "update.sb";

        var res = new PackageDownloadResult
        {
            RepoName = repo,
            Channel = normChan,
            FileName = fileName
        };

        if (string.IsNullOrWhiteSpace(repo) || !StrictRepoNameRegex.IsMatch(repo))
        {
            res.ErrorMessage = "Ungültiger Repository-Name.";
            return res;
        }

        try
        {
            PluginRuntimeItem checkItem = state ?? InspectLocalPluginState(entry, normChan);
            CheckPluginRemoteStatus(checkItem, normChan, forceRefresh: true, cacheMinutes: 1);
            if (!string.IsNullOrEmpty(checkItem.RemoteError))
            {
                res.ErrorMessage = checkItem.RemoteError;
                return res;
            }

            res.DisplayVersion = checkItem.RemoteVersion;
            res.ReleaseUrl = checkItem.RemoteReleaseUrl;

            if (!forceDownload && !fullImport && checkItem.IsInstalled && !checkItem.UpdateAvailable)
            {
                res.Success = true;
                res.UpToDate = true;
                return res;
            }

            string gitRef = checkItem.RemoteTagOrRef;
            string folderName = normChan == "dev"
                ? ("dev-" + checkItem.RemoteSha.Substring(0, Math.Min(7, checkItem.RemoteSha.Length)).ToLowerInvariant())
                : CleanVersionString(checkItem.RemoteVersion);
            if (!StrictFolderRegex.IsMatch(folderName))
                throw new Exception("Ungültiger Zielordner-Name: " + folderName);

            // Download .sb package
            string fileUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileTemplate, repo, gitRef, fileName);
            byte[] fileBytes = HttpGetBytesStrict(fileUrl, MaxImportDownloadBytes, DownloadTimeoutMs, includeAuthToken: true);

            // Verify SHA256SUMS
            if (RequireSha256Verification)
            {
                string sumsUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileTemplate, repo, gitRef, Sha256SumsFileName);
                string sumsText = HttpGetStringStrict(sumsUrl, MaxSha256SumsBytes, HttpTimeoutMs, includeAuthToken: true);
                if (!VerifySha256AgainstSums(fileBytes, fileName, sumsText, out string shaErr))
                    throw new Exception("SHA-256-Prüfung fehlgeschlagen: " + shaErr);
            }

            string payloadText = Encoding.UTF8.GetString(fileBytes).Trim();
            if (!ValidateSbPayload(payloadText, out string sbErr))
                throw new Exception("Ungültiges .sb-Paket: " + sbErr);

            // Save to plugins\<repo>\updates\<folderName>\<fileName>
            string targetDir = Path.Combine(GetPluginUpdatesDir(repo), folderName);
            Directory.CreateDirectory(targetDir);
            string targetPath = Path.Combine(targetDir, fileName);
            AtomicWriteUtf8(targetPath, payloadText + "\n");

            if (normChan == "dev" && !string.IsNullOrEmpty(checkItem.RemoteSha) && !string.IsNullOrWhiteSpace(entry.InstalledDevShaVar))
            {
                try { CPH.SetGlobalVar(entry.InstalledDevShaVar, checkItem.RemoteSha, true); } catch { }
            }

            res.Success = true;
            res.FilePath = targetPath;
            res.PayloadText = payloadText;
            CPH.LogInfo($"{LogTag} Downloaded {repo}/{fileName} ({res.DisplayVersion}) -> {targetPath}");
            return res;
        }
        catch (Exception ex)
        {
            res.ErrorMessage = SanitizeLogText(ex.Message);
            CPH.LogError($"{LogTag} DownloadPluginPackage({repo}/{fileName}) failed: {res.ErrorMessage}");
            return res;
        }
    }

    private static bool VerifySha256AgainstSums(byte[] data, string fileName, string sumsContent, out string error)
    {
        error = "";
        if (data == null || data.Length == 0) { error = "Leere Datei"; return false; }
        if (string.IsNullOrWhiteSpace(sumsContent)) { error = "SHA256SUMS ist leer"; return false; }

        string expected = null;
        string[] lines = sumsContent.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length < 66) continue;
            int sp = line.IndexOf(' ');
            if (sp != 64) continue;
            string hashPart = line.Substring(0, 64).Trim();
            string namePart = line.Substring(64).Trim().TrimStart('*');
            if (string.Equals(namePart, fileName, StringComparison.OrdinalIgnoreCase))
            {
                expected = hashPart.ToLowerInvariant();
                break;
            }
        }

        if (string.IsNullOrEmpty(expected))
        {
            error = "Kein SHA256SUMS-Eintrag für '" + fileName + "'";
            return false;
        }

        using (SHA256 sha = SHA256.Create())
        {
            byte[] actualBytes = sha.ComputeHash(data);
            var sb = new StringBuilder(64);
            for (int i = 0; i < actualBytes.Length; i++)
                sb.Append(actualBytes[i].ToString("x2", CultureInfo.InvariantCulture));
            string actual = sb.ToString();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                error = "Hash-Abweichung (erwartet " + expected.Substring(0, 12) + "..., erhalten " + actual.Substring(0, 12) + "...)";
                return false;
            }
        }
        return true;
    }

    private static bool ValidateSbPayload(string b64, out string error)
    {
        error = "";
        try
        {
            if (string.IsNullOrWhiteSpace(b64)) { error = "Leerer Import-String"; return false; }
            byte[] raw = Convert.FromBase64String(b64.Trim());
            if (raw.Length < 10 || raw[0] != (byte)'S' || raw[1] != (byte)'B' || raw[2] != (byte)'A' || raw[3] != (byte)'E')
            {
                error = "SBAE-Header fehlt";
                return false;
            }
            using (var ms = new MemoryStream(raw, 4, raw.Length - 4))
            using (var gz = new GZipStream(ms, CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int read;
                int total = 0;
                while ((read = gz.Read(buf, 0, buf.Length)) > 0)
                {
                    total += read;
                    if (total > MaxImportDecompressedBytes) { error = "Dekompression überschreitet Größenlimit"; return false; }
                    outMs.Write(buf, 0, read);
                }
                string json = Encoding.UTF8.GetString(outMs.ToArray());
                JObject obj = JObject.Parse(json);
                if (obj["data"] == null || obj["version"] == null)
                {
                    error = "Pflichtfelder (data/version) fehlen";
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // =========================================================================
    // HARDENED HTTP, DPAPI SECRETS & ATOMIC PERSISTENCE
    // =========================================================================
    private static bool IsAllowedGitHubHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        string h = host.Trim().ToLowerInvariant();
        return h == "api.github.com" || h == "raw.githubusercontent.com" || h == "github.com" || h.EndsWith(".githubusercontent.com");
    }

    private static string ValidateReleaseUrl(string rawUrl, string repoName)
    {
        string fallback = "https://github.com/" + GitHubRepoOwner + "/" + repoName;
        if (string.IsNullOrWhiteSpace(rawUrl)) return fallback;
        try
        {
            Uri uri = new Uri(rawUrl.Trim(), UriKind.Absolute);
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return fallback;
            if (!IsAllowedGitHubHost(uri.Host)) return fallback;
            string abs = uri.AbsoluteUri;
            if (abs.Contains("..")) return fallback;
            return abs;
        }
        catch { return fallback; }
    }

    private string HttpGetStringStrict(string url, int maxBytes, int timeoutMs, bool includeAuthToken)
    {
        byte[] bytes = HttpGetBytesStrict(url, maxBytes, timeoutMs, includeAuthToken);
        return Encoding.UTF8.GetString(bytes);
    }

    private byte[] HttpGetBytesStrict(string url, int maxBytes, int timeoutMs, bool includeAuthToken)
    {
        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string currentUrl = url;
        string token = includeAuthToken ? LoadGitHubToken() : "";

        for (int hop = 0; hop < 4; hop++)
        {
            Uri uri = new Uri(currentUrl, UriKind.Absolute);
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) || !IsAllowedGitHubHost(uri.Host))
                throw new Exception("Blockierter Ziel-Host: " + uri.Host);

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(uri);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = false;
            req.UserAgent = GitHubRepoName + "/" + ScriptVersion;
            req.Accept = "application/vnd.github+json";

            // Only send token on initial hop to api.github.com / raw.githubusercontent.com (strip on redirect)
            if (hop == 0 && !string.IsNullOrEmpty(token))
                req.Headers["Authorization"] = "Bearer " + token;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            {
                int code = (int)resp.StatusCode;
                if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                {
                    string loc = resp.Headers["Location"];
                    if (string.IsNullOrWhiteSpace(loc))
                        throw new Exception("Leerer Redirect-Header.");
                    currentUrl = new Uri(uri, loc).AbsoluteUri;
                    continue;
                }

                if (code < 200 || code >= 300)
                    throw new Exception("HTTP " + code);

                using (Stream s = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    byte[] buf = new byte[8192];
                    int read;
                    int total = 0;
                    while ((read = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += read;
                        if (total > maxBytes)
                            throw new Exception("Antwort überschreitet Größenlimit (" + maxBytes + " Bytes).");
                        ms.Write(buf, 0, read);
                    }
                    return ms.ToArray();
                }
            }
        }
        throw new Exception("Zu viele HTTP-Redirects.");
    }

    private string LoadGitHubToken()
    {
        try
        {
            string envTok = Environment.GetEnvironmentVariable(GitHubTokenEnvVar);
            if (!string.IsNullOrWhiteSpace(envTok)) return envTok.Trim();
        }
        catch { }

        string path = Path.Combine(GetPluginDataDir(GitHubRepoName), GitHubTokenFileName);
        return ReadSecretFile(path);
    }

    private static bool ResolveProtectedDataTypes(out Type pdType, out Type scopeType)
    {
        const string sysSec = "System.Security, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a";
        pdType = Type.GetType("System.Security.Cryptography.ProtectedData, " + sysSec, false)
            ?? Type.GetType("System.Security.Cryptography.ProtectedData, System.Security.Cryptography.ProtectedData", false);
        scopeType = Type.GetType("System.Security.Cryptography.DataProtectionScope, " + sysSec, false)
            ?? Type.GetType("System.Security.Cryptography.DataProtectionScope, System.Security.Cryptography.ProtectedData", false);
        if (pdType == null || scopeType == null)
        {
            try
            {
                Assembly asm = Assembly.Load(sysSec);
                if (asm != null)
                {
                    pdType = asm.GetType("System.Security.Cryptography.ProtectedData", false);
                    scopeType = asm.GetType("System.Security.Cryptography.DataProtectionScope", false);
                }
            }
            catch { }
        }
        return pdType != null && scopeType != null;
    }

    // Fail-closed: returns "" if DPAPI is unavailable. NEVER falls back to plaintext.
    private static string ProtectSecretDpapi(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        try
        {
            if (!ResolveProtectedDataTypes(out Type pdType, out Type scopeType)) return "";
            MethodInfo m = pdType.GetMethod("Protect", new Type[] { typeof(byte[]), typeof(byte[]), scopeType });
            if (m == null) return "";
            object currentUser = Enum.Parse(scopeType, "CurrentUser");
            byte[] enc = (byte[])m.Invoke(null, new object[] { Encoding.UTF8.GetBytes(plain), null, currentUser });
            if (enc == null || enc.Length == 0) return "";
            return SecretDpapiPrefix + Convert.ToBase64String(enc);
        }
        catch { }
        return "";
    }

    private static string UnprotectSecretDpapi(string stored, out bool wasPlaintext)
    {
        wasPlaintext = false;
        if (string.IsNullOrWhiteSpace(stored)) return "";
        string trimmed = stored.Trim();
        if (!trimmed.StartsWith(SecretDpapiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            wasPlaintext = true;
            return trimmed;
        }
        try
        {
            string b64 = trimmed.Substring(SecretDpapiPrefix.Length).Trim();
            byte[] enc = Convert.FromBase64String(b64);
            if (ResolveProtectedDataTypes(out Type pdType, out Type scopeType))
            {
                MethodInfo m = pdType.GetMethod("Unprotect", new Type[] { typeof(byte[]), typeof(byte[]), scopeType });
                object currentUser = Enum.Parse(scopeType, "CurrentUser");
                byte[] plain = (byte[])m.Invoke(null, new object[] { enc, null, currentUser });
                return Encoding.UTF8.GetString(plain).Trim();
            }
        }
        catch { }
        return "";
    }

    private static string ReadSecretFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return "";
            string raw = File.ReadAllText(path, Encoding.UTF8).Trim();
            if (string.IsNullOrEmpty(raw)) return "";
            string plain = UnprotectSecretDpapi(raw, out bool wasPlain);
            if (wasPlain && !string.IsNullOrEmpty(plain))
            {
                // Auto-migrate legacy plaintext file to DPAPI (only overwrites if encryption succeeds)
                try { SaveSecretFile(path, plain); } catch { }
            }
            return plain;
        }
        catch { return ""; }
    }

    private static void SaveSecretFile(string path, string plainSecret)
    {
        string payload = ProtectSecretDpapi((plainSecret ?? "").Trim());
        if (string.IsNullOrEmpty(payload) || !payload.StartsWith(SecretDpapiPrefix, StringComparison.Ordinal))
            throw new InvalidOperationException("DPAPI-Verschlüsselung nicht verfügbar – Token wurde NICHT gespeichert.");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        AtomicWriteUtf8(path, payload);
    }

    private static void AtomicWriteUtf8(string targetPath, string content)
    {
        string dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmpPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmpPath, content ?? "", new UTF8Encoding(false));
        if (File.Exists(targetPath))
        {
            try { File.Replace(tmpPath, targetPath, null); }
            catch
            {
                File.Copy(tmpPath, targetPath, true);
                try { File.Delete(tmpPath); } catch { }
            }
        }
        else
        {
            File.Move(tmpPath, targetPath);
        }
    }

    private static string GetStreamerBotRootDir()
    {
        try
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrWhiteSpace(baseDir)) return baseDir;
        }
        catch { }
        return Environment.CurrentDirectory;
    }

    private static string GetPluginBaseDir(string repoName)
    {
        return Path.Combine(Path.Combine(GetStreamerBotRootDir(), PluginsRootFolderName), repoName);
    }

    private static string GetPluginDataDir(string repoName)
    {
        return Path.Combine(GetPluginBaseDir(repoName), PluginDataFolderName);
    }

    private static string GetPluginUpdatesDir(string repoName)
    {
        return Path.Combine(GetPluginBaseDir(repoName), PluginUpdatesFolderName);
    }

    private static string GetPluginBackupsDir(string repoName)
    {
        return Path.Combine(GetPluginDataDir(repoName), PluginBackupsFolderName);
    }

    private static string GetSettingsFilePath()
    {
        return Path.Combine(GetPluginDataDir(GitHubRepoName), PluginSettingsFileName);
    }

    private void EnsurePluginDirectoryAndReadmeLink()
    {
        try
        {
            string baseDir = GetPluginBaseDir(GitHubRepoName);
            Directory.CreateDirectory(baseDir);
            Directory.CreateDirectory(GetPluginDataDir(GitHubRepoName));
            Directory.CreateDirectory(GetPluginBackupsDir(GitHubRepoName));
            Directory.CreateDirectory(GetPluginUpdatesDir(GitHubRepoName));

            string lnkPath = Path.Combine(baseDir, PluginReadmeLinkFileName);
            string urlPath = Path.Combine(baseDir, PluginReadmeUrlFallbackFileName);
            if (!File.Exists(lnkPath) && !File.Exists(urlPath))
            {
                bool createdLnk = false;
                try
                {
                    Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                    if (shellType != null)
                    {
                        object shell = Activator.CreateInstance(shellType);
                        object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                        shortcut.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { GitHubRepoUrl });
                        shortcut.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                        createdLnk = File.Exists(lnkPath);
                    }
                }
                catch { }
                if (!createdLnk)
                    AtomicWriteUtf8(urlPath, "[InternetShortcut]\r\nURL=" + GitHubRepoUrl + "\r\n");
            }
        }
        catch { }
    }

    private PluginCenterSettings GetLoadedSettings(bool forceDiskReload = false)
    {
        lock (SettingsLock)
        {
            string path = GetSettingsFilePath();
            DateTime writeUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (!forceDiskReload && CachedSettings != null && writeUtc == CachedSettingsWriteUtc)
                return CachedSettings;

            PluginCenterSettings loaded = null;
            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    loaded = JsonConvert.DeserializeObject<PluginCenterSettings>(json);
                }
                catch (Exception ex)
                {
                    CPH.LogWarn($"{LogTag} Could not read settings.json: {SanitizeLogText(ex.Message)}");
                }
            }

            if (loaded == null)
            {
                loaded = PluginCenterSettings.CreateDefaults();
                SaveSettingsWithBackup(loaded, createBackup: false);
            }
            else
            {
                loaded.Normalize();
            }

            CachedSettings = loaded;
            CachedSettingsWriteUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            return CachedSettings;
        }
    }

    private void SaveSettingsWithBackup(PluginCenterSettings s, bool createBackup)
    {
        lock (SettingsLock)
        {
            if (s == null) return;
            s.Normalize();
            string path = GetSettingsFilePath();
            string backupsDir = GetPluginBackupsDir(GitHubRepoName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Directory.CreateDirectory(backupsDir);

            if (createBackup && File.Exists(path))
            {
                try
                {
                    string bak = Path.Combine(backupsDir, "settings_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".json");
                    File.Copy(path, bak, true);
                    string[] files = Directory.GetFiles(backupsDir, "settings_*.json");
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < files.Length - MaxSettingsBackups; i++)
                    {
                        try { File.Delete(files[i]); } catch { }
                    }
                }
                catch { }
            }

            AtomicWriteUtf8(path, JsonConvert.SerializeObject(s, Formatting.Indented));
            CachedSettings = s.Clone();
            CachedSettingsWriteUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            ApplySettingsToRuntimeGlobals(s);
        }
    }

    private void ApplySettingsToRuntimeGlobals(PluginCenterSettings s)
    {
        if (s == null) return;
        try
        {
            CPH.SetGlobalVar(VarScriptVersion, ScriptVersion, true);
            CPH.SetGlobalVar(VarLanguage, s.Language, true);
            CPH.SetGlobalVar(VarUpdateChannel, s.UpdateChannel, true);
            CPH.SetGlobalVar(VarDefaultInstallChannel, s.DefaultInstallChannel, true);
        }
        catch { }
    }

    private void TryRunScheduledUpdateCheck(string lang)
    {
        try
        {
            PluginCenterSettings s = GetLoadedSettings();
            if (!s.CheckForUpdates) return;
            string lastIso = GetGlobalStringRaw(VarLastUpdateCheckIso);
            if (DateTime.TryParse(lastIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime lastUtc))
            {
                if ((DateTime.UtcNow - lastUtc).TotalHours < UpdateCheckIntervalHours)
                    return;
            }
            PluginRuntimeItem self = BuildSelfRuntimeItem(s, s.UpdateChannel);
            CheckPluginRemoteStatus(self, s.UpdateChannel, forceRefresh: true, cacheMinutes: 1);
            CPH.SetGlobalVar(VarLastUpdateCheckIso, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), true);
            if (string.IsNullOrEmpty(self.RemoteError))
            {
                CPH.SetGlobalVar(VarLatestVersion, self.RemoteVersion ?? "", true);
                CPH.SetGlobalVar(VarUpdateAvailable, self.UpdateAvailable, true);
                if (self.UpdateAvailable && s.UpdateNotifyChat)
                {
                    SafeSendMessage(Msg("pcMsgUpdateAvailable", lang)
                        .Replace("%currentVersion%", ScriptVersion)
                        .Replace("%latestVersion%", self.RemoteVersion ?? "")
                        .Replace("%url%", self.RemoteReleaseUrl ?? GitHubRepoUrl));
                }
            }
        }
        catch { }
    }

    // =========================================================================
    // I18N (8 LANGUAGES + CUSTOM)
    // =========================================================================
    private string GetStoredLanguageFast()
    {
        PluginCenterSettings s = GetLoadedSettings();
        if (s != null && !string.IsNullOrWhiteSpace(s.Language))
            return s.Language;
        string g = GetGlobalStringRaw(VarLanguage);
        return string.IsNullOrWhiteSpace(g) ? "de" : g.Trim().ToLowerInvariant();
    }

    private string Msg(string key, string lang)
    {
        PluginCenterSettings s = GetLoadedSettings();
        if (string.Equals(lang, "custom", StringComparison.OrdinalIgnoreCase) && s != null && s.CustomMessages != null)
        {
            if (s.CustomMessages.TryGetValue(key, out string custom) && !string.IsNullOrWhiteSpace(custom))
                return custom;
        }
        return GetBuiltInMessage(key, lang);
    }

    private static string GetBuiltInMessage(string key, string lang)
    {
        string l = string.IsNullOrWhiteSpace(lang) ? "de" : lang.Trim().ToLowerInvariant();
        if (l == "custom") l = "de";

        switch (l)
        {
            case "en":
                switch (key)
                {
                    case "pcMsgUpdateAvailable": return "🆕 Plugin Center update available: v%latestVersion% (installed: v%currentVersion%) — use !pcGetUpdate (%url%)";
                    case "pcMsgUpdateUpToDate": return "✅ Plugin Center is up to date (v%currentVersion%).";
                    case "pcMsgUpdateCheckFailed": return "⚠️ Plugin Center update check failed: %error%";
                    case "pcMsgUpdateDenied": return "⛔ @%user%, only the broadcaster can run !pcUpdate.";
                    case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% downloaded & copied to clipboard! (%filePath%)";
                    case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% saved to %filePath% (import in Streamer.bot).";
                    case "pcMsgUpdateDownloadFailed": return "❌ Plugin Center update download failed: %error%";
                    case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, only the broadcaster can run !pcGetUpdate.";
                }
                break;
            case "es":
                switch (key)
                {
                    case "pcMsgUpdateAvailable": return "🆕 Actualización disponible para Plugin Center: v%latestVersion% (actual: v%currentVersion%) — !pcGetUpdate (%url%)";
                    case "pcMsgUpdateUpToDate": return "✅ Plugin Center está actualizado (v%currentVersion%).";
                    case "pcMsgUpdateCheckFailed": return "⚠️ Error al comprobar actualizaciones: %error%";
                    case "pcMsgUpdateDenied": return "⛔ @%user%, solo el broadcaster puede usar !pcUpdate.";
                    case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% descargado y copiado al portapapeles (%filePath%).";
                    case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% guardado en %filePath%.";
                    case "pcMsgUpdateDownloadFailed": return "❌ Error al descargar la actualización: %error%";
                    case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, solo el broadcaster puede usar !pcGetUpdate.";
                }
                break;
            case "fr":
                switch (key)
                {
                    case "pcMsgUpdateAvailable": return "🆕 Mise à jour Plugin Center disponible : v%latestVersion% (installée : v%currentVersion%) — !pcGetUpdate (%url%)";
                    case "pcMsgUpdateUpToDate": return "✅ Plugin Center est à jour (v%currentVersion%).";
                    case "pcMsgUpdateCheckFailed": return "⚠️ Échec de la vérification des mises à jour : %error%";
                    case "pcMsgUpdateDenied": return "⛔ @%user%, seul le broadcaster peut exécuter !pcUpdate.";
                    case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% téléchargé et copié dans le presse-papiers (%filePath%).";
                    case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% enregistré dans %filePath%.";
                    case "pcMsgUpdateDownloadFailed": return "❌ Échec du téléchargement : %error%";
                    case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, seul le broadcaster peut exécuter !pcGetUpdate.";
                }
                break;
            case "pt-br":
                switch (key)
                {
                    case "pcMsgUpdateAvailable": return "🆕 Atualização do Plugin Center disponível: v%latestVersion% (atual: v%currentVersion%) — !pcGetUpdate (%url%)";
                    case "pcMsgUpdateUpToDate": return "✅ Plugin Center está atualizado (v%currentVersion%).";
                    case "pcMsgUpdateCheckFailed": return "⚠️ Falha ao verificar atualizações: %error%";
                    case "pcMsgUpdateDenied": return "⛔ @%user%, apenas o broadcaster pode usar !pcUpdate.";
                    case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% baixado e copiado para a área de transferência (%filePath%).";
                    case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% salvo em %filePath%.";
                    case "pcMsgUpdateDownloadFailed": return "❌ Falha ao baixar atualização: %error%";
                    case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, apenas o broadcaster pode usar !pcGetUpdate.";
                }
                break;
            case "tr":
                switch (key)
                {
                    case "pcMsgUpdateAvailable": return "🆕 Plugin Center güncellemesi mevcut: v%latestVersion% (yüklü: v%currentVersion%) — !pcGetUpdate (%url%)";
                    case "pcMsgUpdateUpToDate": return "✅ Plugin Center güncel (v%currentVersion%).";
                    case "pcMsgUpdateCheckFailed": return "⚠️ Güncelleme kontrolü başarısız: %error%";
                    case "pcMsgUpdateDenied": return "⛔ @%user%, !pcUpdate sadece yayıncı tarafından kullanılabilir.";
                    case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% indirildi ve panoya kopyalandı (%filePath%).";
                    case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% kaydedildi: %filePath%.";
                    case "pcMsgUpdateDownloadFailed": return "❌ İndirme başarısız: %error%";
                    case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, !pcGetUpdate sadece yayıncı tarafından kullanılabilir.";
                }
                break;
            case "nl":
                switch (key)
                {
                    case "pcMsgUpdateAvailable": return "🆕 Plugin Center update beschikbaar: v%latestVersion% (geïnstalleerd: v%currentVersion%) — !pcGetUpdate (%url%)";
                    case "pcMsgUpdateUpToDate": return "✅ Plugin Center is up-to-date (v%currentVersion%).";
                    case "pcMsgUpdateCheckFailed": return "⚠️ Update-controle mislukt: %error%";
                    case "pcMsgUpdateDenied": return "⛔ @%user%, alleen de broadcaster mag !pcUpdate uitvoeren.";
                    case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% gedownload en gekopieerd naar klembord (%filePath%).";
                    case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% opgeslagen in %filePath%.";
                    case "pcMsgUpdateDownloadFailed": return "❌ Download mislukt: %error%";
                    case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, alleen de broadcaster mag !pcGetUpdate uitvoeren.";
                }
                break;
            case "pl":
                switch (key)
                {
                    case "pcMsgUpdateAvailable": return "🆕 Dostępna aktualizacja Plugin Center: v%latestVersion% (zainstalowana: v%currentVersion%) — !pcGetUpdate (%url%)";
                    case "pcMsgUpdateUpToDate": return "✅ Plugin Center jest aktualny (v%currentVersion%).";
                    case "pcMsgUpdateCheckFailed": return "⚠️ Nie udało się sprawdzić aktualizacji: %error%";
                    case "pcMsgUpdateDenied": return "⛔ @%user%, tylko broadcaster może użyć !pcUpdate.";
                    case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% pobrano i skopiowano do schowka (%filePath%).";
                    case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% zapisano w %filePath%.";
                    case "pcMsgUpdateDownloadFailed": return "❌ Pobieranie nie powiodło się: %error%";
                    case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, tylko broadcaster może użyć !pcGetUpdate.";
                }
                break;
        }

        // Default: de
        switch (key)
        {
            case "pcMsgUpdateAvailable": return "🆕 Plugin Center Update verfügbar: v%latestVersion% (installiert: v%currentVersion%) — nutze !pcGetUpdate (%url%)";
            case "pcMsgUpdateUpToDate": return "✅ Plugin Center ist aktuell (v%currentVersion%).";
            case "pcMsgUpdateCheckFailed": return "⚠️ Update-Prüfung fehlgeschlagen: %error%";
            case "pcMsgUpdateDenied": return "⛔ @%user%, nur der Broadcaster darf !pcUpdate ausführen.";
            case "pcMsgUpdateDownloadSuccess": return "✅ Plugin Center v%latestVersion% heruntergeladen & in die Zwischenablage kopiert! (%filePath%)";
            case "pcMsgUpdateDownloadFileOnly": return "✅ Plugin Center v%latestVersion% gespeichert unter %filePath% (in Streamer.bot importieren).";
            case "pcMsgUpdateDownloadFailed": return "❌ Update-Download fehlgeschlagen: %error%";
            case "pcMsgUpdateDownloadDenied": return "⛔ @%user%, nur der Broadcaster darf !pcGetUpdate ausführen.";
            default: return key;
        }
    }

    // =========================================================================
    // HELPERS (ARGS, SECURITY, VERSIONS, CLIPBOARD, DWM, ICON)
    // =========================================================================
    private string GetArgString(string key)
    {
        try
        {
            if (args != null && args.TryGetValue(key, out object v) && v != null)
                return v.ToString().Trim();
        }
        catch { }
        return "";
    }

    private string GetGlobalStringRaw(string key)
    {
        try
        {
            string v = CPH.GetGlobalVar<string>(key, true);
            return v ?? "";
        }
        catch { return ""; }
    }

    private static string NormalizeChannel(string raw)
    {
        return string.Equals((raw ?? "").Trim(), "dev", StringComparison.OrdinalIgnoreCase) ? "dev" : "stable";
    }

    private static string CleanVersionString(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        string v = raw.Trim();
        if (v.StartsWith("v", StringComparison.OrdinalIgnoreCase)) v = v.Substring(1);
        int dash = v.IndexOf('-');
        if (dash >= 0) v = v.Substring(0, dash);
        return StrictCleanVersionRegex.IsMatch(v) ? v : "0.0.0";
    }

    private static int CompareSemanticVersions(string a, string b)
    {
        string[] pa = CleanVersionString(a).Split('.');
        string[] pb = CleanVersionString(b).Split('.');
        int max = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < max; i++)
        {
            int va = i < pa.Length && int.TryParse(pa[i], out int x) ? x : 0;
            int vb = i < pb.Length && int.TryParse(pb[i], out int y) ? y : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    private static string SanitizeLogText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Replace("\r", " ").Replace("\n", " ").Trim();
    }

    private static string FormatChatSafePath(string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath)) return "";
        int idx = fullPath.IndexOf(PluginsRootFolderName + "\\", StringComparison.OrdinalIgnoreCase);
        return idx >= 0 ? fullPath.Substring(idx) : Path.GetFileName(fullPath);
    }

    private void SafeSendMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string clean = message.Replace("\r", " ").Replace("\n", " ").Trim();
        if (clean.Length > MaxChatMessageLength)
            clean = clean.Substring(0, MaxChatMessageLength - 3) + "...";
        try { CPH.SendMessage(clean, true); } catch { }
    }

    private bool IsBroadcasterOrEditorTest(out string userName)
    {
        userName = GetArgString("user");
        if (string.IsNullOrEmpty(userName)) userName = GetArgString("userName");
        string sharedGuest = GetArgString("isFromSharedChatGuest");
        if (string.Equals(sharedGuest, "true", StringComparison.OrdinalIgnoreCase))
            return false;

        string userId = GetArgString("userId");
        string broadcastId = GetArgString("broadcastUserId");
        if (!string.IsNullOrEmpty(userId) && !string.IsNullOrEmpty(broadcastId))
            return string.Equals(userId, broadcastId, StringComparison.OrdinalIgnoreCase);

        try
        {
            var bc = CPH.TwitchGetBroadcaster();
            if (bc != null)
            {
                if (!string.IsNullOrEmpty(userId) && !string.IsNullOrEmpty(bc.UserId))
                    return string.Equals(userId, bc.UserId, StringComparison.OrdinalIgnoreCase);
                string source = GetArgString("commandSource");
                if (string.Equals(source, "twitch", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(userName))
                {
                    if (string.Equals(userName, bc.UserName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(userName, bc.UserLogin, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        catch { }

        string trig = GetArgString("triggerName");
        return string.IsNullOrEmpty(userId) && string.Equals(trig, "Test", StringComparison.OrdinalIgnoreCase);
    }

    private bool CheckManualUpdateCooldown()
    {
        string lastIso = GetGlobalStringRaw(VarLastManualUpdateIso);
        if (DateTime.TryParse(lastIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime lastUtc))
        {
            if ((DateTime.UtcNow - lastUtc).TotalSeconds < ManualUpdateCooldownSeconds)
                return false;
        }
        CPH.SetGlobalVar(VarLastManualUpdateIso, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), true);
        return true;
    }

    private static bool TryCopyTextToClipboardSta(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        bool ok = false;
        try
        {
            Thread t = new Thread((ThreadStart)delegate
            {
                try { Clipboard.SetText(text); ok = true; } catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(2000);
        }
        catch { }
        return ok;
    }

    private static List<PluginVarDescriptor> GetKnownPluginVariables()
    {
        return new List<PluginVarDescriptor>
        {
            new PluginVarDescriptor { Key = VarScriptVersion, Category = "Core", Type = "string", DefaultValue = ScriptVersion, Description = "Installierte Version von sbot_plugin_center", Persisted = true },
            new PluginVarDescriptor { Key = VarUpdateChannel, Category = "Update", Type = "string", DefaultValue = DefaultUpdateChannel, Description = "Aktiver Update-Kanal für Plugin Center (stable / dev)", Persisted = true },
            new PluginVarDescriptor { Key = VarDefaultInstallChannel, Category = "Installer", Type = "string", DefaultValue = "stable", Description = "Standard-Kanal für Neuinstallationen (stable / dev)", Persisted = true },
            new PluginVarDescriptor { Key = VarLanguage, Category = "Sprache", Type = "string", DefaultValue = "de", Description = "Aktive Sprache (de, en, es, fr, pt-br, tr, nl, pl, custom)", Persisted = true },
            new PluginVarDescriptor { Key = VarLatestVersion, Category = "Update", Type = "string", DefaultValue = "", Description = "Zuletzt ermittelte Remote-Version", Persisted = true },
            new PluginVarDescriptor { Key = VarUpdateAvailable, Category = "Update", Type = "bool", DefaultValue = "false", Description = "Ob ein Update für Plugin Center verfügbar ist", Persisted = true },
            new PluginVarDescriptor { Key = VarInstalledDevSha, Category = "Update", Type = "string", DefaultValue = "", Description = "Installierte Dev-Commit-SHA", Persisted = true },
            new PluginVarDescriptor { Key = VarLatestDevSha, Category = "Update", Type = "string", DefaultValue = "", Description = "Neueste Dev-Commit-SHA auf GitHub", Persisted = true },
            new PluginVarDescriptor { Key = VarLastUpdateCheckIso, Category = "Update", Type = "string", DefaultValue = "", Description = "Zeitpunkt der letzten automatischen Update-Prüfung (ISO-8601)", Persisted = true }
        };
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private static void TryEnableDarkTitleBar(Window win)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return;
            int val = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref val, sizeof(int));
        }
        catch { }
    }

    private static ImageSource CreatePluginWindowIcon()
    {
        try
        {
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var bgBrush = new LinearGradientBrush(Color.FromRgb(145, 70, 255), Color.FromRgb(88, 28, 185), 45);
                dc.DrawRoundedRectangle(bgBrush, null, new Rect(1, 1, 30, 30), 7, 7);
                var tileBrush = new SolidColorBrush(Color.FromRgb(245, 245, 255));
                dc.DrawRoundedRectangle(tileBrush, null, new Rect(6, 6, 8, 8), 2, 2);
                dc.DrawRoundedRectangle(tileBrush, null, new Rect(18, 6, 8, 8), 2, 2);
                dc.DrawRoundedRectangle(tileBrush, null, new Rect(6, 18, 8, 8), 2, 2);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(74, 222, 128)), null, new Rect(18, 18, 8, 8), 2, 2);
            }
            var rtb = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
        catch { return null; }
    }

    // =========================================================================
    // NATIVE WPF DARK-MODE SETTINGS GUI (6-TAB STANDARD + FLUID PLUGIN CARDS)
    // =========================================================================
    private string BuildSettingsXaml()
    {
        return @"<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Plugin Center Settings""
        Width=""1140"" Height=""770"" MinWidth=""920"" MinHeight=""640""
        WindowStartupLocation=""CenterScreen""
        Background=""#1C1C23"" Foreground=""#F0F0F8"" FontFamily=""Segoe UI"" FontSize=""12.5"">
  <Window.Resources>
    <SolidColorBrush x:Key=""BgWindow"" Color=""#1C1C23""/>
    <SolidColorBrush x:Key=""BgHeader"" Color=""#16161C""/>
    <SolidColorBrush x:Key=""BgNav"" Color=""#191920""/>
    <SolidColorBrush x:Key=""BgCard"" Color=""#23232D""/>
    <SolidColorBrush x:Key=""BgInput"" Color=""#17171E""/>
    <SolidColorBrush x:Key=""BorderSubtle"" Color=""#323242""/>
    <SolidColorBrush x:Key=""AccentPurple"" Color=""#9146FF""/>
    <SolidColorBrush x:Key=""TextMuted"" Color=""#9A9AB0""/>

    <Style TargetType=""ScrollBar"">
      <Setter Property=""Width"" Value=""8""/>
      <Setter Property=""Background"" Value=""Transparent""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ScrollBar"">
            <Grid Background=""Transparent"">
              <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                <Track.Thumb>
                  <Thumb>
                    <Thumb.Template>
                      <ControlTemplate TargetType=""Thumb"">
                        <Border Background=""#3A3A4E"" CornerRadius=""4"" Margin=""1""/>
                      </ControlTemplate>
                    </Thumb.Template>
                  </Thumb>
                </Track.Thumb>
              </Track>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key=""CardStyle"" TargetType=""Border"">
      <Setter Property=""Background"" Value=""{StaticResource BgCard}""/>
      <Setter Property=""BorderBrush"" Value=""{StaticResource BorderSubtle}""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""CornerRadius"" Value=""8""/>
      <Setter Property=""Padding"" Value=""16,14""/>
    </Style>

    <Style x:Key=""CardTitleStyle"" TargetType=""TextBlock"">
      <Setter Property=""Foreground"" Value=""#C49BFF""/>
      <Setter Property=""FontSize"" Value=""11.5""/>
      <Setter Property=""FontWeight"" Value=""Bold""/>
      <Setter Property=""Margin"" Value=""0,0,0,10""/>
    </Style>

    <Style x:Key=""HintStyle"" TargetType=""TextBlock"">
      <Setter Property=""Foreground"" Value=""{StaticResource TextMuted}""/>
      <Setter Property=""FontSize"" Value=""11.5""/>
      <Setter Property=""TextWrapping"" Value=""Wrap""/>
    </Style>

    <Style x:Key=""DarkTextBox"" TargetType=""TextBox"">
      <Setter Property=""Background"" Value=""{StaticResource BgInput}""/>
      <Setter Property=""Foreground"" Value=""#F0F0F8""/>
      <Setter Property=""CaretBrush"" Value=""#F0F0F8""/>
      <Setter Property=""BorderBrush"" Value=""#3A3A4C""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""Padding"" Value=""8,6""/>
      <Setter Property=""MinHeight"" Value=""32""/>
      <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""TextBox"">
            <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""5"">
              <ScrollViewer x:Name=""PART_ContentHost"" Margin=""2,0""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsFocused"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""BorderBrush"" Value=""#9146FF""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key=""DarkPasswordBox"" TargetType=""PasswordBox"">
      <Setter Property=""Background"" Value=""{StaticResource BgInput}""/>
      <Setter Property=""Foreground"" Value=""#F0F0F8""/>
      <Setter Property=""CaretBrush"" Value=""#F0F0F8""/>
      <Setter Property=""BorderBrush"" Value=""#3A3A4C""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""Padding"" Value=""8,6""/>
      <Setter Property=""MinHeight"" Value=""32""/>
      <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""PasswordBox"">
            <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""5"">
              <ScrollViewer x:Name=""PART_ContentHost"" Margin=""2,0""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsFocused"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""BorderBrush"" Value=""#9146FF""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key=""DarkButton"" TargetType=""Button"">
      <Setter Property=""Background"" Value=""#272733""/>
      <Setter Property=""BorderBrush"" Value=""#3C3C4E""/>
      <Setter Property=""Foreground"" Value=""#E8E8F4""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""Padding"" Value=""14,7""/>
      <Setter Property=""FontSize"" Value=""12.5""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""6"" Padding=""{TemplateBinding Padding}"">
              <ContentPresenter HorizontalAlignment=""{TemplateBinding HorizontalContentAlignment}"" VerticalAlignment=""{TemplateBinding VerticalContentAlignment}""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Background"" Value=""#333344""/>
              </Trigger>
              <Trigger Property=""IsPressed"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.85""/>
              </Trigger>
              <Trigger Property=""IsEnabled"" Value=""False"">
                <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.45""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key=""PrimaryButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#9146FF""/>
      <Setter Property=""BorderBrush"" Value=""#A970FF""/>
      <Setter Property=""Foreground"" Value=""#FFFFFF""/>
      <Setter Property=""FontWeight"" Value=""SemiBold""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""6"" Padding=""{TemplateBinding Padding}"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Background"" Value=""#A970FF""/>
              </Trigger>
              <Trigger Property=""IsPressed"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Background"" Value=""#772CE8""/>
              </Trigger>
              <Trigger Property=""IsEnabled"" Value=""False"">
                <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.45""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key=""GreenButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#143222""/>
      <Setter Property=""BorderBrush"" Value=""#22C55E""/>
      <Setter Property=""Foreground"" Value=""#86EFAC""/>
      <Setter Property=""FontWeight"" Value=""SemiBold""/>
    </Style>

    <Style x:Key=""AmberButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#2E2414""/>
      <Setter Property=""BorderBrush"" Value=""#F59E0B""/>
      <Setter Property=""Foreground"" Value=""#FCD34D""/>
      <Setter Property=""FontWeight"" Value=""SemiBold""/>
    </Style>

    <Style x:Key=""DangerButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#331A1D""/>
      <Setter Property=""BorderBrush"" Value=""#EF4444""/>
      <Setter Property=""Foreground"" Value=""#FCA5A5""/>
      <Setter Property=""FontWeight"" Value=""SemiBold""/>
    </Style>

    <Style x:Key=""NavButton"" TargetType=""Button"">
      <Setter Property=""Background"" Value=""Transparent""/>
      <Setter Property=""Foreground"" Value=""#A0A0B8""/>
      <Setter Property=""BorderThickness"" Value=""0,0,0,2""/>
      <Setter Property=""BorderBrush"" Value=""Transparent""/>
      <Setter Property=""Padding"" Value=""14,10""/>
      <Setter Property=""FontSize"" Value=""12.5""/>
      <Setter Property=""FontWeight"" Value=""SemiBold""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" Padding=""{TemplateBinding Padding}"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True"">
                <Setter Property=""Foreground"" Value=""#F0F0F8""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style TargetType=""CheckBox"">
      <Setter Property=""Foreground"" Value=""#E6E6F2""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    </Style>

    <Style TargetType=""RadioButton"">
      <Setter Property=""Foreground"" Value=""#E6E6F2""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    </Style>

    <Style TargetType=""ComboBoxItem"">
      <Setter Property=""Background"" Value=""#1C1C25""/>
      <Setter Property=""Foreground"" Value=""#F0F0F8""/>
      <Setter Property=""Padding"" Value=""10,6""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ComboBoxItem"">
            <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" Padding=""{TemplateBinding Padding}"">
              <ContentPresenter/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsHighlighted"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Background"" Value=""#352854""/>
              </Trigger>
              <Trigger Property=""IsSelected"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Background"" Value=""#4B2E83""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key=""DarkComboBox"" TargetType=""ComboBox"">
      <Setter Property=""Background"" Value=""{StaticResource BgInput}""/>
      <Setter Property=""Foreground"" Value=""#F0F0F8""/>
      <Setter Property=""BorderBrush"" Value=""#3A3A4C""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""MinHeight"" Value=""32""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ComboBox"">
            <Grid MinHeight=""32"">
              <ToggleButton Focusable=""False"" IsChecked=""{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"" ClickMode=""Press"">
                <ToggleButton.Template>
                  <ControlTemplate TargetType=""ToggleButton"">
                    <Border MinHeight=""30"" Background=""#17171E"" BorderBrush=""#3A3A4C"" BorderThickness=""1"" CornerRadius=""5"">
                      <TextBlock Text=""▾"" Foreground=""#9A9AB0"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,9,0""/>
                    </Border>
                  </ControlTemplate>
                </ToggleButton.Template>
              </ToggleButton>
              <ContentPresenter IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}"" Margin=""10,4,26,4"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
              <Popup IsOpen=""{TemplateBinding IsDropDownOpen}"" Placement=""Bottom"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Slide"">
                <Border Background=""#1C1C25"" BorderBrush=""#4A4A62"" BorderThickness=""1"" CornerRadius=""6"" MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""260"">
                  <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                    <ItemsPresenter/>
                  </ScrollViewer>
                </Border>
              </Popup>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style TargetType=""ListBoxItem"">
      <Setter Property=""Background"" Value=""Transparent""/>
      <Setter Property=""Foreground"" Value=""#E8E8F4""/>
      <Setter Property=""Padding"" Value=""8,6""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ListBoxItem"">
            <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" CornerRadius=""5"" Padding=""{TemplateBinding Padding}"" Margin=""0,1"">
              <ContentPresenter/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Background"" Value=""#2B2B3A""/>
              </Trigger>
              <Trigger Property=""IsSelected"" Value=""True"">
                <Setter TargetName=""Bd"" Property=""Background"" Value=""#3B2667""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Window.Resources>

  <DockPanel LastChildFill=""True"">
    <!-- HEADER -->
    <Border DockPanel.Dock=""Top"" Background=""{StaticResource BgHeader}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,0,0,1"" Padding=""18,12"">
      <DockPanel>
        <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
          <Image x:Name=""ImgHeaderIcon"" Width=""26"" Height=""26"" Margin=""0,0,10,0""/>
          <TextBlock Text=""Streamer.bot Plugin Center"" Foreground=""#F5F5FF"" FontSize=""15"" FontWeight=""Bold"" VerticalAlignment=""Center"" Margin=""0,0,12,0""/>
          <Border Background=""#2E2248"" BorderBrush=""#6B3FA0"" BorderThickness=""1"" CornerRadius=""10"" Padding=""9,2"" Margin=""0,0,8,0"" VerticalAlignment=""Center"">
            <TextBlock x:Name=""TxtHeaderVer"" Text=""v1.0.0-dev"" Foreground=""#C49BFF"" FontSize=""11"" FontWeight=""SemiBold""/>
          </Border>
          <Border x:Name=""BdChanBadge"" Background=""#3A2B12"" BorderBrush=""#B47409"" BorderThickness=""1"" CornerRadius=""10"" Padding=""9,2"" VerticalAlignment=""Center"">
            <TextBlock x:Name=""TxtChanBadge"" Text=""DEV"" Foreground=""#FBBF24"" FontSize=""11"" FontWeight=""Bold""/>
          </Border>
        </StackPanel>
        <TextBlock x:Name=""TxtHeaderCatalogInfo"" DockPanel.Dock=""Right"" Text=""Katalog wird geladen..."" Foreground=""#9A9AB0"" FontSize=""11.5"" VerticalAlignment=""Center"" HorizontalAlignment=""Right""/>
      </DockPanel>
    </Border>

    <!-- HORIZONTAL NUMBERED NAVIGATION (NO ICONS) -->
    <Border DockPanel.Dock=""Top"" Background=""{StaticResource BgNav}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,0,0,1"" Padding=""12,0"">
      <StackPanel Orientation=""Horizontal"">
        <Button x:Name=""NavBtn0"" Content=""1. Plugin Center"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn1"" Content=""2. Details &amp; Aktionen"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn2"" Content=""3. Sprache &amp; Texte"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn3"" Content=""4. Update &amp; Kanal"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn4"" Content=""5. System &amp; Status"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn5"" Content=""6. Changelog"" Style=""{StaticResource NavButton}""/>
      </StackPanel>
    </Border>

    <!-- FOOTER -->
    <Border DockPanel.Dock=""Bottom"" Background=""{StaticResource BgHeader}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,1,0,0"" Padding=""18,11"">
      <DockPanel>
        <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"">
          <Button x:Name=""BtnDefaults"" Content=""↺ Standardwerte"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0""/>
          <Button x:Name=""BtnCancel"" Content=""Abbrechen"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0""/>
          <Button x:Name=""BtnSave"" Content=""💾 Speichern"" Style=""{StaticResource PrimaryButton}""/>
        </StackPanel>
        <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
          <Ellipse x:Name=""EllFooterDot"" Width=""8"" Height=""8"" Fill=""#22C55E"" Margin=""0,0,8,0""/>
          <TextBlock x:Name=""TxtStatus"" Text=""Bereit"" Foreground=""#9A9AB0"" FontSize=""12"" VerticalAlignment=""Center""/>
        </StackPanel>
      </DockPanel>
    </Border>

    <!-- MAIN CONTENT -->
    <Grid Margin=""16,14"">
      <!-- TAB 1: PLUGIN CENTER (SUB-TABS: PLUGINS + ERWEITERT VARIABLEN) -->
      <Grid x:Name=""TabPanel0"" Visibility=""Visible"">
        <Grid.RowDefinitions>
          <RowDefinition Height=""Auto""/>
          <RowDefinition Height=""12""/>
          <RowDefinition Height=""*""/>
        </Grid.RowDefinitions>
        <WrapPanel Grid.Row=""0"" Orientation=""Horizontal"">
          <Button x:Name=""Tab1SubBtn0"" Content=""📦 Öffentliche Plugins"" Style=""{StaticResource PrimaryButton}"" Padding=""12,5"" Margin=""0,0,8,0""/>
          <Button x:Name=""Tab1SubBtn1"" Content=""🔧 Erweitert (Variablen)"" Style=""{StaticResource DarkButton}"" Padding=""12,5""/>
        </WrapPanel>

        <!-- SUB-TAB 1.0: PLUGIN CATALOG & MANAGER -->
        <Grid x:Name=""Tab1SubPanel0"" Grid.Row=""2"" Visibility=""Visible"">
          <Grid.RowDefinitions>
            <RowDefinition Height=""Auto""/>
            <RowDefinition Height=""12""/>
            <RowDefinition Height=""*""/>
          </Grid.RowDefinitions>

          <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
            <DockPanel>
              <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
                <TextBlock Text=""Standard-Kanal:"" Foreground=""#9A9AB0"" VerticalAlignment=""Center"" Margin=""0,0,6,0""/>
                <ComboBox x:Name=""CmbDefaultInstallChan"" Width=""110"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,10,0""/>
                <CheckBox x:Name=""ChkAutoCloseImport"" Content=""Nach Kopieren schließen"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
                <Button x:Name=""BtnRefreshCatalog"" Content=""🔄 Katalog &amp; Updates prüfen"" Style=""{StaticResource PrimaryButton}"" Padding=""11,6""/>
              </StackPanel>
              <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                <TextBox x:Name=""TxtPluginSearch"" Width=""200"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,8,0"" ToolTip=""Nach Name, Repo oder Tag filtern""/>
                <ComboBox x:Name=""CmbPluginFilter"" Width=""165"" Style=""{StaticResource DarkComboBox}""/>
              </StackPanel>
            </DockPanel>
          </Border>

          <ScrollViewer x:Name=""SvPlugins"" Grid.Row=""2"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
            <WrapPanel x:Name=""WpPlugins""/>
          </ScrollViewer>
        </Grid>

        <!-- SUB-TAB 1.1: ERWEITERT (VARIABLEN) -->
        <Grid x:Name=""Tab1SubPanel1"" Grid.Row=""2"" Visibility=""Collapsed"">
          <Grid.RowDefinitions>
            <RowDefinition Height=""Auto""/>
            <RowDefinition Height=""12""/>
            <RowDefinition Height=""*""/>
          </Grid.RowDefinitions>
          <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
            <StackPanel Orientation=""Horizontal"">
              <ComboBox x:Name=""CmbVarCat"" Width=""150"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,8,0""/>
              <TextBox x:Name=""TxtVarSearch"" Width=""240"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,8,0""/>
              <Button x:Name=""BtnVarReload"" Content=""🔄 Live laden"" Style=""{StaticResource DarkButton}"" Padding=""10,5""/>
            </StackPanel>
          </Border>
          <Grid Grid.Row=""2"">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width=""*""/>
              <ColumnDefinition Width=""14""/>
              <ColumnDefinition Width=""380""/>
            </Grid.ColumnDefinitions>
            <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"" Padding=""10"">
              <ListBox x:Name=""ListPluginVars"" Background=""Transparent"" BorderThickness=""0""/>
            </Border>
            <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
              <StackPanel>
                <TextBlock Text=""🔧 VARIABLE BEARBEITEN"" Style=""{StaticResource CardTitleStyle}""/>
                <TextBlock x:Name=""TxtVarSelKey"" Text=""(Keine Variable gewählt)"" FontWeight=""Bold"" Margin=""0,0,0,4""/>
                <TextBlock x:Name=""TxtVarSelDesc"" Text="""" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,10""/>
                <TextBox x:Name=""TxtVarEditVal"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,10""/>
                <StackPanel Orientation=""Horizontal"" Margin=""0,0,0,16"">
                  <Button x:Name=""BtnVarApply"" Content=""💾 Setzen"" Style=""{StaticResource PrimaryButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                  <Button x:Name=""BtnVarReset"" Content=""↺ Default"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                  <Button x:Name=""BtnVarUnset"" Content=""🗑 Löschen"" Style=""{StaticResource DangerButton}"" Padding=""10,5""/>
                </StackPanel>
                <Border Height=""1"" Background=""#323242"" Margin=""0,0,0,12""/>
                <TextBlock Text=""➕ FREIE GLOBAL-VARIABLE SETZEN"" Style=""{StaticResource CardTitleStyle}""/>
                <TextBox x:Name=""TxtCustomVarKey"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,6"" ToolTip=""Variablenname""/>
                <TextBox x:Name=""TxtCustomVarVal"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8"" ToolTip=""Wert""/>
                <Button x:Name=""BtnCustomVarApply"" Content=""➕ Speichern"" Style=""{StaticResource GreenButton}"" Padding=""10,5"" HorizontalAlignment=""Left""/>
              </StackPanel>
            </Border>
          </Grid>
        </Grid>
      </Grid>

      <!-- TAB 2: DETAILS & AKTIONEN -->
      <Grid x:Name=""TabPanel1"" Visibility=""Collapsed"">
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width=""300""/>
          <ColumnDefinition Width=""14""/>
          <ColumnDefinition Width=""*""/>
        </Grid.ColumnDefinitions>
        <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"" Padding=""10"">
          <DockPanel>
            <TextBlock DockPanel.Dock=""Top"" Text=""📋 ÖFFENTLICHE PLUGINS"" Style=""{StaticResource CardTitleStyle}""/>
            <ListBox x:Name=""ListDetailPlugins"" Background=""Transparent"" BorderThickness=""0""/>
          </DockPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <ScrollViewer VerticalScrollBarVisibility=""Auto"">
            <StackPanel>
              <TextBlock x:Name=""TxtDetailTitle"" Text=""Plugin auswählen..."" FontSize=""18"" FontWeight=""Bold"" Foreground=""#F5F5FF"" Margin=""0,0,0,4""/>
              <TextBlock x:Name=""TxtDetailMeta"" Text="""" Foreground=""#C49BFF"" FontSize=""12"" Margin=""0,0,0,10""/>
              <TextBlock x:Name=""TxtDetailDesc"" Text=""Wähle links ein öffentliches Plugin aus oder klicke auf einer Kachel auf 'Details'."" Style=""{StaticResource HintStyle}"" FontSize=""13"" Margin=""0,0,0,14""/>
              <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,14"">
                <TextBlock x:Name=""TxtDetailStatusBox"" Text=""—"" FontFamily=""Consolas"" FontSize=""12"" Foreground=""#DCDCEB"" TextWrapping=""Wrap""/>
              </Border>
              <TextBlock Text=""⚡ AKTIONEN &amp; KANAL-STEUERUNG"" Style=""{StaticResource CardTitleStyle}""/>
              <WrapPanel Margin=""0,0,0,12"">
                <Button x:Name=""BtnDetInstallStable"" Content=""⬇️ Installieren (Stable import.sb)"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetInstallDev"" Content=""🧪 Installieren (DEV import.sb)"" Style=""{StaticResource AmberButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetUpdate"" Content=""⚡ Update laden (update.sb)"" Style=""{StaticResource GreenButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetSwitchDev"" Content=""⇄ Auf DEV wechseln &amp; laden"" Style=""{StaticResource AmberButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetSwitchStable"" Content=""↩️ Rollback auf Stable &amp; laden"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
              </WrapPanel>
              <WrapPanel>
                <Button x:Name=""BtnDetOpenGui"" Content=""⚙️ Plugin-Settings öffnen"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetOpenFolder"" Content=""📂 Plugin-Ordner"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetOpenGitHub"" Content=""🌐 GitHub öffnen"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
              </WrapPanel>
            </StackPanel>
          </ScrollViewer>
        </Border>
      </Grid>

      <!-- TAB 3: SPRACHE & TEXTE -->
      <Grid x:Name=""TabPanel2"" Visibility=""Collapsed"">
        <Grid.RowDefinitions>
          <RowDefinition Height=""Auto""/>
          <RowDefinition Height=""12""/>
          <RowDefinition Height=""*""/>
        </Grid.RowDefinitions>
        <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""14,10"">
          <StackPanel>
            <WrapPanel VerticalAlignment=""Center"">
              <TextBlock Text=""🌐 Aktive Sprache:"" VerticalAlignment=""Center"" FontWeight=""SemiBold"" Margin=""0,0,10,0""/>
              <ComboBox x:Name=""CmbLang"" Width=""170"" Style=""{StaticResource DarkComboBox}""/>
              <Button x:Name=""BtnLoadTemplate"" Content=""📋 Vorlage in Custom übernehmen"" Style=""{StaticResource DarkButton}"" Margin=""12,0,8,0""/>
              <Button x:Name=""BtnResetTexts"" Content=""↺ Zurücksetzen"" Style=""{StaticResource DarkButton}""/>
            </WrapPanel>
            <Border Height=""1"" Background=""#30303E"" Margin=""0,10,0,10""/>
            <WrapPanel VerticalAlignment=""Center"">
              <Button x:Name=""BtnApplyLangAll"" Content=""🌍 Sprache in alle Plugins übernehmen"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,12,0""/>
              <TextBlock x:Name=""TxtApplyLangAllHint"" Text=""Übernimmt die gewählte Sprache in alle lokal installierten sbot_*-Plugins (settings.json inkl. Backup &amp; Global-Variable)."" Style=""{StaticResource HintStyle}"" VerticalAlignment=""Center"" TextWrapping=""Wrap""/>
            </WrapPanel>
          </StackPanel>
        </Border>
        <Grid Grid.Row=""2"">
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width=""280""/>
            <ColumnDefinition Width=""14""/>
            <ColumnDefinition Width=""*""/>
          </Grid.ColumnDefinitions>
          <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"" Padding=""10"">
            <ListBox x:Name=""ListMsgs"" Background=""Transparent"" BorderThickness=""0""/>
          </Border>
          <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
            <StackPanel>
              <TextBlock x:Name=""LblEditKey"" Text=""Text bearbeiten"" Style=""{StaticResource CardTitleStyle}""/>
              <TextBox x:Name=""TxtMsgEditor"" Style=""{StaticResource DarkTextBox}"" Height=""80"" TextWrapping=""Wrap"" AcceptsReturn=""False"" VerticalContentAlignment=""Top"" Margin=""0,0,0,10""/>
              <TextBlock Text=""Klickbare Platzhalter:"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,6""/>
              <WrapPanel x:Name=""PnlTokens"" Margin=""0,0,0,12""/>
              <TextBlock Text=""Live-Chat-Vorschau:"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,4""/>
              <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""10,8"">
                <TextBlock x:Name=""TxtChatPreview"" Text="""" Foreground=""#DCDCEB"" TextWrapping=""Wrap""/>
              </Border>
            </StackPanel>
          </Border>
        </Grid>
      </Grid>

      <!-- TAB 4: UPDATE & KANAL (2-SPALTEN-LAYOUT) -->
      <Grid x:Name=""TabPanel3"" Visibility=""Collapsed"">
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width=""*""/>
          <ColumnDefinition Width=""16""/>
          <ColumnDefinition Width=""*""/>
        </Grid.ColumnDefinitions>
        <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"">
          <StackPanel>
            <TextBlock Text=""📡 UPDATE-KANAL &amp; AUTOMATIK (PLUGIN CENTER)"" Style=""{StaticResource CardTitleStyle}""/>
            <Border x:Name=""BdChanStable"" Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,8"">
              <RadioButton x:Name=""RbChanStable"" GroupName=""SelfChan"" Content=""Stable — Geprüfte GitHub Releases (empfohlen)""/>
            </Border>
            <Border x:Name=""BdChanDev"" Background=""#17171E"" BorderBrush=""#9146FF"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,12"">
              <RadioButton x:Name=""RbChanDev"" GroupName=""SelfChan"" Content=""Dev — Aktuellster dev-Branch (frühe Features)""/>
            </Border>
            <CheckBox x:Name=""ChkAutoUpd"" Content=""Automatische 24h-Update-Prüfung aktivieren"" Margin=""0,0,0,6""/>
            <CheckBox x:Name=""ChkNotifyChat"" Content=""Bei verfügbarem Update im Chat benachrichtigen"" Margin=""0,0,0,14""/>
            <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
            <TextBlock Text=""🔑 GITHUB-TOKEN (OPTIONAL, DPAPI-VERSCHLÜSSELT)"" Style=""{StaticResource CardTitleStyle}""/>
            <TextBlock x:Name=""TxtTokenStatus"" Text=""Status: wird geprüft..."" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,6""/>
            <PasswordBox x:Name=""PwdGitHubToken"" Style=""{StaticResource DarkPasswordBox}"" Margin=""0,0,0,8""/>
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
              <Button x:Name=""BtnSaveToken"" Grid.Column=""0"" Content=""🔒 Token verschlüsselt speichern"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnClearToken"" Grid.Column=""2"" Content=""🗑️ Entfernen"" Style=""{StaticResource DangerButton}""/>
            </Grid>
          </StackPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <StackPanel>
            <TextBlock Text=""🚀 UPDATE-STEUERUNG"" Style=""{StaticResource CardTitleStyle}""/>
            <Border x:Name=""BdUpdBanner"" Background=""#2E2414"" BorderBrush=""#F59E0B"" BorderThickness=""1.5"" CornerRadius=""7"" Padding=""14,12"" Margin=""0,0,0,14"">
              <StackPanel>
                <TextBlock Text=""Installierte Version:"" Foreground=""#9A9AB0"" FontSize=""11""/>
                <TextBlock x:Name=""TxtUpdBannerVer"" Text=""v1.0.0-dev (DEV)"" Foreground=""#FCD34D"" FontSize=""15"" FontWeight=""Bold"" Margin=""0,2,0,4""/>
                <TextBlock x:Name=""TxtUpdBannerRemote"" Text=""Remote-Version: wird geprüft..."" Foreground=""#FCD34D"" FontSize=""12"" Margin=""0,0,0,4""/>
                <TextBlock x:Name=""TxtUpdResult"" Text=""Verbinde mit GitHub..."" Foreground=""#FDE68A"" FontSize=""11.5"" TextWrapping=""Wrap""/>
              </StackPanel>
            </Border>
            <Button x:Name=""BtnCheckUpd"" Content=""🔍 Jetzt auf Update prüfen"" Style=""{StaticResource DarkButton}"" Margin=""0,0,0,8""/>
            <Button x:Name=""BtnDlUpd"" Content=""⬇️ Update herunterladen (update.sb)"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,0,8""/>
            <Button x:Name=""BtnRollback"" Content=""↩️ Rollback auf neuestes Stable-Release"" Style=""{StaticResource AmberButton}"" Margin=""0,0,0,8""/>
            <Button x:Name=""BtnOpenUpdDir"" Content=""📂 Updates-Ordner öffnen"" Style=""{StaticResource DarkButton}""/>
          </StackPanel>
        </Border>
      </Grid>

      <!-- TAB 5: SYSTEM & STATUS (2-SPALTEN-LAYOUT) -->
      <Grid x:Name=""TabPanel4"" Visibility=""Collapsed"">
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width=""*""/>
          <ColumnDefinition Width=""16""/>
          <ColumnDefinition Width=""*""/>
        </Grid.ColumnDefinitions>
        <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""True"">
            <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,10"">
              <TextBlock Text=""📡 LIVE-STATUS &amp; WARTUNG (1s AUTO-REFRESH)"" Style=""{StaticResource CardTitleStyle}"" Margin=""0""/>
              <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
                <Ellipse x:Name=""EllLiveDot"" Width=""8"" Height=""8"" Fill=""#22C55E"" Margin=""0,0,6,0""/>
                <TextBlock x:Name=""TxtLiveBadge"" Text=""BEREIT"" Foreground=""#4ADE80"" FontWeight=""Bold"" FontSize=""11""/>
              </StackPanel>
            </DockPanel>
            <StackPanel DockPanel.Dock=""Bottom"" Orientation=""Horizontal"" Margin=""0,12,0,0"">
              <Button x:Name=""BtnReloadSettings"" Content=""🔄 settings.json neu laden"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0""/>
              <Button x:Name=""BtnOpenGitHub"" Content=""🌐 GitHub öffnen"" Style=""{StaticResource DarkButton}""/>
            </StackPanel>
            <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"">
              <TextBlock x:Name=""TxtLiveBox"" Text="""" FontFamily=""Consolas"" FontSize=""12"" Foreground=""#DCDCEB"" TextWrapping=""Wrap""/>
            </Border>
          </DockPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""True"">
            <TextBlock DockPanel.Dock=""Top"" Text=""🛠️ DIAGNOSE, DEBUG &amp; ABLAGE"" Style=""{StaticResource CardTitleStyle}""/>
            <Grid DockPanel.Dock=""Bottom"" Margin=""0,12,0,0"">
              <Grid.RowDefinitions>
                <RowDefinition Height=""Auto""/>
                <RowDefinition Height=""8""/>
                <RowDefinition Height=""Auto""/>
              </Grid.RowDefinitions>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width=""*""/>
                <ColumnDefinition Width=""8""/>
                <ColumnDefinition Width=""*""/>
              </Grid.ColumnDefinitions>
              <Button x:Name=""BtnOpenPluginDir"" Grid.Row=""0"" Grid.Column=""0"" Content=""📂 Plugin-Ordner"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnOpenDataDir"" Grid.Row=""0"" Grid.Column=""2"" Content=""📁 Data-Ordner"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnOpenBackupsDir"" Grid.Row=""2"" Grid.Column=""0"" Content=""🗂️ Backups-Ordner"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnMigrate"" Grid.Row=""2"" Grid.Column=""2"" Content=""📋 Katalog-Cache leeren"" Style=""{StaticResource AmberButton}""/>
            </Grid>
            <StackPanel>
              <CheckBox x:Name=""ChkDebug"" Content=""Erweitertes Debug-Logging im Streamer.bot-Log aktivieren"" Margin=""0,0,0,12""/>
              <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"">
                <TextBlock Text=""💾 Einheitliche Plugin-Ablagestruktur:&#x0a;• plugins\sbot_plugin_center\data\settings.json&#x0a;• plugins\sbot_plugin_center\data\catalog_cache.json&#x0a;• plugins\sbot_plugin_center\data\backups\ (letzte 10)&#x0a;• plugins\sbot_plugin_center\data\github_token.txt (DPAPI)&#x0a;• plugins\&lt;repo&gt;\updates\&lt;ver|dev-sha&gt;\import.sb | update.sb"" Foreground=""#A9A9C0"" FontSize=""11.5"" TextWrapping=""Wrap""/>
              </Border>
            </StackPanel>
          </DockPanel>
        </Border>
      </Grid>

      <!-- TAB 6: CHANGELOG -->
      <Grid x:Name=""TabPanel5"" Visibility=""Collapsed"">
        <Grid.RowDefinitions>
          <RowDefinition Height=""Auto""/>
          <RowDefinition Height=""12""/>
          <RowDefinition Height=""*""/>
        </Grid.RowDefinitions>
        <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
          <DockPanel>
            <StackPanel Orientation=""Horizontal"">
              <Button x:Name=""BtnLogDev"" Content=""🧪 Dev-Commits"" Style=""{StaticResource PrimaryButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
              <Button x:Name=""BtnLogStable"" Content=""🏷️ Releases"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,10,0""/>
              <Button x:Name=""BtnLogRefresh"" Content=""🔄 Neu laden"" Style=""{StaticResource DarkButton}"" Padding=""10,5""/>
            </StackPanel>
            <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"">
              <TextBlock x:Name=""TxtChangelogMeta"" Text="""" Style=""{StaticResource HintStyle}"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
              <Button x:Name=""BtnLogOpenGitHub"" Content=""🌐 Auf GitHub"" Style=""{StaticResource DarkButton}"" Padding=""10,5""/>
            </StackPanel>
          </DockPanel>
        </Border>
        <Border Grid.Row=""2"" Style=""{StaticResource CardStyle}"">
          <ScrollViewer VerticalScrollBarVisibility=""Auto"">
            <StackPanel x:Name=""PnlChangelogList""/>
          </ScrollViewer>
        </Border>
      </Grid>
    </Grid>
  </DockPanel>
</Window>";
    }

    private void RunSettingsGuiThread()
    {
        Window win = null;
        DispatcherTimer liveTimer = null;
        try
        {
            PluginCenterSettings working = GetLoadedSettings().Clone();
            DateTime lastKnownSettingsWriteUtc = File.Exists(GetSettingsFilePath()) ? File.GetLastWriteTimeUtc(GetSettingsFilePath()) : DateTime.MinValue;

            win = (Window)XamlReader.Parse(BuildSettingsXaml());
            win.Icon = CreatePluginWindowIcon();
            win.SourceInitialized += delegate { TryEnableDarkTitleBar(win); };

            lock (UiLock) { ActiveSettingsWindow = win; }

            Func<byte, byte, byte, SolidColorBrush> brush = delegate(byte r, byte g, byte b)
            {
                var br = new SolidColorBrush(Color.FromRgb(r, g, b));
                br.Freeze();
                return br;
            };

            bool isWindowClosed = false;
            bool isBindingUi = false;
            bool isCatalogBusy = false;
            int updateCheckSeq = 0;
            string currentChangelogMode = "dev";

            // Header & Nav controls
            var imgHeaderIcon = (Image)win.FindName("ImgHeaderIcon");
            var txtHeaderVer = (TextBlock)win.FindName("TxtHeaderVer");
            var bdChanBadge = (Border)win.FindName("BdChanBadge");
            var txtChanBadge = (TextBlock)win.FindName("TxtChanBadge");
            var txtHeaderCatalogInfo = (TextBlock)win.FindName("TxtHeaderCatalogInfo");
            var txtStatus = (TextBlock)win.FindName("TxtStatus");
            var btnDefaults = (Button)win.FindName("BtnDefaults");
            var btnCancel = (Button)win.FindName("BtnCancel");
            var btnSave = (Button)win.FindName("BtnSave");

            imgHeaderIcon.Source = win.Icon;

            Button[] navBtns = new Button[]
            {
                (Button)win.FindName("NavBtn0"), (Button)win.FindName("NavBtn1"), (Button)win.FindName("NavBtn2"),
                (Button)win.FindName("NavBtn3"), (Button)win.FindName("NavBtn4"), (Button)win.FindName("NavBtn5")
            };
            Grid[] tabPanels = new Grid[]
            {
                (Grid)win.FindName("TabPanel0"), (Grid)win.FindName("TabPanel1"), (Grid)win.FindName("TabPanel2"),
                (Grid)win.FindName("TabPanel3"), (Grid)win.FindName("TabPanel4"), (Grid)win.FindName("TabPanel5")
            };

            // Tab 1 controls
            var tab1SubBtn0 = (Button)win.FindName("Tab1SubBtn0");
            var tab1SubBtn1 = (Button)win.FindName("Tab1SubBtn1");
            var tab1SubPanel0 = (Grid)win.FindName("Tab1SubPanel0");
            var tab1SubPanel1 = (Grid)win.FindName("Tab1SubPanel1");
            var txtPluginSearch = (TextBox)win.FindName("TxtPluginSearch");
            var cmbPluginFilter = (ComboBox)win.FindName("CmbPluginFilter");
            var cmbDefaultInstallChan = (ComboBox)win.FindName("CmbDefaultInstallChan");
            var chkAutoCloseImport = (CheckBox)win.FindName("ChkAutoCloseImport");
            var btnRefreshCatalog = (Button)win.FindName("BtnRefreshCatalog");
            var svPlugins = (ScrollViewer)win.FindName("SvPlugins");
            var wpPlugins = (WrapPanel)win.FindName("WpPlugins");

            // Tab 1.1 Variables controls
            var cmbVarCat = (ComboBox)win.FindName("CmbVarCat");
            var txtVarSearch = (TextBox)win.FindName("TxtVarSearch");
            var btnVarReload = (Button)win.FindName("BtnVarReload");
            var listPluginVars = (ListBox)win.FindName("ListPluginVars");
            var txtVarSelKey = (TextBlock)win.FindName("TxtVarSelKey");
            var txtVarSelDesc = (TextBlock)win.FindName("TxtVarSelDesc");
            var txtVarEditVal = (TextBox)win.FindName("TxtVarEditVal");
            var btnVarApply = (Button)win.FindName("BtnVarApply");
            var btnVarReset = (Button)win.FindName("BtnVarReset");
            var btnVarUnset = (Button)win.FindName("BtnVarUnset");
            var txtCustomVarKey = (TextBox)win.FindName("TxtCustomVarKey");
            var txtCustomVarVal = (TextBox)win.FindName("TxtCustomVarVal");
            var btnCustomVarApply = (Button)win.FindName("BtnCustomVarApply");

            // Tab 2 Details controls
            var listDetailPlugins = (ListBox)win.FindName("ListDetailPlugins");
            var txtDetailTitle = (TextBlock)win.FindName("TxtDetailTitle");
            var txtDetailMeta = (TextBlock)win.FindName("TxtDetailMeta");
            var txtDetailDesc = (TextBlock)win.FindName("TxtDetailDesc");
            var txtDetailStatusBox = (TextBlock)win.FindName("TxtDetailStatusBox");
            var btnDetInstallStable = (Button)win.FindName("BtnDetInstallStable");
            var btnDetInstallDev = (Button)win.FindName("BtnDetInstallDev");
            var btnDetUpdate = (Button)win.FindName("BtnDetUpdate");
            var btnDetSwitchDev = (Button)win.FindName("BtnDetSwitchDev");
            var btnDetSwitchStable = (Button)win.FindName("BtnDetSwitchStable");
            var btnDetOpenGui = (Button)win.FindName("BtnDetOpenGui");
            var btnDetOpenFolder = (Button)win.FindName("BtnDetOpenFolder");
            var btnDetOpenGitHub = (Button)win.FindName("BtnDetOpenGitHub");

            // Tab 3 Language controls
            var cmbLang = (ComboBox)win.FindName("CmbLang");
            var btnLoadTemplate = (Button)win.FindName("BtnLoadTemplate");
            var btnResetTexts = (Button)win.FindName("BtnResetTexts");
            var btnApplyLangAll = (Button)win.FindName("BtnApplyLangAll");
            var listMsgs = (ListBox)win.FindName("ListMsgs");
            var lblEditKey = (TextBlock)win.FindName("LblEditKey");
            var txtMsgEditor = (TextBox)win.FindName("TxtMsgEditor");
            var pnlTokens = (WrapPanel)win.FindName("PnlTokens");
            var txtChatPreview = (TextBlock)win.FindName("TxtChatPreview");

            // Tab 4 Update controls
            var bdChanStable = (Border)win.FindName("BdChanStable");
            var bdChanDev = (Border)win.FindName("BdChanDev");
            var rbChanStable = (RadioButton)win.FindName("RbChanStable");
            var rbChanDev = (RadioButton)win.FindName("RbChanDev");
            var chkAutoUpd = (CheckBox)win.FindName("ChkAutoUpd");
            var chkNotifyChat = (CheckBox)win.FindName("ChkNotifyChat");
            var bdUpdBanner = (Border)win.FindName("BdUpdBanner");
            var txtUpdBannerVer = (TextBlock)win.FindName("TxtUpdBannerVer");
            var txtUpdBannerRemote = (TextBlock)win.FindName("TxtUpdBannerRemote");
            var txtUpdResult = (TextBlock)win.FindName("TxtUpdResult");
            var btnCheckUpd = (Button)win.FindName("BtnCheckUpd");
            var btnDlUpd = (Button)win.FindName("BtnDlUpd");
            var btnRollback = (Button)win.FindName("BtnRollback");
            var btnOpenUpdDir = (Button)win.FindName("BtnOpenUpdDir");
            var txtTokenStatus = (TextBlock)win.FindName("TxtTokenStatus");
            var pwdGitHubToken = (PasswordBox)win.FindName("PwdGitHubToken");
            var btnSaveToken = (Button)win.FindName("BtnSaveToken");
            var btnClearToken = (Button)win.FindName("BtnClearToken");

            // Tab 5 System controls
            var chkDebug = (CheckBox)win.FindName("ChkDebug");
            var btnReloadSettings = (Button)win.FindName("BtnReloadSettings");
            var btnOpenGitHub = (Button)win.FindName("BtnOpenGitHub");
            var btnOpenPluginDir = (Button)win.FindName("BtnOpenPluginDir");
            var btnOpenDataDir = (Button)win.FindName("BtnOpenDataDir");
            var btnOpenBackupsDir = (Button)win.FindName("BtnOpenBackupsDir");
            var btnMigrate = (Button)win.FindName("BtnMigrate");
            var txtLiveBox = (TextBlock)win.FindName("TxtLiveBox");

            // Tab 6 Changelog controls
            var btnLogDev = (Button)win.FindName("BtnLogDev");
            var btnLogStable = (Button)win.FindName("BtnLogStable");
            var btnLogRefresh = (Button)win.FindName("BtnLogRefresh");
            var btnLogOpenGitHub = (Button)win.FindName("BtnLogOpenGitHub");
            var txtChangelogMeta = (TextBlock)win.FindName("TxtChangelogMeta");
            var pnlChangelogList = (StackPanel)win.FindName("PnlChangelogList");

            cmbPluginFilter.Items.Add("Alle öffentlichen");
            cmbPluginFilter.Items.Add("Installiert");
            cmbPluginFilter.Items.Add("Updates verfügbar");
            cmbPluginFilter.Items.Add("Noch nicht installiert");
            cmbPluginFilter.SelectedIndex = 0;

            cmbDefaultInstallChan.Items.Add("stable");
            cmbDefaultInstallChan.Items.Add("dev");
            cmbDefaultInstallChan.SelectedIndex = 0;

            string[] langs = new string[] { "de", "en", "es", "fr", "pt-br", "tr", "nl", "pl", "custom" };
            for (int i = 0; i < langs.Length; i++) cmbLang.Items.Add(langs[i]);
            for (int i = 0; i < MessageKeys.Length; i++) listMsgs.Items.Add(MessageKeys[i]);

            string[] tokens = new string[] { "%user%", "%currentVersion%", "%latestVersion%", "%filePath%", "%url%", "%error%" };
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i];
                var chip = new Button
                {
                    Content = tok,
                    Background = brush(46, 34, 72),
                    Foreground = brush(215, 194, 255),
                    BorderBrush = brush(107, 63, 160),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(0, 0, 5, 5),
                    FontSize = 11.5,
                    FontFamily = new FontFamily("Consolas")
                };
                chip.Click += delegate
                {
                    int pos = txtMsgEditor.CaretIndex;
                    string cur = txtMsgEditor.Text ?? "";
                    txtMsgEditor.Text = cur.Insert(pos, tok);
                    txtMsgEditor.CaretIndex = pos + tok.Length;
                    txtMsgEditor.Focus();
                };
                pnlTokens.Children.Add(chip);
            }

            List<PluginRuntimeItem> catalogItems = new List<PluginRuntimeItem>();
            PluginRuntimeItem selectedDetailItem = null;

            Action<string> openUrlSafe = delegate(string url)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch { }
            };

            Action<string> openFolderSafe = delegate(string dir)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
                }
                catch { }
            };

            Action<ScrollViewer, WrapPanel> resizeFluidCards = delegate(ScrollViewer sv, WrapPanel wp)
            {
                if (sv == null || wp == null) return;
                double sbAllowance = sv.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 16.0 : 4.0;
                double avail = Math.Floor(sv.ActualWidth - sbAllowance);
                if (avail <= 40) return;
                const double gap = 14.0;
                int childCount = wp.Children.Count;
                int maxCols = avail >= 1240 && childCount >= 3 ? 3 : (avail >= 760 && childCount >= 2 ? 2 : 1);
                double cardW = Math.Floor((avail - (maxCols - 1) * gap) / maxCols);
                if (cardW < 300) cardW = 300;
                wp.Width = avail;
                for (int ci = 0; ci < childCount; ci++)
                {
                    FrameworkElement fe = wp.Children[ci] as FrameworkElement;
                    if (fe == null) continue;
                    bool isLastInRow = ((ci + 1) % maxCols == 0) || (maxCols == 1);
                    fe.Width = cardW;
                    fe.Margin = new Thickness(0, 0, isLastInRow ? 0 : gap, gap);
                }
            };

            Action scheduleFluidResize = delegate
            {
                resizeFluidCards(svPlugins, wpPlugins);
                win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { resizeFluidCards(svPlugins, wpPlugins); }));
            };

            svPlugins.SizeChanged += delegate { scheduleFluidResize(); };
            svPlugins.ScrollChanged += delegate(object sObj, ScrollChangedEventArgs eArgs) { if (Math.Abs(eArgs.ViewportWidthChange) > 0.5) scheduleFluidResize(); };
            win.SizeChanged += delegate { scheduleFluidResize(); };
            win.Loaded += delegate { scheduleFluidResize(); };

            Action<int> selectMainTab = null;
            Action loadChangelogAsync = null;
            Action<PluginRuntimeItem> bindDetailPanel = null;
            Action renderPluginCards = null;
            Action<bool> refreshCatalogAsync = null;

            selectMainTab = delegate(int idx)
            {
                for (int i = 0; i < navBtns.Length; i++)
                {
                    bool active = (i == idx);
                    tabPanels[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                    navBtns[i].Foreground = active ? brush(245, 245, 255) : brush(160, 160, 184);
                    navBtns[i].BorderBrush = active ? brush(145, 70, 255) : Brushes.Transparent;
                }
                if (idx == 0) scheduleFluidResize();
                if (idx == 5 && pnlChangelogList.Children.Count == 0 && loadChangelogAsync != null) loadChangelogAsync();
            };
            for (int ni = 0; ni < navBtns.Length; ni++)
            {
                int captured = ni;
                navBtns[ni].Click += delegate { selectMainTab(captured); };
            }

            Action<int> selectTab1Sub = delegate(int subIdx)
            {
                tab1SubPanel0.Visibility = subIdx == 0 ? Visibility.Visible : Visibility.Collapsed;
                tab1SubPanel1.Visibility = subIdx == 1 ? Visibility.Visible : Visibility.Collapsed;
                tab1SubBtn0.Style = (Style)win.FindResource(subIdx == 0 ? "PrimaryButton" : "DarkButton");
                tab1SubBtn1.Style = (Style)win.FindResource(subIdx == 1 ? "PrimaryButton" : "DarkButton");
                if (subIdx == 0) scheduleFluidResize();
            };
            tab1SubBtn0.Click += delegate { selectTab1Sub(0); };
            tab1SubBtn1.Click += delegate { selectTab1Sub(1); };

            Action<PluginCatalogEntry, string, bool, bool> runPluginDownload = delegate(PluginCatalogEntry entry, string channel, bool fullImport, bool force)
            {
                if (entry == null || isCatalogBusy) return;
                isCatalogBusy = true;
                string modeName = fullImport ? "import.sb (Neuinstallation)" : "update.sb (Update)";
                txtStatus.Text = "⬇️ Lade " + entry.Name + " [" + channel.ToUpperInvariant() + "] " + modeName + "...";

                ThreadPool.QueueUserWorkItem(delegate
                {
                    PackageDownloadResult res = DownloadPluginPackage(entry, channel, fullImport, force, null);
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        isCatalogBusy = false;
                        if (isWindowClosed) return;

                        if (!res.Success)
                        {
                            txtStatus.Text = "❌ Fehler bei " + entry.Name + ": " + res.ErrorMessage;
                            MessageBox.Show(win, "Download fehlgeschlagen:\n" + res.ErrorMessage, entry.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }

                        if (res.UpToDate)
                        {
                            txtStatus.Text = "✅ " + entry.Name + " ist bereits aktuell (" + res.DisplayVersion + ").";
                            MessageBox.Show(win, entry.Name + " ist bereits aktuell (" + res.DisplayVersion + ").", entry.Name, MessageBoxButton.OK, MessageBoxImage.Information);
                            return;
                        }

                        bool copied = false;
                        try { Clipboard.SetText(res.PayloadText); copied = true; } catch { }

                        string stepHint = fullImport
                            ? "1. In Streamer.bot oben links auf 'Import' klicken\n2. Strg+V einfügen → 'Import' klicken\n3. Core-Action öffnen → 'Find Refs' → 'Save and Compile'"
                            : "1. In Streamer.bot oben links auf 'Import' klicken\n2. Strg+V einfügen → 'Overwrite Existing' aktivieren → 'Import'\n3. Core-Action öffnen → 'Save and Compile'";

                        string msg = (copied ? "✅ " + res.FileName + " wurde verifiziert (SHA-256) und in die Zwischenablage kopiert!\n\n" : "✅ " + res.FileName + " wurde gespeichert!\n\n")
                            + "Plugin: " + entry.Name + " (" + res.DisplayVersion + " • " + res.Channel.ToUpperInvariant() + ")\n"
                            + "Datei: " + FormatChatSafePath(res.FilePath) + "\n\n"
                            + stepHint;

                        txtStatus.Text = "✅ " + entry.Name + " (" + res.DisplayVersion + ") bereit zum Import in Streamer.bot.";
                        MessageBox.Show(win, msg, entry.Name + " — Bereit zum Import", MessageBoxButton.OK, MessageBoxImage.Information);

                        if (working.AutoCloseOnImportCopy)
                        {
                            SaveSettingsWithBackup(working, false);
                            win.Close();
                        }
                    }));
                });
            };

            Action<PluginRuntimeItem, string> runChannelSwitch = delegate(PluginRuntimeItem item, string targetChannel)
            {
                if (item == null || item.Entry == null || isCatalogBusy) return;
                if (!SwitchPluginChannel(item.Entry, targetChannel, out string swMsg))
                {
                    txtStatus.Text = "❌ " + swMsg;
                    MessageBox.Show(win, swMsg, "Kanal-Wechsel", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                item.ActiveChannel = NormalizeChannel(targetChannel);
                txtStatus.Text = "⇄ " + swMsg;
                if (renderPluginCards != null) renderPluginCards();
                if (bindDetailPanel != null && selectedDetailItem == item) bindDetailPanel(item);

                if (MessageBox.Show(win,
                    swMsg + "\n\nMöchtest du jetzt sofort das passende update.sb (" + item.ActiveChannel.ToUpperInvariant() + ") herunterladen und in die Zwischenablage kopieren?",
                    "Kanal gewechselt — Paket laden?", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    runPluginDownload(item.Entry, item.ActiveChannel, !item.IsInstalled, true);
                }
            };

            bindDetailPanel = delegate(PluginRuntimeItem item)
            {
                selectedDetailItem = item;
                if (item == null || item.Entry == null)
                {
                    txtDetailTitle.Text = "Plugin auswählen...";
                    txtDetailMeta.Text = "";
                    txtDetailDesc.Text = "";
                    txtDetailStatusBox.Text = "—";
                    return;
                }

                PluginCatalogEntry e = item.Entry;
                txtDetailTitle.Text = (e.Icon ?? "🧩") + " " + e.Name;
                txtDetailMeta.Text = GitHubRepoOwner + "/" + e.Repo + "  •  " + e.Category + "  •  Streamer.bot v" + e.MinStreamerBotVersion + "+";
                txtDetailDesc.Text = e.Description;

                var sb = new StringBuilder();
                sb.AppendLine("Status:              " + (item.IsInstalled ? (item.UpdateAvailable ? "🔴 Update verfügbar" : "🟢 Aktuell / Installiert") : "⚪ Nicht installiert"));
                sb.AppendLine("Installierte Ver.:   " + FormatInstalledVersionDisplay(item));
                sb.AppendLine("Aktiver Kanal:       " + item.ActiveChannel.ToUpperInvariant());
                sb.AppendLine("Remote-Version:      " + FormatRemoteVersionDisplay(item));
                sb.AppendLine("Lokaler Ordner:      " + FormatChatSafePath(item.LocalPluginDir));
                sb.AppendLine("Settings-GUI Action: " + (string.IsNullOrEmpty(e.OpenGuiAction) ? "—" : e.OpenGuiAction));
                txtDetailStatusBox.Text = sb.ToString().TrimEnd();

                btnDetUpdate.IsEnabled = item.IsInstalled;
                btnDetOpenGui.IsEnabled = item.IsInstalled && !string.IsNullOrEmpty(e.OpenGuiAction);
                btnDetOpenFolder.IsEnabled = Directory.Exists(item.LocalPluginDir);
            };

            renderPluginCards = delegate
            {
                wpPlugins.Children.Clear();
                string search = (txtPluginSearch.Text ?? "").Trim();
                int filterIdx = cmbPluginFilter.SelectedIndex;

                var filtered = new List<PluginRuntimeItem>();
                for (int i = 0; i < catalogItems.Count; i++)
                {
                    PluginRuntimeItem it = catalogItems[i];
                    if (it == null || it.Entry == null) continue;
                    if (filterIdx == 1 && !it.IsInstalled) continue;
                    if (filterIdx == 2 && !(it.IsInstalled && it.UpdateAvailable)) continue;
                    if (filterIdx == 3 && it.IsInstalled) continue;

                    if (!string.IsNullOrEmpty(search))
                    {
                        bool match = (it.Entry.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Entry.Repo ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Entry.Category ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Entry.Description ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!match) continue;
                    }
                    filtered.Add(it);
                }

                if (filtered.Count == 0)
                {
                    wpPlugins.Children.Add(new TextBlock
                    {
                        Text = catalogItems.Count == 0
                            ? "Noch keine öffentlichen Plugins geladen — klicke oben auf „🔄 Katalog & Updates prüfen“."
                            : "Keine öffentlichen Plugins entsprechen dem aktuellen Filter.",
                        Foreground = brush(154, 154, 176),
                        Margin = new Thickness(6, 12, 6, 12)
                    });
                    return;
                }

                for (int i = 0; i < filtered.Count; i++)
                {
                    PluginRuntimeItem it = filtered[i];
                    PluginCatalogEntry e = it.Entry;

                    SolidColorBrush statusBg = !it.IsInstalled ? brush(34, 34, 46) : (it.UpdateAvailable ? brush(46, 22, 27) : brush(20, 43, 32));
                    SolidColorBrush statusBd = !it.IsInstalled ? brush(68, 68, 88) : (it.UpdateAvailable ? brush(239, 68, 68) : brush(34, 197, 94));
                    SolidColorBrush statusFg = !it.IsInstalled ? brush(180, 180, 200) : (it.UpdateAvailable ? brush(248, 113, 113) : brush(74, 222, 128));
                    string statusText = !it.IsInstalled ? "VERFÜGBAR" : (it.UpdateAvailable ? "UPDATE" : "INSTALLIERT");

                    bool isDev = string.Equals(it.ActiveChannel, "dev", StringComparison.OrdinalIgnoreCase);

                    var card = new Border
                    {
                        Style = (Style)win.FindResource("CardStyle"),
                        VerticalAlignment = VerticalAlignment.Top,
                        Padding = new Thickness(14, 12, 14, 12)
                    };

                    var root = new StackPanel();

                    // Top row: Icon + Title + Badges
                    var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                    var badges = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                    DockPanel.SetDock(badges, Dock.Right);

                    badges.Children.Add(new Border
                    {
                        Background = isDev ? brush(58, 43, 18) : brush(20, 50, 34),
                        BorderBrush = isDev ? brush(180, 116, 9) : brush(34, 197, 94),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(7, 1, 7, 1),
                        Margin = new Thickness(0, 0, 5, 0),
                        Child = new TextBlock { Text = it.ActiveChannel.ToUpperInvariant(), Foreground = isDev ? brush(251, 191, 36) : brush(74, 222, 128), FontSize = 10, FontWeight = FontWeights.Bold }
                    });
                    badges.Children.Add(new Border
                    {
                        Background = statusBg,
                        BorderBrush = statusBd,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(7, 1, 7, 1),
                        Child = new TextBlock { Text = statusText, Foreground = statusFg, FontSize = 10, FontWeight = FontWeights.Bold }
                    });

                    topRow.Children.Add(badges);
                    topRow.Children.Add(new TextBlock
                    {
                        Text = (e.Icon ?? "🧩") + " " + e.Name,
                        Foreground = brush(245, 245, 255),
                        FontSize = 13.5,
                        FontWeight = FontWeights.Bold,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    root.Children.Add(topRow);

                    // Repo & Category line
                    root.Children.Add(new TextBlock
                    {
                        Text = e.Repo + "  •  " + e.Category,
                        Foreground = brush(154, 154, 176),
                        FontSize = 11,
                        Margin = new Thickness(0, 0, 0, 6)
                    });

                    // Description
                    root.Children.Add(new TextBlock
                    {
                        Text = e.Description,
                        Foreground = brush(210, 210, 228),
                        FontSize = 11.5,
                        TextWrapping = TextWrapping.Wrap,
                        MinHeight = 34,
                        Margin = new Thickness(0, 0, 0, 8)
                    });

                    // Version info (unified format for Stable & Dev)
                    string verLine = it.IsInstalled
                        ? ("Lokal:  " + FormatInstalledVersionDisplay(it) + (it.RemoteChecked ? ("\nRemote: " + FormatRemoteVersionDisplay(it)) : ""))
                        : ("Noch nicht installiert" + (it.RemoteChecked ? ("\nRemote: " + FormatRemoteVersionDisplay(it)) : ""));
                    root.Children.Add(new TextBlock
                    {
                        Text = verLine,
                        Foreground = brush(196, 155, 255),
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 10.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 10)
                    });

                    // Action buttons
                    var btnBar = new WrapPanel { Orientation = Orientation.Horizontal };
                    PluginRuntimeItem capturedItem = it;

                    if (!it.IsInstalled)
                    {
                        var btnInst = new Button
                        {
                            Content = "⬇️ Installieren",
                            Style = (Style)win.FindResource("PrimaryButton"),
                            Padding = new Thickness(10, 4, 10, 4),
                            FontSize = 11.5,
                            Margin = new Thickness(0, 0, 6, 4)
                        };
                        btnInst.Click += delegate { runPluginDownload(capturedItem.Entry, capturedItem.ActiveChannel, true, true); };
                        btnBar.Children.Add(btnInst);
                    }
                    else
                    {
                        var btnUpd = new Button
                        {
                            Content = it.UpdateAvailable ? "⚡ Updaten" : "⬇️ Neu laden",
                            Style = (Style)win.FindResource(it.UpdateAvailable ? "GreenButton" : "DarkButton"),
                            Padding = new Thickness(10, 4, 10, 4),
                            FontSize = 11.5,
                            Margin = new Thickness(0, 0, 6, 4)
                        };
                        btnUpd.Click += delegate { runPluginDownload(capturedItem.Entry, capturedItem.ActiveChannel, false, true); };
                        btnBar.Children.Add(btnUpd);

                        if (!string.IsNullOrEmpty(e.OpenGuiAction) && !string.Equals(e.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
                        {
                            var btnGui = new Button
                            {
                                Content = "⚙️ GUI",
                                Style = (Style)win.FindResource("DarkButton"),
                                Padding = new Thickness(8, 4, 8, 4),
                                FontSize = 11.5,
                                Margin = new Thickness(0, 0, 6, 4),
                                ToolTip = "Öffnet " + e.OpenGuiAction
                            };
                            btnGui.Click += delegate
                            {
                                try
                                {
                                    CPH.RunAction(capturedItem.Entry.OpenGuiAction, true);
                                    txtStatus.Text = "⚙️ Öffne " + capturedItem.Entry.Name + " Settings-GUI...";
                                }
                                catch (Exception ex)
                                {
                                    txtStatus.Text = "⚠️ Konnte GUI-Action nicht starten: " + SanitizeLogText(ex.Message);
                                }
                            };
                            btnBar.Children.Add(btnGui);
                        }
                    }

                    string nextChan = isDev ? "stable" : "dev";
                    var btnSwitch = new Button
                    {
                        Content = isDev ? "⇄ STABLE" : "⇄ DEV",
                        Style = (Style)win.FindResource(isDev ? "DarkButton" : "AmberButton"),
                        Padding = new Thickness(8, 4, 8, 4),
                        FontSize = 11.5,
                        Margin = new Thickness(0, 0, 6, 4),
                        ToolTip = "Zwischen Stable und Dev umschalten"
                    };
                    btnSwitch.Click += delegate
                    {
                        if (capturedItem.IsInstalled)
                        {
                            runChannelSwitch(capturedItem, nextChan);
                        }
                        else
                        {
                            capturedItem.ActiveChannel = nextChan;
                            renderPluginCards();
                            txtStatus.Text = "Installations-Kanal für " + capturedItem.Entry.Name + " auf " + nextChan.ToUpperInvariant() + " gestellt.";
                        }
                    };
                    btnBar.Children.Add(btnSwitch);

                    var btnDetails = new Button
                    {
                        Content = "ℹ️ Details",
                        Style = (Style)win.FindResource("DarkButton"),
                        Padding = new Thickness(8, 4, 8, 4),
                        FontSize = 11.5,
                        Margin = new Thickness(0, 0, 0, 4)
                    };
                    btnDetails.Click += delegate
                    {
                        bindDetailPanel(capturedItem);
                        selectMainTab(1);
                    };
                    btnBar.Children.Add(btnDetails);

                    root.Children.Add(btnBar);
                    card.Child = root;
                    wpPlugins.Children.Add(card);
                }

                scheduleFluidResize();
            };

            refreshCatalogAsync = delegate(bool forceRefresh)
            {
                if (isCatalogBusy) return;
                isCatalogBusy = true;
                txtHeaderCatalogInfo.Text = "🔄 Prüfe öffentliche GitHub-Repos...";
                txtStatus.Text = "🔄 Lade Public-Katalog & installierte Plugins...";
                PluginCenterSettings snap = working.Clone();

                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<PluginRuntimeItem> loaded = LoadPublicPluginCatalogWithLocalState(snap, forceRefresh, out string catStatus);

                    // Check remote updates for installed plugins (or all on explicit refresh)
                    for (int i = 0; i < loaded.Count; i++)
                    {
                        if (loaded[i].IsInstalled || forceRefresh)
                            CheckPluginRemoteStatus(loaded[i], loaded[i].ActiveChannel, forceRefresh, snap.CatalogCacheMinutes);
                    }

                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        isCatalogBusy = false;
                        if (isWindowClosed) return;
                        catalogItems = loaded;
                        txtHeaderCatalogInfo.Text = catStatus;
                        txtStatus.Text = "✅ " + catStatus;

                        listDetailPlugins.Items.Clear();
                        for (int i = 0; i < catalogItems.Count; i++)
                            listDetailPlugins.Items.Add((catalogItems[i].Entry.Icon ?? "🧩") + " " + catalogItems[i].Entry.Name);
                        if (catalogItems.Count > 0 && selectedDetailItem == null)
                        {
                            listDetailPlugins.SelectedIndex = 0;
                            bindDetailPanel(catalogItems[0]);
                        }
                        renderPluginCards();
                    }));
                });
            };

            txtPluginSearch.TextChanged += delegate { if (!isBindingUi) renderPluginCards(); };
            cmbPluginFilter.SelectionChanged += delegate { if (!isBindingUi) renderPluginCards(); };
            cmbDefaultInstallChan.SelectionChanged += delegate
            {
                if (isBindingUi) return;
                working.DefaultInstallChannel = cmbDefaultInstallChan.SelectedIndex == 1 ? "dev" : "stable";
            };
            chkAutoCloseImport.Click += delegate { working.AutoCloseOnImportCopy = chkAutoCloseImport.IsChecked == true; };
            btnRefreshCatalog.Click += delegate { refreshCatalogAsync(true); };

            listDetailPlugins.SelectionChanged += delegate
            {
                int idx = listDetailPlugins.SelectedIndex;
                if (idx >= 0 && idx < catalogItems.Count)
                    bindDetailPanel(catalogItems[idx]);
            };
            btnDetInstallStable.Click += delegate { if (selectedDetailItem != null) runPluginDownload(selectedDetailItem.Entry, "stable", true, true); };
            btnDetInstallDev.Click += delegate { if (selectedDetailItem != null) runPluginDownload(selectedDetailItem.Entry, "dev", true, true); };
            btnDetUpdate.Click += delegate { if (selectedDetailItem != null) runPluginDownload(selectedDetailItem.Entry, selectedDetailItem.ActiveChannel, false, true); };
            btnDetSwitchDev.Click += delegate { if (selectedDetailItem != null) runChannelSwitch(selectedDetailItem, "dev"); };
            btnDetSwitchStable.Click += delegate { if (selectedDetailItem != null) runChannelSwitch(selectedDetailItem, "stable"); };
            btnDetOpenGui.Click += delegate
            {
                if (selectedDetailItem != null && !string.IsNullOrEmpty(selectedDetailItem.Entry.OpenGuiAction))
                {
                    try { CPH.RunAction(selectedDetailItem.Entry.OpenGuiAction, true); } catch { }
                }
            };
            btnDetOpenFolder.Click += delegate { if (selectedDetailItem != null) openFolderSafe(selectedDetailItem.LocalPluginDir); };
            btnDetOpenGitHub.Click += delegate { if (selectedDetailItem != null) openUrlSafe("https://github.com/" + GitHubRepoOwner + "/" + selectedDetailItem.Entry.Repo); };

            // Tab 1.1: Live Variables Editor
            List<PluginVarDescriptor> allVars = GetKnownPluginVariables();
            List<PluginVarDescriptor> filteredVars = new List<PluginVarDescriptor>();
            cmbVarCat.Items.Add("Alle Kategorien");
            for (int i = 0; i < allVars.Count; i++)
            {
                if (!cmbVarCat.Items.Contains(allVars[i].Category))
                    cmbVarCat.Items.Add(allVars[i].Category);
            }
            cmbVarCat.SelectedIndex = 0;

            Action refreshVarsList = delegate
            {
                string cat = cmbVarCat.SelectedItem != null ? cmbVarCat.SelectedItem.ToString() : "Alle Kategorien";
                string q = (txtVarSearch.Text ?? "").Trim();
                filteredVars.Clear();
                listPluginVars.Items.Clear();
                for (int i = 0; i < allVars.Count; i++)
                {
                    PluginVarDescriptor v = allVars[i];
                    if (cat != "Alle Kategorien" && v.Category != cat) continue;
                    if (!string.IsNullOrEmpty(q) && v.Key.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && v.Description.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    filteredVars.Add(v);
                    string curVal = GetGlobalStringRaw(v.Key);
                    listPluginVars.Items.Add(v.Key + "  =  " + (string.IsNullOrEmpty(curVal) ? "(leer)" : curVal));
                }
            };
            cmbVarCat.SelectionChanged += delegate { refreshVarsList(); };
            txtVarSearch.TextChanged += delegate { refreshVarsList(); };
            btnVarReload.Click += delegate { refreshVarsList(); };
            listPluginVars.SelectionChanged += delegate
            {
                int idx = listPluginVars.SelectedIndex;
                if (idx < 0 || idx >= filteredVars.Count) return;
                PluginVarDescriptor v = filteredVars[idx];
                txtVarSelKey.Text = v.Key + " (" + v.Type + ")";
                txtVarSelDesc.Text = v.Description;
                txtVarEditVal.Text = GetGlobalStringRaw(v.Key);
            };
            btnVarApply.Click += delegate
            {
                int idx = listPluginVars.SelectedIndex;
                if (idx < 0 || idx >= filteredVars.Count) return;
                PluginVarDescriptor v = filteredVars[idx];
                if (v.Type == "bool") CPH.SetGlobalVar(v.Key, string.Equals(txtVarEditVal.Text.Trim(), "true", StringComparison.OrdinalIgnoreCase), v.Persisted);
                else CPH.SetGlobalVar(v.Key, txtVarEditVal.Text ?? "", v.Persisted);
                refreshVarsList();
                txtStatus.Text = "Global-Variable '" + v.Key + "' aktualisiert.";
            };
            btnVarReset.Click += delegate
            {
                int idx = listPluginVars.SelectedIndex;
                if (idx < 0 || idx >= filteredVars.Count) return;
                PluginVarDescriptor v = filteredVars[idx];
                CPH.SetGlobalVar(v.Key, v.DefaultValue, v.Persisted);
                txtVarEditVal.Text = v.DefaultValue;
                refreshVarsList();
            };
            btnVarUnset.Click += delegate
            {
                int idx = listPluginVars.SelectedIndex;
                if (idx < 0 || idx >= filteredVars.Count) return;
                CPH.UnsetGlobalVar(filteredVars[idx].Key, filteredVars[idx].Persisted);
                txtVarEditVal.Text = "";
                refreshVarsList();
            };
            btnCustomVarApply.Click += delegate
            {
                string k = (txtCustomVarKey.Text ?? "").Trim();
                if (string.IsNullOrEmpty(k)) return;
                CPH.SetGlobalVar(k, txtCustomVarVal.Text ?? "", true);
                txtStatus.Text = "Global-Variable '" + k + "' gesetzt.";
            };

            // Tab 3: Language events
            bool suppressMsg = false;
            Action updateChatPreview = delegate
            {
                txtChatPreview.Text = (txtMsgEditor.Text ?? "")
                    .Replace("%user%", "Streamer")
                    .Replace("%currentVersion%", ScriptVersion)
                    .Replace("%latestVersion%", "1.0.1")
                    .Replace("%filePath%", @"plugins\sbot_plugin_center\updates\1.0.1\update.sb")
                    .Replace("%url%", GitHubRepoUrl)
                    .Replace("%error%", "HTTP 404");
            };
            Action loadSelectedMsg = delegate
            {
                if (listMsgs.SelectedItem == null) return;
                string key = listMsgs.SelectedItem.ToString();
                string curLang = cmbLang.SelectedItem != null ? cmbLang.SelectedItem.ToString() : "de";
                lblEditKey.Text = "Text bearbeiten: " + key;
                suppressMsg = true;
                if (curLang == "custom" && working.CustomMessages.TryGetValue(key, out string cv) && !string.IsNullOrEmpty(cv))
                    txtMsgEditor.Text = cv;
                else
                    txtMsgEditor.Text = GetBuiltInMessage(key, curLang == "custom" ? "de" : curLang);
                suppressMsg = false;
                updateChatPreview();
            };
            listMsgs.SelectionChanged += delegate { loadSelectedMsg(); };
            cmbLang.SelectionChanged += delegate
            {
                if (cmbLang.SelectedItem != null) working.Language = cmbLang.SelectedItem.ToString();
                loadSelectedMsg();
            };
            txtMsgEditor.TextChanged += delegate
            {
                if (suppressMsg || listMsgs.SelectedItem == null) return;
                working.CustomMessages[listMsgs.SelectedItem.ToString()] = txtMsgEditor.Text ?? "";
                if (cmbLang.SelectedItem == null || cmbLang.SelectedItem.ToString() != "custom")
                    cmbLang.SelectedItem = "custom";
                updateChatPreview();
            };
            btnLoadTemplate.Click += delegate
            {
                string src = (cmbLang.SelectedItem != null && cmbLang.SelectedItem.ToString() != "custom") ? cmbLang.SelectedItem.ToString() : "de";
                for (int i = 0; i < MessageKeys.Length; i++) working.CustomMessages[MessageKeys[i]] = GetBuiltInMessage(MessageKeys[i], src);
                working.Language = "custom";
                cmbLang.SelectedItem = "custom";
                loadSelectedMsg();
            };
            btnResetTexts.Click += delegate { working.CustomMessages.Clear(); loadSelectedMsg(); };
            btnApplyLangAll.Click += delegate
            {
                string selectedLang = cmbLang.SelectedItem != null ? cmbLang.SelectedItem.ToString() : "de";
                if (!IsStandardBroadcastLanguage(selectedLang, out string normLang))
                {
                    MessageBox.Show(win,
                        "Die Auswahl 'custom' gilt nur für die benutzerdefinierten Texte von Plugin Center.\n\nBitte wähle zuerst eine der 8 Standardsprachen (de, en, es, fr, pt-br, tr, nl, pl) aus.",
                        "Sprache in alle Plugins übernehmen", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                List<PluginCatalogEntry> targets = CollectInstalledPluginTargetsForLanguageSync(catalogItems);
                if (targets.Count == 0)
                {
                    MessageBox.Show(win, "Es wurden keine lokal installierten sbot_*-Plugins gefunden.", "Sprache in alle Plugins übernehmen", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var preview = new StringBuilder();
                preview.AppendLine("Soll die Sprache '" + normLang.ToUpperInvariant() + "' für alle " + targets.Count + " installierten Plugins übernommen werden?");
                preview.AppendLine();
                for (int ti = 0; ti < targets.Count; ti++)
                    preview.AppendLine("• " + (string.IsNullOrWhiteSpace(targets[ti].Name) ? targets[ti].Repo : targets[ti].Name));
                preview.AppendLine();
                preview.Append("Vor dem Überschreiben wird automatisch ein Backup jeder settings.json angelegt.");

                if (MessageBox.Show(win, preview.ToString(), "Sprache zentral übernehmen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                BatchLanguageApplyResult applyRes = ApplyLanguageToAllInstalledPlugins(normLang, catalogItems, working);
                if (applyRes.Rejected)
                {
                    MessageBox.Show(win, applyRes.RejectReason, "Sprache zentral übernehmen", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var summary = new StringBuilder();
                summary.AppendLine("Sprache '" + normLang.ToUpperInvariant() + "' wurde übernommen:");
                summary.AppendLine();
                summary.AppendLine("✅ Aktualisiert (" + applyRes.UpdatedPlugins.Count + "): " + (applyRes.UpdatedPlugins.Count > 0 ? string.Join(", ", applyRes.UpdatedPlugins.ToArray()) : "—"));
                if (applyRes.SkippedPlugins.Count > 0)
                    summary.AppendLine("⏭️ Übersprungen (" + applyRes.SkippedPlugins.Count + "): " + string.Join(", ", applyRes.SkippedPlugins.ToArray()));
                if (applyRes.FailedPlugins.Count > 0)
                    summary.AppendLine("❌ Fehler (" + applyRes.FailedPlugins.Count + "): " + string.Join(", ", applyRes.FailedPlugins.ToArray()));

                txtStatus.Text = "Sprache '" + normLang.ToUpperInvariant() + "' in " + applyRes.UpdatedPlugins.Count + " Plugin(s) übernommen" +
                    (applyRes.FailedPlugins.Count > 0 ? (" (" + applyRes.FailedPlugins.Count + " Fehler)") : ".");
                MessageBox.Show(win, summary.ToString(), "Sprache zentral übernommen", MessageBoxButton.OK,
                    applyRes.FailedPlugins.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            };

            // Tab 4: Self-Updater events
            Action<string> styleUpdateBanner = delegate(string state)
            {
                if (state == "ok")
                {
                    bdUpdBanner.Background = brush(20, 43, 32);
                    bdUpdBanner.BorderBrush = brush(34, 197, 94);
                    txtUpdBannerVer.Foreground = brush(74, 222, 128);
                    txtUpdBannerRemote.Foreground = brush(134, 239, 172);
                    txtUpdResult.Foreground = brush(208, 245, 224);
                }
                else if (state == "outdated")
                {
                    bdUpdBanner.Background = brush(46, 22, 27);
                    bdUpdBanner.BorderBrush = brush(239, 68, 68);
                    txtUpdBannerVer.Foreground = brush(248, 113, 113);
                    txtUpdBannerRemote.Foreground = brush(252, 165, 165);
                    txtUpdResult.Foreground = brush(254, 202, 202);
                }
                else
                {
                    bdUpdBanner.Background = brush(46, 36, 20);
                    bdUpdBanner.BorderBrush = brush(245, 158, 11);
                    txtUpdBannerVer.Foreground = brush(252, 211, 77);
                    txtUpdBannerRemote.Foreground = brush(252, 211, 77);
                    txtUpdResult.Foreground = brush(253, 230, 138);
                }
            };

            Action<string> applyChanBadge = delegate(string chan)
            {
                bool isDev = string.Equals(chan, "dev", StringComparison.OrdinalIgnoreCase);
                bdChanBadge.Background = isDev ? brush(58, 43, 18) : brush(20, 50, 34);
                bdChanBadge.BorderBrush = isDev ? brush(180, 116, 9) : brush(34, 197, 94);
                txtChanBadge.Foreground = isDev ? brush(251, 191, 36) : brush(74, 222, 128);
                txtChanBadge.Text = isDev ? "DEV" : "STABLE";
                txtHeaderVer.Text = "v" + ScriptVersion;
                win.Title = "Plugin Center Settings — v" + ScriptVersion + " (" + (isDev ? "DEV" : "STABLE") + ")";
            };

            Action<string, bool> runSelfUpdateCheckAsync = delegate(string chan, bool force)
            {
                int seq = Interlocked.Increment(ref updateCheckSeq);
                styleUpdateBanner("unknown");
                txtUpdBannerVer.Text = "v" + ScriptVersion + " (" + chan.ToUpperInvariant() + ")";
                txtUpdBannerRemote.Text = "Remote-Version: wird geprüft...";
                txtUpdResult.Text = "Verbinde mit GitHub...";
                PluginCenterSettings snap = working.Clone();

                ThreadPool.QueueUserWorkItem(delegate
                {
                    PluginRuntimeItem self = BuildSelfRuntimeItem(snap, chan);
                    CheckPluginRemoteStatus(self, chan, forceRefresh: force, cacheMinutes: 5);
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (isWindowClosed || seq != updateCheckSeq) return;
                        if (!string.IsNullOrEmpty(self.RemoteError))
                        {
                            styleUpdateBanner("unknown");
                            txtUpdBannerVer.Text = FormatInstalledVersionDisplay(self) + " (" + chan.ToUpperInvariant() + ")";
                            txtUpdBannerRemote.Text = "Remote-Version: nicht erreichbar";
                            txtUpdResult.Text = "Hinweis: " + self.RemoteError;
                        }
                        else if (self.UpdateAvailable)
                        {
                            styleUpdateBanner("outdated");
                            txtUpdBannerVer.Text = FormatInstalledVersionDisplay(self) + " (" + chan.ToUpperInvariant() + ")";
                            txtUpdBannerRemote.Text = "Remote-Version: " + FormatRemoteVersionDisplay(self);
                            txtUpdResult.Text = "Update verfügbar! Klicke auf 'Update herunterladen'.";
                        }
                        else
                        {
                            styleUpdateBanner("ok");
                            txtUpdBannerVer.Text = FormatInstalledVersionDisplay(self) + " (" + chan.ToUpperInvariant() + ")";
                            txtUpdBannerRemote.Text = "Remote-Version: " + FormatRemoteVersionDisplay(self);
                            txtUpdResult.Text = "Plugin Center ist auf dem neuesten Stand.";
                        }
                    }));
                });
            };

            Action refreshTokenStatus = delegate
            {
                string envTok = "";
                try { envTok = (Environment.GetEnvironmentVariable(GitHubTokenEnvVar) ?? "").Trim(); } catch { }
                string tokPath = Path.Combine(GetPluginDataDir(GitHubRepoName), GitHubTokenFileName);
                if (File.Exists(tokPath))
                {
                    string raw = "";
                    try { raw = File.ReadAllText(tokPath, Encoding.UTF8).Trim(); } catch { }
                    if (raw.StartsWith(SecretDpapiPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        txtTokenStatus.Text = "🔒 Gespeichert in data\\github_token.txt (Windows DPAPI verschlüsselt)";
                        txtTokenStatus.Foreground = brush(74, 222, 128);
                        return;
                    }
                    if (!string.IsNullOrEmpty(raw))
                    {
                        txtTokenStatus.Text = "⚠️ Klartext in data\\github_token.txt gefunden (wird beim Prüfen migriert)";
                        txtTokenStatus.Foreground = brush(252, 211, 77);
                        return;
                    }
                }
                if (!string.IsNullOrEmpty(envTok))
                {
                    txtTokenStatus.Text = "🌐 Aktiv über Umgebungsvariable " + GitHubTokenEnvVar;
                    txtTokenStatus.Foreground = brush(134, 239, 172);
                    return;
                }
                txtTokenStatus.Text = "Kein Token hinterlegt (nur für private Repos oder höhere API-Limits nötig)";
                txtTokenStatus.Foreground = brush(154, 154, 176);
            };

            rbChanStable.Checked += delegate
            {
                if (isBindingUi) return;
                working.UpdateChannel = "stable";
                bdChanStable.BorderBrush = brush(145, 70, 255);
                bdChanDev.BorderBrush = brush(50, 50, 66);
                applyChanBadge("stable");
                runSelfUpdateCheckAsync("stable", false);
            };
            rbChanDev.Checked += delegate
            {
                if (isBindingUi) return;
                working.UpdateChannel = "dev";
                bdChanDev.BorderBrush = brush(145, 70, 255);
                bdChanStable.BorderBrush = brush(50, 50, 66);
                applyChanBadge("dev");
                runSelfUpdateCheckAsync("dev", false);
            };
            btnCheckUpd.Click += delegate { runSelfUpdateCheckAsync(working.UpdateChannel, true); };
            btnDlUpd.Click += delegate { runPluginDownload(BuildSelfRuntimeItem(working, working.UpdateChannel).Entry, working.UpdateChannel, false, true); };
            btnRollback.Click += delegate { runPluginDownload(BuildSelfRuntimeItem(working, "stable").Entry, "stable", false, true); };
            btnOpenUpdDir.Click += delegate { openFolderSafe(GetPluginUpdatesDir(GitHubRepoName)); };
            btnSaveToken.Click += delegate
            {
                string raw = (pwdGitHubToken.Password ?? "").Trim();
                if (string.IsNullOrEmpty(raw)) return;
                try
                {
                    SaveSecretFile(Path.Combine(GetPluginDataDir(GitHubRepoName), GitHubTokenFileName), raw);
                }
                catch (Exception ex)
                {
                    txtStatus.Text = "❌ " + SanitizeLogText(ex.Message);
                    MessageBox.Show(win, SanitizeLogText(ex.Message), "Token-Speicherung", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                pwdGitHubToken.Clear();
                refreshTokenStatus();
                txtStatus.Text = "🔐 GitHub Token DPAPI-verschlüsselt gespeichert.";
            };
            btnClearToken.Click += delegate
            {
                string tp = Path.Combine(GetPluginDataDir(GitHubRepoName), GitHubTokenFileName);
                try { if (File.Exists(tp)) File.Delete(tp); } catch { }
                refreshTokenStatus();
                txtStatus.Text = "GitHub Token entfernt.";
            };

            // Tab 5: System & Status
            Action refreshLiveStatus = delegate
            {
                int instCount = 0;
                int updCount = 0;
                for (int i = 0; i < catalogItems.Count; i++)
                {
                    if (catalogItems[i].IsInstalled) instCount++;
                    if (catalogItems[i].IsInstalled && catalogItems[i].UpdateAvailable) updCount++;
                }
                var sb = new StringBuilder();
                sb.AppendLine("Plugin Center Version:  v" + ScriptVersion + " (" + working.UpdateChannel.ToUpperInvariant() + ")");
                sb.AppendLine("Öffentliche Plugins:    " + catalogItems.Count);
                sb.AppendLine("Lokal installiert:      " + instCount);
                sb.AppendLine("Updates verfügbar:      " + updCount);
                sb.AppendLine("Standard-Install-Kanal: " + working.DefaultInstallChannel.ToUpperInvariant());
                sb.AppendLine("Aktive Sprache:         " + working.Language);
                sb.AppendLine("Settings-Datei:         " + FormatChatSafePath(GetSettingsFilePath()));
                txtLiveBox.Text = sb.ToString().TrimEnd();
            };

            btnOpenPluginDir.Click += delegate { openFolderSafe(GetPluginBaseDir(GitHubRepoName)); };
            btnOpenDataDir.Click += delegate { openFolderSafe(GetPluginDataDir(GitHubRepoName)); };
            btnOpenBackupsDir.Click += delegate { openFolderSafe(GetPluginBackupsDir(GitHubRepoName)); };
            btnOpenGitHub.Click += delegate { openUrlSafe(GitHubRepoUrl); };
            btnMigrate.Click += delegate
            {
                lock (CacheLock) { CachedPublicRepos = null; RemoteStatusCache.Clear(); }
                string cp = Path.Combine(GetPluginDataDir(GitHubRepoName), CatalogCacheFileName);
                try { if (File.Exists(cp)) File.Delete(cp); } catch { }
                txtStatus.Text = "🧹 Katalog-Cache geleert — lade neu...";
                refreshCatalogAsync(true);
            };

            // Tab 6: Changelog
            loadChangelogAsync = delegate
            {
                pnlChangelogList.Children.Clear();
                txtChangelogMeta.Text = "Lade GitHub-Verlauf...";
                string mode = currentChangelogMode;
                string url = mode == "dev" ? GitHubDevCommitsListUrl : GitHubReleasesListUrl;

                ThreadPool.QueueUserWorkItem(delegate
                {
                    var entries = new List<Tuple<string, string, string>>();
                    string err = "";
                    try
                    {
                        string json = HttpGetStringStrict(url, MaxReleaseJsonBytes, HttpTimeoutMs, includeAuthToken: true);
                        JArray arr = JArray.Parse(json);
                        foreach (JToken tok in arr)
                        {
                            if (mode == "dev")
                            {
                                string sha = tok["sha"] != null ? tok["sha"].Value<string>() : "";
                                string shortSha = sha.Length >= 7 ? sha.Substring(0, 7) : sha;
                                string msgText = tok["commit"] != null && tok["commit"]["message"] != null ? tok["commit"]["message"].Value<string>() : "";
                                string firstLine = msgText.Split(new char[] { '\r', '\n' })[0];
                                string date = tok["commit"] != null && tok["commit"]["author"] != null && tok["commit"]["author"]["date"] != null ? tok["commit"]["author"]["date"].Value<string>() : "";
                                entries.Add(Tuple.Create(shortSha, date, firstLine));
                            }
                            else
                            {
                                string tag = tok["tag_name"] != null ? tok["tag_name"].Value<string>() : "";
                                string date = tok["published_at"] != null ? tok["published_at"].Value<string>() : "";
                                string name = tok["name"] != null ? tok["name"].Value<string>() : tag;
                                entries.Add(Tuple.Create(tag, date, name));
                            }
                        }
                    }
                    catch (Exception ex) { err = SanitizeLogText(ex.Message); }

                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (isWindowClosed) return;
                        pnlChangelogList.Children.Clear();
                        if (!string.IsNullOrEmpty(err))
                        {
                            txtChangelogMeta.Text = "Hinweis: " + err;
                            return;
                        }
                        txtChangelogMeta.Text = entries.Count + " Einträge (" + mode.ToUpperInvariant() + ")";
                        for (int i = 0; i < entries.Count; i++)
                        {
                            var row = new Border
                            {
                                Background = brush(23, 23, 30),
                                BorderBrush = brush(50, 50, 66),
                                BorderThickness = new Thickness(1),
                                CornerRadius = new CornerRadius(5),
                                Padding = new Thickness(10, 7, 10, 7),
                                Margin = new Thickness(0, 0, 0, 6),
                                Child = new TextBlock
                                {
                                    Text = "[" + entries[i].Item1 + "]  " + entries[i].Item3 + "  (" + entries[i].Item2 + ")",
                                    Foreground = brush(224, 224, 240),
                                    TextWrapping = TextWrapping.Wrap
                                }
                            };
                            pnlChangelogList.Children.Add(row);
                        }
                    }));
                });
            };
            btnLogDev.Click += delegate { currentChangelogMode = "dev"; btnLogDev.Style = (Style)win.FindResource("PrimaryButton"); btnLogStable.Style = (Style)win.FindResource("DarkButton"); loadChangelogAsync(); };
            btnLogStable.Click += delegate { currentChangelogMode = "stable"; btnLogStable.Style = (Style)win.FindResource("PrimaryButton"); btnLogDev.Style = (Style)win.FindResource("DarkButton"); loadChangelogAsync(); };
            btnLogRefresh.Click += delegate { loadChangelogAsync(); };
            btnLogOpenGitHub.Click += delegate { openUrlSafe(currentChangelogMode == "dev" ? GitHubDevCommitsWebUrl : GitHubReleasesWebUrl); };

            // Bind UI from settings
            Action<PluginCenterSettings> bindToUi = delegate(PluginCenterSettings s)
            {
                isBindingUi = true;
                try
                {
                    cmbDefaultInstallChan.SelectedIndex = string.Equals(s.DefaultInstallChannel, "dev", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    chkAutoCloseImport.IsChecked = s.AutoCloseOnImportCopy;
                    cmbLang.SelectedItem = s.Language ?? "de";
                    if (cmbLang.SelectedIndex < 0) cmbLang.SelectedIndex = 0;
                    if (listMsgs.SelectedIndex < 0 && listMsgs.Items.Count > 0) listMsgs.SelectedIndex = 0;
                    loadSelectedMsg();

                    bool isDev = string.Equals(s.UpdateChannel, "dev", StringComparison.OrdinalIgnoreCase);
                    rbChanDev.IsChecked = isDev;
                    rbChanStable.IsChecked = !isDev;
                    bdChanDev.BorderBrush = isDev ? brush(145, 70, 255) : brush(50, 50, 66);
                    bdChanStable.BorderBrush = !isDev ? brush(145, 70, 255) : brush(50, 50, 66);
                    chkAutoUpd.IsChecked = s.CheckForUpdates;
                    chkNotifyChat.IsChecked = s.UpdateNotifyChat;
                    chkDebug.IsChecked = s.DebugMode;
                    applyChanBadge(s.UpdateChannel);
                    refreshTokenStatus();
                    refreshVarsList();
                    refreshLiveStatus();
                }
                finally { isBindingUi = false; }
            };

            btnReloadSettings.Click += delegate
            {
                working = GetLoadedSettings(forceDiskReload: true).Clone();
                lastKnownSettingsWriteUtc = File.Exists(GetSettingsFilePath()) ? File.GetLastWriteTimeUtc(GetSettingsFilePath()) : DateTime.MinValue;
                bindToUi(working);
                txtStatus.Text = "🔄 settings.json neu geladen.";
            };

            btnCancel.Click += delegate { win.Close(); };
            btnDefaults.Click += delegate
            {
                if (MessageBox.Show(win, "Alle Einstellungen auf Standardwerte zurücksetzen?", "Standardwerte", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                working = PluginCenterSettings.CreateDefaults();
                SaveSettingsWithBackup(working, createBackup: true);
                lastKnownSettingsWriteUtc = File.Exists(GetSettingsFilePath()) ? File.GetLastWriteTimeUtc(GetSettingsFilePath()) : DateTime.MinValue;
                bindToUi(working);
                txtStatus.Text = "↺ Standardwerte wiederhergestellt & gespeichert.";
            };
            btnSave.Click += delegate
            {
                working.DefaultInstallChannel = cmbDefaultInstallChan.SelectedIndex == 1 ? "dev" : "stable";
                working.AutoCloseOnImportCopy = chkAutoCloseImport.IsChecked == true;
                working.Language = cmbLang.SelectedItem != null ? cmbLang.SelectedItem.ToString() : "de";
                working.UpdateChannel = rbChanDev.IsChecked == true ? "dev" : "stable";
                working.CheckForUpdates = chkAutoUpd.IsChecked == true;
                working.UpdateNotifyChat = chkNotifyChat.IsChecked == true;
                working.DebugMode = chkDebug.IsChecked == true;
                working.Normalize();
                SaveSettingsWithBackup(working, createBackup: true);
                lastKnownSettingsWriteUtc = File.Exists(GetSettingsFilePath()) ? File.GetLastWriteTimeUtc(GetSettingsFilePath()) : DateTime.MinValue;
                txtStatus.Text = "💾 Gespeichert • " + FormatChatSafePath(GetSettingsFilePath());
            };

            // 1s Live-Timer & bidirectional settings.json watch
            liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            liveTimer.Tick += delegate
            {
                if (isWindowClosed) return;
                try
                {
                    string sp = GetSettingsFilePath();
                    if (File.Exists(sp))
                    {
                        DateTime curWrite = File.GetLastWriteTimeUtc(sp);
                        if (curWrite > lastKnownSettingsWriteUtc)
                        {
                            lastKnownSettingsWriteUtc = curWrite;
                            working = GetLoadedSettings(forceDiskReload: true).Clone();
                            bindToUi(working);
                        }
                    }
                    refreshLiveStatus();
                }
                catch { }
            };

            win.Closed += delegate
            {
                isWindowClosed = true;
                try { if (liveTimer != null) liveTimer.Stop(); } catch { }
                lock (UiLock) { if (ActiveSettingsWindow == win) ActiveSettingsWindow = null; }
            };

            selectMainTab(0);
            selectTab1Sub(0);
            bindToUi(working);
            liveTimer.Start();
            runSelfUpdateCheckAsync(working.UpdateChannel, false);
            refreshCatalogAsync(false);

            win.ShowDialog();
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} GUI thread error: {SanitizeLogText(ex.Message)}");
            lock (UiLock) { if (ActiveSettingsWindow == win) ActiveSettingsWindow = null; }
        }
    }
}
