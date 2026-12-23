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
    private const string ScriptVersion = "1.4.1";
    private const string DefaultUpdateChannel = "stable";
    private const string GitHubRepoOwner = "neoshadow02";
    private const string GitHubRepoName = "sbot_plugin_center";
    private const string GitHubRepoUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName;
    private const string GitHubPublicReposUrl = "https://api.github.com/users/" + GitHubRepoOwner + "/repos?type=public&per_page=100";
    private const string GitHubUserReposTemplate = "https://api.github.com/users/{0}/repos?type=all&per_page=100";
    private const string GitHubAuthUserReposUrl = "https://api.github.com/user/repos?per_page=100";
    private const string GitHubCatalogRawTemplate = "https://raw.githubusercontent.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/{0}/plugins.json";
    private const string GitHubRepoInfoTemplate = "https://api.github.com/repos/{0}/{1}";
    private const string GitHubLatestReleaseTemplate = "https://api.github.com/repos/{0}/{1}/releases/latest";
    private const string GitHubDevCommitTemplate = "https://api.github.com/repos/{0}/{1}/commits/{2}";
    private const string GitHubRawFileTemplate = "https://raw.githubusercontent.com/{0}/{1}/{2}/{3}";
    private const string GitHubZipballTemplate = "https://api.github.com/repos/{0}/{1}/zipball/{2}";
    private const string GitHubDevCommitsListUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/commits?sha=dev&per_page=15";
    private const string GitHubReleasesListUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases?per_page=10";
    private const string GitHubDevCommitsWebUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/commits/dev";
    private const string GitHubReleasesWebUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases";
    private const string GitHubReleaseUrlPrefix = "https://github.com/";

    private const bool RequireSha256Verification = true;
    private const string Sha256SumsFileName = "SHA256SUMS";
    private const int MaxSha256SumsBytes = 64 * 1024;
    private const int MaxReleaseJsonBytes = 512 * 1024;
    private const int MaxCatalogJsonBytes = 512 * 1024;
    private const int MaxImportDownloadBytes = 2 * 1024 * 1024;
    private const int MaxImportDecompressedBytes = 4 * 1024 * 1024;
    private const int MaxThemeZipDownloadBytes = 32 * 1024 * 1024;
    private const int MaxThemeZipExtractedBytes = 64 * 1024 * 1024;
    private const string ThemesFolderName = "themes";
    private const string ThemeManifestFileName = "theme.json";

    private const string LogTag = "[PluginCenter]";
    private const string PluginsRootFolderName = "plugins";
    private const string PluginUpdatesFolderName = "updates";
    private const string PluginDataFolderName = "data";
    private const string PluginBackupsFolderName = "backups";
    private const string PluginSettingsFileName = "settings.json";
    private const string CatalogCacheFileName = "catalog_cache.json";
    private const string PluginManifestFileName = "plugin.catalog.json";
    private const string CustomSourcesFileName = "custom_sources.json";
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
    private const string GlobalPrefix = "sbot_plugin_center_";
    private const string VarLanguage = GlobalPrefix + "language";
    private const string VarScriptVersion = GlobalPrefix + "script_version";
    private const string VarUpdateChannel = GlobalPrefix + "update_channel";
    private const string VarInstalledDevSha = GlobalPrefix + "installed_dev_sha";
    private const string VarLatestDevSha = GlobalPrefix + "latest_dev_sha";
    private const string VarLatestVersion = GlobalPrefix + "latest_version";
    private const string VarUpdateAvailable = GlobalPrefix + "update_available";
    private const string VarLastUpdateCheckIso = GlobalPrefix + "last_update_check_iso";
    private const string VarLastManualUpdateIso = GlobalPrefix + "last_manual_update_iso";
    private const string VarDefaultInstallChannel = GlobalPrefix + "default_install_channel";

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
    private static readonly Regex StrictOwnerRegex = new Regex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictRepoNameRegex = new Regex(@"^(?!\.)[A-Za-z0-9._-]{2,80}(?<!\.)\z", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictBranchRegex = new Regex(@"^[A-Za-z0-9._/-]{1,80}$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictGitHubUrlRegex = new Regex(@"^https://github\.com/([A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?)/([A-Za-z0-9._-]{2,80})(?:\.git)?/?$", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexTimeout);
    private static readonly Regex StrictGitHubOwnerUrlRegex = new Regex(@"^https://github\.com/([A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?)/?$", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexTimeout);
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
        public string Language { get; set; } = "";
        public string UninstallCleanupMode { get; set; } = "ask"; // "ask" | "auto_restart" | "wait_exit" | "manual"
        public bool DeleteUserVarsOnUninstall { get; set; } = false;
        public List<string> TrustedCustomRepos { get; set; } = new List<string>();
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
            Language = "";
            UninstallCleanupMode = "ask";
            DeleteUserVarsOnUninstall = false;
            TrustedCustomRepos = new List<string>();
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
            UpdateChannel = string.Equals((UpdateChannel ?? "").Trim(), "dev", StringComparison.OrdinalIgnoreCase) ? "dev" : "stable";
            Language = string.IsNullOrWhiteSpace(Language) ? "" : Language.Trim().ToLowerInvariant();
            string um = (UninstallCleanupMode ?? "ask").Trim().ToLowerInvariant();
            if (um != "ask" && um != "auto_restart" && um != "wait_exit" && um != "manual") um = "ask";
            UninstallCleanupMode = um;
            if (TrustedCustomRepos == null)
                TrustedCustomRepos = new List<string>();
            else
            {
                var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var cleaned = new List<string>();
                for (int i = 0; i < TrustedCustomRepos.Count; i++)
                {
                    string v = (TrustedCustomRepos[i] ?? "").Trim().ToLowerInvariant();
                    if (!string.IsNullOrEmpty(v) && dedup.Add(v)) cleaned.Add(v);
                }
                TrustedCustomRepos = cleaned;
            }
            if (CustomMessages == null)
                CustomMessages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            else
                CustomMessages = new Dictionary<string, string>(CustomMessages, StringComparer.OrdinalIgnoreCase);
        }
    }

    private class PluginCatalogFile
    {
        public int SchemaVersion { get; set; } = 2;
        public string Owner { get; set; } = GitHubRepoOwner;
        public List<PluginCatalogEntry> Plugins { get; set; } = new List<PluginCatalogEntry>();
    }

    private class PluginRequirements
    {
        public List<string> Plugins { get; set; } = new List<string>();
        public bool Obs { get; set; } = false;
        public bool TtsEngine { get; set; } = false;
        public string Os { get; set; } = "windows";
    }

    private class PluginChannels
    {
        public string Stable { get; set; } = "main";
        public string Dev { get; set; } = "dev";
    }

    private class PluginPackages
    {
        public string Import { get; set; } = "import.sb";
        public string Update { get; set; } = "update.sb";
        public string Sums { get; set; } = Sha256SumsFileName;
    }

    private class PluginVars
    {
        public string ScriptVersion { get; set; } = "";
        public string UpdateChannel { get; set; } = "";
        public string InstalledDevSha { get; set; } = "";
        public string Language { get; set; } = "";
        public List<string> UserVars { get; set; } = new List<string>();
    }

    private class PluginCatalogEntry
    {
        public int SchemaVersion { get; set; } = 1;
        public string Type { get; set; } = "plugin";
        public string Owner { get; set; } = GitHubRepoOwner;
        public string Repo { get; set; } = "";
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "🧩";
        public string Category { get; set; } = "Utilities";
        public string Description { get; set; } = "";
        public string Author { get; set; } = "";
        public string License { get; set; } = "MIT";
        public string Version { get; set; } = "";
        public string Visibility { get; set; } = "public";
        public string ManifestUrl { get; set; } = "";
        public string OpenGuiAction { get; set; } = "";
        public string ScriptVersionVar { get; set; } = "";
        public string UpdateChannelVar { get; set; } = "";
        public string InstalledDevShaVar { get; set; } = "";
        public string LanguageVar { get; set; } = "";
        public PluginVars Vars { get; set; } = null;
        public PluginRequirements Requires { get; set; } = null;
        public PluginChannels Channels { get; set; } = null;
        public PluginPackages Packages { get; set; } = null;
        public bool HasOverlay { get; set; } = false;
        public string MinStreamerBotVersion { get; set; } = "1.0.7";
        public string StreamerBotVersionRange { get; set; } = ">=1.0.7 <2.0.0";
        public List<string> Tags { get; set; } = new List<string>();

        public bool IsTheme()
        {
            return string.Equals((Type ?? "").Trim(), "theme", StringComparison.OrdinalIgnoreCase);
        }

        public string GetThemeHostRepo()
        {
            if (Requires != null && Requires.Plugins != null)
            {
                for (int i = 0; i < Requires.Plugins.Count; i++)
                {
                    string dep = (Requires.Plugins[i] ?? "").Trim();
                    if (!string.IsNullOrEmpty(dep) && StrictRepoNameRegex.IsMatch(dep))
                        return dep;
                }
            }
            return "sbot_overlay";
        }

        public string GetEffectiveStreamerBotRange()
        {
            if (!string.IsNullOrWhiteSpace(StreamerBotVersionRange))
                return StreamerBotVersionRange.Trim();
            string minV = CleanVersionString(MinStreamerBotVersion);
            return string.IsNullOrEmpty(minV) ? ">=1.0.7 <2.0.0" : (">=" + minV);
        }

        public string GetEffectiveOwner()
        {
            string o = (Owner ?? "").Trim();
            if (!string.IsNullOrEmpty(o) && StrictOwnerRegex.IsMatch(o)) return o;
            return GitHubRepoOwner;
        }

        public string GetDevBranch()
        {
            string b = Channels != null ? (Channels.Dev ?? "").Trim() : "dev";
            return (!string.IsNullOrEmpty(b) && StrictBranchRegex.IsMatch(b)) ? b : "dev";
        }

        public string GetStableBranch()
        {
            string b = Channels != null ? (Channels.Stable ?? "").Trim() : "main";
            return (!string.IsNullOrEmpty(b) && StrictBranchRegex.IsMatch(b)) ? b : "main";
        }

        public string GetPackageFileName(bool fullImport)
        {
            string raw = fullImport
                ? (Packages != null ? Packages.Import : "import.sb")
                : (Packages != null ? Packages.Update : "update.sb");
            string clean = (raw ?? "").Trim();
            if (clean == "import.sb" || clean == "update.sb") return clean;
            return fullImport ? "import.sb" : "update.sb";
        }

        public void Normalize(string fallbackOwner)
        {
            string fo = (!string.IsNullOrWhiteSpace(fallbackOwner) && StrictOwnerRegex.IsMatch(fallbackOwner.Trim())) ? fallbackOwner.Trim() : GitHubRepoOwner;
            if (string.IsNullOrWhiteSpace(Owner) || !StrictOwnerRegex.IsMatch(Owner.Trim()))
                Owner = fo;
            else
                Owner = Owner.Trim();

            Repo = (Repo ?? "").Trim();
            Type = string.Equals((Type ?? "").Trim(), "theme", StringComparison.OrdinalIgnoreCase) ? "theme" : "plugin";
            if (string.IsNullOrWhiteSpace(Name)) Name = Repo;
            if (string.IsNullOrWhiteSpace(Icon)) Icon = "🧩";
            if (string.IsNullOrWhiteSpace(Category)) Category = "Utilities";
            if (string.IsNullOrWhiteSpace(Author)) Author = Owner;
            if (string.IsNullOrWhiteSpace(License)) License = "MIT";
            if (string.IsNullOrWhiteSpace(MinStreamerBotVersion)) MinStreamerBotVersion = "1.3.1";
            Visibility = string.Equals((Visibility ?? "").Trim(), "private", StringComparison.OrdinalIgnoreCase) ? "private" : "public";

            if (Vars != null)
            {
                if (string.IsNullOrWhiteSpace(ScriptVersionVar) && !string.IsNullOrWhiteSpace(Vars.ScriptVersion))
                    ScriptVersionVar = Vars.ScriptVersion.Trim();
                if (string.IsNullOrWhiteSpace(UpdateChannelVar) && !string.IsNullOrWhiteSpace(Vars.UpdateChannel))
                    UpdateChannelVar = Vars.UpdateChannel.Trim();
                if (string.IsNullOrWhiteSpace(InstalledDevShaVar) && !string.IsNullOrWhiteSpace(Vars.InstalledDevSha))
                    InstalledDevShaVar = Vars.InstalledDevSha.Trim();
                if (string.IsNullOrWhiteSpace(LanguageVar) && !string.IsNullOrWhiteSpace(Vars.Language))
                    LanguageVar = Vars.Language.Trim();
            }

            // Enforce unified sbot_<repo>_* variable names (exact lowercase prefix via Ordinal, preserving plugin-specific suffixes)
            if (!string.IsNullOrWhiteSpace(Repo) && Repo.StartsWith("sbot_", StringComparison.OrdinalIgnoreCase))
            {
                ScriptVersionVar = CanonicalizePluginGlobalVar(Repo, ScriptVersionVar, "script_version");
                InstalledDevShaVar = CanonicalizePluginGlobalVar(Repo, InstalledDevShaVar, "installed_dev_sha");
                UpdateChannelVar = CanonicalizePluginGlobalVar(Repo, UpdateChannelVar, "update_channel");
                LanguageVar = CanonicalizePluginGlobalVar(Repo, LanguageVar, "language");
            }

            if (Tags == null) Tags = new List<string>();
            if (Requires == null) Requires = new PluginRequirements();
            if (Requires.Plugins == null) Requires.Plugins = new List<string>();
            if (Channels == null) Channels = new PluginChannels();
            if (Packages == null) Packages = new PluginPackages();
        }
    }

    private class CustomSourceEntry
    {
        public string SourceType { get; set; } = "repo"; // "repo" | "owner"
        public string Owner { get; set; } = GitHubRepoOwner;
        public string Repo { get; set; } = "";
        public string Visibility { get; set; } = "public";
        public string AddedUtc { get; set; } = "";
        public PluginCatalogEntry CachedManifest { get; set; } = null;
        public List<PluginCatalogEntry> DiscoveredRepos { get; set; } = new List<PluginCatalogEntry>();

        public bool IsOwnerSource()
        {
            return string.Equals((SourceType ?? "").Trim(), "owner", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(Repo);
        }
    }

    private class CustomSourcesFile
    {
        public int SchemaVersion { get; set; } = 1;
        public List<CustomSourceEntry> Sources { get; set; } = new List<CustomSourceEntry>();
    }

    private class PluginRuntimeItem
    {
        public PluginCatalogEntry Entry { get; set; }
        public bool IsInstalled { get; set; }
        public bool HasSettingsFile { get; set; }
        public bool IsPrivate { get; set; }
        public bool IsCustomSource { get; set; }
        public bool IsLocalOnly { get; set; }
        public bool ManifestLoaded { get; set; }
        public string TokenSource { get; set; } = "";
        public bool RequirementsMet { get; set; } = true;
        public List<string> MissingRequirements { get; set; } = new List<string>();
        public bool CompatibleWithStreamerBot { get; set; } = true;
        public bool HasLocalImportCache { get; set; }
        public string LocalImportSbPath { get; set; } = "";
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

    private class PluginUninstallPlan
    {
        public string Repo { get; set; } = "";
        public string PluginName { get; set; } = "";
        public string PluginDir { get; set; } = "";
        public bool HasLocalImportSb { get; set; }
        public string LocalImportSbPath { get; set; } = "";
        public List<string> ActionIds { get; set; } = new List<string>();
        public List<string> ActionNames { get; set; } = new List<string>();
        public List<string> ActionGroups { get; set; } = new List<string>();
        public List<string> CommandIds { get; set; } = new List<string>();
        public List<string> CommandNames { get; set; } = new List<string>();
        public List<string> TimerIds { get; set; } = new List<string>();
        public List<string> TimerNames { get; set; } = new List<string>();
        public List<string> QueueIds { get; set; } = new List<string>();
        public int SkippedForeignEntries { get; set; }
        public List<string> GlobalVarKeys { get; set; } = new List<string>();
        public List<string> UserVarKeys { get; set; } = new List<string>();
    }

    private class LegacyVarMigrationItem
    {
        public string Repo { get; set; } = "";
        public string OldKey { get; set; } = "";
        public string NewKey { get; set; } = "";
        public object Value { get; set; }
        public bool TargetAlreadyExists { get; set; }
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
            new PluginCatalogEntry { Repo = "sbot_plugin_center", Name = "Plugin Center", Icon = "🧩", Category = "System & Management", Description = "Zentraler Plugin-Manager & Installer für alle öffentlichen sbot_*-Plugins inkl. Update-Prüfung und Stable/Dev-Switch.", OpenGuiAction = "[Plugin Center] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_plugin_center_script_version", UpdateChannelVar = "sbot_plugin_center_update_channel", InstalledDevShaVar = "sbot_plugin_center_installed_dev_sha", LanguageVar = "sbot_plugin_center_language", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "system", "installer", "updater" } },
            new PluginCatalogEntry { Repo = "sbot_rewardmenu", Name = "Reward Menu Controller", Icon = "🎛️", Category = "Twitch Rewards", Description = "Verschachtelbare Kanalpunkte-Submenüs, Live-Simulator und ID-erhaltendes Umbenennen (01_ / Zero-Width).", OpenGuiAction = "[Reward Menu] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_rewardmenu_script_version", UpdateChannelVar = "sbot_rewardmenu_update_channel", InstalledDevShaVar = "sbot_rewardmenu_installed_dev_sha", LanguageVar = "sbot_rewardmenu_language", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "twitch", "rewards", "menu" } },
            new PluginCatalogEntry { Repo = "sbot_overlay_zelda", Name = "Zelda Overlay Suite", Icon = "🛡️", Category = "Overlays & Visuals", Description = "Interaktives Zelda-Overlay (Ocarina, Wind Waker, HUD, Startscreen, Credits, Subathon & Giveaway-Widget).", OpenGuiAction = "[Zelda Overlay] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_overlay_zelda_script_version", UpdateChannelVar = "sbot_overlay_zelda_update_channel", InstalledDevShaVar = "sbot_overlay_zelda_installed_dev_sha", LanguageVar = "sbot_overlay_zelda_overlayLanguage", HasOverlay = true, MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "overlay", "zelda", "hud" } },
            new PluginCatalogEntry { Repo = "sbot_subathon", Name = "Subathon Timer", Icon = "⏱️", Category = "Stream Events", Description = "Flexibler Subathon-Countdown-Timer mit Event-Zeitgutschrift/-abzug, Caps, Pause und Settings-GUI.", OpenGuiAction = "[Subathon] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_subathon_script_version", UpdateChannelVar = "sbot_subathon_update_channel", InstalledDevShaVar = "sbot_subathon_installed_dev_sha", LanguageVar = "sbot_subathon_subathonLanguage", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "subathon", "timer", "events" } },
            new PluginCatalogEntry { Repo = "sbot_giveaway", Name = "Giveaway Manager", Icon = "🎁", Category = "Community & Games", Description = "Komplettes Giveaway-System mit Ticket-Multiplikatoren, Sub-Bonus, Ausschlusslisten und Auslosung.", OpenGuiAction = "[Giveaway] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_giveaway_script_version", UpdateChannelVar = "sbot_giveaway_giveawayUpdateChannel", InstalledDevShaVar = "sbot_giveaway_installed_dev_sha", LanguageVar = "sbot_giveaway_giveawayLanguage", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "giveaway", "raffle" } },
            new PluginCatalogEntry { Repo = "sbot_bankheist", Name = "Bankheist Minigame", Icon = "💰", Category = "Community & Games", Description = "Interaktives Chat-Minigame (Banküberfall) mit Gruppen-Chancen, Cooldowns und Rängen.", OpenGuiAction = "[Bankheist] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_bankheist_script_version", UpdateChannelVar = "sbot_bankheist_update_channel", InstalledDevShaVar = "sbot_bankheist_installed_dev_sha", LanguageVar = "sbot_bankheist_language", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "minigame", "chat" } },
            new PluginCatalogEntry { Repo = "sbot_multirank", Name = "MultiRank & Punkte-System", Icon = "🏆", Category = "Community & Games", Description = "Mehrere unabhängige Rang- und Punktesysteme mit Leaderboards und MixItUp-Migration.", OpenGuiAction = "[Multirank] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_multirank_script_version", UpdateChannelVar = "sbot_multirank_updateChannel", InstalledDevShaVar = "sbot_multirank_installed_dev_sha", LanguageVar = "sbot_multirank_multirankLanguage", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "ranks", "points", "leaderboard" } },
            new PluginCatalogEntry { Repo = "sbot_ai_chat", Name = "AI Chat Assistant", Icon = "🤖", Category = "Chat & Automation", Description = "KI-gestützter Chat-Assistent mit Persönlichkeiten, Cooldowns, Filtern und sicherer API-Key-Verwaltung.", OpenGuiAction = "[AI Chat] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_ai_chat_script_version", UpdateChannelVar = "sbot_ai_chat_aiChatUpdateChannel", InstalledDevShaVar = "sbot_ai_chat_installed_dev_sha", LanguageVar = "sbot_ai_chat_aiChatLanguage", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "ai", "chat" } },
            new PluginCatalogEntry { Repo = "sbot_counter", Name = "Universal Counter", Icon = "🔢", Category = "Utilities", Description = "Beliebig viele benutzerdefinierte Stream-Zähler (Tode, Siege, Wins) inkl. OBS-Textdatei-Export.", OpenGuiAction = "[Counter] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_counter_script_version", UpdateChannelVar = "sbot_counter_counterUpdateChannel", InstalledDevShaVar = "sbot_counter_installed_dev_sha", LanguageVar = "sbot_counter_counterLanguage", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "counter", "obs" } },
            new PluginCatalogEntry { Repo = "sbot_stringreplace", Name = "String Replace & Filter", Icon = "✂️", Category = "Utilities", Description = "Regelbasierte Textersetzung und Wörterbuch-Filter für TTS, Overlays und Chat-Nachrichten.", OpenGuiAction = "[String Replace] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_stringreplace_script_version", UpdateChannelVar = "sbot_stringreplace_strReplaceUpdateChannel", InstalledDevShaVar = "sbot_stringreplace_installed_dev_sha", LanguageVar = "sbot_stringreplace_strReplaceLanguage", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "filter", "tts" } },
            new PluginCatalogEntry { Repo = "sbot_excel_key_manager", Name = "Excel Key Manager", Icon = "🔑", Category = "Utilities", Description = "Verwaltet Game-Keys aus Excel/CSV-Tabellen und versendet gewonnene Keys automatisch per Whisper.", OpenGuiAction = "[Excel Key Manager] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_excel_key_manager_script_version", UpdateChannelVar = "sbot_excel_key_manager_excelUpdateChannel", InstalledDevShaVar = "sbot_excel_key_manager_installed_dev_sha", LanguageVar = "sbot_excel_key_manager_excelLanguage", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "keys", "excel", "whisper" } },
            new PluginCatalogEntry { Repo = "sbot_music", Name = "Music Controller", Icon = "🎵", Category = "Music & Audio", Description = "Musik-Erkennung, Song-Request-Warteschlange & Player-Steuerung für Spotify, Tidal, YouTube Music, Amazon Music & Windows SMTC.", OpenGuiAction = "[Music Controller] - Settings GUI - Open GUI", ScriptVersionVar = "sbot_music_script_version", UpdateChannelVar = "sbot_music_update_channel", InstalledDevShaVar = "sbot_music_installed_dev_sha", LanguageVar = "sbot_music_language", MinStreamerBotVersion = "1.3.1", Tags = new List<string> { "music", "spotify", "tidal", "youtube-music", "smtc", "queue" } }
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
                        for (int i = 0; i < parsed.Plugins.Count; i++)
                        {
                            if (parsed.Plugins[i] != null) parsed.Plugins[i].Normalize(parsed.Owner);
                        }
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
                    for (int i = 0; i < parsed.Plugins.Count; i++)
                    {
                        if (parsed.Plugins[i] != null) parsed.Plugins[i].Normalize(parsed.Owner);
                    }
                    sourceNote = "Lokaler Cache";
                    return parsed.Plugins;
                }
            }
        }
        catch { }

        // 3. Built-in fallback
        List<PluginCatalogEntry> fb = CreateBuiltInFallbackCatalog();
        for (int i = 0; i < fb.Count; i++) fb[i].Normalize(GitHubRepoOwner);
        return fb;
    }

    private static string GetCustomSourcesFilePath()
    {
        return Path.Combine(GetPluginDataDir(GitHubRepoName), CustomSourcesFileName);
    }

    private List<CustomSourceEntry> LoadCustomSources()
    {
        try
        {
            string path = GetCustomSourcesFilePath();
            if (!File.Exists(path)) return new List<CustomSourceEntry>();
            string json = File.ReadAllText(path, Encoding.UTF8);
            CustomSourcesFile parsed = JsonConvert.DeserializeObject<CustomSourcesFile>(json);
            if (parsed == null || parsed.Sources == null) return new List<CustomSourceEntry>();
            var valid = new List<CustomSourceEntry>();
            for (int i = 0; i < parsed.Sources.Count; i++)
            {
                CustomSourceEntry cs = parsed.Sources[i];
                if (cs == null || string.IsNullOrWhiteSpace(cs.Owner)) continue;
                cs.Owner = cs.Owner.Trim();
                cs.Repo = (cs.Repo ?? "").Trim();
                if (!StrictOwnerRegex.IsMatch(cs.Owner)) continue;

                bool isOwner = cs.IsOwnerSource();
                if (isOwner)
                {
                    cs.SourceType = "owner";
                    cs.Repo = "";
                    if (cs.DiscoveredRepos == null) cs.DiscoveredRepos = new List<PluginCatalogEntry>();
                    for (int di = 0; di < cs.DiscoveredRepos.Count; di++)
                    {
                        if (cs.DiscoveredRepos[di] != null) cs.DiscoveredRepos[di].Normalize(cs.Owner);
                    }
                }
                else
                {
                    if (!StrictRepoNameRegex.IsMatch(cs.Repo)) continue;
                    cs.SourceType = "repo";
                    if (cs.CachedManifest != null) cs.CachedManifest.Normalize(cs.Owner);
                }
                valid.Add(cs);
            }
            return valid;
        }
        catch { return new List<CustomSourceEntry>(); }
    }

    private void SaveCustomSources(List<CustomSourceEntry> sources)
    {
        var file = new CustomSourcesFile
        {
            SchemaVersion = 1,
            Sources = sources ?? new List<CustomSourceEntry>()
        };
        AtomicWriteUtf8(GetCustomSourcesFilePath(), JsonConvert.SerializeObject(file, Formatting.Indented));
    }

    private static string GetOwnerTokenFilePath(string owner)
    {
        string cleanOwner = (owner ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(cleanOwner) || !StrictOwnerRegex.IsMatch(cleanOwner)) return "";
        return Path.Combine(GetPluginDataDir(GitHubRepoName), "owner_token_" + cleanOwner + ".txt");
    }

    private static string NormalizeGitHubSourceUrlInput(string rawInput)
    {
        string trimmed = (rawInput ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed)) return "";
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            trimmed = "https://" + trimmed.Substring(7);
        if (trimmed.StartsWith("https://www.github.com/", StringComparison.OrdinalIgnoreCase))
            trimmed = "https://github.com/" + trimmed.Substring("https://www.github.com/".Length);
        if (!trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            string clean = trimmed.TrimStart('/');
            if (clean.StartsWith("www.github.com/", StringComparison.OrdinalIgnoreCase))
                trimmed = "https://github.com/" + clean.Substring("www.github.com/".Length);
            else if (clean.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase))
                trimmed = "https://" + clean;
            else if (clean.Contains("/"))
            {
                int slashIdx = clean.IndexOf('/');
                string firstSeg = clean.Substring(0, slashIdx);
                trimmed = firstSeg.Contains(".") ? ("https://" + clean) : ("https://github.com/" + clean);
            }
            else if (StrictOwnerRegex.IsMatch(clean))
                trimmed = "https://github.com/" + clean;
            else
                trimmed = "https://" + clean;
        }
        return trimmed;
    }

    private static bool TryParseGitHubSourceUrl(string rawInput, out string owner, out string repo, out bool isOwnerOnly, out string error)
    {
        owner = "";
        repo = "";
        isOwnerOnly = false;
        error = "";
        string trimmed = NormalizeGitHubSourceUrlInput(rawInput);
        if (string.IsNullOrEmpty(trimmed))
        {
            error = "Bitte einen GitHub-Link (Repo oder Owner) eingeben, z. B. https://github.com/owner/sbot_plugin oder https://github.com/owner";
            return false;
        }

        Match repoMatch = StrictGitHubUrlRegex.Match(trimmed);
        if (repoMatch.Success)
        {
            owner = repoMatch.Groups[1].Value.Trim();
            repo = repoMatch.Groups[2].Value.Trim();
            if (!StrictOwnerRegex.IsMatch(owner) || !StrictRepoNameRegex.IsMatch(repo))
            {
                error = "Ungültiger Owner- oder Repository-Name.";
                return false;
            }
            isOwnerOnly = false;
            return true;
        }

        Match ownerMatch = StrictGitHubOwnerUrlRegex.Match(trimmed);
        if (ownerMatch.Success)
        {
            owner = ownerMatch.Groups[1].Value.Trim();
            if (!StrictOwnerRegex.IsMatch(owner))
            {
                error = "Ungültiger GitHub-Owner-Name.";
                return false;
            }
            repo = "";
            isOwnerOnly = true;
            return true;
        }

        error = "Ungültiger GitHub-Link. Erwartet wird: https://github.com/<owner>/<repo> oder https://github.com/<owner>";
        return false;
    }

    private static bool TryParseGitHubRepoUrl(string rawInput, out string owner, out string repo, out string error)
    {
        return TryParseGitHubSourceUrl(rawInput, out owner, out repo, out bool isOwnerOnly, out error) && !isOwnerOnly;
    }

    private bool ScanOwnerSbotRepos(string owner, string token, string defaultChannel, out List<PluginCatalogEntry> found, out bool hasPrivate, out string error)
    {
        found = new List<PluginCatalogEntry>();
        hasPrivate = false;
        error = "";
        if (string.IsNullOrWhiteSpace(owner) || !StrictOwnerRegex.IsMatch(owner.Trim()))
        {
            error = "Ungültiger Owner-Name.";
            return false;
        }
        string cleanOwner = owner.Trim();
        var seenByRepo = new Dictionary<string, JToken>(StringComparer.OrdinalIgnoreCase);

        try
        {
            // 1. Public (and token-visible) repos via /users/{owner}/repos
            string userUrl = string.Format(CultureInfo.InvariantCulture, GitHubUserReposTemplate, cleanOwner);
            string body = HttpGetStringStrict(userUrl, MaxCatalogJsonBytes * 2, HttpTimeoutMs, token);
            JArray arr = JArray.Parse(body);
            foreach (JToken tok in arr)
            {
                string rName = tok["name"] != null ? (tok["name"].Value<string>() ?? "").Trim() : "";
                if (rName.StartsWith("sbot_", StringComparison.OrdinalIgnoreCase) && StrictRepoNameRegex.IsMatch(rName))
                    seenByRepo[rName] = tok;
            }
        }
        catch (Exception ex)
        {
            error = SanitizeLogText(ex.Message);
        }

        // 2. If token is present, also query /user/repos to discover private sbot_* repos of that owner
        if (!string.IsNullOrEmpty(token))
        {
            try
            {
                string authBody = HttpGetStringStrict(GitHubAuthUserReposUrl, MaxCatalogJsonBytes * 2, HttpTimeoutMs, token);
                JArray authArr = JArray.Parse(authBody);
                foreach (JToken tok in authArr)
                {
                    string rOwner = tok["owner"] != null && tok["owner"]["login"] != null ? (tok["owner"]["login"].Value<string>() ?? "").Trim() : "";
                    if (!string.Equals(rOwner, cleanOwner, StringComparison.OrdinalIgnoreCase)) continue;
                    string rName = tok["name"] != null ? (tok["name"].Value<string>() ?? "").Trim() : "";
                    if (rName.StartsWith("sbot_", StringComparison.OrdinalIgnoreCase) && StrictRepoNameRegex.IsMatch(rName))
                        seenByRepo[rName] = tok;
                }
                error = "";
            }
            catch { }
        }

        if (seenByRepo.Count == 0 && !string.IsNullOrEmpty(error))
            return false;

        foreach (var kv in seenByRepo)
        {
            string rName = kv.Key;
            JToken tok = kv.Value;
            bool isPriv = tok["private"] != null && tok["private"].Value<bool>();
            if (isPriv) hasPrivate = true;
            string rDesc = tok["description"] != null ? (tok["description"].Value<string>() ?? "") : "";

            string repoToken = ResolveTokenForRepo(rName, out _, cleanOwner);
            if (string.IsNullOrEmpty(repoToken)) repoToken = token;

            PluginCatalogEntry entry;
            bool hasMf = TryLoadPluginManifest(cleanOwner, rName, defaultChannel, repoToken, allowRemote: true, forceRemote: true, out entry);
            if (!hasMf || entry == null)
            {
                // Skip non-plugin sbot_* repos (e.g. sbot_skills, sbot_forum_posts) that have neither plugin.catalog.json nor import.sb
                bool hasImportSb = false;
                string[] checkBranches = new string[] { "main", "dev" };
                for (int bi = 0; bi < checkBranches.Length; bi++)
                {
                    try
                    {
                        string sbUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileTemplate, cleanOwner, rName, checkBranches[bi], "import.sb");
                        if (RemoteFileExists(sbUrl, 3000, repoToken)) { hasImportSb = true; break; }
                    }
                    catch { }
                }
                if (!hasImportSb) continue;

                entry = new PluginCatalogEntry
                {
                    Owner = cleanOwner,
                    Repo = rName,
                    Name = rName,
                    Icon = isPriv ? "🔒" : "📦",
                    Category = "Community / Custom",
                    Description = string.IsNullOrWhiteSpace(rDesc) ? ("Gefunden unter " + cleanOwner + "/" + rName + ".") : rDesc,
                    Visibility = isPriv ? "private" : "public",
                    LanguageVar = ResolveKnownLanguageVar(rName, "")
                };
            }
            entry.Owner = cleanOwner;
            entry.Repo = rName;
            entry.Visibility = isPriv ? "private" : "public";
            entry.Normalize(cleanOwner);
            found.Add(entry);
        }

        found.Sort(delegate (PluginCatalogEntry a, PluginCatalogEntry b)
        {
            return string.Compare(a.Name ?? a.Repo, b.Name ?? b.Repo, StringComparison.OrdinalIgnoreCase);
        });
        return true;
    }

    private bool RemoveCustomSource(CustomSourceEntry target, bool deleteToken, out string statusMessage)
    {
        statusMessage = "";
        if (target == null || string.IsNullOrWhiteSpace(target.Owner))
        {
            statusMessage = "Ungültige Quelle.";
            return false;
        }

        List<CustomSourceEntry> sources = LoadCustomSources();
        bool isOwner = target.IsOwnerSource();
        int removed = sources.RemoveAll(delegate (CustomSourceEntry x)
        {
            if (isOwner)
                return x.IsOwnerSource() && string.Equals(x.Owner, target.Owner, StringComparison.OrdinalIgnoreCase);
            return !x.IsOwnerSource()
                && string.Equals(x.Owner, target.Owner, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Repo, target.Repo, StringComparison.OrdinalIgnoreCase);
        });

        if (removed == 0)
        {
            statusMessage = "Quelle wurde nicht gefunden.";
            return false;
        }

        SaveCustomSources(sources);

        if (deleteToken)
        {
            try
            {
                if (isOwner)
                {
                    string otp = GetOwnerTokenFilePath(target.Owner);
                    if (!string.IsNullOrEmpty(otp) && File.Exists(otp)) File.Delete(otp);
                }
                else if (!string.IsNullOrWhiteSpace(target.Repo))
                {
                    string ptp = Path.Combine(GetPluginDataDir(target.Repo, target.Owner), GitHubTokenFileName);
                    if (File.Exists(ptp)) File.Delete(ptp);
                }
            }
            catch { }
        }

        lock (CacheLock) { RemoteStatusCache.Clear(); }
        string label = isOwner ? ("Owner-Quelle '" + target.Owner + "'") : (target.Owner + "/" + target.Repo);
        statusMessage = "🗑️ " + label + " wurde entfernt" + (deleteToken ? " (inkl. Token)." : ".");
        return true;
    }

    private bool TryLoadPluginManifest(string owner, string repo, string channel, string authToken, bool allowRemote, bool forceRemote, out PluginCatalogEntry manifest)
    {
        manifest = null;
        if (string.IsNullOrWhiteSpace(repo) || !StrictRepoNameRegex.IsMatch(repo.Trim())) return false;
        string cleanOwner = (!string.IsNullOrWhiteSpace(owner) && StrictOwnerRegex.IsMatch(owner.Trim())) ? owner.Trim() : GitHubRepoOwner;
        string cleanRepo = repo.Trim();
        string localManifestPath = Path.Combine(GetPluginDataDir(cleanRepo), PluginManifestFileName);

        // 1. Try local cached manifest first (unless forceRemote)
        if (!forceRemote && File.Exists(localManifestPath))
        {
            try
            {
                string rawLocal = File.ReadAllText(localManifestPath, Encoding.UTF8);
                PluginCatalogEntry parsedLocal = JsonConvert.DeserializeObject<PluginCatalogEntry>(rawLocal);
                if (parsedLocal != null && !string.IsNullOrWhiteSpace(parsedLocal.Repo))
                {
                    parsedLocal.Owner = cleanOwner;
                    parsedLocal.Repo = cleanRepo;
                    parsedLocal.Normalize(cleanOwner);
                    manifest = parsedLocal;
                    return true;
                }
            }
            catch { }
        }

        // 2. Try remote plugin.catalog.json from repo (dev/main)
        if (allowRemote)
        {
            string[] refs = string.Equals(channel, "dev", StringComparison.OrdinalIgnoreCase)
                ? new string[] { "dev", "main" }
                : new string[] { "main", "dev" };
            for (int i = 0; i < refs.Length; i++)
            {
                try
                {
                    string url = string.Format(CultureInfo.InvariantCulture, GitHubRawFileTemplate, cleanOwner, cleanRepo, refs[i], PluginManifestFileName);
                    string json = HttpGetStringStrict(url, MaxCatalogJsonBytes, HttpTimeoutMs, authToken);
                    PluginCatalogEntry parsed = JsonConvert.DeserializeObject<PluginCatalogEntry>(json);
                    if (parsed != null)
                    {
                        parsed.Owner = cleanOwner;
                        parsed.Repo = cleanRepo;
                        parsed.Normalize(cleanOwner);
                        manifest = parsed;
                        try
                        {
                            if (Directory.Exists(GetPluginBaseDir(cleanRepo)))
                                AtomicWriteUtf8(localManifestPath, json);
                        }
                        catch { }
                        return true;
                    }
                }
                catch { }
            }
        }

        // 3. Fallback to local manifest even if forceRemote failed
        if (forceRemote && File.Exists(localManifestPath))
        {
            try
            {
                string rawLocal = File.ReadAllText(localManifestPath, Encoding.UTF8);
                PluginCatalogEntry parsedLocal = JsonConvert.DeserializeObject<PluginCatalogEntry>(rawLocal);
                if (parsedLocal != null)
                {
                    if (string.IsNullOrWhiteSpace(parsedLocal.Repo)) parsedLocal.Repo = cleanRepo;
                    parsedLocal.Owner = cleanOwner;
                    parsedLocal.Repo = cleanRepo;
                    parsedLocal.Normalize(cleanOwner);
                    manifest = parsedLocal;
                    return true;
                }
            }
            catch { }
        }

        return false;
    }

    private List<string> DiscoverLocalPluginRepos()
    {
        var repos = new List<string>();
        try
        {
            string pluginsRoot = Path.Combine(GetStreamerBotRootDir(), PluginsRootFolderName);
            if (!Directory.Exists(pluginsRoot)) return repos;
            string[] dirs = Directory.GetDirectories(pluginsRoot, "sbot_*");
            for (int i = 0; i < dirs.Length; i++)
            {
                string repo = Path.GetFileName(dirs[i]);
                if (string.IsNullOrWhiteSpace(repo) || !StrictRepoNameRegex.IsMatch(repo)) continue;
                repos.Add(repo.Trim());
            }
        }
        catch { }
        return repos;
    }

    private static string CachedStreamerBotVersion = null;

    private static string DetectStreamerBotVersion()
    {
        // Version aendert sich nicht, solange Streamer.bot laeuft
        return CachedStreamerBotVersion ?? (CachedStreamerBotVersion = ReadStreamerBotVersion());
    }

    private static string ReadStreamerBotVersion()
    {
        try
        {
            string exePath = Path.Combine(GetStreamerBotRootDir(), "Streamer.bot.exe");
            if (File.Exists(exePath))
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exePath);
                string ver = CleanVersionString(fvi.ProductVersion ?? fvi.FileVersion ?? "");
                if (!string.IsNullOrEmpty(ver) && StrictCleanVersionRegex.IsMatch(ver))
                    return ver;
            }
        }
        catch { }
        return "1.0.7";
    }

    // Composer-style version range matcher: supports ||, space/comma AND, >=, <=, >, <, =, ^, ~, wildcard (*)
    private static bool IsVersionMatchingRange(string actualVersion, string rangeSpec)
    {
        string cleanActual = CleanVersionString(actualVersion);
        if (string.IsNullOrEmpty(cleanActual)) return true;
        string spec = (rangeSpec ?? "").Trim();
        if (string.IsNullOrEmpty(spec) || spec == "*") return true;

        string[] orGroups = spec.Split(new string[] { "||" }, StringSplitOptions.RemoveEmptyEntries);
        for (int oi = 0; oi < orGroups.Length; oi++)
        {
            string grp = orGroups[oi].Trim();
            if (string.IsNullOrEmpty(grp)) continue;
            string[] tokens = grp.Split(new char[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            bool allMatch = true;
            for (int ti = 0; ti < tokens.Length; ti++)
            {
                if (!MatchSingleVersionConstraint(cleanActual, tokens[ti].Trim()))
                {
                    allMatch = false;
                    break;
                }
            }
            if (allMatch) return true;
        }
        return false;
    }

    private static bool MatchSingleVersionConstraint(string cleanActual, string token)
    {
        if (string.IsNullOrEmpty(token) || token == "*") return true;

        if (token.StartsWith(">=", StringComparison.Ordinal))
            return CompareSemanticVersions(cleanActual, CleanVersionString(token.Substring(2))) >= 0;
        if (token.StartsWith("<=", StringComparison.Ordinal))
            return CompareSemanticVersions(cleanActual, CleanVersionString(token.Substring(2))) <= 0;
        if (token.StartsWith(">", StringComparison.Ordinal))
            return CompareSemanticVersions(cleanActual, CleanVersionString(token.Substring(1))) > 0;
        if (token.StartsWith("<", StringComparison.Ordinal))
            return CompareSemanticVersions(cleanActual, CleanVersionString(token.Substring(1))) < 0;
        if (token.StartsWith("==", StringComparison.Ordinal))
            return CompareSemanticVersions(cleanActual, CleanVersionString(token.Substring(2))) == 0;
        if (token.StartsWith("=", StringComparison.Ordinal))
            return CompareSemanticVersions(cleanActual, CleanVersionString(token.Substring(1))) == 0;

        if (token.StartsWith("^", StringComparison.Ordinal))
        {
            string baseV = CleanVersionString(token.Substring(1));
            if (string.IsNullOrEmpty(baseV)) return true;
            int[] p = ParseSemVerParts(baseV);
            string upper = p[0] > 0
                ? ((p[0] + 1) + ".0.0")
                : (p[1] > 0 ? ("0." + (p[1] + 1) + ".0") : ("0.0." + (p[2] + 1)));
            return CompareSemanticVersions(cleanActual, baseV) >= 0 && CompareSemanticVersions(cleanActual, upper) < 0;
        }

        if (token.StartsWith("~", StringComparison.Ordinal))
        {
            string baseV = CleanVersionString(token.Substring(1));
            if (string.IsNullOrEmpty(baseV)) return true;
            int[] p = ParseSemVerParts(baseV);
            string upper = p[0] + "." + (p[1] + 1) + ".0";
            return CompareSemanticVersions(cleanActual, baseV) >= 0 && CompareSemanticVersions(cleanActual, upper) < 0;
        }

        if (token.EndsWith(".*", StringComparison.Ordinal))
        {
            string prefix = token.Substring(0, token.Length - 2).TrimStart('v', 'V');
            return cleanActual.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase) || string.Equals(cleanActual, prefix, StringComparison.OrdinalIgnoreCase);
        }

        // Bare version (e.g. "1.0.7") behaves as >=1.0.7 for backwards compatibility
        string bare = CleanVersionString(token);
        if (string.IsNullOrEmpty(bare)) return true;
        return CompareSemanticVersions(cleanActual, bare) >= 0;
    }

    private static int[] ParseSemVerParts(string cleanVer)
    {
        int[] res = new int[] { 0, 0, 0 };
        if (string.IsNullOrWhiteSpace(cleanVer)) return res;
        string[] parts = cleanVer.Split('.');
        for (int i = 0; i < Math.Min(3, parts.Length); i++)
        {
            int.TryParse(parts[i], out res[i]);
        }
        return res;
    }

    private static bool IsProtectedCurrencyOrPointsVar(string varName)
    {
        string k = (varName ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(k)) return true;
        string[] protectedTokens = new string[]
        {
            "points", "point", "rupees", "rupee", "rubin", "coins", "coin",
            "currency", "money", "gold", "balance", "wallet", "bank",
            "xp", "exp", "level", "rank", "score", "loyalty", "bits", "watchtime", "hours"
        };
        for (int i = 0; i < protectedTokens.Length; i++)
        {
            if (k == protectedTokens[i] || k.EndsWith("_" + protectedTokens[i], StringComparison.Ordinal) || k.StartsWith(protectedTokens[i] + "_", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static void EvaluateCompatibilityAndRequirements(IList<PluginRuntimeItem> items, string streamerBotVersion)
    {
        if (items == null) return;
        var installedByRepo = new Dictionary<string, PluginRuntimeItem>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] != null && items[i].Entry != null && items[i].IsInstalled && !string.IsNullOrWhiteSpace(items[i].Entry.Repo))
                installedByRepo[items[i].Entry.Repo.Trim()] = items[i];
        }

        for (int i = 0; i < items.Count; i++)
        {
            PluginRuntimeItem it = items[i];
            if (it == null || it.Entry == null) continue;
            it.MissingRequirements = new List<string>();

            // Check Composer-style Streamer.bot version range
            string sbRange = it.Entry.GetEffectiveStreamerBotRange();
            if (!string.IsNullOrEmpty(sbRange) && !string.IsNullOrEmpty(streamerBotVersion))
                it.CompatibleWithStreamerBot = IsVersionMatchingRange(streamerBotVersion, sbRange);
            else
                it.CompatibleWithStreamerBot = true;

            if (!it.CompatibleWithStreamerBot)
                it.MissingRequirements.Add("Streamer.bot " + sbRange + " erforderlich (erkannt: v" + streamerBotVersion + ")");

            // Check plugin dependencies (e.g. "sbot_counter>=1.0.0" or "sbot_counter")
            if (it.Entry.Requires != null && it.Entry.Requires.Plugins != null)
            {
                for (int ri = 0; ri < it.Entry.Requires.Plugins.Count; ri++)
                {
                    string depSpec = (it.Entry.Requires.Plugins[ri] ?? "").Trim();
                    if (string.IsNullOrEmpty(depSpec)) continue;
                    string depRepo = depSpec;
                    string depMinVer = "";
                    int geIdx = depSpec.IndexOf(">=", StringComparison.Ordinal);
                    if (geIdx > 0)
                    {
                        depRepo = depSpec.Substring(0, geIdx).Trim();
                        depMinVer = CleanVersionString(depSpec.Substring(geIdx + 2).Trim());
                    }

                    if (!installedByRepo.TryGetValue(depRepo, out PluginRuntimeItem depItem))
                    {
                        it.MissingRequirements.Add("Plugin fehlt: " + depSpec);
                    }
                    else if (!string.IsNullOrEmpty(depMinVer) && !string.IsNullOrWhiteSpace(depItem.InstalledVersion))
                    {
                        string instVer = CleanVersionString(depItem.InstalledVersion);
                        if (!string.IsNullOrEmpty(instVer) && CompareSemanticVersions(instVer, depMinVer) < 0)
                            it.MissingRequirements.Add(depRepo + " >= " + depMinVer + " (installiert: " + instVer + ")");
                    }
                }
            }

            it.RequirementsMet = it.MissingRequirements.Count == 0;
        }
    }

    private bool AddOrInspectCustomRepoSource(string rawUrl, string optionalToken, string defaultChannel, out PluginRuntimeItem addedItem, out string statusMessage)
    {
        addedItem = null;
        statusMessage = "";
        if (!TryParseGitHubSourceUrl(rawUrl, out string owner, out string repo, out bool isOwnerOnly, out string parseErr))
        {
            statusMessage = parseErr;
            return false;
        }

        string cleanOptToken = (optionalToken ?? "").Trim();

        // CASE A: Owner-only URL -> scan all sbot_* repos of this GitHub user/org
        if (isOwnerOnly)
        {
            if (!string.IsNullOrEmpty(cleanOptToken))
            {
                try
                {
                    string ownerTokPath = GetOwnerTokenFilePath(owner);
                    if (!string.IsNullOrEmpty(ownerTokPath))
                        SaveSecretFile(ownerTokPath, cleanOptToken);
                }
                catch (Exception ex)
                {
                    statusMessage = "Owner-Token konnte nicht DPAPI-verschlüsselt gespeichert werden: " + SanitizeLogText(ex.Message);
                    return false;
                }
            }

            string ownerToken = ResolveTokenForRepo("", out _, owner);
            if (!ScanOwnerSbotRepos(owner, ownerToken, defaultChannel, out List<PluginCatalogEntry> found, out bool hasPrivate, out string scanErr))
            {
                statusMessage = "Owner-Scan für '" + owner + "' fehlgeschlagen: " + scanErr;
                return false;
            }

            List<CustomSourceEntry> ownerSources = LoadCustomSources();
            ownerSources.RemoveAll(delegate (CustomSourceEntry x)
            {
                return x.IsOwnerSource() && string.Equals(x.Owner, owner, StringComparison.OrdinalIgnoreCase);
            });
            ownerSources.Add(new CustomSourceEntry
            {
                SourceType = "owner",
                Owner = owner,
                Repo = "",
                Visibility = hasPrivate ? "private" : "public",
                AddedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                DiscoveredRepos = found
            });
            SaveCustomSources(ownerSources);

            if (found.Count > 0)
            {
                addedItem = InspectLocalPluginState(found[0], defaultChannel);
                addedItem.IsCustomSource = true;
            }

            statusMessage = "✅ Owner-Quelle '" + owner + "' hinzugefügt • " + found.Count + " sbot_*-Plugin(s) gefunden" + (hasPrivate ? " (inkl. privat 🔒)" : "") + ".";
            return true;
        }

        // CASE B: Specific owner/repo URL
        if (!string.IsNullOrEmpty(cleanOptToken))
        {
            try
            {
                string tokPath = Path.Combine(GetPluginDataDir(repo), GitHubTokenFileName);
                SaveSecretFile(tokPath, cleanOptToken);
            }
            catch (Exception ex)
            {
                statusMessage = "Token konnte nicht DPAPI-verschlüsselt gespeichert werden: " + SanitizeLogText(ex.Message);
                return false;
            }
        }

        string token = ResolveTokenForRepo(repo, out string tokenSource, owner);
        bool isPrivateRepo = false;
        string repoDescription = "";
        bool repoVerified = false;

        // 1. Query GitHub repo metadata to verify accessibility & visibility
        try
        {
            string repoInfoUrl = string.Format(CultureInfo.InvariantCulture, GitHubRepoInfoTemplate, owner, repo);
            string body = HttpGetStringStrict(repoInfoUrl, MaxReleaseJsonBytes, HttpTimeoutMs, token);
            JObject obj = JObject.Parse(body);
            isPrivateRepo = obj["private"] != null && obj["private"].Value<bool>();
            repoDescription = obj["description"] != null ? (obj["description"].Value<string>() ?? "") : "";
            repoVerified = true;
        }
        catch (WebException wex)
        {
            HttpWebResponse hresp = wex.Response as HttpWebResponse;
            int code = hresp != null ? (int)hresp.StatusCode : 0;
            if (code == 401 || code == 403 || code == 404)
            {
                statusMessage = string.IsNullOrEmpty(token)
                    ? "Repository '" + owner + "/" + repo + "' nicht gefunden oder privat — bitte GitHub-Token angeben."
                    : "Kein Zugriff auf '" + owner + "/" + repo + "' (HTTP " + code + ") — Token-Berechtigung (Contents: Read) prüfen.";
                return false;
            }
            statusMessage = "GitHub-Abfrage fehlgeschlagen: " + SanitizeLogText(wex.Message);
            return false;
        }
        catch (Exception ex)
        {
            statusMessage = "GitHub-Abfrage fehlgeschlagen: " + SanitizeLogText(ex.Message);
            return false;
        }

        // 2. Try loading plugin.catalog.json from repo
        PluginCatalogEntry entry;
        bool hasManifest = TryLoadPluginManifest(owner, repo, defaultChannel, token, allowRemote: true, forceRemote: true, out entry);
        if (!hasManifest || entry == null)
        {
            entry = new PluginCatalogEntry
            {
                Owner = owner,
                Repo = repo,
                Name = repo,
                Icon = isPrivateRepo ? "🔒" : "📦",
                Category = "Community / Custom",
                Description = string.IsNullOrWhiteSpace(repoDescription) ? ("Per GitHub-Link hinzugefügtes Repository (" + owner + "/" + repo + ").") : repoDescription,
                Visibility = isPrivateRepo ? "private" : "public",
                LanguageVar = ResolveKnownLanguageVar(repo, "")
            };
            entry.Normalize(owner);
        }
        else
        {
            entry.Owner = owner;
            entry.Repo = repo;
            if (isPrivateRepo) entry.Visibility = "private";
        }

        // 3. Persist in custom_sources.json
        List<CustomSourceEntry> sources = LoadCustomSources();
        sources.RemoveAll(delegate (CustomSourceEntry x) { return string.Equals(x.Repo, repo, StringComparison.OrdinalIgnoreCase); });
        sources.Add(new CustomSourceEntry
        {
            Owner = owner,
            Repo = repo,
            Visibility = isPrivateRepo ? "private" : "public",
            AddedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            CachedManifest = entry
        });
        SaveCustomSources(sources);

        addedItem = InspectLocalPluginState(entry, defaultChannel);
        addedItem.IsPrivate = isPrivateRepo;
        addedItem.IsCustomSource = true;
        addedItem.ManifestLoaded = hasManifest;
        addedItem.TokenSource = tokenSource;

        statusMessage = (repoVerified ? "✅ " : "") + owner + "/" + repo
            + (isPrivateRepo ? " (Privat 🔒)" : " (Öffentlich)")
            + (hasManifest ? " • Manifest geladen" : " • Standard-Metadaten")
            + " hinzugefügt.";
        return true;
    }

    private List<PluginRuntimeItem> LoadPublicPluginCatalogWithLocalState(PluginCenterSettings s, bool forceRefresh, out string catalogStatus)
    {
        int cacheMin = s != null ? s.CatalogCacheMinutes : 15;
        string chan = s != null ? s.UpdateChannel : DefaultUpdateChannel;
        string defInstallChan = s != null ? s.DefaultInstallChannel : "stable";

        List<PluginCatalogEntry> rawEntries = LoadCatalogEntriesRaw(chan, forceRefresh, out string srcNote);
        HashSet<string> publicRepos = FetchPublicRepoNames(forceRefresh, cacheMin, out string pubErr);
        List<PluginCatalogEntry> builtIn = CreateBuiltInFallbackCatalog();
        var builtInByRepo = new Dictionary<string, PluginCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < builtIn.Count; i++)
        {
            builtIn[i].Normalize(GitHubRepoOwner);
            builtInByRepo[builtIn[i].Repo] = builtIn[i];
        }

        var rawByRepo = new Dictionary<string, PluginCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rawEntries.Count; i++)
        {
            if (rawEntries[i] != null && !string.IsNullOrWhiteSpace(rawEntries[i].Repo))
            {
                rawEntries[i].Normalize(GitHubRepoOwner);
                rawByRepo[rawEntries[i].Repo] = rawEntries[i];
            }
        }

        var itemsByRepo = new Dictionary<string, PluginRuntimeItem>(StringComparer.OrdinalIgnoreCase);
        int publicCount = 0;
        int localPrivateCount = 0;
        int customCount = 0;

        // 1. Add public catalog entries (from global plugins.json)
        for (int i = 0; i < rawEntries.Count; i++)
        {
            PluginCatalogEntry e = rawEntries[i];
            if (e == null || string.IsNullOrWhiteSpace(e.Repo)) continue;
            string repo = e.Repo.Trim();
            string owner = e.GetEffectiveOwner();
            bool isOwnOwner = string.Equals(owner, GitHubRepoOwner, StringComparison.OrdinalIgnoreCase);
            bool isPublic = !isOwnOwner || publicRepos.Contains(repo);
            if (!isPublic) continue;

            PluginRuntimeItem it = InspectLocalPluginState(e, defInstallChan);
            it.IsPrivate = false;
            ResolveTokenForRepo(repo, out string tokSrc);
            it.TokenSource = tokSrc;

            // Enrich with local or remote plugin.catalog.json if locally installed or on explicit refresh
            if (it.IsInstalled && TryLoadPluginManifest(owner, repo, it.ActiveChannel, ResolveTokenForRepo(repo, out _), allowRemote: forceRefresh, forceRemote: forceRefresh, out PluginCatalogEntry mf) && mf != null)
            {
                it.Entry = mf;
                it.ManifestLoaded = true;
            }

            itemsByRepo[repo] = it;
            publicCount++;
        }

        // 2. Discover locally installed sbot_* plugins (including private repos!)
        List<string> localRepos = DiscoverLocalPluginRepos();
        for (int i = 0; i < localRepos.Count; i++)
        {
            string repo = localRepos[i];
            if (itemsByRepo.ContainsKey(repo)) continue;

            string token = ResolveTokenForRepo(repo, out string tokSrc);
            PluginCatalogEntry baseEntry = null;
            if (rawByRepo.TryGetValue(repo, out PluginCatalogEntry fromRaw)) baseEntry = fromRaw;
            else if (builtInByRepo.TryGetValue(repo, out PluginCatalogEntry fromBuiltIn)) baseEntry = fromBuiltIn;

            string owner = baseEntry != null ? baseEntry.GetEffectiveOwner() : GitHubRepoOwner;
            string localChan = defInstallChan;
            if (baseEntry != null)
            {
                PluginRuntimeItem tmpState = InspectLocalPluginState(baseEntry, defInstallChan);
                localChan = tmpState.ActiveChannel;
            }

            bool loadedManifest = TryLoadPluginManifest(owner, repo, localChan, token, allowRemote: !string.IsNullOrEmpty(token) || forceRefresh, forceRemote: forceRefresh, out PluginCatalogEntry manifestEntry);
            PluginCatalogEntry effectiveEntry = manifestEntry ?? baseEntry;
            if (effectiveEntry == null)
            {
                effectiveEntry = new PluginCatalogEntry
                {
                    Owner = owner,
                    Repo = repo,
                    Name = repo,
                    Icon = "🔒",
                    Category = "Lokal / Privat",
                    Description = "Lokal installiertes Plugin (plugins\\" + repo + ").",
                    Visibility = "private",
                    LanguageVar = ResolveKnownLanguageVar(repo, "")
                };
            }
            effectiveEntry.Normalize(owner);
            string effectiveRepoKey = effectiveEntry.Repo.Trim();
            if (itemsByRepo.ContainsKey(effectiveRepoKey)) continue;

            bool isKnownPublic = string.Equals(effectiveEntry.GetEffectiveOwner(), GitHubRepoOwner, StringComparison.OrdinalIgnoreCase) && publicRepos.Contains(effectiveRepoKey);
            PluginRuntimeItem item = InspectLocalPluginState(effectiveEntry, defInstallChan);
            item.IsInstalled = true;
            item.IsPrivate = !isKnownPublic;
            item.IsLocalOnly = !isKnownPublic;
            item.ManifestLoaded = loadedManifest;
            item.TokenSource = tokSrc;
            if (item.IsPrivate) effectiveEntry.Visibility = "private";

            itemsByRepo[effectiveRepoKey] = item;
            localPrivateCount++;
        }

        // 3. Merge custom GitHub-link sources (custom_sources.json — both single repos and owner scans)
        List<CustomSourceEntry> customSources = LoadCustomSources();
        bool customSourcesDirty = false;
        for (int i = 0; i < customSources.Count; i++)
        {
            CustomSourceEntry cs = customSources[i];
            if (cs.IsOwnerSource())
            {
                string ownerToken = ResolveTokenForRepo("", out _, cs.Owner);
                List<PluginCatalogEntry> entries = cs.DiscoveredRepos ?? new List<PluginCatalogEntry>();
                if (forceRefresh || entries.Count == 0)
                {
                    if (ScanOwnerSbotRepos(cs.Owner, ownerToken, defInstallChan, out List<PluginCatalogEntry> rescanned, out bool hasPriv, out _))
                    {
                        entries = rescanned;
                        cs.DiscoveredRepos = rescanned;
                        cs.Visibility = hasPriv ? "private" : "public";
                        customSourcesDirty = true;
                    }
                }
                for (int ei = 0; ei < entries.Count; ei++)
                {
                    PluginCatalogEntry entry = entries[ei];
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Repo)) continue;
                    entry.Normalize(cs.Owner);
                    string rKey = entry.Repo.Trim();
                    if (itemsByRepo.TryGetValue(rKey, out PluginRuntimeItem existing))
                    {
                        existing.IsCustomSource = true;
                        continue;
                    }
                    ResolveTokenForRepo(rKey, out string tokSrc, cs.Owner);
                    PluginRuntimeItem item = InspectLocalPluginState(entry, defInstallChan);
                    item.IsCustomSource = true;
                    item.IsPrivate = string.Equals(entry.Visibility, "private", StringComparison.OrdinalIgnoreCase);
                    item.ManifestLoaded = true;
                    item.TokenSource = tokSrc;
                    itemsByRepo[rKey] = item;
                    customCount++;
                }
                continue;
            }

            if (itemsByRepo.TryGetValue(cs.Repo, out PluginRuntimeItem existingRepo))
            {
                existingRepo.IsCustomSource = true;
                continue;
            }

            string token = ResolveTokenForRepo(cs.Repo, out string repoTokSrc, cs.Owner);
            PluginCatalogEntry singleEntry = cs.CachedManifest;
            bool loadedManifest = TryLoadPluginManifest(cs.Owner, cs.Repo, defInstallChan, token, allowRemote: forceRefresh || singleEntry == null, forceRemote: forceRefresh, out PluginCatalogEntry freshManifest);
            if (loadedManifest && freshManifest != null)
            {
                singleEntry = freshManifest;
                cs.CachedManifest = freshManifest;
                customSourcesDirty = true;
            }
            if (singleEntry == null)
            {
                singleEntry = new PluginCatalogEntry
                {
                    Owner = cs.Owner,
                    Repo = cs.Repo,
                    Name = cs.Repo,
                    Icon = string.Equals(cs.Visibility, "private", StringComparison.OrdinalIgnoreCase) ? "🔒" : "📦",
                    Category = "Community / Custom",
                    Description = "Per GitHub-Link hinzugefügt (" + cs.Owner + "/" + cs.Repo + ").",
                    Visibility = cs.Visibility ?? "public"
                };
            }
            singleEntry.Normalize(cs.Owner);

            PluginRuntimeItem singleItem = InspectLocalPluginState(singleEntry, defInstallChan);
            singleItem.IsCustomSource = true;
            singleItem.IsPrivate = string.Equals(singleEntry.Visibility, "private", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cs.Visibility, "private", StringComparison.OrdinalIgnoreCase);
            singleItem.ManifestLoaded = loadedManifest || cs.CachedManifest != null;
            singleItem.TokenSource = repoTokSrc;

            itemsByRepo[cs.Repo] = singleItem;
            customCount++;
        }
        if (customSourcesDirty)
        {
            try { SaveCustomSources(customSources); } catch { }
        }

        var items = new List<PluginRuntimeItem>(itemsByRepo.Values);
        items.Sort(delegate (PluginRuntimeItem a, PluginRuntimeItem b)
        {
            if (a.IsInstalled != b.IsInstalled) return a.IsInstalled ? -1 : 1;
            return string.Compare(a.Entry.Name ?? a.Entry.Repo, b.Entry.Name ?? b.Entry.Repo, StringComparison.OrdinalIgnoreCase);
        });

        EvaluateCompatibilityAndRequirements(items, DetectStreamerBotVersion());

        var parts = new List<string>();
        parts.Add("Katalog: " + srcNote);
        parts.Add(publicCount + " öffentlich");
        if (localPrivateCount > 0) parts.Add(localPrivateCount + " lokal/privat 🔒");
        if (customCount > 0) parts.Add(customCount + " per Link");
        if (!string.IsNullOrEmpty(pubErr)) parts.Add("⚠️ Public-Check: " + pubErr);
        catalogStatus = string.Join(" • ", parts.ToArray());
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
        string owner = entry != null ? entry.GetEffectiveOwner() : "";
        string pluginDir = GetPluginBaseDir(repo, owner);
        string settingsPath = Path.Combine(GetPluginDataDir(repo, owner), PluginSettingsFileName);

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

        // 1b. Theme-Pakete: Prüfe themes\<id>\theme.json im Host-Plugin (z. B. plugins\sbot_overlay\themes\zelda)
        if (entry != null && entry.IsTheme())
        {
            try
            {
                string themeDir = FindInstalledThemeDirectory(entry, out string themeVersion);
                if (!string.IsNullOrEmpty(themeDir))
                {
                    item.IsInstalled = true;
                    item.LocalPluginDir = themeDir;
                    if (string.IsNullOrWhiteSpace(item.InstalledVersion) && !string.IsNullOrWhiteSpace(themeVersion))
                        item.InstalledVersion = themeVersion;
                }
            }
            catch { }
        }

        // 2. Check Streamer.bot Global Variables (unified sbot_<plugin>_* first, legacy fallback for older installations)
        try
        {
            if (!string.IsNullOrWhiteSpace(entry.ScriptVersionVar))
            {
                string gv = GetGlobalStringWithLegacyFallback(repo, entry.ScriptVersionVar);
                if (!string.IsNullOrWhiteSpace(gv))
                {
                    item.InstalledVersion = gv.Trim();
                    item.IsInstalled = true;
                }
            }
            if (!string.IsNullOrWhiteSpace(entry.UpdateChannelVar))
            {
                string gc = GetGlobalStringWithLegacyFallback(repo, entry.UpdateChannelVar);
                if (!string.IsNullOrWhiteSpace(gc))
                    item.ActiveChannel = NormalizeChannel(gc);
            }
            if (!string.IsNullOrWhiteSpace(entry.InstalledDevShaVar))
            {
                string gsha = GetGlobalStringWithLegacyFallback(repo, entry.InstalledDevShaVar);
                if (!string.IsNullOrWhiteSpace(gsha))
                    item.InstalledDevSha = NormalizeShortSha(gsha);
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
                        item.InstalledDevSha = NormalizeShortSha(latestDevDir.Substring(4));
                }
            }
        }
        catch { }

        // Check for locally cached import.sb (enables reinstall without re-downloading)
        string localSb = FindLatestLocalImportSb(repo);
        if (!string.IsNullOrEmpty(localSb))
        {
            item.HasLocalImportCache = true;
            item.LocalImportSbPath = localSb;
        }

        return item;
    }

    // =========================================================================
    // PLUGIN UNINSTALL ENGINE, POST-EXIT CLEANUP HELPER & LEGACY VAR MIGRATION
    // =========================================================================
    private static string FindLatestLocalImportSb(string repo)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(repo) || !StrictRepoNameRegex.IsMatch(repo.Trim())) return "";
            string updDir = GetPluginUpdatesDir(repo.Trim());
            if (!Directory.Exists(updDir)) return "";
            string[] files = Directory.GetFiles(updDir, "import.sb", SearchOption.AllDirectories);
            string latest = "";
            DateTime latestWrite = DateTime.MinValue;
            for (int i = 0; i < files.Length; i++)
            {
                DateTime wt = File.GetLastWriteTimeUtc(files[i]);
                if (wt > latestWrite) { latestWrite = wt; latest = files[i]; }
            }
            return latest;
        }
        catch { return ""; }
    }

    private static string CanonicalizePluginGlobalVar(string repo, string rawVarName, string defaultSuffix)
    {
        string cleanRepo = (repo ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(cleanRepo)) return (rawVarName ?? "").Trim();
        string canonicalPrefix = cleanRepo + "_";
        string trimmed = (rawVarName ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed)) return canonicalPrefix + defaultSuffix;

        // Already exact lowercase canonical prefix (case-sensitive!)
        if (trimmed.StartsWith(canonicalPrefix, StringComparison.Ordinal))
            return trimmed;

        // Special legacy key without underscore
        if (string.Equals(trimmed, "heistLanguage", StringComparison.OrdinalIgnoreCase))
            return "sbot_bankheist_language";
        if (string.Equals(trimmed, "heistWordPoints", StringComparison.OrdinalIgnoreCase))
            return "sbot_bankheist_word_points";

        // Rewrite known legacy prefix -> exact canonicalPrefix (preserving suffix, e.g. AICHAT_aiChatUpdateChannel -> sbot_ai_chat_aiChatUpdateChannel)
        List<Tuple<string, string, string>> rules = GetLegacyGlobalVarPrefixRules();
        for (int i = 0; i < rules.Count; i++)
        {
            if (trimmed.StartsWith(rules[i].Item2, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = trimmed.Substring(rules[i].Item2.Length);
                if (!string.IsNullOrWhiteSpace(suffix))
                    return canonicalPrefix + suffix;
            }
        }

        // Case-only mismatch (e.g. SBOT_COUNTER_foo -> sbot_counter_foo)
        if (trimmed.StartsWith(canonicalPrefix, StringComparison.OrdinalIgnoreCase))
            return canonicalPrefix + trimmed.Substring(canonicalPrefix.Length);

        return canonicalPrefix + defaultSuffix;
    }

    private static List<Tuple<string, string, string>> GetLegacyGlobalVarPrefixRules()
    {
        // Tuple: (Repo, LegacyPrefix, UnifiedPrefix)
        return new List<Tuple<string, string, string>>
        {
            Tuple.Create("sbot_plugin_center", "PLUGINCENTER_", "sbot_plugin_center_"),
            Tuple.Create("sbot_rewardmenu", "REWARDMENU_", "sbot_rewardmenu_"),
            Tuple.Create("sbot_overlay_zelda", "OVERLAY_", "sbot_overlay_zelda_"),
            Tuple.Create("sbot_subathon", "SUBATHON_", "sbot_subathon_"),
            Tuple.Create("sbot_giveaway", "GIVEAWAY_", "sbot_giveaway_"),
            Tuple.Create("sbot_bankheist", "heist_", "sbot_bankheist_"),
            Tuple.Create("sbot_multirank", "MULTIRANK_", "sbot_multirank_"),
            Tuple.Create("sbot_ai_chat", "AICHAT_", "sbot_ai_chat_"),
            Tuple.Create("sbot_counter", "SBOT_COUNTER_", "sbot_counter_"),
            Tuple.Create("sbot_stringreplace", "STRREPLACE_", "sbot_stringreplace_"),
            Tuple.Create("sbot_excel_key_manager", "SBOT_EXCEL_", "sbot_excel_key_manager_")
        };
    }

    private List<Tuple<string, object>> ReadAllGlobalVariablesSafe(bool persisted)
    {
        var result = new List<Tuple<string, object>>();
        try
        {
            MethodInfo mi = CPH.GetType().GetMethod("GetGlobalVarValues", new Type[] { typeof(bool) });
            if (mi == null) return result;
            object rawList = mi.Invoke(CPH, new object[] { persisted });
            var enumerable = rawList as System.Collections.IEnumerable;
            if (enumerable == null) return result;
            foreach (object item in enumerable)
            {
                if (item == null) continue;
                Type t = item.GetType();
                PropertyInfo pName = t.GetProperty("VariableName") ?? t.GetProperty("Name") ?? t.GetProperty("Key");
                PropertyInfo pVal = t.GetProperty("Value");
                if (pName == null) continue;
                string k = pName.GetValue(item, null) as string;
                object v = pVal != null ? pVal.GetValue(item, null) : null;
                if (!string.IsNullOrWhiteSpace(k))
                    result.Add(Tuple.Create(k.Trim(), v));
            }
        }
        catch { }
        return result;
    }

    private string GetGlobalStringWithLegacyFallback(string repo, string varName)
    {
        if (string.IsNullOrWhiteSpace(varName)) return "";
        string val = GetGlobalStringRaw(varName);
        if (!string.IsNullOrWhiteSpace(val)) return val;

        // Fallback to legacy key if plugin hasn't been updated to sbot_<plugin>_* yet
        if (string.Equals(varName, "sbot_bankheist_language", StringComparison.OrdinalIgnoreCase))
            return GetGlobalStringRaw("heistLanguage");

        List<Tuple<string, string, string>> rules = GetLegacyGlobalVarPrefixRules();
        for (int i = 0; i < rules.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(repo) && !string.Equals(rules[i].Item1, repo, StringComparison.OrdinalIgnoreCase))
                continue;
            string legacyPrefix = rules[i].Item2;
            string newPrefix = rules[i].Item3;
            if (varName.StartsWith(newPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string legacyKey = legacyPrefix + varName.Substring(newPrefix.Length);
                if (!string.Equals(legacyKey, varName, StringComparison.Ordinal))
                {
                    string legacyVal = GetGlobalStringRaw(legacyKey);
                    if (!string.IsNullOrWhiteSpace(legacyVal)) return legacyVal;
                }
            }
        }
        return "";
    }

    private List<LegacyVarMigrationItem> ScanLegacyGlobalVariables()
    {
        var items = new List<LegacyVarMigrationItem>();
        List<Tuple<string, object>> allVars = ReadAllGlobalVariablesSafe(true);
        if (allVars.Count == 0) return items;

        var existingKeysExact = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < allVars.Count; i++) existingKeysExact.Add(allVars[i].Item1);

        List<Tuple<string, string, string>> rules = GetLegacyGlobalVarPrefixRules();
        var zeldaHudLegacyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bitsCount", "bitsLast", "magicBarValue", "magicBarMaxValue", "magicBarText",
            "naviTrigger", "subCount", "subMaxCount", "subMaxHeartColumns", "subMaxHeartRows"
        };

        for (int i = 0; i < allVars.Count; i++)
        {
            string key = allVars[i].Item1;
            object val = allVars[i].Item2;
            if (IsProtectedCurrencyOrPointsVar(key)) continue;

            // 0. Repair corrupted repeated 'sbot_excel_key_manager_key_manager_...' keys
            if (key.StartsWith("sbot_excel_key_manager_key_manager_", StringComparison.OrdinalIgnoreCase))
            {
                string rest = key.Substring("sbot_excel_key_manager_".Length);
                while (rest.StartsWith("key_manager_", StringComparison.OrdinalIgnoreCase))
                    rest = rest.Substring("key_manager_".Length);
                if (!string.IsNullOrWhiteSpace(rest))
                {
                    string repairedKey = "sbot_excel_key_manager_" + rest;
                    items.Add(new LegacyVarMigrationItem
                    {
                        Repo = "sbot_excel_key_manager",
                        OldKey = key,
                        NewKey = repairedKey,
                        Value = val,
                        TargetAlreadyExists = existingKeysExact.Contains(repairedKey)
                    });
                    continue;
                }
            }

            // 1. Skip keys that already have an exact unified sbot_<plugin>_ prefix
            // (prevents shorter legacy prefixes like SBOT_EXCEL_ from matching sbot_excel_key_manager_*)
            bool alreadyUnified = false;
            for (int ri = 0; ri < rules.Count; ri++)
            {
                if (key.StartsWith(rules[ri].Item3, StringComparison.Ordinal))
                {
                    alreadyUnified = true;
                    break;
                }
            }
            if (alreadyUnified) continue;

            // 2. Special legacy keys without standard prefix
            if (string.Equals(key, "heistLanguage", StringComparison.OrdinalIgnoreCase))
            {
                string nk = "sbot_bankheist_language";
                items.Add(new LegacyVarMigrationItem
                {
                    Repo = "sbot_bankheist",
                    OldKey = key,
                    NewKey = nk,
                    Value = val,
                    TargetAlreadyExists = existingKeysExact.Contains(nk)
                });
                continue;
            }
            if (string.Equals(key, "heistWordPoints", StringComparison.OrdinalIgnoreCase))
            {
                string nk = "sbot_bankheist_word_points";
                items.Add(new LegacyVarMigrationItem
                {
                    Repo = "sbot_bankheist",
                    OldKey = key,
                    NewKey = nk,
                    Value = val,
                    TargetAlreadyExists = existingKeysExact.Contains(nk)
                });
                continue;
            }
            if (key.StartsWith("PENDING_DELETE_", StringComparison.OrdinalIgnoreCase))
            {
                string suffix = key.Substring("PENDING_DELETE_".Length);
                if (!string.IsNullOrWhiteSpace(suffix))
                {
                    string nk = "sbot_counter_pending_delete_" + suffix;
                    items.Add(new LegacyVarMigrationItem
                    {
                        Repo = "sbot_counter",
                        OldKey = key,
                        NewKey = nk,
                        Value = val,
                        TargetAlreadyExists = existingKeysExact.Contains(nk)
                    });
                }
                continue;
            }
            if (key.StartsWith("leaderboard_", StringComparison.OrdinalIgnoreCase))
            {
                string suffix = key.Substring("leaderboard_".Length);
                if (!string.IsNullOrWhiteSpace(suffix))
                {
                    string nk = "sbot_multirank_leaderboard_" + suffix;
                    items.Add(new LegacyVarMigrationItem
                    {
                        Repo = "sbot_multirank",
                        OldKey = key,
                        NewKey = nk,
                        Value = val,
                        TargetAlreadyExists = existingKeysExact.Contains(nk)
                    });
                }
                continue;
            }
            if (zeldaHudLegacyKeys.Contains(key))
            {
                string nk = "sbot_overlay_zelda_" + key;
                items.Add(new LegacyVarMigrationItem
                {
                    Repo = "sbot_overlay_zelda",
                    OldKey = key,
                    NewKey = nk,
                    Value = val,
                    TargetAlreadyExists = existingKeysExact.Contains(nk)
                });
                continue;
            }

            // 3. Standard legacy prefix rules (case-sensitive output check so SBOT_COUNTER_* -> sbot_counter_* migrates)
            for (int ri = 0; ri < rules.Count; ri++)
            {
                string legacyPrefix = rules[ri].Item2;
                string newPrefix = rules[ri].Item3;
                if (key.StartsWith(legacyPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string suffix = key.Substring(legacyPrefix.Length);
                    if (string.IsNullOrWhiteSpace(suffix)) break;
                    string newKey = newPrefix + suffix;
                    if (!string.Equals(key, newKey, StringComparison.Ordinal))
                    {
                        items.Add(new LegacyVarMigrationItem
                        {
                            Repo = rules[ri].Item1,
                            OldKey = key,
                            NewKey = newKey,
                            Value = val,
                            TargetAlreadyExists = existingKeysExact.Contains(newKey)
                        });
                    }
                    break;
                }
            }
        }
        return items;
    }

    private bool MigrateLegacyGlobalVariables(bool removeOldKeys, out string backupPath, out string summary)
    {
        backupPath = "";
        summary = "";
        List<LegacyVarMigrationItem> items = ScanLegacyGlobalVariables();
        if (items.Count == 0)
        {
            summary = "Keine Legacy-Global-Variablen zur Migration gefunden.";
            return true;
        }

        try
        {
            // 1. Write JSON backup before touching any global variable
            string bakDir = GetPluginBackupsDir(GitHubRepoName);
            Directory.CreateDirectory(bakDir);
            backupPath = Path.Combine(bakDir, "global_var_migration_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".json");
            AtomicWriteUtf8(backupPath, JsonConvert.SerializeObject(items, Formatting.Indented));

            int migrated = 0;
            int skippedExisting = 0;
            int removedOld = 0;
            for (int i = 0; i < items.Count; i++)
            {
                LegacyVarMigrationItem it = items[i];
                if (IsProtectedCurrencyOrPointsVar(it.OldKey) || IsProtectedCurrencyOrPointsVar(it.NewKey)) continue;

                bool caseOnlyRename = string.Equals(it.OldKey, it.NewKey, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(it.OldKey, it.NewKey, StringComparison.Ordinal);

                if (caseOnlyRename)
                {
                    if (removeOldKeys)
                    {
                        try { CPH.UnsetGlobalVar(it.OldKey, true); removedOld++; } catch { }
                    }
                    CPH.SetGlobalVar(it.NewKey, it.Value ?? "", true);
                    migrated++;
                    continue;
                }

                if (!it.TargetAlreadyExists)
                {
                    CPH.SetGlobalVar(it.NewKey, it.Value ?? "", true);
                    migrated++;
                }
                else
                {
                    skippedExisting++;
                }

                if (removeOldKeys)
                {
                    try { CPH.UnsetGlobalVar(it.OldKey, true); removedOld++; } catch { }
                }
            }

            summary = "Migration abgeschlossen: " + migrated + " kopiert, " + skippedExisting + " bereits vorhanden"
                + (removeOldKeys ? (", " + removedOld + " alte Keys entfernt") : " (alte Keys zur Sicherheit behalten)")
                + ".\nBackup: " + FormatChatSafePath(backupPath);
            CPH.LogInfo($"{LogTag} {summary}");
            return true;
        }
        catch (Exception ex)
        {
            summary = "Migration fehlgeschlagen: " + SanitizeLogText(ex.Message);
            CPH.LogError($"{LogTag} MigrateLegacyGlobalVariables error: {summary}");
            return false;
        }
    }

    private PluginUninstallPlan BuildPluginUninstallPlan(PluginRuntimeItem item)
    {
        var plan = new PluginUninstallPlan();
        if (item == null || item.Entry == null || string.IsNullOrWhiteSpace(item.Entry.Repo))
            return plan;

        string repo = item.Entry.Repo.Trim();
        plan.Repo = repo;
        plan.PluginName = string.IsNullOrWhiteSpace(item.Entry.Name) ? repo : item.Entry.Name;
        plan.PluginDir = GetPluginBaseDir(repo);

        var actionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actionGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var commandIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var commandNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queueIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var globalKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var userVarKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Standard group prefix per sbot_* naming convention
        actionGroups.Add("[" + repo + "]");

        // 1. Parse latest local import.sb if present to get exact GUIDs & names
        string sbPath = FindLatestLocalImportSb(repo);
        if (!string.IsNullOrEmpty(sbPath) && File.Exists(sbPath))
        {
            plan.HasLocalImportSb = true;
            plan.LocalImportSbPath = sbPath;
            try
            {
                string b64 = File.ReadAllText(sbPath, Encoding.UTF8).Trim();
                byte[] raw = Convert.FromBase64String(b64);
                if (raw.Length >= 10 && raw[0] == 'S' && raw[1] == 'B' && raw[2] == 'A' && raw[3] == 'E')
                {
                    using (var ms = new MemoryStream(raw, 4, raw.Length - 4))
                    using (var gz = new GZipStream(ms, CompressionMode.Decompress))
                    using (var outMs = new MemoryStream())
                    {
                        byte[] buf = new byte[8192];
                        int r; int tot = 0;
                        while ((r = gz.Read(buf, 0, buf.Length)) > 0)
                        {
                            tot += r;
                            if (tot > MaxImportDecompressedBytes) break;
                            outMs.Write(buf, 0, r);
                        }
                        string json = Encoding.UTF8.GetString(outMs.ToArray());
                        JObject root = JObject.Parse(json);
                        JToken data = root["data"];
                        if (data != null)
                        {
                            string expectedGroupPrefix = "[" + repo + "]";
                            string selfCenterGroupPrefix = "[" + GitHubRepoName + "]";
                            if (data["actions"] is JArray actions)
                            {
                                foreach (JToken a in actions)
                                {
                                    string id = a["id"] != null ? (a["id"].Value<string>() ?? "").Trim() : "";
                                    string nm = a["name"] != null ? (a["name"].Value<string>() ?? "").Trim() : "";
                                    string grp = a["group"] != null ? (a["group"].Value<string>() ?? "").Trim() : "";
                                    bool isSelfProtected = grp.StartsWith(selfCenterGroupPrefix, StringComparison.OrdinalIgnoreCase)
                                        || nm.StartsWith(selfCenterGroupPrefix, StringComparison.OrdinalIgnoreCase);
                                    bool matchesRepoScope = !string.IsNullOrEmpty(grp)
                                        && grp.StartsWith(expectedGroupPrefix, StringComparison.OrdinalIgnoreCase);
                                    if (isSelfProtected || !matchesRepoScope)
                                    {
                                        plan.SkippedForeignEntries++;
                                        continue;
                                    }
                                    if (!string.IsNullOrEmpty(id)) actionIds.Add(id);
                                    if (!string.IsNullOrEmpty(nm)) actionNames.Add(nm);
                                    if (!string.IsNullOrEmpty(grp)) actionGroups.Add(grp);
                                }
                            }
                            if (data["commands"] is JArray commands)
                            {
                                foreach (JToken c in commands)
                                {
                                    string id = c["id"] != null ? (c["id"].Value<string>() ?? "").Trim() : "";
                                    string nm = c["name"] != null ? (c["name"].Value<string>() ?? "").Trim() : "";
                                    string grp = c["group"] != null ? (c["group"].Value<string>() ?? "").Trim() : "";
                                    bool isSelfProtected = grp.StartsWith(selfCenterGroupPrefix, StringComparison.OrdinalIgnoreCase)
                                        || nm.StartsWith(selfCenterGroupPrefix, StringComparison.OrdinalIgnoreCase);
                                    bool matchesRepoScope = string.IsNullOrEmpty(grp)
                                        ? nm.StartsWith(expectedGroupPrefix, StringComparison.OrdinalIgnoreCase)
                                        : grp.StartsWith(expectedGroupPrefix, StringComparison.OrdinalIgnoreCase);
                                    if (isSelfProtected || !matchesRepoScope)
                                    {
                                        plan.SkippedForeignEntries++;
                                        continue;
                                    }
                                    if (!string.IsNullOrEmpty(id)) commandIds.Add(id);
                                    if (!string.IsNullOrEmpty(nm)) commandNames.Add(nm);
                                }
                            }
                            if (data["timers"] is JArray timers)
                            {
                                foreach (JToken tm in timers)
                                {
                                    string id = tm["id"] != null ? (tm["id"].Value<string>() ?? "").Trim() : "";
                                    string nm = tm["name"] != null ? (tm["name"].Value<string>() ?? "").Trim() : "";
                                    bool isSelfProtected = nm.StartsWith(selfCenterGroupPrefix, StringComparison.OrdinalIgnoreCase);
                                    bool matchesRepoScope = nm.StartsWith(expectedGroupPrefix, StringComparison.OrdinalIgnoreCase)
                                        || nm.IndexOf(repo, StringComparison.OrdinalIgnoreCase) >= 0;
                                    if (isSelfProtected || !matchesRepoScope)
                                    {
                                        plan.SkippedForeignEntries++;
                                        continue;
                                    }
                                    if (!string.IsNullOrEmpty(id)) timerIds.Add(id);
                                    if (!string.IsNullOrEmpty(nm)) timerNames.Add(nm);
                                }
                            }
                            if (data["queues"] is JArray queues)
                            {
                                foreach (JToken q in queues)
                                {
                                    string id = q["id"] != null ? (q["id"].Value<string>() ?? "").Trim() : "";
                                    string nm = q["name"] != null ? (q["name"].Value<string>() ?? "").Trim() : "";
                                    bool isSelfProtected = nm.StartsWith(selfCenterGroupPrefix, StringComparison.OrdinalIgnoreCase);
                                    bool matchesRepoScope = !string.IsNullOrEmpty(nm)
                                        && (nm.StartsWith(expectedGroupPrefix, StringComparison.OrdinalIgnoreCase)
                                            || nm.IndexOf(repo, StringComparison.OrdinalIgnoreCase) >= 0);
                                    if (isSelfProtected || !matchesRepoScope)
                                    {
                                        plan.SkippedForeignEntries++;
                                        continue;
                                    }
                                    if (!string.IsNullOrEmpty(id)) queueIds.Add(id);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // 2. Collect Global Variables belonging to this plugin (manifest vars + unified + legacy prefixes)
        PluginCatalogEntry e = item.Entry;
        string[] explicitVars = new string[] { e.ScriptVersionVar, e.UpdateChannelVar, e.InstalledDevShaVar, e.LanguageVar };
        for (int i = 0; i < explicitVars.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(explicitVars[i]) && !IsProtectedCurrencyOrPointsVar(explicitVars[i])
                && explicitVars[i].Trim().StartsWith(repo + "_", StringComparison.OrdinalIgnoreCase))
                globalKeys.Add(explicitVars[i].Trim());
        }

        var matchPrefixes = new List<string>();
        matchPrefixes.Add(repo + "_");
        List<Tuple<string, string, string>> prefixRules = GetLegacyGlobalVarPrefixRules();
        for (int i = 0; i < prefixRules.Count; i++)
        {
            if (string.Equals(prefixRules[i].Item1, repo, StringComparison.OrdinalIgnoreCase))
            {
                matchPrefixes.Add(prefixRules[i].Item2);
                matchPrefixes.Add(prefixRules[i].Item3);
            }
        }

        bool[] persistedModes = new bool[] { true, false };
        for (int pm = 0; pm < persistedModes.Length; pm++)
        {
            List<Tuple<string, object>> liveVars = ReadAllGlobalVariablesSafe(persistedModes[pm]);
            for (int vi = 0; vi < liveVars.Count; vi++)
            {
                string k = liveVars[vi].Item1;
                if (IsProtectedCurrencyOrPointsVar(k)) continue;
                for (int pi = 0; pi < matchPrefixes.Count; pi++)
                {
                    if (k.StartsWith(matchPrefixes[pi], StringComparison.OrdinalIgnoreCase))
                    {
                        globalKeys.Add(k);
                        break;
                    }
                }
            }
        }

        // 3. Collect declared technical UserVars (strictly excluding protected points/currency vars)
        if (e.Vars != null && e.Vars.UserVars != null)
        {
            for (int ui = 0; ui < e.Vars.UserVars.Count; ui++)
            {
                string uk = (e.Vars.UserVars[ui] ?? "").Trim();
                if (!string.IsNullOrEmpty(uk) && !IsProtectedCurrencyOrPointsVar(uk))
                    userVarKeys.Add(uk);
            }
        }

        plan.ActionIds = new List<string>(actionIds);
        plan.ActionNames = new List<string>(actionNames);
        plan.ActionGroups = new List<string>(actionGroups);
        plan.CommandIds = new List<string>(commandIds);
        plan.CommandNames = new List<string>(commandNames);
        plan.TimerIds = new List<string>(timerIds);
        plan.TimerNames = new List<string>(timerNames);
        plan.QueueIds = new List<string>(queueIds);
        plan.GlobalVarKeys = new List<string>(globalKeys);
        plan.UserVarKeys = new List<string>(userVarKeys);
        return plan;
    }

    private static bool DeletePluginFolderSafe(string repo, out string error)
    {
        error = "";
        string cleanRepo = (repo ?? "").Trim();
        if (string.IsNullOrEmpty(cleanRepo) || !StrictRepoNameRegex.IsMatch(cleanRepo))
        {
            error = "Ungültiger Plugin-Ordnername.";
            return false;
        }
        if (string.Equals(cleanRepo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
        {
            error = "Plugin Center kann sich nicht selbst löschen.";
            return false;
        }

        string pluginsRoot = Path.GetFullPath(Path.Combine(GetStreamerBotRootDir(), PluginsRootFolderName));
        if (!pluginsRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            pluginsRoot += Path.DirectorySeparatorChar;
        string targetDir = Path.GetFullPath(GetPluginBaseDir(cleanRepo));

        if (!targetDir.StartsWith(pluginsRoot, StringComparison.OrdinalIgnoreCase) || string.Equals(targetDir, pluginsRoot, StringComparison.OrdinalIgnoreCase))
        {
            error = "Sicherheitsblock: Zielpfad liegt außerhalb von plugins\\.";
            return false;
        }

        try
        {
            if (Directory.Exists(targetDir))
                Directory.Delete(targetDir, true);
            return true;
        }
        catch (Exception ex)
        {
            error = "Ordner konnte nicht vollständig gelöscht werden: " + SanitizeLogText(ex.Message);
            return false;
        }
    }

    private static bool LaunchPostExitCleanupHelper(PluginUninstallPlan plan, bool autoRestart, out string scriptPath, out string error)
    {
        scriptPath = "";
        error = "";
        try
        {
            string sbRoot = GetStreamerBotRootDir();
            int pid = Process.GetCurrentProcess().Id;
            string token = Guid.NewGuid().ToString("N");
            string planPath = Path.Combine(Path.GetTempPath(), "sbot_uninstall_plan_" + token + ".json");
            scriptPath = Path.Combine(Path.GetTempPath(), "sbot_uninstall_helper_" + token + ".ps1");

            var helperPayload = new
            {
                repo = plan.Repo,
                groupPrefix = "[" + plan.Repo + "]",
                actionIds = plan.ActionIds,
                actionGroups = plan.ActionGroups,
                commandIds = plan.CommandIds,
                timerIds = plan.TimerIds,
                queueIds = plan.QueueIds
            };
            AtomicWriteUtf8(planPath, JsonConvert.SerializeObject(helperPayload, Formatting.Indented));

            string psCode =
@"param([int]$SbPid, [string]$SbRoot, [string]$PlanJson, [int]$AutoRestart)
$ErrorActionPreference = 'SilentlyContinue'
for ($w = 0; $w -lt 600; $w++) {
    $p = Get-Process -Id $SbPid -ErrorAction SilentlyContinue
    if (-not $p) { break }
    Start-Sleep -Milliseconds 500
}
Start-Sleep -Milliseconds 800
if (-not (Test-Path $PlanJson)) { exit 0 }
$plan = Get-Content $PlanJson -Raw -Encoding UTF8 | ConvertFrom-Json
$dataDir = Join-Path $SbRoot 'data'
if (Test-Path $dataDir) {
    $ts = (Get-Date).ToUniversalTime().ToString('yyyyMMdd_HHmmss')
    $bakDir = Join-Path (Join-Path $dataDir 'backups') ('uninstall_' + $plan.repo + '_' + $ts)
    New-Item -ItemType Directory -Path $bakDir -Force | Out-Null
    foreach ($f in @('actions.json','commands.json','timers.json','queues.json','settings.json')) {
        $fp = Join-Path $dataDir $f
        if (Test-Path $fp) { Copy-Item $fp (Join-Path $bakDir $f) -Force }
    }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $aIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($x in $plan.actionIds) { [void]$aIds.Add($x) }
    $cIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($x in $plan.commandIds) { [void]$cIds.Add($x) }
    $tIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($x in $plan.timerIds) { [void]$tIds.Add($x) }
    $qIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($x in $plan.queueIds) { [void]$qIds.Add($x) }
    $gPrefix = [string]$plan.groupPrefix

    $actFile = Join-Path $dataDir 'actions.json'
    if (Test-Path $actFile) {
        $j = [System.IO.File]::ReadAllText($actFile, $utf8) | ConvertFrom-Json
        if ($j.actions) {
            $j.actions = @($j.actions | Where-Object {
                $idMatch = $_.id -and $aIds.Contains([string]$_.id)
                $grpMatch = $_.group -and ([string]$_.group).StartsWith($gPrefix, [System.StringComparison]::OrdinalIgnoreCase)
                -not ($idMatch -or $grpMatch)
            })
        }
        if ($j.queues) {
            $j.queues = @($j.queues | Where-Object { -not ($_.id -and $qIds.Contains([string]$_.id)) })
        }
        [System.IO.File]::WriteAllText($actFile, ($j | ConvertTo-Json -Depth 32), $utf8)
    }
    $cmdFile = Join-Path $dataDir 'commands.json'
    if (Test-Path $cmdFile) {
        $j = [System.IO.File]::ReadAllText($cmdFile, $utf8) | ConvertFrom-Json
        if ($j.commands) {
            $j.commands = @($j.commands | Where-Object {
                $idMatch = $_.id -and $cIds.Contains([string]$_.id)
                $grpMatch = $_.group -and ([string]$_.group).StartsWith($gPrefix, [System.StringComparison]::OrdinalIgnoreCase)
                -not ($idMatch -or $grpMatch)
            })
            [System.IO.File]::WriteAllText($cmdFile, ($j | ConvertTo-Json -Depth 32), $utf8)
        }
    }
    $tmrFile = Join-Path $dataDir 'timers.json'
    if (Test-Path $tmrFile) {
        $j = [System.IO.File]::ReadAllText($tmrFile, $utf8) | ConvertFrom-Json
        if ($j.timers) {
            $j.timers = @($j.timers | Where-Object { -not ($_.id -and $tIds.Contains([string]$_.id)) })
            [System.IO.File]::WriteAllText($tmrFile, ($j | ConvertTo-Json -Depth 32), $utf8)
        }
    }
}
Remove-Item $PlanJson -Force -ErrorAction SilentlyContinue
if ($AutoRestart -eq 1) {
    $exe = Join-Path $SbRoot 'Streamer.bot.exe'
    if (Test-Path $exe) { Start-Process -FilePath $exe -WorkingDirectory $SbRoot }
}
Remove-Item $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
";
            AtomicWriteUtf8(scriptPath, psCode);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\" -SbPid " + pid + " -SbRoot \"" + sbRoot.TrimEnd('\\') + "\" -PlanJson \"" + planPath + "\" -AutoRestart " + (autoRestart ? "1" : "0"),
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            error = SanitizeLogText(ex.Message);
            return false;
        }
    }

    private bool ExecutePluginUninstall(PluginUninstallPlan plan, bool deletePluginFolder, string effectiveCleanupMode, bool deleteUserVars, out bool shouldCloseStreamerBot, out string summary)
    {
        shouldCloseStreamerBot = false;
        summary = "";
        if (plan == null || string.IsNullOrWhiteSpace(plan.Repo))
        {
            summary = "Ungültiger Deinstallationsplan.";
            return false;
        }
        if (string.Equals(plan.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
        {
            summary = "Plugin Center kann nicht über sich selbst deinstalliert werden.";
            return false;
        }

        var sb = new StringBuilder();
        int unsetGlobals = 0;
        int unsetUserVars = 0;
        int disabledActions = 0;
        int disabledTimers = 0;

        // 1. Unset all identified plugin Global Variables (persisted + temporary)
        for (int i = 0; i < plan.GlobalVarKeys.Count; i++)
        {
            string k = plan.GlobalVarKeys[i];
            if (IsProtectedCurrencyOrPointsVar(k)) continue;
            try { CPH.UnsetGlobalVar(k, true); unsetGlobals++; } catch { }
            try { CPH.UnsetGlobalVar(k, false); } catch { }
        }

        // 2. Danger Zone: optionally unset declared technical UserVars (never points/currency!)
        if (deleteUserVars && plan.UserVarKeys.Count > 0)
        {
            MethodInfo unsetAll = CPH.GetType().GetMethod("UnsetAllUsersVar", new Type[] { typeof(string), typeof(bool) });
            if (unsetAll != null)
            {
                for (int i = 0; i < plan.UserVarKeys.Count; i++)
                {
                    string uk = plan.UserVarKeys[i];
                    if (IsProtectedCurrencyOrPointsVar(uk)) continue;
                    try { unsetAll.Invoke(CPH, new object[] { uk, true }); unsetUserVars++; } catch { }
                    try { unsetAll.Invoke(CPH, new object[] { uk, false }); } catch { }
                }
            }
        }

        // 3. Disable plugin actions & timers immediately so nothing triggers anymore
        MethodInfo disAct = CPH.GetType().GetMethod("DisableAction", new Type[] { typeof(string) });
        if (disAct != null)
        {
            for (int i = 0; i < plan.ActionNames.Count; i++)
            {
                try { disAct.Invoke(CPH, new object[] { plan.ActionNames[i] }); disabledActions++; } catch { }
            }
        }
        MethodInfo disTmr = CPH.GetType().GetMethod("DisableTimer", new Type[] { typeof(string) });
        if (disTmr != null)
        {
            for (int i = 0; i < plan.TimerNames.Count; i++)
            {
                try { disTmr.Invoke(CPH, new object[] { plan.TimerNames[i] }); disabledTimers++; } catch { }
            }
        }

        sb.AppendLine("✅ Global Variables entfernt: " + unsetGlobals);
        if (deleteUserVars) sb.AppendLine("⚠️ User-Variablen entfernt: " + unsetUserVars + " (Währungen/Points geschützt)");
        if (disabledActions > 0 || disabledTimers > 0)
            sb.AppendLine("⏸️ Sofort deaktiviert: " + disabledActions + " Action(s), " + disabledTimers + " Timer");

        // 4. Launch Post-Exit Cleanup Helper for Actions/Commands/Timers/Queues
        if (effectiveCleanupMode == "auto_restart" || effectiveCleanupMode == "wait_exit")
        {
            bool autoRestart = (effectiveCleanupMode == "auto_restart");
            if (LaunchPostExitCleanupHelper(plan, autoRestart, out _, out string helperErr))
            {
                shouldCloseStreamerBot = autoRestart;
                sb.AppendLine(autoRestart
                    ? "🔄 Post-Exit-Helper aktiv: Streamer.bot wird beendet, Backup angelegt, Actions/Commands/Timers entfernt und neu gestartet."
                    : "⏳ Post-Exit-Helper wartet im Hintergrund, bis du Streamer.bot beendest (legt dann Backup an und entfernt Actions/Commands/Timers).");
            }
            else
            {
                sb.AppendLine("⚠️ Post-Exit-Helper konnte nicht gestartet werden: " + helperErr);
            }
        }
        else
        {
            sb.AppendLine("ℹ️ Manueller Modus: Bitte in Streamer.bot die Gruppe(n) [" + plan.Repo + "] ... per Rechtsklick löschen.");
        }

        // 5. Mode 1 vs Mode 2: Delete or keep plugins\<repo>\ folder
        if (deletePluginFolder)
        {
            if (DeletePluginFolderSafe(plan.Repo, out string delErr))
                sb.AppendLine("🔥 Plugin-Ordner vollständig gelöscht: plugins\\" + plan.Repo);
            else
                sb.AppendLine("⚠️ " + delErr);
        }
        else
        {
            sb.AppendLine("📁 Plugin-Ordner behalten (plugins\\" + plan.Repo + ") — Reinstallation ohne Download möglich.");
        }

        lock (CacheLock) { RemoteStatusCache.Clear(); }
        summary = sb.ToString().TrimEnd();
        CPH.LogInfo($"{LogTag} Uninstall {plan.Repo} (deleteFolder={deletePluginFolder}, mode={effectiveCleanupMode}): {summary}");
        return true;
    }

    private void CheckPluginRemoteStatus(PluginRuntimeItem item, string channel, bool forceRefresh, int cacheMinutes)
    {
        if (item == null || item.Entry == null || string.IsNullOrWhiteSpace(item.Entry.Repo))
            return;

        string owner = item.Entry.GetEffectiveOwner();
        string repo = item.Entry.Repo.Trim();
        string normChan = NormalizeChannel(channel);
        string cacheKey = owner + "/" + repo + "|" + normChan;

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

        string authToken = ResolveTokenForRepo(repo, out string tokenSource, owner);
        item.TokenSource = tokenSource;

        var fresh = new RemoteCheckCacheEntry
        {
            CheckedUtc = DateTime.UtcNow,
            Channel = normChan,
            ReleaseUrl = "https://github.com/" + owner + "/" + repo
        };

        try
        {
            if (normChan == "dev")
            {
                string devBranch = item.Entry.GetDevBranch();
                string url = string.Format(CultureInfo.InvariantCulture, GitHubDevCommitTemplate, owner, repo, devBranch);
                string body = HttpGetStringStrict(url, MaxReleaseJsonBytes, HttpTimeoutMs, authToken);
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
                fresh.ReleaseUrl = "https://github.com/" + owner + "/" + repo + "/tree/" + devBranch;
            }
            else
            {
                string url = string.Format(CultureInfo.InvariantCulture, GitHubLatestReleaseTemplate, owner, repo);
                string body = HttpGetStringStrict(url, MaxReleaseJsonBytes, HttpTimeoutMs, authToken);
                JObject obj = JObject.Parse(body);
                string tag = obj["tag_name"] != null ? obj["tag_name"].Value<string>() : "";
                if (string.IsNullOrWhiteSpace(tag) || !StrictTagNameRegex.IsMatch(tag.Trim()))
                    throw new Exception("Kein gültiges Stable-Release gefunden.");
                fresh.TagOrRef = tag.Trim();
                fresh.RemoteVersion = "v" + CleanVersionString(tag.Trim());
                string htmlUrl = obj["html_url"] != null ? obj["html_url"].Value<string>() : "";
                fresh.ReleaseUrl = ValidateReleaseUrl(htmlUrl, owner, repo);
            }
        }
        catch (WebException wex)
        {
            HttpWebResponse hresp = wex.Response as HttpWebResponse;
            int code = hresp != null ? (int)hresp.StatusCode : 0;
            if ((code == 401 || code == 403 || code == 404) && item.IsPrivate && string.IsNullOrEmpty(authToken))
                fresh.ErrorMessage = "🔒 Privates Repo — Token fehlt (plugins\\" + repo + "\\data\\github_token.txt oder Center-Token)";
            else if ((code == 401 || code == 403) && item.IsPrivate)
                fresh.ErrorMessage = "🔒 Kein Zugriff (HTTP " + code + ") — Token-Rechte prüfen (" + tokenSource + ")";
            else if (code == 404 && normChan == "stable")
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

            // 2. Update plugin Global Variable (always enforce exact lowercase sbot_<repo>_* prefix)
            string chanVar = CanonicalizePluginGlobalVar(repo, entry.UpdateChannelVar, "update_channel");
            if (!string.IsNullOrWhiteSpace(chanVar))
                CPH.SetGlobalVar(chanVar, normChan, true);

            // 3. Invalidate cached remote status for this plugin
            string owner = entry.GetEffectiveOwner();
            lock (CacheLock)
            {
                RemoteStatusCache.Remove(owner + "/" + repo + "|stable");
                RemoteStatusCache.Remove(owner + "/" + repo + "|dev");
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
        list.Sort(delegate (PluginCatalogEntry a, PluginCatalogEntry b)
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
                    langVar = CanonicalizePluginGlobalVar(repo, langVar, "language");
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

    private string FindInstalledThemeDirectory(PluginCatalogEntry entry, out string themeVersion)
    {
        themeVersion = "";
        if (entry == null) return "";
        string hostRepo = entry.GetThemeHostRepo();
        string themesRoot = Path.Combine(GetPluginBaseDir(hostRepo), ThemesFolderName);
        if (!Directory.Exists(themesRoot)) return "";

        string expectedFullRepo = (entry.GetEffectiveOwner() + "/" + (entry.Repo ?? "").Trim()).ToLowerInvariant();
        string expectedRepoOnly = (entry.Repo ?? "").Trim().ToLowerInvariant();
        string suffixFallback = expectedRepoOnly.StartsWith(hostRepo.ToLowerInvariant() + "_", StringComparison.Ordinal)
            ? expectedRepoOnly.Substring(hostRepo.Length + 1)
            : "";

        string[] dirs = Directory.GetDirectories(themesRoot);
        for (int i = 0; i < dirs.Length; i++)
        {
            string mfPath = Path.Combine(dirs[i], ThemeManifestFileName);
            if (!File.Exists(mfPath)) continue;
            try
            {
                JObject obj = JObject.Parse(File.ReadAllText(mfPath, Encoding.UTF8));
                string repoVal = (obj["repo"] != null ? obj["repo"].ToString() : "").Trim().ToLowerInvariant();
                string idVal = (obj["id"] != null ? obj["id"].ToString() : "").Trim().ToLowerInvariant();
                string dirName = Path.GetFileName(dirs[i]).Trim().ToLowerInvariant();
                bool match = (!string.IsNullOrEmpty(repoVal) && (repoVal == expectedFullRepo || repoVal == expectedRepoOnly))
                    || (!string.IsNullOrEmpty(suffixFallback) && (idVal == suffixFallback || dirName == suffixFallback));
                if (match)
                {
                    themeVersion = obj["version"] != null ? obj["version"].ToString().Trim() : "";
                    return dirs[i];
                }
            }
            catch { }
        }
        return "";
    }

    private static void ExtractThemeZipViaReflection(byte[] zipBytes, string extractRoot, long maxExtractedBytes)
    {
        // Runtime-Auflösung von System.IO.Compression.ZipArchive, damit keine extra Assembly-Referenz in Streamer.bot nötig ist
        Type zipArchiveType = Type.GetType("System.IO.Compression.ZipArchive, System.IO.Compression", false)
            ?? Type.GetType("System.IO.Compression.ZipArchive, System.IO.Compression, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", false);
        Type zipModeType = Type.GetType("System.IO.Compression.ZipArchiveMode, System.IO.Compression", false)
            ?? Type.GetType("System.IO.Compression.ZipArchiveMode, System.IO.Compression, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", false);

        if (zipArchiveType == null || zipModeType == null)
        {
            try
            {
                Assembly asm = Assembly.Load("System.IO.Compression, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
                if (asm != null)
                {
                    zipArchiveType = asm.GetType("System.IO.Compression.ZipArchive", false);
                    zipModeType = asm.GetType("System.IO.Compression.ZipArchiveMode", false);
                }
            }
            catch { }
        }
        if (zipArchiveType == null || zipModeType == null)
            throw new Exception("System.IO.Compression.ZipArchive konnte nicht geladen werden.");

        object readMode = Enum.Parse(zipModeType, "Read");
        long totalExtracted = 0;

        using (var ms = new MemoryStream(zipBytes))
        {
            object archive = Activator.CreateInstance(zipArchiveType, new object[] { ms, readMode });
            try
            {
                PropertyInfo entriesProp = zipArchiveType.GetProperty("Entries");
                System.Collections.IEnumerable entries = entriesProp != null ? entriesProp.GetValue(archive, null) as System.Collections.IEnumerable : null;
                if (entries == null) return;

                foreach (object ze in entries)
                {
                    if (ze == null) continue;
                    Type zeType = ze.GetType();
                    string name = zeType.GetProperty("Name").GetValue(ze, null) as string;
                    if (string.IsNullOrEmpty(name)) continue; // directory entry

                    string fullName = zeType.GetProperty("FullName").GetValue(ze, null) as string ?? "";
                    string normalized = fullName.Replace('\\', '/').TrimStart('/');
                    int slashIdx = normalized.IndexOf('/');
                    if (slashIdx < 0 || slashIdx >= normalized.Length - 1) continue;
                    string relPath = normalized.Substring(slashIdx + 1);
                    if (relPath.StartsWith(".git/", StringComparison.OrdinalIgnoreCase) || relPath.StartsWith(".github/", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string destPath = Path.GetFullPath(Path.Combine(extractRoot, relPath.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destPath.StartsWith(extractRoot, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Unsicherer Pfad im Theme-Archiv blockiert.");

                    long entryLen = Convert.ToInt64(zeType.GetProperty("Length").GetValue(ze, null), CultureInfo.InvariantCulture);
                    totalExtracted += entryLen;
                    if (totalExtracted > maxExtractedBytes)
                        throw new Exception("Theme-Archiv überschreitet das maximale Entpack-Limit.");

                    string destDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                    using (Stream src = (Stream)zeType.GetMethod("Open", Type.EmptyTypes).Invoke(ze, null))
                    using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                        src.CopyTo(dst);
                }
            }
            finally
            {
                IDisposable disp = archive as IDisposable;
                if (disp != null) disp.Dispose();
            }
        }
    }

    private PackageDownloadResult DownloadThemePackage(PluginCatalogEntry entry, string channel, bool fullImport, bool forceDownload, PluginRuntimeItem state)
    {
        string owner = entry != null ? entry.GetEffectiveOwner() : GitHubRepoOwner;
        string repo = entry != null ? (entry.Repo ?? "").Trim() : "";
        string normChan = NormalizeChannel(channel);
        string hostRepo = entry != null ? entry.GetThemeHostRepo() : "sbot_overlay";

        var res = new PackageDownloadResult
        {
            RepoName = repo,
            Channel = normChan,
            FileName = "theme.zip"
        };

        if (string.IsNullOrWhiteSpace(repo) || !StrictRepoNameRegex.IsMatch(repo) || !StrictOwnerRegex.IsMatch(owner))
        {
            res.ErrorMessage = "Ungültiger Owner- oder Repository-Name.";
            return res;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "sbot_theme_" + Guid.NewGuid().ToString("N"));
        try
        {
            string authToken = ResolveTokenForRepo(repo, out _, owner);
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
            string zipUrl = string.Format(CultureInfo.InvariantCulture, GitHubZipballTemplate, owner, repo, Uri.EscapeDataString(gitRef));
            byte[] zipBytes = HttpGetBytesStrict(zipUrl, MaxThemeZipDownloadBytes, DownloadTimeoutMs, authToken);

            Directory.CreateDirectory(tempDir);
            string extractRoot = Path.GetFullPath(tempDir);
            if (!extractRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                extractRoot += Path.DirectorySeparatorChar;

            ExtractThemeZipViaReflection(zipBytes, extractRoot, MaxThemeZipExtractedBytes);

            string themeId = "";
            string extractedThemeJson = Path.Combine(tempDir, ThemeManifestFileName);
            if (File.Exists(extractedThemeJson))
            {
                JObject tj = JObject.Parse(File.ReadAllText(extractedThemeJson, Encoding.UTF8));
                themeId = (tj["id"] != null ? tj["id"].ToString() : "").Trim().ToLowerInvariant();
            }
            if (string.IsNullOrEmpty(themeId))
            {
                string lowRepo = repo.ToLowerInvariant();
                themeId = lowRepo.StartsWith(hostRepo.ToLowerInvariant() + "_", StringComparison.Ordinal)
                    ? lowRepo.Substring(hostRepo.Length + 1)
                    : lowRepo;
            }
            if (!Regex.IsMatch(themeId, @"^[a-z0-9][a-z0-9_-]{0,63}$"))
                throw new Exception("Ungültige Theme-ID in theme.json: " + themeId);

            string targetThemeDir = Path.Combine(Path.Combine(GetPluginBaseDir(hostRepo), ThemesFolderName), themeId);
            Directory.CreateDirectory(targetThemeDir);

            // Copy extracted files into plugins\<hostRepo>\themes\<themeId>
            string[] extractedFiles = Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories);
            for (int fi = 0; fi < extractedFiles.Length; fi++)
            {
                string rel = extractedFiles[fi].Substring(extractRoot.Length);
                string dstFile = Path.Combine(targetThemeDir, rel);
                string dstSubDir = Path.GetDirectoryName(dstFile);
                if (!string.IsNullOrEmpty(dstSubDir)) Directory.CreateDirectory(dstSubDir);
                File.Copy(extractedFiles[fi], dstFile, true);
            }

            // Cache plugin.catalog.json in plugin data dir if present
            string extractedCatalog = Path.Combine(tempDir, PluginManifestFileName);
            if (File.Exists(extractedCatalog))
            {
                try
                {
                    string mfPath = Path.Combine(GetPluginDataDir(repo, owner), PluginManifestFileName);
                    AtomicWriteUtf8(mfPath, File.ReadAllText(extractedCatalog, Encoding.UTF8));
                }
                catch { }
            }

            SyncPluginPostDownloadState(entry, checkItem, normChan);

            res.Success = true;
            res.FilePath = targetThemeDir;
            res.PayloadText = "";
            CPH.LogInfo($"{LogTag} Installed/Updated theme {owner}/{repo} ({res.DisplayVersion}) -> {targetThemeDir}");
            return res;
        }
        catch (Exception ex)
        {
            res.ErrorMessage = SanitizeLogText(ex.Message);
            CPH.LogError($"{LogTag} DownloadThemePackage({owner}/{repo}) failed: {res.ErrorMessage}");
            return res;
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    private PackageDownloadResult DownloadPluginPackage(PluginCatalogEntry entry, string channel, bool fullImport, bool forceDownload, PluginRuntimeItem state)
    {
        if (entry != null && entry.IsTheme())
            return DownloadThemePackage(entry, channel, fullImport, forceDownload, state);
        string owner = entry != null ? entry.GetEffectiveOwner() : GitHubRepoOwner;
        string repo = entry != null ? (entry.Repo ?? "").Trim() : "";
        string normChan = NormalizeChannel(channel);
        string fileName = entry != null ? entry.GetPackageFileName(fullImport) : (fullImport ? "import.sb" : "update.sb");

        var res = new PackageDownloadResult
        {
            RepoName = repo,
            Channel = normChan,
            FileName = fileName
        };

        if (string.IsNullOrWhiteSpace(repo) || !StrictRepoNameRegex.IsMatch(repo) || !StrictOwnerRegex.IsMatch(owner))
        {
            res.ErrorMessage = "Ungültiger Owner- oder Repository-Name.";
            return res;
        }

        try
        {
            string authToken = ResolveTokenForRepo(repo, out _, owner);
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
            string fileUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileTemplate, owner, repo, gitRef, fileName);
            byte[] fileBytes = HttpGetBytesStrict(fileUrl, MaxImportDownloadBytes, DownloadTimeoutMs, authToken);

            // Verify SHA256SUMS
            if (RequireSha256Verification)
            {
                string sumsUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileTemplate, owner, repo, gitRef, Sha256SumsFileName);
                string sumsText = HttpGetStringStrict(sumsUrl, MaxSha256SumsBytes, HttpTimeoutMs, authToken);
                if (!VerifySha256AgainstSums(fileBytes, fileName, sumsText, out string shaErr))
                    throw new Exception("SHA-256-Prüfung fehlgeschlagen: " + shaErr);
            }

            string payloadText = Encoding.UTF8.GetString(fileBytes).Trim();
            if (!ValidateSbPayload(payloadText, out string sbErr))
                throw new Exception("Ungültiges .sb-Paket: " + sbErr);

            // Save to plugins\<folderKey>\updates\<folderName>\<fileName>
            string targetDir = Path.Combine(GetPluginUpdatesDir(repo, owner), folderName);
            Directory.CreateDirectory(targetDir);
            string targetPath = Path.Combine(targetDir, fileName);
            AtomicWriteUtf8(targetPath, payloadText + "\n");

            // On full import, also cache plugin.catalog.json locally if available
            if (fullImport)
            {
                try
                {
                    string mfUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileTemplate, owner, repo, gitRef, PluginManifestFileName);
                    string mfJson = HttpGetStringStrict(mfUrl, MaxCatalogJsonBytes, HttpTimeoutMs, authToken);
                    if (!string.IsNullOrWhiteSpace(mfJson))
                    {
                        string mfPath = Path.Combine(GetPluginDataDir(repo, owner), PluginManifestFileName);
                        AtomicWriteUtf8(mfPath, mfJson);
                    }
                }
                catch { }
            }

            SyncPluginPostDownloadState(entry, checkItem, normChan);

            res.Success = true;
            res.FilePath = targetPath;
            res.PayloadText = payloadText;
            CPH.LogInfo($"{LogTag} Downloaded {owner}/{repo}/{fileName} ({res.DisplayVersion}) -> {targetPath}");
            return res;
        }
        catch (Exception ex)
        {
            res.ErrorMessage = SanitizeLogText(ex.Message);
            CPH.LogError($"{LogTag} DownloadPluginPackage({owner}/{repo}/{fileName}) failed: {res.ErrorMessage}");
            return res;
        }
    }

    private static string NormalizeShortSha(string rawSha)
    {
        if (string.IsNullOrWhiteSpace(rawSha)) return "";
        string s = rawSha.Trim().ToLowerInvariant();
        if (s.StartsWith("dev-", StringComparison.Ordinal)) s = s.Substring(4).Trim();
        return s.Length > 7 ? s.Substring(0, 7) : s;
    }

    private void SyncPluginPostDownloadState(PluginCatalogEntry entry, PluginRuntimeItem checkItem, string normChan)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Repo)) return;
        string repo = entry.Repo.Trim();
        string prefix = repo.ToLowerInvariant() + "_";
        string shortSha = NormalizeShortSha(checkItem != null ? checkItem.RemoteSha : "");

        try
        {
            string chanVar = CanonicalizePluginGlobalVar(repo, entry.UpdateChannelVar, "update_channel");
            CPH.SetGlobalVar(chanVar, normChan, true);
            CPH.SetGlobalVar(prefix + "update_available", "false", true);

            if (normChan == "dev" && !string.IsNullOrEmpty(shortSha))
            {
                // Always write canonical sbot_<repo>_installed_dev_sha (NEVER legacy heist_ / OVERLAY_ keys!)
                CPH.SetGlobalVar(prefix + "installed_dev_sha", shortSha, true);
                CPH.SetGlobalVar(prefix + "latest_dev_sha", shortSha, true);
                CPH.SetGlobalVar(prefix + "last_downloaded_dev_sha", shortSha, true);
                if (string.Equals(repo, "sbot_multirank", StringComparison.OrdinalIgnoreCase))
                    CPH.SetGlobalVar(prefix + "last_dev_sha", shortSha, true);
            }
            else if (normChan == "stable")
            {
                CPH.SetGlobalVar(prefix + "installed_dev_sha", "", true);
                string cleanVer = (checkItem != null ? (checkItem.RemoteVersion ?? "") : "").Trim().TrimStart('v', 'V');
                if (!string.IsNullOrWhiteSpace(cleanVer))
                    CPH.SetGlobalVar(prefix + "script_version", cleanVer, true);
            }

            // Also sync UpdateChannel in target plugin's data\settings.json (atomic File.Replace) so its GUI matches immediately
            string settingsPath = Path.Combine(GetPluginDataDir(repo, entry.GetEffectiveOwner()), "settings.json");
            if (File.Exists(settingsPath))
            {
                try
                {
                    string rawJson = File.ReadAllText(settingsPath, Encoding.UTF8);
                    JObject jo = JObject.Parse(rawJson);
                    if (jo != null && jo["UpdateChannel"] != null)
                    {
                        string curChan = (jo["UpdateChannel"].ToString() ?? "").Trim().ToLowerInvariant();
                        if (!string.Equals(curChan, normChan, StringComparison.OrdinalIgnoreCase))
                        {
                            jo["UpdateChannel"] = normChan;
                            AtomicWriteUtf8(settingsPath, jo.ToString(Formatting.Indented));
                        }
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            CPH.LogWarn($"{LogTag} SyncPluginPostDownloadState({repo}) warning: {SanitizeLogText(ex.Message)}");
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
        return h == "api.github.com" || h == "raw.githubusercontent.com" || h == "github.com" || h == "codeload.github.com" || h.EndsWith(".githubusercontent.com");
    }

    private static string ValidateReleaseUrl(string rawUrl, string owner, string repoName)
    {
        string cleanOwner = (!string.IsNullOrWhiteSpace(owner) && StrictOwnerRegex.IsMatch(owner.Trim())) ? owner.Trim() : GitHubRepoOwner;
        string fallback = "https://github.com/" + cleanOwner + "/" + repoName;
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
        string tok = includeAuthToken ? LoadGitHubToken() : "";
        return HttpGetStringStrict(url, maxBytes, timeoutMs, tok);
    }

    private string HttpGetStringStrict(string url, int maxBytes, int timeoutMs, string authToken)
    {
        byte[] bytes = HttpGetBytesStrict(url, maxBytes, timeoutMs, authToken);
        return Encoding.UTF8.GetString(bytes);
    }

    private byte[] HttpGetBytesStrict(string url, int maxBytes, int timeoutMs, bool includeAuthToken)
    {
        string tok = includeAuthToken ? LoadGitHubToken() : "";
        return HttpGetBytesStrict(url, maxBytes, timeoutMs, tok);
    }

    private class HttpCacheEntry
    {
        public DateTime Utc;
        public string ETag;
        public byte[] Data;
        public WebException NotFound;
    }

    private const int HttpCacheSeconds = 60;
    private static readonly Dictionary<string, HttpCacheEntry> HttpCache = new Dictionary<string, HttpCacheEntry>(StringComparer.Ordinal);

    private static bool IsSafeGuiAction(string name)
    {
        return !string.IsNullOrEmpty(name) && name.StartsWith("[", StringComparison.Ordinal)
            && name.EndsWith(" - Settings GUI - Open GUI", StringComparison.Ordinal);
    }

    private bool RemoteFileExists(string url, int timeoutMs, string authToken)
    {
        Uri uri = new Uri(url, UriKind.Absolute);
        if (uri.Scheme != "https" || !IsAllowedGitHubHost(uri.Host)) return false;
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(uri);
        req.Method = "HEAD";
        req.Timeout = timeoutMs;
        req.AllowAutoRedirect = false;
        req.UserAgent = GitHubRepoName + "/" + ScriptVersion;
        if (!string.IsNullOrEmpty(authToken)) req.Headers["Authorization"] = "Bearer " + authToken;
        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            return resp.StatusCode == HttpStatusCode.OK;
    }

    private byte[] HttpGetBytesStrict(string url, int maxBytes, int timeoutMs, string authToken)
    {
        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string currentUrl = url;
        string token = (authToken ?? "").Trim();

        // Pakete, Theme-ZIPs und Pruefsummen nie cachen, damit sie immer frisch sind
        bool cacheable = !url.EndsWith(".sb", StringComparison.OrdinalIgnoreCase)
            && !url.EndsWith(Sha256SumsFileName, StringComparison.Ordinal)
            && url.IndexOf("/zipball/", StringComparison.OrdinalIgnoreCase) < 0;
        string cacheKey = url + "|" + token.GetHashCode();
        HttpCacheEntry hit = null;
        if (cacheable)
        {
            lock (CacheLock) { HttpCache.TryGetValue(cacheKey, out hit); }
            if (hit != null && hit.Data != null && hit.Data.Length > maxBytes) hit = null;
            if (hit != null && (DateTime.UtcNow - hit.Utc).TotalSeconds < HttpCacheSeconds)
            {
                if (hit.NotFound != null) throw hit.NotFound;
                return hit.Data;
            }
        }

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

            if (hop == 0 && hit != null && hit.Data != null && !string.IsNullOrEmpty(hit.ETag))
                req.Headers["If-None-Match"] = hit.ETag;

            HttpWebResponse response;
            try { response = (HttpWebResponse)req.GetResponse(); }
            catch (WebException wex)
            {
                HttpWebResponse err = wex.Response as HttpWebResponse;
                if (err != null && err.StatusCode == HttpStatusCode.NotModified && hit != null && hit.Data != null)
                {
                    err.Close();
                    hit.Utc = DateTime.UtcNow;
                    return hit.Data;
                }
                if (cacheable && err != null && err.StatusCode == HttpStatusCode.NotFound)
                    lock (CacheLock) { HttpCache[cacheKey] = new HttpCacheEntry { Utc = DateTime.UtcNow, NotFound = wex }; }
                throw;
            }

            using (HttpWebResponse resp = response)
            {
                int code = (int)resp.StatusCode;
                if (resp.StatusCode == HttpStatusCode.NotModified && hit != null && hit.Data != null)
                {
                    hit.Utc = DateTime.UtcNow;
                    return hit.Data;
                }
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
                    byte[] data = ms.ToArray();
                    if (cacheable)
                        lock (CacheLock) { HttpCache[cacheKey] = new HttpCacheEntry { Utc = DateTime.UtcNow, ETag = resp.Headers["ETag"], Data = data }; }
                    return data;
                }
            }
        }
        throw new Exception("Zu viele HTTP-Redirects.");
    }

    // Priority: 1) Plugin's own data\github_token.txt -> 2) Owner token -> 3) Plugin Center data\github_token.txt -> 4) Env var
    private string ResolveTokenForRepo(string repoName, out string sourceLabel, string ownerHint = "")
    {
        sourceLabel = "Kein Token";
        string cleanRepo = (repoName ?? "").Trim();
        string cleanOwner = (ownerHint ?? "").Trim();
        bool isForeignOwner = !string.IsNullOrEmpty(cleanOwner)
            && StrictOwnerRegex.IsMatch(cleanOwner)
            && !string.Equals(cleanOwner, GitHubRepoOwner, StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(cleanRepo) && StrictRepoNameRegex.IsMatch(cleanRepo) &&
            !string.Equals(cleanRepo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
        {
            string pluginTokPath = Path.Combine(GetPluginDataDir(cleanRepo, cleanOwner), GitHubTokenFileName);
            string pluginTok = ReadSecretFile(pluginTokPath);
            if (!string.IsNullOrEmpty(pluginTok))
            {
                sourceLabel = "Plugin-Token";
                return pluginTok;
            }
        }

        if (!string.IsNullOrEmpty(cleanOwner) && StrictOwnerRegex.IsMatch(cleanOwner))
        {
            string ownerTokPath = GetOwnerTokenFilePath(cleanOwner);
            string ownerTok = ReadSecretFile(ownerTokPath);
            if (!string.IsNullOrEmpty(ownerTok))
            {
                sourceLabel = "Owner-Token (" + cleanOwner + ")";
                return ownerTok;
            }
        }

        // Security: Never send Plugin Center's own token or global env token to foreign GitHub owners
        if (isForeignOwner)
            return "";

        string centerPath = Path.Combine(GetPluginDataDir(GitHubRepoName), GitHubTokenFileName);
        string centerTok = ReadSecretFile(centerPath);
        if (!string.IsNullOrEmpty(centerTok))
        {
            sourceLabel = "Center-Token";
            return centerTok;
        }

        try
        {
            string envTok = Environment.GetEnvironmentVariable(GitHubTokenEnvVar);
            if (!string.IsNullOrWhiteSpace(envTok))
            {
                sourceLabel = "Umgebungsvariable";
                return envTok.Trim();
            }
        }
        catch { }

        return "";
    }

    private string LoadGitHubToken()
    {
        return ResolveTokenForRepo(GitHubRepoName, out _);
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

    private static readonly Dictionary<string, Tuple<DateTime, string>> SecretCache = new Dictionary<string, Tuple<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

    private static string ReadSecretFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return "";
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            lock (SecretCache)
            {
                if (SecretCache.TryGetValue(path, out Tuple<DateTime, string> c) && c.Item1 == stamp) return c.Item2;
            }
            string raw = File.ReadAllText(path, Encoding.UTF8).Trim();
            if (string.IsNullOrEmpty(raw)) return "";
            string plain = UnprotectSecretDpapi(raw, out bool wasPlain);
            if (wasPlain && !string.IsNullOrEmpty(plain))
            {
                // Auto-migrate legacy plaintext file to DPAPI (only overwrites if encryption succeeds)
                try { SaveSecretFile(path, plain); } catch { }
            }
            else if (!string.IsNullOrEmpty(plain))
            {
                lock (SecretCache) { SecretCache[path] = Tuple.Create(stamp, plain); }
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

    private static string GetPluginFolderKey(string repoName, string owner = "")
    {
        string cleanRepo = (repoName ?? "").Trim();
        string cleanOwner = (owner ?? "").Trim();
        if (!string.IsNullOrEmpty(cleanOwner)
            && StrictOwnerRegex.IsMatch(cleanOwner)
            && !string.Equals(cleanOwner, GitHubRepoOwner, StringComparison.OrdinalIgnoreCase))
        {
            return cleanOwner + "__" + cleanRepo;
        }
        return cleanRepo;
    }

    private static string GetPluginBaseDir(string repoName, string owner = "")
    {
        return Path.Combine(Path.Combine(GetStreamerBotRootDir(), PluginsRootFolderName), GetPluginFolderKey(repoName, owner));
    }

    private static string GetPluginDataDir(string repoName, string owner = "")
    {
        return Path.Combine(GetPluginBaseDir(repoName, owner), PluginDataFolderName);
    }

    private static string GetPluginUpdatesDir(string repoName, string owner = "")
    {
        return Path.Combine(GetPluginBaseDir(repoName, owner), PluginUpdatesFolderName);
    }

    private static string GetPluginBackupsDir(string repoName, string owner = "")
    {
        return Path.Combine(GetPluginDataDir(repoName, owner), PluginBackupsFolderName);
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

    private bool IsDebugModeEnabled()
    {
        try
        {
            PluginCenterSettings s = GetLoadedSettings();
            return s != null && s.DebugMode;
        }
        catch { return false; }
    }

    private void LogDebug(string msg)
    {
        if (string.IsNullOrEmpty(msg) || !IsDebugModeEnabled()) return;
        try { CPH.LogInfo($"{LogTag} [DEBUG] {SanitizeLogText(msg)}"); } catch { }
    }

    private bool HasLegacySettings()
    {
        return !string.IsNullOrEmpty(GetGlobalStringRaw("pcUpdateChannel"))
            || !string.IsNullOrEmpty(GetGlobalStringRaw("pcLanguage"));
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
                loaded.Language = NormalizeLanguage(loaded.Language);
                SaveSettingsWithBackup(loaded, createBackup: false);
            }
            else
            {
                loaded.Normalize();
                loaded.Language = NormalizeLanguage(loaded.Language);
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
            s.Language = NormalizeLanguage(s.Language);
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
            if (GetGlobalStringRaw(VarScriptVersion) != ScriptVersion) CPH.SetGlobalVar(VarScriptVersion, ScriptVersion, true);
            if (GetGlobalStringRaw(VarLanguage) != s.Language) CPH.SetGlobalVar(VarLanguage, s.Language, true);
            if (GetGlobalStringRaw(VarUpdateChannel) != s.UpdateChannel) CPH.SetGlobalVar(VarUpdateChannel, s.UpdateChannel, true);
            if (GetGlobalStringRaw(VarDefaultInstallChannel) != s.DefaultInstallChannel) CPH.SetGlobalVar(VarDefaultInstallChannel, s.DefaultInstallChannel, true);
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
    // I18N (8 LANGUAGES + CUSTOM + OS AUTO-DETECTION + MULTILINGUAL GUI)
    // =========================================================================
    protected virtual string GetOsCultureName()
    {
        try
        {
            var ui = CultureInfo.CurrentUICulture;
            if (ui != null && !string.IsNullOrEmpty(ui.Name)) return ui.Name;
            var inst = CultureInfo.InstalledUICulture;
            if (inst != null && !string.IsNullOrEmpty(inst.Name)) return inst.Name;
        }
        catch { }
        return "en";
    }

    protected string DetectSystemLanguage()
    {
        string raw = (GetOsCultureName() ?? "").Trim().ToLowerInvariant().Replace("_", "-");
        if (string.IsNullOrEmpty(raw)) return "en";
        if (raw == "de" || raw.StartsWith("de-")) return "de";
        if (raw == "en" || raw.StartsWith("en-")) return "en";
        if (raw == "es" || raw.StartsWith("es-")) return "es";
        if (raw == "fr" || raw.StartsWith("fr-")) return "fr";
        if (raw == "pt" || raw.StartsWith("pt-")) return "pt-br";
        if (raw == "tr" || raw.StartsWith("tr-")) return "tr";
        if (raw == "nl" || raw.StartsWith("nl-")) return "nl";
        if (raw == "pl" || raw.StartsWith("pl-")) return "pl";
        return "en";
    }

    protected string ResolveGuiLanguage(string lang)
    {
        string normalized = NormalizeLanguage(lang);
        return normalized == "custom" ? "en" : normalized;
    }

    private static int GetGuiLangIndex(string lang)
    {
        if (string.IsNullOrEmpty(lang)) return 1;
        switch (lang.Trim().ToLowerInvariant())
        {
            case "de": return 0;
            case "en": return 1;
            case "es": return 2;
            case "fr": return 3;
            case "pt-br": return 4;
            case "tr": return 5;
            case "nl": return 6;
            case "pl": return 7;
            default: return 1;
        }
    }

    // [0]=de, [1]=en, [2]=es, [3]=fr, [4]=pt-br, [5]=tr, [6]=nl, [7]=pl
    private static readonly Dictionary<string, string[]> GuiTexts = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        // Header, Nav & Footer
        ["hdr_title"] = new[] { "Streamer.bot Plugin Center", "Streamer.bot Plugin Center", "Streamer.bot Plugin Center", "Streamer.bot Plugin Center", "Streamer.bot Plugin Center", "Streamer.bot Plugin Center", "Streamer.bot Plugin Center", "Streamer.bot Plugin Center" },
        ["win_title_fmt"] = new[] { "Plugin Center Einstellungen — v{0} ({1})", "Plugin Center Settings — v{0} ({1})", "Ajustes de Plugin Center — v{0} ({1})", "Paramètres Plugin Center — v{0} ({1})", "Configurações Plugin Center — v{0} ({1})", "Plugin Center Ayarları — v{0} ({1})", "Plugin Center Instellingen — v{0} ({1})", "Ustawienia Plugin Center — v{0} ({1})" },
        ["hdr_chan_dev"] = new[] { "DEV", "DEV", "DEV", "DEV", "DEV", "DEV", "DEV", "DEV" },
        ["hdr_chan_stable"] = new[] { "STABLE", "STABLE", "STABLE", "STABLE", "STABLE", "STABLE", "STABLE", "STABLE" },
        ["hdr_cat_loading"] = new[] { "Katalog wird geladen...", "Loading catalog...", "Cargando catálogo...", "Chargement du catalogue...", "Carregando catálogo...", "Katalog yükleniyor...", "Catalogus laden...", "Ładowanie katalogu..." },
        ["nav_0"] = new[] { "1. Plugin Center", "1. Plugin Center", "1. Plugin Center", "1. Plugin Center", "1. Plugin Center", "1. Plugin Center", "1. Plugin Center", "1. Plugin Center" },
        ["nav_1"] = new[] { "2. Details & Aktionen", "2. Details & Actions", "2. Detalles y Acciones", "2. Détails & Actions", "2. Detalhes e Ações", "2. Ayrıntılar ve İşlemler", "2. Details & Acties", "2. Szczegóły i Akcje" },
        ["nav_2"] = new[] { "3. Sprache & Texte", "3. Language & Texts", "3. Idioma y Textos", "3. Langue & Textes", "3. Idioma e Textos", "3. Dil ve Metinler", "3. Taal & Teksten", "3. Język i Teksty" },
        ["nav_3"] = new[] { "4. Update & Kanal", "4. Update & Channel", "4. Actualización y Canal", "4. Mise à jour & Canal", "4. Atualização e Canal", "4. Güncelleme ve Kanal", "4. Update & Kanaal", "4. Aktualizacja i Kanał" },
        ["nav_4"] = new[] { "5. System & Status", "5. System & Status", "5. Sistema y Estado", "5. Système & Statut", "5. Sistema e Status", "5. Sistem ve Durum", "5. Systeem & Status", "5. System i Status" },
        ["nav_5"] = new[] { "6. Changelog", "6. Changelog", "6. Historial", "6. Changelog", "6. Changelog", "6. Değişiklikler", "6. Changelog", "6. Zmiany" },
        ["btn_defaults"] = new[] { "↺ Standardwerte", "↺ Defaults", "↺ Predeterminados", "↺ Par défaut", "↺ Padrões", "↺ Varsayılanlar", "↺ Standaard", "↺ Domyślne" },
        ["btn_close"] = new[] { "Schließen", "Close", "Cerrar", "Fermer", "Fechar", "Kapat", "Sluiten", "Zamknij" },
        ["btn_save"] = new[] { "💾 Speichern", "💾 Save", "💾 Guardar", "💾 Enregistrer", "💾 Salvar", "💾 Kaydet", "💾 Opslaan", "💾 Zapisz" },
        ["status_ready"] = new[] { "Bereit", "Ready", "Listo", "Prêt", "Pronto", "Hazır", "Gereed", "Gotowe" },
        ["status_saved"] = new[] { "💾 Gespeichert • {0}", "💾 Saved • {0}", "💾 Guardado • {0}", "💾 Enregistré • {0}", "💾 Salvo • {0}", "💾 Kaydedildi • {0}", "💾 Opgeslagen • {0}", "💾 Zapisano • {0}" },
        ["status_reloaded"] = new[] { "🔄 settings.json neu geladen.", "🔄 Reloaded settings.json.", "🔄 settings.json recargado.", "🔄 settings.json rechargé.", "🔄 settings.json recarregado.", "🔄 settings.json yenilendi.", "🔄 settings.json herladen.", "🔄 Przeładowano settings.json." },
        ["status_defaults_saved"] = new[] { "↺ Standardwerte wiederhergestellt & gespeichert.", "↺ Defaults restored & saved.", "↺ Predeterminados restaurados y guardados.", "↺ Valeurs par défaut rétablies et enregistrées.", "↺ Padrões restaurados e salvos.", "↺ Varsayılanlar geri yüklendi ve kaydedildi.", "↺ Standaardwaarden hersteld en opgeslagen.", "↺ Przywrócono i zapisano domyślne." },
        ["msg_defaults_title"] = new[] { "Standardwerte", "Defaults", "Valores predeterminados", "Valeurs par défaut", "Padrões", "Varsayılanlar", "Standaardwaarden", "Wartości domyślne" },
        ["msg_defaults_confirm"] = new[] { "Alle Einstellungen auf Standardwerte zurücksetzen?", "Reset all settings to default values?", "¿Restablecer todos los ajustes a los valores predeterminados?", "Réinitialiser tous les paramètres aux valeurs par défaut ?", "Redefinir todas as configurações para os padrões?", "Tüm ayarlar varsayılan değerlere sıfırlansın mı?", "Alle instellingen terugzetten naar standaardwaarden?", "Zresetować wszystkie ustawienia do wartości domyślnych?" },

        // Tab 1: Plugin Center & Sub-Tabs
        ["t1_sub_catalog"] = new[] { "📦 Plugin-Katalog & Lokal", "📦 Plugin Catalog & Local", "📦 Catálogo y Local", "📦 Catalogue & Local", "📦 Catálogo e Local", "📦 Eklenti Kataloğu ve Yerel", "📦 Plugincatalogus & Lokaal", "📦 Katalog i Lokalne" },
        ["t1_sub_sources"] = new[] { "🌐 Sources / Katalog", "🌐 Sources / Catalog", "🌐 Fuentes / Catálogo", "🌐 Sources / Catalogue", "🌐 Fontes / Catálogo", "🌐 Kaynaklar / Katalog", "🌐 Bronnen / Catalogus", "🌐 Źródła / Katalog" },
        ["subtab_vars"] = new[] { "🔧 Erweitert (Variablen)", "🔧 Advanced (Variables)", "🔧 Avanzado (Variables)", "🔧 Avancé (Variables)", "🔧 Avançado (Variáveis)", "🔧 Gelişmiş (Değişkenler)", "🔧 Geavanceerd (Variabelen)", "🔧 Zaawansowane (Zmienne)" },
        ["t1_chan_lbl"] = new[] { "Kanal:", "Channel:", "Canal:", "Canal :", "Canal:", "Kanal:", "Kanaal:", "Kanał:" },
        ["t1_autoclose"] = new[] { "Auto-Close (Self)", "Auto-Close (Self)", "Auto-cerrar (Self)", "Auto-fermer (Self)", "Auto-fechar (Self)", "Otomatik Kapat (Self)", "Auto-sluiten (Self)", "Auto-zamykanie (Self)" },
        ["t1_btn_check"] = new[] { "🔄 Prüfen", "🔄 Check", "🔄 Comprobar", "🔄 Vérifier", "🔄 Verificar", "🔄 Kontrol", "🔄 Controleren", "🔄 Sprawdź" },
        ["t1_ph_search"] = new[] { "🔍 Suchen...", "🔍 Search...", "🔍 Buscar...", "🔍 Rechercher...", "🔍 Pesquisar...", "🔍 Ara...", "🔍 Zoeken...", "🔍 Szukaj..." },
        ["t1_btn_add_src"] = new[] { "➕ Quelle hinzufügen", "➕ Add Source", "➕ Añadir fuente", "➕ Ajouter source", "➕ Adicionar fonte", "➕ Kaynak Ekle", "➕ Bron toevoegen", "➕ Dodaj źródło" },
        ["t1_btn_add_inst"] = new[] { "⬇️ Laden & installieren", "⬇️ Fetch & Install", "⬇️ Cargar e instalar", "⬇️ Charger & installer", "⬇️ Baixar e instalar", "⬇️ İndir ve Kur", "⬇️ Laden & installeren", "⬇️ Pobierz i zainstaluj" },
        ["t1_ph_url"] = new[] { "https://github.com/owner/repo oder https://github.com/owner", "https://github.com/owner/repo or https://github.com/owner", "https://github.com/owner/repo o https://github.com/owner", "https://github.com/owner/repo ou https://github.com/owner", "https://github.com/owner/repo ou https://github.com/owner", "https://github.com/owner/repo veya https://github.com/owner", "https://github.com/owner/repo of https://github.com/owner", "https://github.com/owner/repo lub https://github.com/owner" },
        ["t1_ph_tok"] = new[] { "🔑 GitHub-Token (optional)", "🔑 GitHub Token (optional)", "🔑 Token GitHub (opcional)", "🔑 Jeton GitHub (optionnel)", "🔑 Token GitHub (opcional)", "🔑 GitHub Tokeni (isteğe bağlı)", "🔑 GitHub-token (optioneel)", "🔑 Token GitHub (opcjonalny)" },
        ["t1_src_title"] = new[] { "🌐 BENUTZERDEFINIERTE QUELLEN & OWNER-KATALOGE", "🌐 CUSTOM SOURCES & OWNER CATALOGS", "🌐 FUENTES PERSONALIZADAS Y CATÁLOGOS", "🌐 SOURCES PERSONNALISÉES & CATALOGUES", "🌐 FONTES PERSONALIZADAS E CATÁLOGOS", "🌐 ÖZEL KAYNAKLAR VE SAHİP KATALOGLARI", "🌐 AANGEPASTE BRONNEN & CATALOGI", "🌐 WŁASNE ŹRÓDŁA I KATALOGI" },
        ["t1_src_rescan_all"] = new[] { "🔄 Alle Quellen neu scannen", "🔄 Rescan All Sources", "🔄 Re-escanear todas las fuentes", "🔄 Rescanner toutes les sources", "🔄 Re-escanear todas as fontes", "🔄 Tüm Kaynakları Yeniden Tara", "🔄 Alle bronnen opnieuw scannen", "🔄 Przeskanuj wszystkie źródła" },
        ["t1_src_list"] = new[] { "📋 GESPEICHERTE CUSTOM SOURCES", "📋 SAVED CUSTOM SOURCES", "📋 FUENTES PERSONALIZADAS GUARDADAS", "📋 SOURCES PERSONNALISÉES ENREGISTRÉES", "📋 FONTES PERSONALIZADAS SALVAS", "📋 KAYITLI ÖZEL KAYNAKLAR", "📋 OPGESLAGEN AANGEPASTE BRONNEN", "📋 ZAPISANE WŁASNE ŹRÓDŁA" },
        ["t1_src_rm_tok"] = new[] { "Beim Entfernen auch das zugehörige GitHub-Token (DPAPI) löschen", "Also delete associated GitHub token (DPAPI) on removal", "Eliminar también el token de GitHub (DPAPI) asociado", "Supprimer aussi le jeton GitHub (DPAPI) associé", "Também excluir o token GitHub (DPAPI) associado", "Kaldırırken ilişkili GitHub tokenini (DPAPI) de sil", "Ook bijbehorend GitHub-token (DPAPI) verwijderen", "Usuń także powiązany token GitHub (DPAPI)" },
        ["t1_src_rescan"] = new[] { "🔄 Quelle neu scannen", "🔄 Rescan Source", "🔄 Re-escanear fuente", "🔄 Rescanner la source", "🔄 Re-escanear fonte", "🔄 Kaynağı Yeniden Tara", "🔄 Bron opnieuw scannen", "🔄 Przeskanuj źródło" },
        ["t1_src_open_gh"] = new[] { "🌐 Auf GitHub öffnen", "🌐 Open on GitHub", "🌐 Abrir en GitHub", "🌐 Ouvrir sur GitHub", "🌐 Abrir no GitHub", "🌐 GitHub'da Aç", "🌐 Openen op GitHub", "🌐 Otwórz na GitHub" },
        ["t1_src_remove"] = new[] { "🗑️ Quelle entfernen", "🗑️ Remove Source", "🗑️ Eliminar fuente", "🗑️ Supprimer la source", "🗑️ Remover fonte", "🗑️ Kaynağı Kaldır", "🗑️ Bron verwijderen", "🗑️ Usuń źródło" },

        // Variables Sub-Tab
        ["var_btn_reload"] = new[] { "🔄 Live laden", "🔄 Reload Live", "🔄 Recargar", "🔄 Recharger", "🔄 Recarregar", "🔄 Yenile", "🔄 Herladen", "🔄 Odśwież" },
        ["var_edit_title"] = new[] { "🔧 VARIABLE BEARBEITEN", "🔧 EDIT VARIABLE", "🔧 EDITAR VARIABLE", "🔧 MODIFIER LA VARIABLE", "🔧 EDITAR VARIÁVEL", "🔧 DEĞİŞKENİ DÜZENLE", "🔧 VARIABELE BEWERKEN", "🔧 EDYTUJ ZMIENNĄ" },
        ["var_btn_apply"] = new[] { "💾 Setzen", "💾 Set", "💾 Aplicar", "💾 Définir", "💾 Definir", "💾 Ayarla", "💾 Instellen", "💾 Ustaw" },
        ["var_btn_reset"] = new[] { "↺ Default", "↺ Default", "↺ Predet.", "↺ Défaut", "↺ Padrão", "↺ Varsayılan", "↺ Standaard", "↺ Domyślna" },
        ["var_btn_unset"] = new[] { "🗑 Löschen", "🗑 Delete", "🗑 Eliminar", "🗑 Supprimer", "🗑 Excluir", "🗑 Sil", "🗑 Verwijderen", "🗑 Usuń" },
        ["var_custom_title"] = new[] { "➕ FREIE GLOBAL-VARIABLE SETZEN", "➕ SET CUSTOM GLOBAL VARIABLE", "➕ ESTABLECER VARIABLE GLOBAL LIBRE", "➕ DÉFINIR UNE VARIABLE GLOBALE LIBRE", "➕ DEFINIR VARIÁVEL GLOBAL LIVRE", "➕ ÖZEL GENEL DEĞİŞKEN AYARLA", "➕ VRIJE GLOBALE VARIABELE INSTELLEN", "➕ USTAW DOWOLNĄ ZMIENNĄ GLOBALNĄ" },
        ["var_custom_apply"] = new[] { "➕ Speichern", "➕ Save", "➕ Guardar", "➕ Enregistrer", "➕ Salvar", "➕ Kaydet", "➕ Opslaan", "➕ Zapisz" },

        // Tab 2: Details & Actions
        ["t2_list_title"] = new[] { "📋 PLUGINS (ÖFFENTLICH & PRIVAT)", "📋 PLUGINS (PUBLIC & PRIVATE)", "📋 PLUGINS (PÚBLICOS Y PRIVADOS)", "📋 PLUGINS (PUBLICS & PRIVÉS)", "📋 PLUGINS (PÚBLICOS E PRIVADOS)", "📋 EKLENTİLER (GENEL VE ÖZEL)", "📋 PLUGINS (PUBLIEK & PRIVÉ)", "📋 WTYCZKI (PUBLICZNE I PRYWATNE)" },
        ["t2_actions_title"] = new[] { "⚡ AKTIONEN & KANAL-STEUERUNG", "⚡ ACTIONS & CHANNEL CONTROLS", "⚡ ACCIONES Y CONTROL DE CANAL", "⚡ ACTIONS & CONTRÔLE DU CANAL", "⚡ AÇÕES E CONTROLE DE CANAL", "⚡ İŞLEMLER VE KANAL KONTROLÜ", "⚡ ACTIES & KANAALBEHEER", "⚡ AKCJE I STEROWANIE KANAŁEM" },
        ["t2_inst_stable"] = new[] { "⬇️ Installieren (Stable import.sb)", "⬇️ Install (Stable import.sb)", "⬇️ Instalar (Stable import.sb)", "⬇️ Installer (Stable import.sb)", "⬇️ Instalar (Stable import.sb)", "⬇️ Kur (Stable import.sb)", "⬇️ Installeren (Stable import.sb)", "⬇️ Zainstaluj (Stable import.sb)" },
        ["t2_inst_dev"] = new[] { "🧪 Installieren (DEV import.sb)", "🧪 Install (DEV import.sb)", "🧪 Instalar (DEV import.sb)", "🧪 Installer (DEV import.sb)", "🧪 Instalar (DEV import.sb)", "🧪 Kur (DEV import.sb)", "🧪 Installeren (DEV import.sb)", "🧪 Zainstaluj (DEV import.sb)" },
        ["t2_update"] = new[] { "⚡ Update laden (update.sb)", "⚡ Download Update (update.sb)", "⚡ Descargar actualización (update.sb)", "⚡ Télécharger mise à jour (update.sb)", "⚡ Baixar atualização (update.sb)", "⚡ Güncellemeyi İndir (update.sb)", "⚡ Update downloaden (update.sb)", "⚡ Pobierz aktualizację (update.sb)" },
        ["t2_switch_dev"] = new[] { "⇄ Auf DEV wechseln & laden", "⇄ Switch to DEV & Download", "⇄ Cambiar a DEV y descargar", "⇄ Passer à DEV & télécharger", "⇄ Mudar para DEV e baixar", "⇄ DEV'e Geç ve İndir", "⇄ Naar DEV schakelen & downloaden", "⇄ Przełącz na DEV i pobierz" },
        ["t2_switch_stable"] = new[] { "↩️ Rollback auf Stable & laden", "↩️ Rollback to Stable & Download", "↩️ Volver a Stable y descargar", "↩️ Revenir à Stable & télécharger", "↩️ Reverter para Stable e baixar", "↩️ Stable'a Geri Dön ve İndir", "↩️ Terug naar Stable & downloaden", "↩️ Przywróć Stable i pobierz" },
        ["t2_open_gui"] = new[] { "⚙️ Plugin-Settings öffnen", "⚙️ Open Plugin Settings", "⚙️ Abrir ajustes del plugin", "⚙️ Ouvrir paramètres du plugin", "⚙️ Abrir configurações do plugin", "⚙️ Eklenti Ayarlarını Aç", "⚙️ Plugininstellingen openen", "⚙️ Otwórz ustawienia wtyczki" },
        ["t2_open_dir"] = new[] { "📂 Plugin-Ordner", "📂 Plugin Folder", "📂 Carpeta Plugin", "📂 Dossier Plugin", "📂 Pasta do Plugin", "📂 Eklenti Klasörü", "📂 Pluginmap", "📂 Folder wtyczki" },
        ["t2_open_gh"] = new[] { "🌐 GitHub öffnen", "🌐 Open GitHub", "🌐 Abrir GitHub", "🌐 Ouvrir GitHub", "🌐 Abrir GitHub", "🌐 GitHub'ı Aç", "🌐 GitHub openen", "🌐 Otwórz GitHub" },
        ["t2_uninst_title"] = new[] { "🗑️ DEINSTALLATION & LOKALE REINSTALLATION", "🗑️ UNINSTALL & LOCAL REINSTALL", "🗑️ DESINSTALACIÓN Y REINSTALACIÓN LOCAL", "🗑️ DÉSINSTALLATION & RÉINSTALLATION LOCALE", "🗑️ DESINSTALAÇÃO E REINSTALAÇÃO LOCAL", "🗑️ KALDIRMA VE YEREL YENİDEN KURULUM", "🗑️ VERWIJDEREN & LOKAAL HERINSTALLEREN", "🗑️ ODINSTALOWANIE I LOKALNA REINSTALACJA" },
        ["t2_reinst_local"] = new[] { "♻️ Lokal reinstallieren (ohne Download)", "♻️ Reinstall Locally (No Download)", "♻️ Reinstalar localmente (sin descarga)", "♻️ Réinstaller localement (sans téléchargement)", "♻️ Reinstalar localmente (sem download)", "♻️ Yerel Yeniden Kur (İndirmesiz)", "♻️ Lokaal herinstalleren (zonder download)", "♻️ Reinstaluj lokalnie (bez pobierania)" },
        ["t2_uninst_keep"] = new[] { "🗑️ Aus Streamer.bot entfernen (Ordner behalten)", "🗑️ Remove from Streamer.bot (Keep Folder)", "🗑️ Quitar de Streamer.bot (mantener carpeta)", "🗑️ Retirer de Streamer.bot (garder le dossier)", "🗑️ Remover do Streamer.bot (manter pasta)", "🗑️ Streamer.bot'tan Kaldır (Klasörü Koru)", "🗑️ Uit Streamer.bot verwijderen (map behouden)", "🗑️ Usuń ze Streamer.bot (zachowaj folder)" },
        ["t2_uninst_full"] = new[] { "🔥 Vollständig deinstallieren (inkl. Ordner)", "🔥 Uninstall Completely (Incl. Folder)", "🔥 Desinstalar por completo (incl. carpeta)", "🔥 Désinstaller complètement (dossier inclus)", "🔥 Desinstalar completamente (incl. pasta)", "🔥 Tamamen Kaldır (Klasör Dahil)", "🔥 Volledig verwijderen (incl. map)", "🔥 Odinstaluj całkowicie (z folderem)" },
        ["t2_tok_title"] = new[] { "🔑 PLUGIN-SPEZIFISCHES GITHUB-TOKEN (FÜR PRIVATE REPOS)", "🔑 PLUGIN-SPECIFIC GITHUB TOKEN (FOR PRIVATE REPOS)", "🔑 TOKEN DE GITHUB DEL PLUGIN (REPOS PRIVADOS)", "🔑 JETON GITHUB DU PLUGIN (DÉPÔTS PRIVÉS)", "🔑 TOKEN GITHUB DO PLUGIN (REPOS PRIVADOS)", "🔑 EKLENTİYE ÖZEL GITHUB TOKENİ (ÖZEL DEPOLAR)", "🔑 PLUGIN-SPECIFIEK GITHUB-TOKEN (PRIVÉ-REPOS)", "🔑 TOKEN GITHUB WTYCZKI (PRYWATNE REPO)" },
        ["t2_tok_hint"] = new[] { "Speichert ein eigenes Fine-Grained Token (DPAPI-verschlüsselt) direkt in plugins\\<repo>\\data\\github_token.txt.", "Saves a dedicated fine-grained token (DPAPI-encrypted) directly in plugins\\<repo>\\data\\github_token.txt.", "Guarda un token dedicado (cifrado DPAPI) en plugins\\<repo>\\data\\github_token.txt.", "Enregistre un jeton dédié (chiffré DPAPI) dans plugins\\<repo>\\data\\github_token.txt.", "Salva um token dedicado (criptografado DPAPI) em plugins\\<repo>\\data\\github_token.txt.", "Özel bir tokeni (DPAPI şifreli) plugins\\<repo>\\data\\github_token.txt içine kaydeder.", "Slaat een eigen token (DPAPI-versleuteld) op in plugins\\<repo>\\data\\github_token.txt.", "Zapisuje dedykowany token (szyfrowany DPAPI) w plugins\\<repo>\\data\\github_token.txt." },
        ["t2_tok_save"] = new[] { "🔒 Für Plugin speichern", "🔒 Save for Plugin", "🔒 Guardar para plugin", "🔒 Enregistrer pour plugin", "🔒 Salvar para plugin", "🔒 Eklenti İçin Kaydet", "🔒 Opslaan voor plugin", "🔒 Zapisz dla wtyczki" },

        // Tab 3: Language & Texts
        ["lang_lbl"] = new[] { "🌐 Aktive Sprache:", "🌐 Active Language:", "🌐 Idioma activo:", "🌐 Langue active :", "🌐 Idioma ativo:", "🌐 Aktif Dil:", "🌐 Actieve taal:", "🌐 Aktywny język:" },
        ["lang_btn_tpl"] = new[] { "📋 Vorlage in Custom übernehmen", "📋 Copy Template to Custom", "📋 Copiar plantilla a Custom", "📋 Copier modèle vers Custom", "📋 Copiar modelo para Custom", "📋 Şablonu Özele Kopyala", "📋 Sjabloon naar Custom kopiëren", "📋 Kopiuj szablon do Custom" },
        ["lang_btn_reset"] = new[] { "↺ Zurücksetzen", "↺ Reset", "↺ Restablecer", "↺ Réinitialiser", "↺ Redefinir", "↺ Sıfırla", "↺ Resetten", "↺ Resetuj" },
        ["lang_btn_all"] = new[] { "🌍 Sprache in alle Plugins übernehmen", "🌍 Apply Language to All Plugins", "🌍 Aplicar idioma a todos los plugins", "🌍 Appliquer la langue à tous les plugins", "🌍 Aplicar idioma a todos os plugins", "🌍 Dili Tüm Eklentilere Uygula", "🌍 Taal toepassen op alle plugins", "🌍 Zastosuj język do wszystkich wtyczek" },
        ["lang_all_hint"] = new[] { "Übernimmt die gewählte Sprache in alle lokal installierten sbot_*-Plugins (settings.json inkl. Backup & Global-Variable).", "Applies the selected language to all locally installed sbot_* plugins (settings.json with backup & global variable).", "Aplica el idioma seleccionado a todos los plugins sbot_* instalados (settings.json con copia y variable global).", "Applique la langue sélectionnée à tous les plugins sbot_* installés (settings.json avec sauvegarde et variable globale).", "Aplica o idioma selecionado a todos os plugins sbot_* instalados (settings.json com backup e variável global).", "Seçilen dili yerel olarak kurulu tüm sbot_* eklentilerine uygular (yedekli settings.json ve genel değişken).", "Past de gekozen taal toe op alle lokaal geïnstalleerde sbot_*-plugins (settings.json met back-up & globale variabele).", "Stosuje wybrany język do wszystkich lokalnie zainstalowanych wtyczek sbot_* (settings.json z kopią i zmienną globalną)." },
        ["lang_edit_key"] = new[] { "Text bearbeiten: {0}", "Edit text: {0}", "Editar texto: {0}", "Modifier le texte : {0}", "Editar texto: {0}", "Metni düzenle: {0}", "Tekst bewerken: {0}", "Edytuj tekst: {0}" },
        ["lang_placeholders"] = new[] { "Klickbare Platzhalter:", "Clickable placeholders:", "Marcadores clicables:", "Variables cliquables :", "Marcadores clicáveis:", "Tıklanabilir yer tutucular:", "Klikbare tijdelijke aanduidingen:", "Klikalne znaczniki:" },
        ["lang_preview"] = new[] { "Live-Chat-Vorschau:", "Live Chat Preview:", "Vista previa del chat:", "Aperçu du chat en direct :", "Prévia do chat ao vivo:", "Canlı Sohbet Önizlemesi:", "Live chatvoorbeeld:", "Podgląd czatu na żywo:" },

        // Tab 4: Update & Channel
        ["upd_chan_title"] = new[] { "📡 UPDATE-KANAL & AUTOMATIK (PLUGIN CENTER)", "📡 UPDATE CHANNEL & AUTOMATION (PLUGIN CENTER)", "📡 CANAL DE ACTUALIZACIÓN (PLUGIN CENTER)", "📡 CANAL DE MISE À JOUR (PLUGIN CENTER)", "📡 CANAL DE ATUALIZAÇÃO (PLUGIN CENTER)", "📡 GÜNCELLEME KANALI (PLUGIN CENTER)", "📡 UPDATEKANAAL & AUTOMATISERING (PLUGIN CENTER)", "📡 KANAŁ AKTUALIZACJI (PLUGIN CENTER)" },
        ["upd_stable_radio"] = new[] { "Stable — Geprüfte GitHub Releases (empfohlen)", "Stable — Verified GitHub Releases (recommended)", "Stable — Lanzamientos verificados (recomendado)", "Stable — Releases GitHub vérifiées (recommandé)", "Stable — Releases verificados (recomendado)", "Stable — Doğrulanmış GitHub Sürümleri (önerilen)", "Stable — Geverifieerde GitHub Releases (aanbevolen)", "Stable — Zweryfikowane wydania GitHub (zalecane)" },
        ["upd_dev_radio"] = new[] { "Dev — Aktuellster dev-Branch (frühe Features)", "Dev — Latest dev branch (early features)", "Dev — Última rama dev (funciones anticipadas)", "Dev — Dernière branche dev (fonctionnalités anticipées)", "Dev — Branch dev mais recente (recursos antecipados)", "Dev — En son dev dalı (erken özellikler)", "Dev — Nieuwste dev-branch (vroege functies)", "Dev — Najnowsza gałąź dev (wczesne funkcje)" },
        ["upd_auto_chk"] = new[] { "Automatische 24h-Update-Prüfung aktivieren", "Enable automatic 24h update check", "Activar comprobación automática cada 24h", "Activer la vérification automatique toutes les 24h", "Ativar verificação automática a cada 24h", "Otomatik 24 saatlik güncelleme kontrolünü etkinleştir", "Automatische 24u-updatecontrole inschakelen", "Włącz automatyczne sprawdzanie aktualizacji co 24h" },
        ["upd_notify_chk"] = new[] { "Bei verfügbarem Update im Chat benachrichtigen", "Notify in chat when an update is available", "Notificar en el chat si hay actualización", "Notifier dans le chat si une mise à jour est disponible", "Notificar no chat quando houver atualização", "Güncelleme olduğunda sohbette bildir", "Melden in chat bij beschikbare update", "Powiadamiaj na czacie o dostępnej aktualizacji" },
        ["upd_tok_title"] = new[] { "🔑 GITHUB-TOKEN (OPTIONAL, DPAPI-VERSCHLÜSSELT)", "🔑 GITHUB TOKEN (OPTIONAL, DPAPI-ENCRYPTED)", "🔑 TOKEN DE GITHUB (OPCIONAL, CIFRADO DPAPI)", "🔑 JETON GITHUB (OPTIONNEL, CHIFFRÉ DPAPI)", "🔑 TOKEN GITHUB (OPCIONAL, CRIPTOGRAFADO DPAPI)", "🔑 GITHUB TOKENİ (İSTEĞE BAĞLI, DPAPI ŞİFRELİ)", "🔑 GITHUB-TOKEN (OPTIONEEL, DPAPI-VERSLEUTELD)", "🔑 TOKEN GITHUB (OPCJONALNY, SZYFROWANY DPAPI)" },
        ["upd_tok_save"] = new[] { "🔒 Token verschlüsselt speichern", "🔒 Save Encrypted Token", "🔒 Guardar token cifrado", "🔒 Enregistrer le jeton chiffré", "🔒 Salvar token criptografado", "🔒 Şifreli Tokeni Kaydet", "🔒 Token versleuteld opslaan", "🔒 Zapisz zaszyfrowany token" },
        ["upd_tok_clear"] = new[] { "🗑️ Entfernen", "🗑️ Remove", "🗑️ Eliminar", "🗑️ Supprimer", "🗑️ Remover", "🗑️ Kaldır", "🗑️ Verwijderen", "🗑️ Usuń" },
        ["upd_ctrl_title"] = new[] { "🚀 UPDATE-STEUERUNG", "🚀 UPDATE CONTROLS", "🚀 CONTROL DE ACTUALIZACIONES", "🚀 CONTRÔLE DES MISES À JOUR", "🚀 CONTROLE DE ATUALIZAÇÕES", "🚀 GÜNCELLEME KONTROLÜ", "🚀 UPDATEBEHEER", "🚀 STEROWANIE AKTUALIZACJĄ" },
        ["upd_installed_lbl"] = new[] { "Installierte Version:", "Installed Version:", "Versión instalada:", "Version installée :", "Versão instalada:", "Yüklü Sürüm:", "Geïnstalleerde versie:", "Zainstalowana wersja:" },
        ["upd_remote_checking"] = new[] { "Remote-Version: wird geprüft...", "Remote Version: checking...", "Versión remota: comprobando...", "Version distante : vérification...", "Versão remota: verificando...", "Uzak Sürüm: kontrol ediliyor...", "Remote versie: controleren...", "Wersja zdalna: sprawdzanie..." },
        ["upd_remote_unreach"] = new[] { "Remote-Version: nicht erreichbar", "Remote Version: unreachable", "Versión remota: inaccesible", "Version distante : inaccessible", "Versão remota: inacessível", "Uzak Sürüm: ulaşılamıyor", "Remote versie: onbereikbaar", "Wersja zdalna: nieosiągalna" },
        ["upd_remote_fmt"] = new[] { "Remote-Version: {0}", "Remote Version: {0}", "Versión remota: {0}", "Version distante : {0}", "Versão remota: {0}", "Uzak Sürüm: {0}", "Remote versie: {0}", "Wersja zdalna: {0}" },
        ["upd_status_checking"] = new[] { "Verbinde mit GitHub...", "Connecting to GitHub...", "Conectando con GitHub...", "Connexion à GitHub...", "Conectando ao GitHub...", "GitHub'a bağlanılıyor...", "Verbinden met GitHub...", "Łączenie z GitHub..." },
        ["upd_status_outdated"] = new[] { "Update verfügbar! Klicke auf 'Update herunterladen'.", "Update available! Click 'Download Update'.", "¡Actualización disponible! Haz clic en 'Descargar actualización'.", "Mise à jour disponible ! Cliquez sur 'Télécharger'.", "Atualização disponível! Clique em 'Baixar atualização'.", "Güncelleme mevcut! 'Güncellemeyi İndir'e tıklayın.", "Update beschikbaar! Klik op 'Update downloaden'.", "Dostępna aktualizacja! Kliknij 'Pobierz aktualizację'." },
        ["upd_status_ok"] = new[] { "Plugin Center ist auf dem neuesten Stand.", "Plugin Center is up to date.", "Plugin Center está actualizado.", "Plugin Center est à jour.", "Plugin Center está atualizado.", "Plugin Center güncel.", "Plugin Center is up-to-date.", "Plugin Center jest aktualny." },
        ["upd_btn_check"] = new[] { "🔍 Jetzt auf Update prüfen", "🔍 Check for Update Now", "🔍 Comprobar actualización ahora", "🔍 Vérifier les mises à jour", "🔍 Verificar atualização agora", "🔍 Şimdi Güncelleme Kontrol Et", "🔍 Nu op update controleren", "🔍 Sprawdź aktualizację teraz" },
        ["upd_btn_dl"] = new[] { "⬇️ Update herunterladen (update.sb)", "⬇️ Download Update (update.sb)", "⬇️ Descargar actualización (update.sb)", "⬇️ Télécharger la mise à jour (update.sb)", "⬇️ Baixar atualização (update.sb)", "⬇️ Güncellemeyi İndir (update.sb)", "⬇️ Update downloaden (update.sb)", "⬇️ Pobierz aktualizację (update.sb)" },
        ["upd_btn_rb"] = new[] { "↩️ Rollback auf neuestes Stable-Release", "↩️ Rollback to Latest Stable Release", "↩️ Volver a la última versión Stable", "↩️ Revenir à la dernière Stable", "↩️ Reverter para a última Stable", "↩️ Son Kararlı Sürüme Geri Dön", "↩️ Terugzetten naar laatste Stable", "↩️ Przywróć ostatnią wersję Stable" },
        ["upd_btn_open"] = new[] { "📂 Updates-Ordner öffnen", "📂 Open Updates Folder", "📂 Abrir carpeta Updates", "📂 Ouvrir dossier Updates", "📂 Abrir pasta Updates", "📂 Güncelleme Klasörünü Aç", "📂 Updatemap openen", "📂 Otwórz folder aktualizacji" },

        // Tab 5: System & Status
        ["sys_live_title"] = new[] { "📡 LIVE-STATUS & WARTUNG (1s AUTO-REFRESH)", "📡 LIVE STATUS & MAINTENANCE (1s AUTO-REFRESH)", "📡 ESTADO EN VIVO Y MANTENIMIENTO (1s AUTO)", "📡 STATUT EN DIRECT & MAINTENANCE (1s AUTO)", "📡 STATUS AO VIVO E MANUTENÇÃO (1s AUTO)", "📡 CANLI DURUM VE BAKIM (1sn OTOMATİK)", "📡 LIVE STATUS & ONDERHOUD (1s AUTO)", "📡 STATUS NA ŻYWO I KONSERWACJA (1s AUTO)" },
        ["sys_badge_ready"] = new[] { "BEREIT", "READY", "LISTO", "PRÊT", "PRONTO", "HAZIR", "GEREED", "GOTOWE" },
        ["sys_btn_reload"] = new[] { "🔄 settings.json neu laden", "🔄 Reload settings.json", "🔄 Recargar settings.json", "🔄 Recharger settings.json", "🔄 Recarregar settings.json", "🔄 settings.json Yenile", "🔄 settings.json herladen", "🔄 Przeładuj settings.json" },
        ["sys_btn_github"] = new[] { "🌐 GitHub öffnen", "🌐 Open GitHub", "🌐 Abrir GitHub", "🌐 Ouvrir GitHub", "🌐 Abrir GitHub", "🌐 GitHub'ı Aç", "🌐 GitHub openen", "🌐 Otwórz GitHub" },
        ["sys_diag_title"] = new[] { "🛠️ DIAGNOSE, DEBUG & ABLAGE", "🛠️ DIAGNOSTICS, DEBUG & STORAGE", "🛠️ DIAGNÓSTICO, DEBUG Y ALMACENAMIENTO", "🛠️ DIAGNOSTIC, DEBUG & STOCKAGE", "🛠️ DIAGNÓSTICO, DEBUG E ARMAZENAMENTO", "🛠️ TANILAMA, HATA AYIKLAMA VE DEPOLAMA", "🛠️ DIAGNOSE, DEBUG & OPSLAG", "🛠️ DIAGNOSTYKA, DEBUG I PLIKI" },
        ["sys_debug_chk"] = new[] { "Erweitertes Debug-Logging im Streamer.bot-Log aktivieren", "Enable verbose debug logging in Streamer.bot log", "Activar registro de depuración detallado en Streamer.bot", "Activer les logs de débogage détaillés dans Streamer.bot", "Ativar log de depuração detalhado no Streamer.bot", "Streamer.bot günlüğünde ayrıntılı hata ayıklamayı etkinleştir", "Uitgebreide debug-logging in Streamer.bot-log inschakelen", "Włącz szczegółowe logowanie debugowania w Streamer.bot" },
        ["sys_uninst_lbl"] = new[] { "🗑️ Deinstallations-Verhalten (Actions/Commands/Timers):", "🗑️ Uninstall Behavior (Actions/Commands/Timers):", "🗑️ Comportamiento al desinstalar (Actions/Commands/Timers):", "🗑️ Comportement de désinstallation (Actions/Commands/Timers) :", "🗑️ Comportamento ao desinstalar (Actions/Commands/Timers):", "🗑️ Kaldırma Davranışı (Actions/Commands/Timers):", "🗑️ Verwijdergedrag (Actions/Commands/Timers):", "🗑️ Zachowanie przy odinstalowaniu (Actions/Commands/Timers):" },
        ["sys_danger_title"] = new[] { "⚠️ GEFAHRENBEREICH (USER-VARIABLEN)", "⚠️ DANGER ZONE (USER VARIABLES)", "⚠️ ZONA DE PELIGRO (VARIABLES DE USUARIO)", "⚠️ ZONE DE DANGER (VARIABLES UTILISATEUR)", "⚠️ ZONA DE PERIGO (VARIÁVEIS DE USUÁRIO)", "⚠️ TEHLİKE BÖLGESİ (KULLANICI DEĞİŞKENLERİ)", "⚠️ GEVARENZONE (GEBRUIKERSVARIABELEN)", "⚠️ STREFA ZAGROŻENIA (ZMIENNE UŻYTKOWNIKA)" },
        ["sys_del_uvars"] = new[] { "Bei Deinstallation auch technische User-Variablen löschen", "Also delete technical user variables on uninstall", "Eliminar también variables técnicas de usuario al desinstalar", "Supprimer aussi les variables utilisateur techniques à la désinstallation", "Também excluir variáveis técnicas de usuário ao desinstalar", "Kaldırırken teknik kullanıcı değişkenlerini de sil", "Ook technische gebruikersvariabelen verwijderen bij de-installatie", "Usuń także techniczne zmienne użytkownika przy odinstalowaniu" },
        ["sys_del_uvars_hint"] = new[] { "User-Points & Währungen (points, rupees, coins, xp, rank, …) bleiben IMMER geschützt.", "User points & currencies (points, rupees, coins, xp, rank, …) ALWAYS remain protected.", "Los puntos y monedas (points, rupees, coins, xp, rank, …) SIEMPRE quedan protegidos.", "Les points et monnaies (points, rupees, coins, xp, rank, …) restent TOUJOURS protégés.", "Pontos e moedas (points, rupees, coins, xp, rank, …) permanecem SEMPRE protegidos.", "Kullanıcı puanları ve para birimleri (points, rupees, coins, xp, rank, …) HER ZAMAN korunur.", "Punten en valuta (points, rupees, coins, xp, rank, …) blijven ALTIJD beschermd.", "Punkty i waluty (points, rupees, coins, xp, rank, …) są ZAWSZE chronione." },
        ["sys_btn_plugin_dir"] = new[] { "📂 Plugin-Ordner", "📂 Plugin Folder", "📂 Carpeta Plugin", "📂 Dossier Plugin", "📂 Pasta do Plugin", "📂 Eklenti Klasörü", "📂 Pluginmap", "📂 Folder wtyczki" },
        ["sys_btn_data_dir"] = new[] { "📁 Data-Ordner", "📁 Data Folder", "📁 Carpeta Data", "📁 Dossier Data", "📁 Pasta Data", "📁 Veri Klasörü", "📁 Datamap", "📁 Folder Data" },
        ["sys_btn_backups_dir"] = new[] { "🗂️ Backups-Ordner", "🗂️ Backups Folder", "🗂️ Carpeta Backups", "🗂️ Dossier Backups", "🗂️ Pasta Backups", "🗂️ Yedekler Klasörü", "🗂️ Back-upmap", "🗂️ Folder kopii" },
        ["sys_btn_clear_cache"] = new[] { "📋 Katalog-Cache leeren", "📋 Clear Catalog Cache", "📋 Limpiar caché del catálogo", "📋 Vider le cache du catalogue", "📋 Limpar cache do catálogo", "📋 Katalog Önbelleğini Temizle", "📋 Cataloguscache wissen", "📋 Wyczyść pamięć katalogu" },

        // Tab 6: Changelog
        ["chg_btn_dev"] = new[] { "🧪 Dev-Commits", "🧪 Dev Commits", "🧪 Commits Dev", "🧪 Commits Dev", "🧪 Commits Dev", "🧪 Dev Commitleri", "🧪 Dev-commits", "🧪 Commity Dev" },
        ["chg_btn_stable"] = new[] { "🏷️ Releases", "🏷️ Releases", "🏷️ Releases", "🏷️ Releases", "🏷️ Releases", "🏷️ Sürümler", "🏷️ Releases", "🏷️ Wydania" },
        ["chg_btn_refresh"] = new[] { "🔄 Neu laden", "🔄 Refresh", "🔄 Actualizar", "🔄 Actualiser", "🔄 Atualizar", "🔄 Yenile", "🔄 Vernieuwen", "🔄 Odśwież" },
        ["chg_btn_github"] = new[] { "🌐 Auf GitHub", "🌐 On GitHub", "🌐 En GitHub", "🌐 Sur GitHub", "🌐 No GitHub", "🌐 GitHub'da", "🌐 Op GitHub", "🌐 Na GitHub" },
        ["chg_loading"] = new[] { "Lade GitHub-Verlauf...", "Loading GitHub history...", "Cargando historial de GitHub...", "Chargement de l'historique GitHub...", "Carregando histórico do GitHub...", "GitHub geçmişi yükleniyor...", "GitHub-geschiedenis laden...", "Ładowanie historii GitHub..." },
        ["chg_loaded"] = new[] { "{0} Einträge ({1})", "{0} entries ({1})", "{0} entradas ({1})", "{0} entrées ({1})", "{0} entradas ({1})", "{0} kayıt ({1})", "{0} items ({1})", "{0} wpisów ({1})" }
    };

    protected string UiText(string key, string lang)
    {
        if (string.IsNullOrEmpty(key)) return "";
        int idx = GetGuiLangIndex(ResolveGuiLanguage(lang));
        string[] row;
        if (GuiTexts.TryGetValue(key, out row) && row != null)
        {
            if (idx >= 0 && idx < row.Length && !string.IsNullOrEmpty(row[idx])) return row[idx];
            if (row.Length > 1 && !string.IsNullOrEmpty(row[1])) return row[1];
            if (row.Length > 0 && !string.IsNullOrEmpty(row[0])) return row[0];
        }
        return key;
    }

    protected string UiTextFmt(string key, string lang, params object[] args)
    {
        string tpl = UiText(key, lang);
        if (args == null || args.Length == 0) return tpl;
        try { return string.Format(CultureInfo.InvariantCulture, tpl, args); }
        catch { return tpl; }
    }

    private void ApplyGuiLanguageToTree(DependencyObject root, string uiLang)
    {
        if (root == null) return;
        FrameworkElement fe = root as FrameworkElement;
        if (fe != null && fe.Tag is string tagStr && tagStr.StartsWith("i18n:", StringComparison.Ordinal))
        {
            string spec = tagStr.Substring(5);
            string textKey = spec;
            string tipKey = null;
            int sep = spec.IndexOf("|tip:", StringComparison.Ordinal);
            if (sep >= 0)
            {
                textKey = spec.Substring(0, sep);
                tipKey = spec.Substring(sep + 5);
            }
            if (!string.IsNullOrEmpty(textKey))
            {
                string localized = UiText(textKey, uiLang);
                TextBlock tb = fe as TextBlock;
                if (tb != null) tb.Text = localized;
                else
                {
                    ContentControl cc = fe as ContentControl;
                    if (cc != null) cc.Content = localized;
                }
            }
            if (!string.IsNullOrEmpty(tipKey))
                fe.ToolTip = UiText(tipKey, uiLang);
        }

        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            DependencyObject dep = child as DependencyObject;
            if (dep != null)
                ApplyGuiLanguageToTree(dep, uiLang);
        }
    }

    private string NormalizeLanguage(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return DetectSystemLanguage();
        string s = raw.Trim().ToLowerInvariant().Replace("_", "-");
        switch (s)
        {
            case "custom": case "eigen": case "benutzerdefiniert": return "custom";
            case "de": case "german": case "deutsch": case "deu": return "de";
            case "en": case "english": case "eng": return "en";
            case "es": case "spanish": case "espanol": case "español": case "esp": return "es";
            case "fr": case "french": case "francais": case "français": case "fra": return "fr";
            case "pt": case "pt-br": case "ptbr": case "portuguese": case "portugues": case "português": case "por": return "pt-br";
            case "tr": case "turkish": case "turkce": case "türkçe": case "tur": return "tr";
            case "nl": case "dutch": case "nederlands": case "nld": return "nl";
            case "pl": case "polish": case "polski": case "pol": return "pl";
            default: return "en";
        }
    }

    private string GetStoredLanguageFast()
    {
        PluginCenterSettings s = GetLoadedSettings();
        if (s != null && !string.IsNullOrWhiteSpace(s.Language))
            return NormalizeLanguage(s.Language);
        string g = GetGlobalStringRaw(VarLanguage);
        return !string.IsNullOrWhiteSpace(g) ? NormalizeLanguage(g) : DetectSystemLanguage();
    }

    private string Msg(string key, string lang)
    {
        PluginCenterSettings s = GetLoadedSettings();
        string norm = NormalizeLanguage(lang);
        if (norm == "custom" && s != null && s.CustomMessages != null)
        {
            if (s.CustomMessages.TryGetValue(key, out string custom) && !string.IsNullOrWhiteSpace(custom))
                return custom;
        }
        return GetBuiltInMessage(key, norm == "custom" ? "en" : norm);
    }

    private static string GetBuiltInMessage(string key, string lang)
    {
        string l = string.IsNullOrWhiteSpace(lang) ? "en" : lang.Trim().ToLowerInvariant();
        if (l == "custom") l = "en";

        switch (l)
        {
            case "de":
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

        // Default: en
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
          <TextBlock Text=""Streamer.bot Plugin Center"" Tag=""i18n:hdr_title"" Foreground=""#F5F5FF"" FontSize=""15"" FontWeight=""Bold"" VerticalAlignment=""Center"" Margin=""0,0,12,0""/>
          <Border Background=""#2E2248"" BorderBrush=""#6B3FA0"" BorderThickness=""1"" CornerRadius=""10"" Padding=""9,2"" Margin=""0,0,8,0"" VerticalAlignment=""Center"">
            <TextBlock x:Name=""TxtHeaderVer"" Text=""v1.0.0-dev"" Foreground=""#C49BFF"" FontSize=""11"" FontWeight=""SemiBold""/>
          </Border>
          <Border x:Name=""BdChanBadge"" Background=""#3A2B12"" BorderBrush=""#B47409"" BorderThickness=""1"" CornerRadius=""10"" Padding=""9,2"" VerticalAlignment=""Center"">
            <TextBlock x:Name=""TxtChanBadge"" Text=""DEV"" Foreground=""#FBBF24"" FontSize=""11"" FontWeight=""Bold""/>
          </Border>
        </StackPanel>
        <TextBlock x:Name=""TxtHeaderCatalogInfo"" DockPanel.Dock=""Right"" Text=""Katalog wird geladen..."" Tag=""i18n:hdr_cat_loading"" Foreground=""#9A9AB0"" FontSize=""11.5"" VerticalAlignment=""Center"" HorizontalAlignment=""Right""/>
      </DockPanel>
    </Border>

    <!-- HORIZONTAL NUMBERED NAVIGATION (NO ICONS) -->
    <Border DockPanel.Dock=""Top"" Background=""{StaticResource BgNav}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,0,0,1"" Padding=""12,0"">
      <StackPanel Orientation=""Horizontal"">
        <Button x:Name=""NavBtn0"" Content=""1. Plugin Center"" Tag=""i18n:nav_0"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn1"" Content=""2. Details &amp; Aktionen"" Tag=""i18n:nav_1"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn2"" Content=""3. Sprache &amp; Texte"" Tag=""i18n:nav_2"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn3"" Content=""4. Update &amp; Kanal"" Tag=""i18n:nav_3"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn4"" Content=""5. System &amp; Status"" Tag=""i18n:nav_4"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn5"" Content=""6. Changelog"" Tag=""i18n:nav_5"" Style=""{StaticResource NavButton}""/>
      </StackPanel>
    </Border>

    <!-- FOOTER -->
    <Border DockPanel.Dock=""Bottom"" Background=""{StaticResource BgHeader}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,1,0,0"" Padding=""18,11"">
      <DockPanel>
        <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"">
          <Button x:Name=""BtnDefaults"" Content=""↺ Standardwerte"" Tag=""i18n:btn_defaults"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0"" MinWidth=""125""/>
          <Button x:Name=""BtnCancel"" Content=""Schließen"" Tag=""i18n:btn_close"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0""/>
          <Button x:Name=""BtnSave"" Content=""💾 Speichern"" Tag=""i18n:btn_save"" Style=""{StaticResource PrimaryButton}"" MinWidth=""125""/>
        </StackPanel>
        <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
          <Ellipse x:Name=""EllFooterDot"" Width=""8"" Height=""8"" Fill=""#22C55E"" Margin=""0,0,8,0""/>
          <TextBlock x:Name=""TxtStatus"" Text=""Bereit"" Tag=""i18n:status_ready"" Foreground=""#9A9AB0"" FontSize=""12"" VerticalAlignment=""Center""/>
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
          <Button x:Name=""Tab1SubBtn0"" Content=""📦 Plugin-Katalog &amp; Lokal"" Tag=""i18n:t1_sub_catalog"" Style=""{StaticResource PrimaryButton}"" Padding=""12,5"" Margin=""0,0,8,0""/>
          <Button x:Name=""Tab1SubBtn1"" Content=""🌐 Sources / Katalog"" Tag=""i18n:t1_sub_sources"" Style=""{StaticResource DarkButton}"" Padding=""12,5"" Margin=""0,0,8,0""/>
          <Button x:Name=""Tab1SubBtn2"" Content=""🔧 Erweitert (Variablen)"" Tag=""i18n:subtab_vars"" Style=""{StaticResource DarkButton}"" Padding=""12,5""/>
        </WrapPanel>

        <!-- SUB-TAB 1.0: PLUGIN CATALOG & MANAGER -->
        <Grid x:Name=""Tab1SubPanel0"" Grid.Row=""2"" Visibility=""Visible"">
          <Grid.RowDefinitions>
            <RowDefinition Height=""Auto""/>
            <RowDefinition Height=""10""/>
            <RowDefinition Height=""*""/>
          </Grid.RowDefinitions>

          <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
            <StackPanel>
              <DockPanel Margin=""0,0,0,8"">
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
                  <TextBlock Text=""Kanal:"" Tag=""i18n:t1_chan_lbl"" Foreground=""#9A9AB0"" VerticalAlignment=""Center"" Margin=""0,0,5,0""/>
                  <ComboBox x:Name=""CmbDefaultInstallChan"" Width=""86"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,8,0""/>
                  <CheckBox x:Name=""ChkAutoCloseImport"" Content=""Auto-Close (Self)"" Tag=""i18n:t1_autoclose"" ToolTip=""Schließt das Fenster automatisch beim Selbst-Update von Plugin Center (bei anderen Plugins bleibt das Fenster offen)"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                  <Button x:Name=""BtnRefreshCatalog"" Content=""🔄 Prüfen"" Tag=""i18n:t1_btn_check"" ToolTip=""Katalog &amp; Updates prüfen"" Style=""{StaticResource PrimaryButton}"" Padding=""10,6""/>
                </StackPanel>
                <WrapPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                  <Grid Width=""175"" Margin=""0,0,6,0"">
                    <TextBox x:Name=""TxtPluginSearch"" Style=""{StaticResource DarkTextBox}"" ToolTip=""Nach Name, Repo, Owner, Autor oder Tag filtern""/>
                    <TextBlock x:Name=""PhPluginSearch"" Text=""🔍 Suchen..."" Tag=""i18n:t1_ph_search"" Foreground=""#6E6E85"" FontSize=""11.5"" Margin=""10,0,8,0"" VerticalAlignment=""Center"" IsHitTestVisible=""False""/>
                  </Grid>
                  <ComboBox x:Name=""CmbPluginFilter"" Width=""150"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,6,0""/>
                  <ComboBox x:Name=""CmbCategoryFilter"" Width=""135"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,6,0""/>
                  <ComboBox x:Name=""CmbOwnerFilter"" Width=""135"" Style=""{StaticResource DarkComboBox}"" ToolTip=""Nach GitHub-Owner / Katalog-User filtern""/>
                </WrapPanel>
              </DockPanel>
              <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,8""/>
              <DockPanel>
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
                  <Button x:Name=""BtnAddRepo"" Content=""➕ Quelle hinzufügen"" Tag=""i18n:t1_btn_add_src"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                  <Button x:Name=""BtnAddAndInstallRepo"" Content=""⬇️ Laden &amp; installieren"" Tag=""i18n:t1_btn_add_inst"" Style=""{StaticResource GreenButton}"" Padding=""10,5""/>
                </StackPanel>
                <Grid Margin=""0,0,8,0"">
                  <Grid.ColumnDefinitions>
                    <ColumnDefinition Width=""Auto""/>
                    <ColumnDefinition Width=""*""/>
                    <ColumnDefinition Width=""8""/>
                    <ColumnDefinition Width=""215""/>
                  </Grid.ColumnDefinitions>
                  <TextBlock Grid.Column=""0"" Text=""🔗 GitHub:"" Foreground=""#C49BFF"" FontWeight=""SemiBold"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                  <Grid Grid.Column=""1"">
                    <TextBox x:Name=""TxtAddRepoUrl"" Style=""{StaticResource DarkTextBox}"" ToolTip=""Repo-Link (https://github.com/owner/sbot_plugin) oder Owner-Link (https://github.com/owner) zum Scannen aller sbot_*-Repos""/>
                    <TextBlock x:Name=""PhAddRepoUrl"" Text=""https://github.com/owner/repo oder https://github.com/owner"" Tag=""i18n:t1_ph_url"" Foreground=""#6E6E85"" FontSize=""11.5"" Margin=""10,0,8,0"" VerticalAlignment=""Center"" IsHitTestVisible=""False""/>
                  </Grid>
                  <Grid Grid.Column=""3"">
                    <PasswordBox x:Name=""PwdAddRepoToken"" Style=""{StaticResource DarkPasswordBox}"" ToolTip=""Optionales GitHub-Token für private Repos (wird DPAPI-verschlüsselt gespeichert)""/>
                    <TextBlock x:Name=""PhAddRepoToken"" Text=""🔑 GitHub-Token (optional)"" Tag=""i18n:t1_ph_tok"" Foreground=""#6E6E85"" FontSize=""11.5"" Margin=""10,0,8,0"" VerticalAlignment=""Center"" IsHitTestVisible=""False""/>
                  </Grid>
                </Grid>
              </DockPanel>
            </StackPanel>
          </Border>

          <ScrollViewer x:Name=""SvPlugins"" Grid.Row=""2"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
            <WrapPanel x:Name=""WpPlugins""/>
          </ScrollViewer>
        </Grid>

        <!-- SUB-TAB 1.1: SOURCES / KATALOG VERWALTUNG -->
        <Grid x:Name=""Tab1SubPanel1"" Grid.Row=""2"" Visibility=""Collapsed"">
          <Grid.RowDefinitions>
            <RowDefinition Height=""Auto""/>
            <RowDefinition Height=""12""/>
            <RowDefinition Height=""*""/>
          </Grid.RowDefinitions>
          <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
            <DockPanel>
              <Button x:Name=""BtnRescanAllSources"" DockPanel.Dock=""Right"" Content=""🔄 Alle Quellen neu scannen"" Tag=""i18n:t1_src_rescan_all"" Style=""{StaticResource PrimaryButton}"" Padding=""11,6""/>
              <StackPanel VerticalAlignment=""Center"">
                <TextBlock Text=""🌐 BENUTZERDEFINIERTE QUELLEN &amp; OWNER-KATALOGE"" Tag=""i18n:t1_src_title"" Style=""{StaticResource CardTitleStyle}"" Margin=""0,0,0,3""/>
                <TextBlock x:Name=""TxtSourcesSummary"" Text=""Standard-Katalog: neoshadow02/sbot_plugin_center • 0 benutzerdefinierte Quellen"" Style=""{StaticResource HintStyle}""/>
              </StackPanel>
            </DockPanel>
          </Border>
          <Grid Grid.Row=""2"">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width=""340""/>
              <ColumnDefinition Width=""14""/>
              <ColumnDefinition Width=""*""/>
            </Grid.ColumnDefinitions>
            <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"" Padding=""10"">
              <DockPanel>
                <TextBlock DockPanel.Dock=""Top"" Text=""📋 GESPEICHERTE CUSTOM SOURCES"" Tag=""i18n:t1_src_list"" Style=""{StaticResource CardTitleStyle}""/>
                <ListBox x:Name=""ListCustomSources"" Background=""Transparent"" BorderThickness=""0""/>
              </DockPanel>
            </Border>
            <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
              <StackPanel>
                <TextBlock x:Name=""TxtSourceSelTitle"" Text=""Quelle auswählen..."" FontSize=""16"" FontWeight=""Bold"" Foreground=""#F5F5FF"" Margin=""0,0,0,8""/>
                <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,14"">
                  <TextBlock x:Name=""TxtSourceSelInfo"" Text=""Wähle links eine hinzugefügte Quelle (Einzel-Repo oder Owner-Scan) aus, um sie neu zu scannen oder zu entfernen."" FontFamily=""Consolas"" FontSize=""12"" Foreground=""#DCDCEB"" TextWrapping=""Wrap""/>
                </Border>
                <CheckBox x:Name=""ChkRemoveSourceToken"" Content=""Beim Entfernen auch das zugehörige GitHub-Token (DPAPI) löschen"" Tag=""i18n:t1_src_rm_tok"" Margin=""0,0,0,12""/>
                <WrapPanel>
                  <Button x:Name=""BtnRescanSource"" Content=""🔄 Quelle neu scannen"" Tag=""i18n:t1_src_rescan"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,8,8""/>
                  <Button x:Name=""BtnOpenSourceGitHub"" Content=""🌐 Auf GitHub öffnen"" Tag=""i18n:t1_src_open_gh"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
                  <Button x:Name=""BtnRemoveSource"" Content=""🗑️ Quelle entfernen"" Tag=""i18n:t1_src_remove"" Style=""{StaticResource DangerButton}"" Margin=""0,0,8,8""/>
                </WrapPanel>
              </StackPanel>
            </Border>
          </Grid>
        </Grid>

        <!-- SUB-TAB 1.2: ERWEITERT (VARIABLEN) -->
        <Grid x:Name=""Tab1SubPanel2"" Grid.Row=""2"" Visibility=""Collapsed"">
          <Grid.RowDefinitions>
            <RowDefinition Height=""Auto""/>
            <RowDefinition Height=""12""/>
            <RowDefinition Height=""*""/>
          </Grid.RowDefinitions>
          <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
            <StackPanel Orientation=""Horizontal"">
              <ComboBox x:Name=""CmbVarCat"" Width=""150"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,8,0""/>
              <TextBox x:Name=""TxtVarSearch"" Width=""240"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,8,0""/>
              <Button x:Name=""BtnVarReload"" Content=""🔄 Live laden"" Tag=""i18n:var_btn_reload"" Style=""{StaticResource DarkButton}"" Padding=""10,5""/>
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
                <TextBlock Text=""🔧 VARIABLE BEARBEITEN"" Tag=""i18n:var_edit_title"" Style=""{StaticResource CardTitleStyle}""/>
                <TextBlock x:Name=""TxtVarSelKey"" Text=""(Keine Variable gewählt)"" FontWeight=""Bold"" Margin=""0,0,0,4""/>
                <TextBlock x:Name=""TxtVarSelDesc"" Text="""" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,10""/>
                <TextBox x:Name=""TxtVarEditVal"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,10""/>
                <StackPanel Orientation=""Horizontal"" Margin=""0,0,0,16"">
                  <Button x:Name=""BtnVarApply"" Content=""💾 Setzen"" Tag=""i18n:var_btn_apply"" Style=""{StaticResource PrimaryButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                  <Button x:Name=""BtnVarReset"" Content=""↺ Default"" Tag=""i18n:var_btn_reset"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                  <Button x:Name=""BtnVarUnset"" Content=""🗑 Löschen"" Tag=""i18n:var_btn_unset"" Style=""{StaticResource DangerButton}"" Padding=""10,5""/>
                </StackPanel>
                <Border Height=""1"" Background=""#323242"" Margin=""0,0,0,12""/>
                <TextBlock Text=""➕ FREIE GLOBAL-VARIABLE SETZEN"" Tag=""i18n:var_custom_title"" Style=""{StaticResource CardTitleStyle}""/>
                <TextBox x:Name=""TxtCustomVarKey"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,6"" ToolTip=""Variablenname""/>
                <TextBox x:Name=""TxtCustomVarVal"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8"" ToolTip=""Wert""/>
                <Button x:Name=""BtnCustomVarApply"" Content=""➕ Speichern"" Tag=""i18n:var_custom_apply"" Style=""{StaticResource GreenButton}"" Padding=""10,5"" HorizontalAlignment=""Left""/>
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
            <TextBlock DockPanel.Dock=""Top"" Text=""📋 PLUGINS (ÖFFENTLICH &amp; PRIVAT)"" Tag=""i18n:t2_list_title"" Style=""{StaticResource CardTitleStyle}""/>
            <ListBox x:Name=""ListDetailPlugins"" Background=""Transparent"" BorderThickness=""0""/>
          </DockPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <ScrollViewer VerticalScrollBarVisibility=""Auto"">
            <StackPanel>
              <TextBlock x:Name=""TxtDetailTitle"" Text=""Plugin auswählen..."" FontSize=""18"" FontWeight=""Bold"" Foreground=""#F5F5FF"" Margin=""0,0,0,4""/>
              <TextBlock x:Name=""TxtDetailMeta"" Text="""" Foreground=""#C49BFF"" FontSize=""12"" Margin=""0,0,0,10""/>
              <TextBlock x:Name=""TxtDetailDesc"" Text=""Wähle links ein Plugin aus oder klicke auf einer Kachel auf 'Details'."" Style=""{StaticResource HintStyle}"" FontSize=""13"" Margin=""0,0,0,14""/>
              <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,14"">
                <TextBlock x:Name=""TxtDetailStatusBox"" Text=""—"" FontFamily=""Consolas"" FontSize=""12"" Foreground=""#DCDCEB"" TextWrapping=""Wrap""/>
              </Border>
              <TextBlock Text=""⚡ AKTIONEN &amp; KANAL-STEUERUNG"" Tag=""i18n:t2_actions_title"" Style=""{StaticResource CardTitleStyle}""/>
              <WrapPanel Margin=""0,0,0,12"">
                <Button x:Name=""BtnDetInstallStable"" Content=""⬇️ Installieren (Stable import.sb)"" Tag=""i18n:t2_inst_stable"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetInstallDev"" Content=""🧪 Installieren (DEV import.sb)"" Tag=""i18n:t2_inst_dev"" Style=""{StaticResource AmberButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetUpdate"" Content=""⚡ Update laden (update.sb)"" Tag=""i18n:t2_update"" Style=""{StaticResource GreenButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetSwitchDev"" Content=""⇄ Auf DEV wechseln &amp; laden"" Tag=""i18n:t2_switch_dev"" Style=""{StaticResource AmberButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetSwitchStable"" Content=""↩️ Rollback auf Stable &amp; laden"" Tag=""i18n:t2_switch_stable"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
              </WrapPanel>
              <WrapPanel Margin=""0,0,0,14"">
                <Button x:Name=""BtnDetOpenGui"" Content=""⚙️ Plugin-Settings öffnen"" Tag=""i18n:t2_open_gui"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetOpenFolder"" Content=""📂 Plugin-Ordner"" Tag=""i18n:t2_open_dir"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetOpenGitHub"" Content=""🌐 GitHub öffnen"" Tag=""i18n:t2_open_gh"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,8""/>
              </WrapPanel>
              <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
              <TextBlock Text=""🗑️ DEINSTALLATION &amp; LOKALE REINSTALLATION"" Tag=""i18n:t2_uninst_title"" Style=""{StaticResource CardTitleStyle}""/>
              <WrapPanel Margin=""0,0,0,14"">
                <Button x:Name=""BtnDetReinstallLocal"" Content=""♻️ Lokal reinstallieren (ohne Download)"" Tag=""i18n:t2_reinst_local"" Style=""{StaticResource GreenButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetUninstallKeepDir"" Content=""🗑️ Aus Streamer.bot entfernen (Ordner behalten)"" Tag=""i18n:t2_uninst_keep"" Style=""{StaticResource AmberButton}"" Margin=""0,0,8,8""/>
                <Button x:Name=""BtnDetUninstallFull"" Content=""🔥 Vollständig deinstallieren (inkl. Ordner)"" Tag=""i18n:t2_uninst_full"" Style=""{StaticResource DangerButton}"" Margin=""0,0,8,8""/>
              </WrapPanel>
              <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
              <TextBlock Text=""🔑 PLUGIN-SPEZIFISCHES GITHUB-TOKEN (FÜR PRIVATE REPOS)"" Tag=""i18n:t2_tok_title"" Style=""{StaticResource CardTitleStyle}""/>
              <TextBlock Text=""Speichert ein eigenes Fine-Grained Token (DPAPI-verschlüsselt) direkt in plugins\&lt;repo&gt;\data\github_token.txt."" Tag=""i18n:t2_tok_hint"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,6""/>
              <Grid>
                <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                <Grid Grid.Column=""0"">
                  <PasswordBox x:Name=""PwdDetPluginToken"" Style=""{StaticResource DarkPasswordBox}""/>
                  <TextBlock x:Name=""PhDetPluginToken"" Text=""🔑 GitHub-Token für dieses Plugin"" Tag=""i18n:t1_ph_tok"" Foreground=""#6E6E85"" FontSize=""11.5"" Margin=""10,0,8,0"" VerticalAlignment=""Center"" IsHitTestVisible=""False""/>
                </Grid>
                <Button x:Name=""BtnDetSavePluginToken"" Grid.Column=""2"" Content=""🔒 Für Plugin speichern"" Tag=""i18n:t2_tok_save"" Style=""{StaticResource DarkButton}""/>
              </Grid>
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
              <TextBlock Text=""🌐 Aktive Sprache:"" Tag=""i18n:lang_lbl"" VerticalAlignment=""Center"" FontWeight=""SemiBold"" Margin=""0,0,10,0""/>
              <ComboBox x:Name=""CmbLang"" Width=""170"" Style=""{StaticResource DarkComboBox}""/>
              <Button x:Name=""BtnLoadTemplate"" Content=""📋 Vorlage in Custom übernehmen"" Tag=""i18n:lang_btn_tpl"" Style=""{StaticResource DarkButton}"" Margin=""12,0,8,0""/>
              <Button x:Name=""BtnResetTexts"" Content=""↺ Zurücksetzen"" Tag=""i18n:lang_btn_reset"" Style=""{StaticResource DarkButton}""/>
            </WrapPanel>
            <Border Height=""1"" Background=""#30303E"" Margin=""0,10,0,10""/>
            <WrapPanel VerticalAlignment=""Center"">
              <Button x:Name=""BtnApplyLangAll"" Content=""🌍 Sprache in alle Plugins übernehmen"" Tag=""i18n:lang_btn_all"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,12,0""/>
              <TextBlock x:Name=""TxtApplyLangAllHint"" Text=""Übernimmt die gewählte Sprache in alle lokal installierten sbot_*-Plugins (settings.json inkl. Backup &amp; Global-Variable)."" Tag=""i18n:lang_all_hint"" Style=""{StaticResource HintStyle}"" VerticalAlignment=""Center"" TextWrapping=""Wrap""/>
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
              <TextBlock Text=""Klickbare Platzhalter:"" Tag=""i18n:lang_placeholders"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,6""/>
              <WrapPanel x:Name=""PnlTokens"" Margin=""0,0,0,12""/>
              <TextBlock Text=""Live-Chat-Vorschau:"" Tag=""i18n:lang_preview"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,4""/>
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
            <TextBlock Text=""📡 UPDATE-KANAL &amp; AUTOMATIK (PLUGIN CENTER)"" Tag=""i18n:upd_chan_title"" Style=""{StaticResource CardTitleStyle}""/>
            <Border x:Name=""BdChanStable"" Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,8"">
              <RadioButton x:Name=""RbChanStable"" GroupName=""SelfChan"" Content=""Stable — Geprüfte GitHub Releases (empfohlen)"" Tag=""i18n:upd_stable_radio""/>
            </Border>
            <Border x:Name=""BdChanDev"" Background=""#17171E"" BorderBrush=""#9146FF"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,12"">
              <RadioButton x:Name=""RbChanDev"" GroupName=""SelfChan"" Content=""Dev — Aktuellster dev-Branch (frühe Features)"" Tag=""i18n:upd_dev_radio""/>
            </Border>
            <CheckBox x:Name=""ChkAutoUpd"" Content=""Automatische 24h-Update-Prüfung aktivieren"" Tag=""i18n:upd_auto_chk"" Margin=""0,0,0,6""/>
            <CheckBox x:Name=""ChkNotifyChat"" Content=""Bei verfügbarem Update im Chat benachrichtigen"" Tag=""i18n:upd_notify_chk"" Margin=""0,0,0,14""/>
            <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
            <TextBlock Text=""🔑 GITHUB-TOKEN (OPTIONAL, DPAPI-VERSCHLÜSSELT)"" Tag=""i18n:upd_tok_title"" Style=""{StaticResource CardTitleStyle}""/>
            <TextBlock x:Name=""TxtTokenStatus"" Text=""Status: wird geprüft..."" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,6""/>
            <PasswordBox x:Name=""PwdGitHubToken"" Style=""{StaticResource DarkPasswordBox}"" Margin=""0,0,0,8""/>
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
              <Button x:Name=""BtnSaveToken"" Grid.Column=""0"" Content=""🔒 Token verschlüsselt speichern"" Tag=""i18n:upd_tok_save"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnClearToken"" Grid.Column=""2"" Content=""🗑️ Entfernen"" Tag=""i18n:upd_tok_clear"" Style=""{StaticResource DangerButton}""/>
            </Grid>
          </StackPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <StackPanel>
            <TextBlock Text=""🚀 UPDATE-STEUERUNG"" Tag=""i18n:upd_ctrl_title"" Style=""{StaticResource CardTitleStyle}""/>
            <Border x:Name=""BdUpdBanner"" Background=""#2E2414"" BorderBrush=""#F59E0B"" BorderThickness=""1.5"" CornerRadius=""7"" Padding=""14,12"" Margin=""0,0,0,14"">
              <StackPanel>
                <TextBlock Text=""Installierte Version:"" Tag=""i18n:upd_installed_lbl"" Foreground=""#9A9AB0"" FontSize=""11""/>
                <TextBlock x:Name=""TxtUpdBannerVer"" Text=""v1.0.0-dev (DEV)"" Foreground=""#FCD34D"" FontSize=""15"" FontWeight=""Bold"" Margin=""0,2,0,4""/>
                <TextBlock x:Name=""TxtUpdBannerRemote"" Text=""Remote-Version: wird geprüft..."" Foreground=""#FCD34D"" FontSize=""12"" Margin=""0,0,0,4""/>
                <TextBlock x:Name=""TxtUpdResult"" Text=""Verbinde mit GitHub..."" Foreground=""#FDE68A"" FontSize=""11.5"" TextWrapping=""Wrap""/>
              </StackPanel>
            </Border>
            <Button x:Name=""BtnCheckUpd"" Content=""🔍 Jetzt auf Update prüfen"" Tag=""i18n:upd_btn_check"" Style=""{StaticResource DarkButton}"" Margin=""0,0,0,8""/>
            <Button x:Name=""BtnDlUpd"" Content=""⬇️ Update herunterladen (update.sb)"" Tag=""i18n:upd_btn_dl"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,0,8""/>
            <Button x:Name=""BtnRollback"" Content=""↩️ Rollback auf neuestes Stable-Release"" Tag=""i18n:upd_btn_rb"" Style=""{StaticResource AmberButton}"" Margin=""0,0,0,8""/>
            <Button x:Name=""BtnOpenUpdDir"" Content=""📂 Updates-Ordner öffnen"" Tag=""i18n:upd_btn_open"" Style=""{StaticResource DarkButton}""/>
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
              <TextBlock Text=""📡 LIVE-STATUS &amp; WARTUNG (1s AUTO-REFRESH)"" Tag=""i18n:sys_live_title"" Style=""{StaticResource CardTitleStyle}"" Margin=""0""/>
              <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
                <Ellipse x:Name=""EllLiveDot"" Width=""8"" Height=""8"" Fill=""#22C55E"" Margin=""0,0,6,0""/>
                <TextBlock x:Name=""TxtLiveBadge"" Text=""BEREIT"" Tag=""i18n:sys_badge_ready"" Foreground=""#4ADE80"" FontWeight=""Bold"" FontSize=""11""/>
              </StackPanel>
            </DockPanel>
            <StackPanel DockPanel.Dock=""Bottom"" Orientation=""Horizontal"" Margin=""0,12,0,0"">
              <Button x:Name=""BtnReloadSettings"" Content=""🔄 settings.json neu laden"" Tag=""i18n:sys_btn_reload"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0""/>
              <Button x:Name=""BtnOpenGitHub"" Content=""🌐 GitHub öffnen"" Tag=""i18n:sys_btn_github"" Style=""{StaticResource DarkButton}""/>
            </StackPanel>
            <Border x:Name=""BdLegacyVarBanner"" DockPanel.Dock=""Top"" Visibility=""Collapsed"" Background=""#2E2414"" BorderBrush=""#F59E0B"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""10,8"" Margin=""0,0,0,10"">
              <DockPanel>
                <Button x:Name=""BtnMigrateLegacyVars"" DockPanel.Dock=""Right"" Content=""🔄 Migrieren"" Style=""{StaticResource AmberButton}"" Padding=""10,4"" Margin=""10,0,0,0"" VerticalAlignment=""Center""/>
                <TextBlock x:Name=""TxtLegacyVarBannerMsg"" Text=""Legacy-Global-Variablen erkannt"" Foreground=""#FDE68A"" FontSize=""11.5"" TextWrapping=""Wrap"" VerticalAlignment=""Center""/>
              </DockPanel>
            </Border>
            <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"">
              <TextBlock x:Name=""TxtLiveBox"" Text="""" FontFamily=""Consolas"" FontSize=""12"" Foreground=""#DCDCEB"" TextWrapping=""Wrap""/>
            </Border>
          </DockPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""True"">
            <TextBlock DockPanel.Dock=""Top"" Text=""🛠️ DIAGNOSE, DEBUG &amp; ABLAGE"" Tag=""i18n:sys_diag_title"" Style=""{StaticResource CardTitleStyle}""/>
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
              <Button x:Name=""BtnOpenPluginDir"" Grid.Row=""0"" Grid.Column=""0"" Content=""📂 Plugin-Ordner"" Tag=""i18n:sys_btn_plugin_dir"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnOpenDataDir"" Grid.Row=""0"" Grid.Column=""2"" Content=""📁 Data-Ordner"" Tag=""i18n:sys_btn_data_dir"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnOpenBackupsDir"" Grid.Row=""2"" Grid.Column=""0"" Content=""🗂️ Backups-Ordner"" Tag=""i18n:sys_btn_backups_dir"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnMigrate"" Grid.Row=""2"" Grid.Column=""2"" Content=""📋 Katalog-Cache leeren"" Tag=""i18n:sys_btn_clear_cache"" Style=""{StaticResource AmberButton}""/>
            </Grid>
            <ScrollViewer VerticalScrollBarVisibility=""Auto"">
              <StackPanel>
                <CheckBox x:Name=""ChkDebug"" Content=""Erweitertes Debug-Logging im Streamer.bot-Log aktivieren"" Tag=""i18n:sys_debug_chk"" Margin=""0,0,0,10""/>
                <TextBlock Text=""🗑️ Deinstallations-Verhalten (Actions/Commands/Timers):"" Tag=""i18n:sys_uninst_lbl"" Foreground=""#C49BFF"" FontSize=""11.5"" FontWeight=""SemiBold"" Margin=""0,0,0,4""/>
                <ComboBox x:Name=""CmbUninstallMode"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,0,10""/>
                <Border Background=""#2E161B"" BorderBrush=""#EF4444"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""10,8"" Margin=""0,0,0,10"">
                  <StackPanel>
                    <TextBlock Text=""⚠️ GEFAHRENBEREICH (USER-VARIABLEN)"" Tag=""i18n:sys_danger_title"" Foreground=""#FCA5A5"" FontSize=""11"" FontWeight=""Bold"" Margin=""0,0,0,4""/>
                    <CheckBox x:Name=""ChkDeleteUserVars"" Content=""Bei Deinstallation auch technische User-Variablen löschen"" Tag=""i18n:sys_del_uvars"" Foreground=""#FECACA""/>
                    <TextBlock Text=""User-Points &amp; Währungen (points, rupees, coins, xp, rank, …) bleiben IMMER geschützt."" Tag=""i18n:sys_del_uvars_hint"" Foreground=""#FDA4AF"" FontSize=""10.5"" TextWrapping=""Wrap"" Margin=""20,3,0,0""/>
                  </StackPanel>
                </Border>
                <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"">
                  <TextBlock Text=""💾 Einheitliche Plugin-Ablagestruktur:&#x0a;• plugins\sbot_plugin_center\data\settings.json&#x0a;• plugins\sbot_plugin_center\data\catalog_cache.json&#x0a;• plugins\sbot_plugin_center\data\custom_sources.json&#x0a;• plugins\sbot_plugin_center\data\backups\ (letzte 10)&#x0a;• plugins\&lt;repo&gt;\data\github_token.txt (DPAPI pro Plugin)&#x0a;• plugins\&lt;repo&gt;\data\plugin.catalog.json (Manifest-Cache)&#x0a;• plugins\&lt;repo&gt;\updates\&lt;ver|dev-sha&gt;\import.sb | update.sb"" Foreground=""#A9A9C0"" FontSize=""11.5"" TextWrapping=""Wrap""/>
                </Border>
              </StackPanel>
            </ScrollViewer>
          </DockPanel>
        </Border>
      </Grid>

      <!-- TAB 6: CHANGELOG -->
      <Grid x:Name=""TabPanel5"" Visibility=""Collapsed"">
        <Border Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""True"">
            <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,8"">
              <TextBlock Text=""📜 LETZTE FIXES &amp; ÄNDERUNGEN (GITHUB)"" Foreground=""#D7C2FF"" FontWeight=""Bold"" FontSize=""12.5"" VerticalAlignment=""Center""/>
              <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"">
                <Button x:Name=""BtnLogDev"" Content=""🧪 Dev-Commits"" Tag=""i18n:chg_btn_dev"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                <Button x:Name=""BtnLogStable"" Content=""📦 Releases"" Tag=""i18n:chg_btn_stable"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,10,0""/>
                <Button x:Name=""BtnLogRefresh"" Content=""🔄 Aktualisieren"" Tag=""i18n:chg_btn_refresh"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                <Button x:Name=""BtnLogOpenGitHub"" Content=""🌐 Auf GitHub öffnen"" Tag=""i18n:chg_btn_github"" Style=""{StaticResource DarkButton}"" Padding=""10,5""/>
              </StackPanel>
            </DockPanel>
            <Border DockPanel.Dock=""Top"" Height=""1"" Background=""#30303E"" Margin=""0,0,0,10""/>
            <TextBlock x:Name=""TxtChangelogMeta"" DockPanel.Dock=""Top"" Text=""Klicke auf „Aktualisieren“ oder wechsle die Ansicht, um die letzten Fixes aus GitHub zu laden."" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,10""/>
            <ScrollViewer VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
              <StackPanel x:Name=""PnlChangelogList"" Margin=""0,0,4,0""/>
            </ScrollViewer>
          </DockPanel>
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

            Func<byte, byte, byte, SolidColorBrush> brush = delegate (byte r, byte g, byte b)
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
            string currentUiLang = ResolveGuiLanguage(working.Language);
            Action<string> applyGuiLanguage = null;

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
            var tab1SubBtn2 = (Button)win.FindName("Tab1SubBtn2");
            var tab1SubPanel0 = (Grid)win.FindName("Tab1SubPanel0");
            var tab1SubPanel1 = (Grid)win.FindName("Tab1SubPanel1");
            var tab1SubPanel2 = (Grid)win.FindName("Tab1SubPanel2");
            var txtPluginSearch = (TextBox)win.FindName("TxtPluginSearch");
            var phPluginSearch = (TextBlock)win.FindName("PhPluginSearch");
            var cmbPluginFilter = (ComboBox)win.FindName("CmbPluginFilter");
            var cmbCategoryFilter = (ComboBox)win.FindName("CmbCategoryFilter");
            var cmbOwnerFilter = (ComboBox)win.FindName("CmbOwnerFilter");
            var txtAddRepoUrl = (TextBox)win.FindName("TxtAddRepoUrl");
            var phAddRepoUrl = (TextBlock)win.FindName("PhAddRepoUrl");
            var pwdAddRepoToken = (PasswordBox)win.FindName("PwdAddRepoToken");
            var phAddRepoToken = (TextBlock)win.FindName("PhAddRepoToken");
            var btnAddRepo = (Button)win.FindName("BtnAddRepo");
            var btnAddAndInstallRepo = (Button)win.FindName("BtnAddAndInstallRepo");
            var cmbDefaultInstallChan = (ComboBox)win.FindName("CmbDefaultInstallChan");
            var chkAutoCloseImport = (CheckBox)win.FindName("ChkAutoCloseImport");
            var btnRefreshCatalog = (Button)win.FindName("BtnRefreshCatalog");
            var svPlugins = (ScrollViewer)win.FindName("SvPlugins");
            Panel wpPlugins = ReplaceWrapPanelWithMasonry((ScrollViewer)win.FindName("SvPlugins"), (WrapPanel)win.FindName("WpPlugins"), 340.0, 3, 14.0) ?? (Panel)win.FindName("WpPlugins");

            // Tab 1.1 Sources / Katalog controls
            var txtSourcesSummary = (TextBlock)win.FindName("TxtSourcesSummary");
            var btnRescanAllSources = (Button)win.FindName("BtnRescanAllSources");
            var listCustomSources = (ListBox)win.FindName("ListCustomSources");
            var txtSourceSelTitle = (TextBlock)win.FindName("TxtSourceSelTitle");
            var txtSourceSelInfo = (TextBlock)win.FindName("TxtSourceSelInfo");
            var chkRemoveSourceToken = (CheckBox)win.FindName("ChkRemoveSourceToken");
            var btnRescanSource = (Button)win.FindName("BtnRescanSource");
            var btnOpenSourceGitHub = (Button)win.FindName("BtnOpenSourceGitHub");
            var btnRemoveSource = (Button)win.FindName("BtnRemoveSource");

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
            var btnDetReinstallLocal = (Button)win.FindName("BtnDetReinstallLocal");
            var btnDetUninstallKeepDir = (Button)win.FindName("BtnDetUninstallKeepDir");
            var btnDetUninstallFull = (Button)win.FindName("BtnDetUninstallFull");
            var pwdDetPluginToken = (PasswordBox)win.FindName("PwdDetPluginToken");
            var phDetPluginToken = (TextBlock)win.FindName("PhDetPluginToken");
            var btnDetSavePluginToken = (Button)win.FindName("BtnDetSavePluginToken");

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
            var cmbUninstallMode = (ComboBox)win.FindName("CmbUninstallMode");
            var chkDeleteUserVars = (CheckBox)win.FindName("ChkDeleteUserVars");
            var bdLegacyVarBanner = (Border)win.FindName("BdLegacyVarBanner");
            var txtLegacyVarBannerMsg = (TextBlock)win.FindName("TxtLegacyVarBannerMsg");
            var btnMigrateLegacyVars = (Button)win.FindName("BtnMigrateLegacyVars");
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

            cmbPluginFilter.Items.Add("Alle Plugins");
            cmbPluginFilter.Items.Add("Installiert");
            cmbPluginFilter.Items.Add("Updates verfügbar");
            cmbPluginFilter.Items.Add("Noch nicht installiert");
            cmbPluginFilter.Items.Add("Nur öffentlich");
            cmbPluginFilter.Items.Add("Lokal / Privat 🔒");
            cmbPluginFilter.Items.Add("Per Link hinzugefügt");
            cmbPluginFilter.Items.Add("Kompatibel & erfüllt");
            cmbPluginFilter.SelectedIndex = 0;

            cmbCategoryFilter.Items.Add("Alle Kategorien");
            cmbCategoryFilter.SelectedIndex = 0;

            cmbOwnerFilter.Items.Add("Alle Owner");
            cmbOwnerFilter.SelectedIndex = 0;

            Action<TextBox, TextBlock> attachTextPlaceholder = delegate (TextBox tb, TextBlock ph)
            {
                if (tb == null || ph == null) return;
                Action sync = delegate { ph.Visibility = (tb.IsKeyboardFocused || !string.IsNullOrEmpty(tb.Text)) ? Visibility.Collapsed : Visibility.Visible; };
                tb.GotFocus += delegate { ph.Visibility = Visibility.Collapsed; };
                tb.LostFocus += delegate { sync(); };
                tb.TextChanged += delegate { sync(); };
                sync();
            };
            Action<PasswordBox, TextBlock> attachPasswordPlaceholder = delegate (PasswordBox pb, TextBlock ph)
            {
                if (pb == null || ph == null) return;
                Action sync = delegate { ph.Visibility = (pb.IsKeyboardFocused || !string.IsNullOrEmpty(pb.Password)) ? Visibility.Collapsed : Visibility.Visible; };
                pb.GotFocus += delegate { ph.Visibility = Visibility.Collapsed; };
                pb.LostFocus += delegate { sync(); };
                pb.PasswordChanged += delegate { sync(); };
                sync();
            };
            attachTextPlaceholder(txtPluginSearch, phPluginSearch);
            attachTextPlaceholder(txtAddRepoUrl, phAddRepoUrl);
            attachPasswordPlaceholder(pwdAddRepoToken, phAddRepoToken);
            attachPasswordPlaceholder(pwdDetPluginToken, phDetPluginToken);

            cmbDefaultInstallChan.Items.Add("stable");
            cmbDefaultInstallChan.Items.Add("dev");
            cmbDefaultInstallChan.SelectedIndex = 0;

            cmbUninstallMode.Items.Add("Immer fragen (empfohlen)");
            cmbUninstallMode.Items.Add("Automatisch beenden, aufräumen & neu starten");
            cmbUninstallMode.Items.Add("Im Hintergrund auf manuelles Beenden warten");
            cmbUninstallMode.Items.Add("Nur manuell (kein Post-Exit-Helper)");
            cmbUninstallMode.SelectedIndex = 0;

            Func<string, int> uninstallModeToIdx = delegate (string m)
            {
                switch ((m ?? "ask").Trim().ToLowerInvariant())
                {
                    case "auto_restart": return 1;
                    case "wait_exit": return 2;
                    case "manual": return 3;
                    default: return 0;
                }
            };
            Func<int, string> idxToUninstallMode = delegate (int idx)
            {
                switch (idx)
                {
                    case 1: return "auto_restart";
                    case 2: return "wait_exit";
                    case 3: return "manual";
                    default: return "ask";
                }
            };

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

            Action<string> openUrlSafe = delegate (string url)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch { }
            };

            Action<string> openFolderSafe = delegate (string dir)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
                }
                catch { }
            };

            Action<int> selectMainTab = null;
            Action loadChangelogAsync = null;
            Action<PluginRuntimeItem> bindDetailPanel = null;
            Action renderPluginCards = null;
            Action<bool> refreshCatalogAsync = null;

            selectMainTab = delegate (int idx)
            {
                for (int i = 0; i < navBtns.Length; i++)
                {
                    bool active = (i == idx);
                    tabPanels[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                    navBtns[i].Foreground = active ? brush(245, 245, 255) : brush(160, 160, 184);
                    navBtns[i].BorderBrush = active ? brush(145, 70, 255) : Brushes.Transparent;
                }
                if (idx == 5 && pnlChangelogList.Children.Count == 0 && loadChangelogAsync != null) loadChangelogAsync();
            };
            for (int ni = 0; ni < navBtns.Length; ni++)
            {
                int captured = ni;
                navBtns[ni].Click += delegate { selectMainTab(captured); };
            }

            List<CustomSourceEntry> loadedCustomSources = new List<CustomSourceEntry>();
            Action refreshCustomSourcesUi = null;

            Action<int> selectTab1Sub = delegate (int subIdx)
            {
                tab1SubPanel0.Visibility = subIdx == 0 ? Visibility.Visible : Visibility.Collapsed;
                tab1SubPanel1.Visibility = subIdx == 1 ? Visibility.Visible : Visibility.Collapsed;
                tab1SubPanel2.Visibility = subIdx == 2 ? Visibility.Visible : Visibility.Collapsed;
                tab1SubBtn0.Style = (Style)win.FindResource(subIdx == 0 ? "PrimaryButton" : "DarkButton");
                tab1SubBtn1.Style = (Style)win.FindResource(subIdx == 1 ? "PrimaryButton" : "DarkButton");
                tab1SubBtn2.Style = (Style)win.FindResource(subIdx == 2 ? "PrimaryButton" : "DarkButton");
                if (subIdx == 1 && refreshCustomSourcesUi != null) refreshCustomSourcesUi();
            };
            tab1SubBtn0.Click += delegate { selectTab1Sub(0); };
            tab1SubBtn1.Click += delegate { selectTab1Sub(1); };
            tab1SubBtn2.Click += delegate { selectTab1Sub(2); };

            Action<PluginCatalogEntry, string, bool, bool> runPluginDownload = delegate (PluginCatalogEntry entry, string channel, bool fullImport, bool force)
            {
                if (entry == null || isCatalogBusy) return;

                // Warn if requirements/compatibility are not met
                PluginRuntimeItem matchingItem = null;
                for (int ci = 0; ci < catalogItems.Count; ci++)
                {
                    if (catalogItems[ci] != null && catalogItems[ci].Entry != null &&
                        string.Equals(catalogItems[ci].Entry.Repo, entry.Repo, StringComparison.OrdinalIgnoreCase))
                    {
                        matchingItem = catalogItems[ci];
                        break;
                    }
                }
                if (fullImport && matchingItem != null && !matchingItem.CompatibleWithStreamerBot)
                {
                    string incompatMsg = "⚠️ INKOMPATIBLE STREAMER.BOT-VERSION!\n\n"
                        + "Plugin: " + entry.Name + "\n"
                        + "Erforderlich: Streamer.bot " + entry.GetEffectiveStreamerBotRange() + "\n"
                        + "Erkannt: Streamer.bot v" + DetectStreamerBotVersion() + "\n\n"
                        + "Eine Installation auf dieser Version wird nicht empfohlen und kann zu Fehlern führen.\nTrotzdem auf eigenes Risiko herunterladen?";
                    if (MessageBox.Show(win, incompatMsg, "Streamer.bot-Versionscheck fehlgeschlagen", MessageBoxButton.YesNo, MessageBoxImage.Error) != MessageBoxResult.Yes)
                        return;
                }
                else if (fullImport && matchingItem != null && !matchingItem.RequirementsMet && matchingItem.MissingRequirements != null && matchingItem.MissingRequirements.Count > 0)
                {
                    string reqText = "Für '" + entry.Name + "' sind folgende Voraussetzungen noch nicht erfüllt:\n\n• "
                        + string.Join("\n• ", matchingItem.MissingRequirements.ToArray())
                        + "\n\nTrotzdem herunterladen?";
                    if (MessageBox.Show(win, reqText, "Voraussetzungen prüfen", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                        return;
                }

                string entryOwner = entry.GetEffectiveOwner();
                bool isExternalSource = !string.Equals(entryOwner, GitHubRepoOwner, StringComparison.OrdinalIgnoreCase);
                if (isExternalSource)
                {
                    string trustKey = (entryOwner + "/" + entry.Repo).ToLowerInvariant();
                    PluginCenterSettings curSet = GetLoadedSettings();
                    bool alreadyTrusted = curSet.TrustedCustomRepos != null && curSet.TrustedCustomRepos.Contains(trustKey);
                    if (!alreadyTrusted)
                    {
                        string warnMsg = "⚠️ SICHERHEITSWARNUNG — FREMDE QUELLE!\n\n"
                            + "Quelle: " + entryOwner + "/" + entry.Repo + "\n\n"
                            + "Streamer.bot-Pakete (.sb) enthalten ausführbaren C#-Code, der mit deinen vollen Benutzerrechten läuft.\n"
                            + "Importiere Plugins aus fremden Repositories nur, wenn du dem Autor vertraust und den Code geprüft hast.\n\n"
                            + "Möchtest du dieser Quelle vertrauen und fortfahren?";
                        if (MessageBox.Show(win, warnMsg, "Fremde Quelle bestätigen", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                            return;

                        if (curSet.TrustedCustomRepos == null) curSet.TrustedCustomRepos = new List<string>();
                        if (!curSet.TrustedCustomRepos.Contains(trustKey))
                        {
                            curSet.TrustedCustomRepos.Add(trustKey);
                            SaveSettingsWithBackup(curSet, false);
                        }
                    }
                }

                isCatalogBusy = true;
                bool isThemePkg = entry.IsTheme();
                string modeName = isThemePkg
                    ? (fullImport ? "Theme-ZIP (Installation)" : "Theme-ZIP (Update)")
                    : (fullImport ? "import.sb (Neuinstallation)" : "update.sb (Update)");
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

                        bool isSelfPkg = string.Equals(entry.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase);
                        if (entry.IsTheme())
                        {
                            string themeMsg = "✅ Theme wurde direkt installiert/aktualisiert!\n\n"
                                + "Theme: " + entry.Name + " (" + res.DisplayVersion + " • " + res.Channel.ToUpperInvariant() + ")\n"
                                + "Ordner: " + FormatChatSafePath(res.FilePath) + "\n\n"
                                + "Du kannst das Theme jetzt direkt im Overlay Theme-Switcher (" + entry.GetThemeHostRepo() + ") auswählen.";
                            txtStatus.Text = "✅ Theme " + entry.Name + " (" + res.DisplayVersion + ") installiert.";
                            MessageBox.Show(win, themeMsg, entry.Name + " — Theme installiert", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                        else
                        {
                            bool copied = false;
                            try { Clipboard.SetText(res.PayloadText); copied = true; } catch { }

                            string stepHint = fullImport
                                ? "1. In Streamer.bot oben links auf 'Import' klicken\n2. Strg+V einfügen → 'Import' klicken\n3. Core-Action öffnen → 'Find Refs' → 'Save and Compile'"
                                : "1. In Streamer.bot oben links auf 'Import' klicken\n2. Strg+V einfügen → 'Overwrite Existing' aktivieren → 'Import'\n3. Core-Action öffnen → 'Save and Compile'";

                            string msg = (copied ? "✅ " + res.FileName + " wurde verifiziert (SHA-256) und in die Zwischenablage kopiert!\n\n" : "✅ " + res.FileName + " wurde gespeichert!\n\n")
                                + "Plugin: " + entry.Name + " (" + res.DisplayVersion + " • " + res.Channel.ToUpperInvariant() + ")\n"
                                + "Datei: " + FormatChatSafePath(res.FilePath) + "\n\n"
                                + stepHint
                                + (isSelfPkg ? "\n\nℹ️ Da sich Plugin Center selbst aktualisiert, wird dieses Fenster danach automatisch geschlossen." : "");

                            txtStatus.Text = "✅ " + entry.Name + " (" + res.DisplayVersion + ") bereit zum Import in Streamer.bot.";
                            MessageBox.Show(win, msg, entry.Name + " — Bereit zum Import", MessageBoxButton.OK, MessageBoxImage.Information);
                        }

                        // Only close the window on Self-Update (other plugins can be installed/updated while keeping Plugin Center open)
                        if (isSelfPkg)
                        {
                            SaveSettingsWithBackup(working, false);
                            win.Close();
                            return;
                        }

                        // Immediately refresh the updated plugin in the overview & details panel
                        for (int ci = 0; ci < catalogItems.Count; ci++)
                        {
                            PluginRuntimeItem existing = catalogItems[ci];
                            if (existing != null && existing.Entry != null &&
                                string.Equals(existing.Entry.Repo, entry.Repo, StringComparison.OrdinalIgnoreCase))
                            {
                                PluginRuntimeItem refreshed = InspectLocalPluginState(existing.Entry, existing.ActiveChannel);
                                existing.IsInstalled = refreshed.IsInstalled || fullImport;
                                existing.HasSettingsFile = refreshed.HasSettingsFile;
                                existing.InstalledVersion = !string.IsNullOrWhiteSpace(refreshed.InstalledVersion) ? refreshed.InstalledVersion : existing.InstalledVersion;
                                existing.InstalledDevSha = !string.IsNullOrWhiteSpace(refreshed.InstalledDevSha) ? refreshed.InstalledDevSha : existing.InstalledDevSha;
                                existing.HasLocalImportCache = refreshed.HasLocalImportCache;
                                existing.LocalImportSbPath = refreshed.LocalImportSbPath;
                                existing.UpdateAvailable = false;
                                if (selectedDetailItem == existing && bindDetailPanel != null)
                                    bindDetailPanel(existing);
                                break;
                            }
                        }
                        if (renderPluginCards != null) renderPluginCards();
                        refreshCatalogAsync(false);
                    }));
                });
            };

            Action<PluginRuntimeItem, string> runChannelSwitch = delegate (PluginRuntimeItem item, string targetChannel)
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

            Action<PluginRuntimeItem> runLocalReinstall = delegate (PluginRuntimeItem item)
            {
                if (item == null || item.Entry == null) return;
                string sbPath = !string.IsNullOrEmpty(item.LocalImportSbPath) ? item.LocalImportSbPath : FindLatestLocalImportSb(item.Entry.Repo);
                if (string.IsNullOrEmpty(sbPath) || !File.Exists(sbPath))
                {
                    MessageBox.Show(win, "Keine lokal gespeicherte import.sb gefunden. Bitte regulär herunterladen.", item.Entry.Name, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                if (!item.CompatibleWithStreamerBot)
                {
                    if (MessageBox.Show(win,
                        "⚠️ Streamer.bot-Version (v" + DetectStreamerBotVersion() + ") passt nicht zum erforderlichen Range (" + item.Entry.GetEffectiveStreamerBotRange() + ").\n\nTrotzdem lokal reinstallieren?",
                        "Versionscheck", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                        return;
                }
                try
                {
                    string payload = File.ReadAllText(sbPath, Encoding.UTF8).Trim();
                    if (!ValidateSbPayload(payload, out string sbErr))
                    {
                        MessageBox.Show(win, "Lokale import.sb ist ungültig: " + sbErr, item.Entry.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }
                    bool copied = false;
                    try { Clipboard.SetText(payload); copied = true; } catch { }
                    string msg = (copied ? "♻️ Lokale import.sb wurde (ohne Download) in die Zwischenablage kopiert!\n\n" : "♻️ Lokale import.sb gefunden:\n\n")
                        + "Datei: " + FormatChatSafePath(sbPath) + "\n\n"
                        + "1. In Streamer.bot oben links auf 'Import' klicken\n2. Strg+V einfügen → 'Import'\n3. Core-Action öffnen → 'Save and Compile'";
                    txtStatus.Text = "♻️ " + item.Entry.Name + " aus lokalem Cache bereit zum Import.";
                    MessageBox.Show(win, msg, item.Entry.Name + " — Lokale Reinstallation", MessageBoxButton.OK, MessageBoxImage.Information);
                    if (string.Equals(item.Entry.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
                    {
                        SaveSettingsWithBackup(working, false);
                        win.Close();
                        return;
                    }
                    item.IsInstalled = true;
                    item.UpdateAvailable = false;
                    if (selectedDetailItem == item && bindDetailPanel != null) bindDetailPanel(item);
                    if (renderPluginCards != null) renderPluginCards();
                    refreshCatalogAsync(false);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(win, "Lokale Reinstallation fehlgeschlagen: " + SanitizeLogText(ex.Message), item.Entry.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            Action<PluginRuntimeItem, bool> runPluginUninstall = delegate (PluginRuntimeItem item, bool deletePluginFolder)
            {
                if (item == null || item.Entry == null || isCatalogBusy) return;
                if (string.Equals(item.Entry.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(win, "Plugin Center kann nicht über sich selbst deinstalliert werden.", "Hinweis", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                PluginUninstallPlan plan = BuildPluginUninstallPlan(item);
                string modeLabel = deletePluginFolder
                    ? "🔥 MODUS 1 — VOLLSTÄNDIGE DEINSTALLATION (inkl. Löschen von plugins\\" + plan.Repo + ")"
                    : "🗑️ MODUS 2 — AUS STREAMER.BOT ENTFERNEN (plugins\\" + plan.Repo + " bleibt für Reinstall erhalten)";

                var preview = new StringBuilder();
                preview.AppendLine(modeLabel);
                preview.AppendLine();
                preview.AppendLine("Plugin: " + plan.PluginName + " (" + plan.Repo + ")");
                preview.AppendLine("• Global Variables: " + plan.GlobalVarKeys.Count + " (werden sofort gelöscht)");
                preview.AppendLine("• Actions: " + plan.ActionIds.Count + " | Commands: " + plan.CommandIds.Count + " | Timers: " + plan.TimerIds.Count + " | Queues: " + plan.QueueIds.Count);
                preview.AppendLine("• Gruppen-Präfix: [" + plan.Repo + "] ...");
                preview.AppendLine("• Ordner plugins\\" + plan.Repo + ": " + (deletePluginFolder ? "WIRD GELÖSCHT" : "BLEIBT ERHALTEN"));
                preview.AppendLine();
                preview.Append("Möchtest du diese Deinstallation jetzt durchführen?");

                if (MessageBox.Show(win, preview.ToString(), "Plugin deinstallieren — " + plan.PluginName, MessageBoxButton.YesNo,
                    deletePluginFolder ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                bool confirmUserVars = false;
                if (working.DeleteUserVarsOnUninstall && plan.UserVarKeys.Count > 0)
                {
                    string uvWarn = "⚠️ GEFAHRENBEREICH — EXTRA-BESTÄTIGUNG\n\n"
                        + "Sollen auch die folgenden " + plan.UserVarKeys.Count + " technischen User-Variablen für ALLE Zuschauer gelöscht werden?\n• "
                        + string.Join("\n• ", plan.UserVarKeys.ToArray())
                        + "\n\n(Währungen & Points wie 'points', 'rupees', 'coins', 'xp' bleiben geschützt.)";
                    confirmUserVars = MessageBox.Show(win, uvWarn, "Gefahrenbereich: User-Variablen löschen?", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
                }

                string effectiveMode = working.UninstallCleanupMode;
                if (effectiveMode == "ask")
                {
                    MessageBoxResult helperChoice = MessageBox.Show(win,
                        "Um Actions, Commands, Timers und Queues rückstandsfrei aus Streamer.bot zu entfernen, muss ein kurzer Post-Exit-Helper (mit automatischem Backup von data\\*.json) nach dem Beenden von Streamer.bot laufen.\n\n"
                        + "• JA = Streamer.bot jetzt schließen, aufräumen & automatisch neu starten\n"
                        + "• NEIN = Helper im Hintergrund warten lassen, bis du Streamer.bot selbst schließt\n"
                        + "• ABBRECHEN = Kein Helper (nur Global Variables & Ordner; Gruppen manuell in Streamer.bot löschen)",
                        "Actions/Commands/Timers rückstandsfrei entfernen?", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                    if (helperChoice == MessageBoxResult.Yes) effectiveMode = "auto_restart";
                    else if (helperChoice == MessageBoxResult.No) effectiveMode = "wait_exit";
                    else effectiveMode = "manual";
                }

                ExecutePluginUninstall(plan, deletePluginFolder, effectiveMode, confirmUserVars, out bool shouldCloseSb, out string resSummary);
                txtStatus.Text = "🗑️ Deinstallation von " + plan.PluginName + " abgeschlossen.";
                MessageBox.Show(win, resSummary, "Deinstallation — " + plan.PluginName, MessageBoxButton.OK, MessageBoxImage.Information);

                if (shouldCloseSb)
                {
                    SaveSettingsWithBackup(working, false);
                    win.Close();
                    try { Process.GetCurrentProcess().CloseMainWindow(); } catch { }
                    return;
                }
                refreshCatalogAsync(false);
            };

            bindDetailPanel = delegate (PluginRuntimeItem item)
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
                string owner = e.GetEffectiveOwner();
                txtDetailTitle.Text = (e.Icon ?? "🧩") + " " + e.Name + (item.IsPrivate ? "  🔒" : "");
                txtDetailMeta.Text = owner + "/" + e.Repo + "  •  " + e.Category + "  •  Autor: " + (string.IsNullOrWhiteSpace(e.Author) ? owner : e.Author) + "  •  Lizenz: " + (e.License ?? "MIT") + "  •  SB v" + e.MinStreamerBotVersion + "+";
                txtDetailDesc.Text = e.Description;

                string tagsText = (e.Tags != null && e.Tags.Count > 0) ? string.Join(", ", e.Tags.ToArray()) : "—";
                string reqSummary = item.RequirementsMet
                    ? "✅ Alle Voraussetzungen erfüllt"
                    : ("⚠️ Fehlt: " + string.Join("; ", item.MissingRequirements.ToArray()));
                if (e.Requires != null && (e.Requires.Obs || e.Requires.TtsEngine))
                {
                    var extras = new List<string>();
                    if (e.Requires.Obs) extras.Add("OBS");
                    if (e.Requires.TtsEngine) extras.Add("TTS");
                    reqSummary += "  (Hinweis: " + string.Join(", ", extras.ToArray()) + ")";
                }

                var sb = new StringBuilder();
                sb.AppendLine("Status:              " + (item.IsInstalled ? (item.UpdateAvailable ? "🔴 Update verfügbar" : "🟢 Aktuell / Installiert") : "⚪ Nicht installiert"));
                sb.AppendLine("Sichtbarkeit:        " + (item.IsPrivate ? "🔒 Privat / Lokal" : "🌐 Öffentlich") + (item.IsCustomSource ? " (Per GitHub-Link)" : ""));
                sb.AppendLine("Manifest:            " + (item.ManifestLoaded ? "✅ plugin.catalog.json geladen" : "📋 Katalog / Standard-Metadaten"));
                sb.AppendLine("GitHub-Token:        " + (string.IsNullOrWhiteSpace(item.TokenSource) ? "Kein Token" : item.TokenSource));
                sb.AppendLine("Installierte Ver.:   " + FormatInstalledVersionDisplay(item));
                sb.AppendLine("Aktiver Kanal:       " + item.ActiveChannel.ToUpperInvariant());
                sb.AppendLine("Remote-Version:      " + FormatRemoteVersionDisplay(item));
                sb.AppendLine("Voraussetzungen:     " + reqSummary);
                sb.AppendLine("SB-Versionsrange:    " + e.GetEffectiveStreamerBotRange() + " (erkannt: v" + DetectStreamerBotVersion() + ")");
                sb.AppendLine("Lokaler Import-Cache:" + (item.HasLocalImportCache ? (" ✅ " + FormatChatSafePath(item.LocalImportSbPath)) : " —"));
                sb.AppendLine("Tags:                " + tagsText);
                sb.AppendLine("Lokaler Ordner:      " + FormatChatSafePath(item.LocalPluginDir));
                sb.AppendLine("Settings-GUI Action: " + (string.IsNullOrEmpty(e.OpenGuiAction) ? "—" : e.OpenGuiAction));
                txtDetailStatusBox.Text = sb.ToString().TrimEnd();

                bool isSelfItem = string.Equals(e.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase);
                btnDetUpdate.IsEnabled = item.IsInstalled;
                btnDetOpenGui.IsEnabled = item.IsInstalled && !string.IsNullOrEmpty(e.OpenGuiAction);
                btnDetOpenFolder.IsEnabled = Directory.Exists(item.LocalPluginDir);
                btnDetReinstallLocal.IsEnabled = item.HasLocalImportCache;
                btnDetUninstallKeepDir.IsEnabled = item.IsInstalled && !isSelfItem;
                btnDetUninstallFull.IsEnabled = (item.IsInstalled || Directory.Exists(item.LocalPluginDir)) && !isSelfItem;
            };

            renderPluginCards = delegate
            {
                wpPlugins.Children.Clear();
                string search = (txtPluginSearch.Text ?? "").Trim();
                int filterIdx = cmbPluginFilter.SelectedIndex;
                string selectedCat = cmbCategoryFilter.SelectedItem != null ? cmbCategoryFilter.SelectedItem.ToString() : "Alle Kategorien";
                string selectedOwner = cmbOwnerFilter.SelectedItem != null ? cmbOwnerFilter.SelectedItem.ToString() : "Alle Owner";

                var filtered = new List<PluginRuntimeItem>();
                for (int i = 0; i < catalogItems.Count; i++)
                {
                    PluginRuntimeItem it = catalogItems[i];
                    if (it == null || it.Entry == null) continue;
                    if (filterIdx == 1 && !it.IsInstalled) continue;
                    if (filterIdx == 2 && !(it.IsInstalled && it.UpdateAvailable)) continue;
                    if (filterIdx == 3 && it.IsInstalled) continue;
                    if (filterIdx == 4 && it.IsPrivate) continue;
                    if (filterIdx == 5 && !it.IsPrivate) continue;
                    if (filterIdx == 6 && !it.IsCustomSource) continue;
                    if (filterIdx == 7 && !(it.CompatibleWithStreamerBot && it.RequirementsMet)) continue;

                    if (selectedCat != "Alle Kategorien" && !string.Equals(it.Entry.Category ?? "", selectedCat, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (selectedOwner != "Alle Owner" && !string.Equals(it.Entry.GetEffectiveOwner(), selectedOwner, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!string.IsNullOrEmpty(search))
                    {
                        bool tagMatch = false;
                        if (it.Entry.Tags != null)
                        {
                            for (int ti = 0; ti < it.Entry.Tags.Count; ti++)
                            {
                                if ((it.Entry.Tags[ti] ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) { tagMatch = true; break; }
                            }
                        }
                        bool match = tagMatch
                            || (it.Entry.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Entry.Repo ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Entry.GetEffectiveOwner() ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Entry.Author ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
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
                            ? "Noch keine Plugins geladen — klicke oben auf „🔄 Katalog & Updates prüfen“."
                            : "Keine Plugins entsprechen dem aktuellen Filter.",
                        Foreground = brush(154, 154, 176),
                        Margin = new Thickness(6, 12, 6, 12)
                    });
                    return;
                }

                for (int i = 0; i < filtered.Count; i++)
                {
                    PluginRuntimeItem it = filtered[i];
                    PluginCatalogEntry e = it.Entry;
                    string owner = e.GetEffectiveOwner();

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

                    if (e.IsTheme())
                    {
                        badges.Children.Add(new Border
                        {
                            Background = brush(18, 48, 56),
                            BorderBrush = brush(34, 211, 238),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(9),
                            Padding = new Thickness(6, 1, 6, 1),
                            Margin = new Thickness(0, 0, 5, 0),
                            ToolTip = "Theme-Paket für " + e.GetThemeHostRepo() + " (direkter ZIP-Install/Update)",
                            Child = new TextBlock { Text = "🎨 THEME", Foreground = brush(103, 232, 249), FontSize = 10, FontWeight = FontWeights.Bold }
                        });
                    }
                    if (it.IsPrivate)
                    {
                        badges.Children.Add(new Border
                        {
                            Background = brush(46, 29, 64),
                            BorderBrush = brush(168, 85, 247),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(9),
                            Padding = new Thickness(6, 1, 6, 1),
                            Margin = new Thickness(0, 0, 5, 0),
                            ToolTip = "Privates / lokales Repository (Token-Quelle: " + (it.TokenSource ?? "Kein Token") + ")",
                            Child = new TextBlock { Text = "🔒 PRIVAT", Foreground = brush(216, 180, 254), FontSize = 10, FontWeight = FontWeights.Bold }
                        });
                    }
                    if (!it.CompatibleWithStreamerBot)
                    {
                        badges.Children.Add(new Border
                        {
                            Background = brush(46, 22, 27),
                            BorderBrush = brush(239, 68, 68),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(9),
                            Padding = new Thickness(6, 1, 6, 1),
                            Margin = new Thickness(0, 0, 5, 0),
                            ToolTip = "Streamer.bot " + e.GetEffectiveStreamerBotRange() + " erforderlich (erkannt: v" + DetectStreamerBotVersion() + ")",
                            Child = new TextBlock { Text = "⚠️ SB-VER", Foreground = brush(248, 113, 113), FontSize = 10, FontWeight = FontWeights.Bold }
                        });
                    }
                    else if (!it.RequirementsMet && it.MissingRequirements != null && it.MissingRequirements.Count > 0)
                    {
                        badges.Children.Add(new Border
                        {
                            Background = brush(46, 36, 20),
                            BorderBrush = brush(245, 158, 11),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(9),
                            Padding = new Thickness(6, 1, 6, 1),
                            Margin = new Thickness(0, 0, 5, 0),
                            ToolTip = "Fehlende Voraussetzungen:\n• " + string.Join("\n• ", it.MissingRequirements.ToArray()),
                            Child = new TextBlock { Text = "⚠️ REQ", Foreground = brush(252, 211, 77), FontSize = 10, FontWeight = FontWeights.Bold }
                        });
                    }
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

                    // Owner/Repo & Category line
                    string metaLine = owner + "/" + e.Repo + "  •  " + e.Category + "  •  SB v" + e.MinStreamerBotVersion + "+";
                    if (it.IsCustomSource) metaLine += "  •  🔗 Link";
                    root.Children.Add(new TextBlock
                    {
                        Text = metaLine,
                        Foreground = brush(154, 154, 176),
                        FontSize = 11,
                        TextTrimming = TextTrimming.CharacterEllipsis,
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

                        if (it.HasLocalImportCache)
                        {
                            var btnReinst = new Button
                            {
                                Content = "♻️ Reinstall",
                                Style = (Style)win.FindResource("GreenButton"),
                                Padding = new Thickness(8, 4, 8, 4),
                                FontSize = 11.5,
                                Margin = new Thickness(0, 0, 6, 4),
                                ToolTip = "Lokal gespeicherte import.sb ohne Download kopieren"
                            };
                            btnReinst.Click += delegate { runLocalReinstall(capturedItem); };
                            btnBar.Children.Add(btnReinst);
                        }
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

                        string effectiveGuiAction = e.OpenGuiAction;
                        if (string.IsNullOrEmpty(effectiveGuiAction) && e.IsTheme())
                        {
                            string hostRepo = e.GetThemeHostRepo();
                            for (int hi = 0; hi < catalogItems.Count; hi++)
                            {
                                if (catalogItems[hi] != null && catalogItems[hi].Entry != null &&
                                    string.Equals(catalogItems[hi].Entry.Repo, hostRepo, StringComparison.OrdinalIgnoreCase) &&
                                    !string.IsNullOrEmpty(catalogItems[hi].Entry.OpenGuiAction))
                                {
                                    effectiveGuiAction = catalogItems[hi].Entry.OpenGuiAction;
                                    break;
                                }
                            }
                            if (string.IsNullOrEmpty(effectiveGuiAction) && string.Equals(hostRepo, "sbot_overlay", StringComparison.OrdinalIgnoreCase))
                                effectiveGuiAction = "[Overlay Suite] - Settings GUI - Open GUI";
                        }

                        if (!string.IsNullOrEmpty(effectiveGuiAction) && !string.Equals(e.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
                        {
                            string capturedGuiAction = effectiveGuiAction;
                            var btnGui = new Button
                            {
                                Content = e.IsTheme() ? "🎨 Theme-GUI" : "⚙️ GUI",
                                Style = (Style)win.FindResource("DarkButton"),
                                Padding = new Thickness(8, 4, 8, 4),
                                FontSize = 11.5,
                                Margin = new Thickness(0, 0, 6, 4),
                                ToolTip = "Öffnet " + capturedGuiAction
                            };
                            btnGui.Click += delegate
                            {
                                try
                                {
                                    if (!IsSafeGuiAction(capturedGuiAction)) throw new Exception("Unzulässige GUI-Action im Manifest.");
                                    CPH.RunAction(capturedGuiAction, true);
                                    txtStatus.Text = "⚙️ Öffne " + capturedItem.Entry.Name + " GUI...";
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

                    if (it.IsInstalled && !string.Equals(e.Repo, GitHubRepoName, StringComparison.OrdinalIgnoreCase))
                    {
                        var btnDel = new Button
                        {
                            Content = "🗑️",
                            Style = (Style)win.FindResource("DangerButton"),
                            Padding = new Thickness(7, 4, 7, 4),
                            FontSize = 11.5,
                            Margin = new Thickness(6, 0, 0, 4),
                            ToolTip = "Plugin deinstallieren (Details & Modi)"
                        };
                        btnDel.Click += delegate
                        {
                            bindDetailPanel(capturedItem);
                            selectMainTab(1);
                        };
                        btnBar.Children.Add(btnDel);
                    }

                    root.Children.Add(btnBar);
                    card.Child = root;
                    wpPlugins.Children.Add(card);
                }
            };

            refreshCatalogAsync = delegate (bool forceRefresh)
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

                        string prevCat = cmbCategoryFilter.SelectedItem != null ? cmbCategoryFilter.SelectedItem.ToString() : "Alle Kategorien";
                        string prevOwner = cmbOwnerFilter.SelectedItem != null ? cmbOwnerFilter.SelectedItem.ToString() : "Alle Owner";
                        isBindingUi = true;
                        cmbCategoryFilter.Items.Clear();
                        cmbCategoryFilter.Items.Add("Alle Kategorien");
                        cmbOwnerFilter.Items.Clear();
                        cmbOwnerFilter.Items.Add("Alle Owner");
                        for (int i = 0; i < catalogItems.Count; i++)
                        {
                            string cat = (catalogItems[i].Entry.Category ?? "").Trim();
                            if (!string.IsNullOrEmpty(cat) && !cmbCategoryFilter.Items.Contains(cat))
                                cmbCategoryFilter.Items.Add(cat);
                            string own = catalogItems[i].Entry.GetEffectiveOwner();
                            if (!string.IsNullOrEmpty(own) && !cmbOwnerFilter.Items.Contains(own))
                                cmbOwnerFilter.Items.Add(own);
                        }
                        cmbCategoryFilter.SelectedItem = cmbCategoryFilter.Items.Contains(prevCat) ? prevCat : "Alle Kategorien";
                        cmbOwnerFilter.SelectedItem = cmbOwnerFilter.Items.Contains(prevOwner) ? prevOwner : "Alle Owner";
                        isBindingUi = false;

                        listDetailPlugins.Items.Clear();
                        for (int i = 0; i < catalogItems.Count; i++)
                            listDetailPlugins.Items.Add((catalogItems[i].Entry.Icon ?? "🧩") + " " + catalogItems[i].Entry.Name + (catalogItems[i].IsPrivate ? " 🔒" : ""));
                        if (catalogItems.Count > 0 && selectedDetailItem == null)
                        {
                            listDetailPlugins.SelectedIndex = 0;
                            bindDetailPanel(catalogItems[0]);
                        }
                        if (refreshCustomSourcesUi != null) refreshCustomSourcesUi();
                        renderPluginCards();
                    }));
                });
            };

            Action<CustomSourceEntry> bindSelectedSource = delegate (CustomSourceEntry cs)
            {
                if (cs == null)
                {
                    txtSourceSelTitle.Text = "Quelle auswählen...";
                    txtSourceSelInfo.Text = "Wähle links eine hinzugefügte Quelle (Einzel-Repo oder Owner-Scan) aus, um sie neu zu scannen oder zu entfernen.";
                    btnRescanSource.IsEnabled = false;
                    btnOpenSourceGitHub.IsEnabled = false;
                    btnRemoveSource.IsEnabled = false;
                    return;
                }
                bool isOwner = cs.IsOwnerSource();
                bool isPriv = string.Equals(cs.Visibility, "private", StringComparison.OrdinalIgnoreCase);
                ResolveTokenForRepo(isOwner ? "" : cs.Repo, out string tokSrc, cs.Owner);

                txtSourceSelTitle.Text = (isOwner ? "👤 Owner-Katalog: " + cs.Owner : "📦 Repo: " + cs.Owner + "/" + cs.Repo) + (isPriv ? "  🔒" : "");
                var sb = new StringBuilder();
                sb.AppendLine("Quellen-Typ:   " + (isOwner ? "Owner-Scan (alle sbot_*-Repos)" : "Einzelnes Repository"));
                sb.AppendLine("GitHub-Owner:  " + cs.Owner);
                if (!isOwner) sb.AppendLine("Repository:    " + cs.Repo);
                sb.AppendLine("Sichtbarkeit:  " + (isPriv ? "🔒 Privat" : "🌐 Öffentlich"));
                sb.AppendLine("GitHub-Token:  " + tokSrc);
                sb.AppendLine("Hinzugefügt:   " + (string.IsNullOrWhiteSpace(cs.AddedUtc) ? "—" : cs.AddedUtc));
                if (isOwner)
                {
                    int cnt = cs.DiscoveredRepos != null ? cs.DiscoveredRepos.Count : 0;
                    sb.AppendLine("Gefundene sbot_*-Plugins (" + cnt + "):");
                    if (cnt == 0)
                        sb.AppendLine("  (keine gefunden)");
                    else
                    {
                        for (int ri = 0; ri < cnt; ri++)
                            sb.AppendLine("  • " + cs.DiscoveredRepos[ri].Repo + " (" + cs.DiscoveredRepos[ri].Name + ")");
                    }
                }
                else if (cs.CachedManifest != null)
                {
                    sb.AppendLine("Plugin-Name:   " + cs.CachedManifest.Name);
                    sb.AppendLine("Kategorie:     " + cs.CachedManifest.Category);
                }
                txtSourceSelInfo.Text = sb.ToString().TrimEnd();
                btnRescanSource.IsEnabled = true;
                btnOpenSourceGitHub.IsEnabled = true;
                btnRemoveSource.IsEnabled = true;
            };

            refreshCustomSourcesUi = delegate
            {
                loadedCustomSources = LoadCustomSources();
                int ownerCnt = 0;
                int repoCnt = 0;
                listCustomSources.Items.Clear();
                for (int i = 0; i < loadedCustomSources.Count; i++)
                {
                    CustomSourceEntry cs = loadedCustomSources[i];
                    bool isOwner = cs.IsOwnerSource();
                    bool isPriv = string.Equals(cs.Visibility, "private", StringComparison.OrdinalIgnoreCase);
                    if (isOwner)
                    {
                        ownerCnt++;
                        int cnt = cs.DiscoveredRepos != null ? cs.DiscoveredRepos.Count : 0;
                        listCustomSources.Items.Add("👤 " + cs.Owner + "  (" + cnt + " sbot_*)" + (isPriv ? " 🔒" : ""));
                    }
                    else
                    {
                        repoCnt++;
                        listCustomSources.Items.Add("📦 " + cs.Owner + "/" + cs.Repo + (isPriv ? " 🔒" : ""));
                    }
                }
                txtSourcesSummary.Text = "Standard-Katalog: " + GitHubRepoOwner + "/" + GitHubRepoName
                    + "  •  " + loadedCustomSources.Count + " Custom Source(s) (" + ownerCnt + " Owner, " + repoCnt + " Repos)";
                if (loadedCustomSources.Count > 0)
                {
                    if (listCustomSources.SelectedIndex < 0 || listCustomSources.SelectedIndex >= loadedCustomSources.Count)
                        listCustomSources.SelectedIndex = 0;
                    bindSelectedSource(loadedCustomSources[listCustomSources.SelectedIndex]);
                }
                else
                {
                    bindSelectedSource(null);
                }
            };

            listCustomSources.SelectionChanged += delegate
            {
                int idx = listCustomSources.SelectedIndex;
                bindSelectedSource(idx >= 0 && idx < loadedCustomSources.Count ? loadedCustomSources[idx] : null);
            };
            btnRescanAllSources.Click += delegate { refreshCatalogAsync(true); };
            btnOpenSourceGitHub.Click += delegate
            {
                int idx = listCustomSources.SelectedIndex;
                if (idx < 0 || idx >= loadedCustomSources.Count) return;
                CustomSourceEntry cs = loadedCustomSources[idx];
                openUrlSafe(cs.IsOwnerSource() ? ("https://github.com/" + cs.Owner) : ("https://github.com/" + cs.Owner + "/" + cs.Repo));
            };
            btnRescanSource.Click += delegate
            {
                int idx = listCustomSources.SelectedIndex;
                if (idx < 0 || idx >= loadedCustomSources.Count || isCatalogBusy) return;
                CustomSourceEntry cs = loadedCustomSources[idx];
                string url = cs.IsOwnerSource() ? ("https://github.com/" + cs.Owner) : ("https://github.com/" + cs.Owner + "/" + cs.Repo);
                string defChan = working.DefaultInstallChannel;
                isCatalogBusy = true;
                txtStatus.Text = "🔄 Scanne Quelle " + url + "...";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    bool ok = AddOrInspectCustomRepoSource(url, "", defChan, out _, out string msg);
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        isCatalogBusy = false;
                        if (isWindowClosed) return;
                        txtStatus.Text = ok ? msg : ("❌ " + msg);
                        refreshCustomSourcesUi();
                        refreshCatalogAsync(true);
                    }));
                });
            };
            btnRemoveSource.Click += delegate
            {
                int idx = listCustomSources.SelectedIndex;
                if (idx < 0 || idx >= loadedCustomSources.Count) return;
                CustomSourceEntry cs = loadedCustomSources[idx];
                string label = cs.IsOwnerSource() ? ("Owner-Quelle '" + cs.Owner + "'") : (cs.Owner + "/" + cs.Repo);
                bool delTok = chkRemoveSourceToken.IsChecked == true;
                if (MessageBox.Show(win,
                    "Möchtest du " + label + " wirklich aus den Custom Sources entfernen?" + (delTok ? "\n(Das zugehörige GitHub-Token wird ebenfalls gelöscht.)" : ""),
                    "Quelle entfernen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                if (RemoveCustomSource(cs, delTok, out string rmMsg))
                {
                    txtStatus.Text = rmMsg;
                    refreshCustomSourcesUi();
                    refreshCatalogAsync(false);
                }
                else
                {
                    MessageBox.Show(win, rmMsg, "Quelle entfernen", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };

            Action<bool> addRepoFromLinkAsync = delegate (bool installImmediately)
            {
                if (isCatalogBusy) return;
                string normalizedUrl = NormalizeGitHubSourceUrlInput(txtAddRepoUrl.Text);
                if (!string.IsNullOrEmpty(normalizedUrl) && !string.Equals(txtAddRepoUrl.Text, normalizedUrl, StringComparison.Ordinal))
                {
                    txtAddRepoUrl.Text = normalizedUrl;
                    txtAddRepoUrl.CaretIndex = normalizedUrl.Length;
                }
                string rawUrl = normalizedUrl;
                string optTok = (pwdAddRepoToken.Password ?? "").Trim();
                string defChan = working.DefaultInstallChannel;
                bool isOwnerLink = TryParseGitHubSourceUrl(rawUrl, out string parsedOwner, out _, out bool ownerOnly, out _) && ownerOnly;
                isCatalogBusy = true;
                txtStatus.Text = isOwnerLink
                    ? ("👤 Durchsuche GitHub-Owner '" + parsedOwner + "' nach sbot_*-Repos...")
                    : ("🔗 Prüfe GitHub-Repository " + rawUrl + "...");

                ThreadPool.QueueUserWorkItem(delegate
                {
                    bool ok = AddOrInspectCustomRepoSource(rawUrl, optTok, defChan, out PluginRuntimeItem added, out string msg);
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        isCatalogBusy = false;
                        if (isWindowClosed) return;
                        if (!ok)
                        {
                            txtStatus.Text = "❌ " + msg;
                            MessageBox.Show(win, msg, "GitHub-Quelle hinzufügen", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        txtAddRepoUrl.Clear();
                        pwdAddRepoToken.Clear();
                        txtStatus.Text = msg;
                        refreshCustomSourcesUi();
                        if (installImmediately && !isOwnerLink && added != null && added.Entry != null)
                        {
                            runPluginDownload(added.Entry, defChan, true, true);
                        }
                        else
                        {
                            refreshCatalogAsync(true);
                        }
                    }));
                });
            };

            txtPluginSearch.TextChanged += delegate { if (!isBindingUi) renderPluginCards(); };
            cmbPluginFilter.SelectionChanged += delegate { if (!isBindingUi) renderPluginCards(); };
            cmbCategoryFilter.SelectionChanged += delegate { if (!isBindingUi) renderPluginCards(); };
            cmbOwnerFilter.SelectionChanged += delegate { if (!isBindingUi) renderPluginCards(); };
            btnAddRepo.Click += delegate { addRepoFromLinkAsync(false); };
            btnAddAndInstallRepo.Click += delegate { addRepoFromLinkAsync(true); };
            txtAddRepoUrl.LostFocus += delegate
            {
                string norm = NormalizeGitHubSourceUrlInput(txtAddRepoUrl.Text);
                if (!string.IsNullOrEmpty(norm) && !string.Equals(txtAddRepoUrl.Text, norm, StringComparison.Ordinal))
                    txtAddRepoUrl.Text = norm;
            };
            txtAddRepoUrl.KeyDown += delegate (object sObj, System.Windows.Input.KeyEventArgs eKey)
            {
                if (eKey.Key == System.Windows.Input.Key.Enter || eKey.Key == System.Windows.Input.Key.Return)
                {
                    eKey.Handled = true;
                    addRepoFromLinkAsync(false);
                }
            };
            pwdAddRepoToken.KeyDown += delegate (object sObj, System.Windows.Input.KeyEventArgs eKey)
            {
                if (eKey.Key == System.Windows.Input.Key.Enter || eKey.Key == System.Windows.Input.Key.Return)
                {
                    eKey.Handled = true;
                    addRepoFromLinkAsync(false);
                }
            };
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
                    try { if (IsSafeGuiAction(selectedDetailItem.Entry.OpenGuiAction)) CPH.RunAction(selectedDetailItem.Entry.OpenGuiAction, true); } catch { }
                }
            };
            btnDetOpenFolder.Click += delegate { if (selectedDetailItem != null) openFolderSafe(selectedDetailItem.LocalPluginDir); };
            btnDetOpenGitHub.Click += delegate
            {
                if (selectedDetailItem != null && selectedDetailItem.Entry != null)
                    openUrlSafe("https://github.com/" + selectedDetailItem.Entry.GetEffectiveOwner() + "/" + selectedDetailItem.Entry.Repo);
            };
            btnDetReinstallLocal.Click += delegate { if (selectedDetailItem != null) runLocalReinstall(selectedDetailItem); };
            btnDetUninstallKeepDir.Click += delegate { if (selectedDetailItem != null) runPluginUninstall(selectedDetailItem, false); };
            btnDetUninstallFull.Click += delegate { if (selectedDetailItem != null) runPluginUninstall(selectedDetailItem, true); };
            btnDetSavePluginToken.Click += delegate
            {
                if (selectedDetailItem == null || selectedDetailItem.Entry == null) return;
                string rawTok = (pwdDetPluginToken.Password ?? "").Trim();
                if (string.IsNullOrEmpty(rawTok)) return;
                string repo = selectedDetailItem.Entry.Repo;
                try
                {
                    SaveSecretFile(Path.Combine(GetPluginDataDir(repo), GitHubTokenFileName), rawTok);
                    pwdDetPluginToken.Clear();
                    txtStatus.Text = "🔐 Token für " + repo + " DPAPI-verschlüsselt gespeichert — prüfe neu...";
                    refreshCatalogAsync(true);
                }
                catch (Exception ex)
                {
                    txtStatus.Text = "❌ " + SanitizeLogText(ex.Message);
                    MessageBox.Show(win, SanitizeLogText(ex.Message), "Plugin-Token", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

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
                string curLang = cmbLang.SelectedItem != null ? cmbLang.SelectedItem.ToString() : currentUiLang;
                lblEditKey.Text = UiTextFmt("lang_edit_key", currentUiLang, key);
                suppressMsg = true;
                if (curLang == "custom" && working.CustomMessages.TryGetValue(key, out string cv) && !string.IsNullOrEmpty(cv))
                    txtMsgEditor.Text = cv;
                else
                    txtMsgEditor.Text = GetBuiltInMessage(key, curLang == "custom" ? "en" : curLang);
                suppressMsg = false;
                updateChatPreview();
            };
            listMsgs.SelectionChanged += delegate { loadSelectedMsg(); };
            cmbLang.SelectionChanged += delegate
            {
                if (cmbLang.SelectedItem != null) working.Language = NormalizeLanguage(cmbLang.SelectedItem.ToString());
                if (!isBindingUi && applyGuiLanguage != null) applyGuiLanguage(working.Language);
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
            Action<string> styleUpdateBanner = delegate (string state)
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

            Action<string> applyChanBadge = delegate (string chan)
            {
                bool isDev = string.Equals(chan, "dev", StringComparison.OrdinalIgnoreCase);
                bdChanBadge.Background = isDev ? brush(58, 43, 18) : brush(20, 50, 34);
                bdChanBadge.BorderBrush = isDev ? brush(180, 116, 9) : brush(34, 197, 94);
                txtChanBadge.Foreground = isDev ? brush(251, 191, 36) : brush(74, 222, 128);
                txtChanBadge.Text = UiText(isDev ? "hdr_chan_dev" : "hdr_chan_stable", currentUiLang);
                txtHeaderVer.Text = "v" + ScriptVersion;
                win.Title = UiTextFmt("win_title_fmt", currentUiLang, ScriptVersion, isDev ? "DEV" : "STABLE");
            };

            Action<string, bool> runSelfUpdateCheckAsync = delegate (string chan, bool force)
            {
                int seq = Interlocked.Increment(ref updateCheckSeq);
                styleUpdateBanner("unknown");
                txtUpdBannerVer.Text = "v" + ScriptVersion + " (" + chan.ToUpperInvariant() + ")";
                txtUpdBannerRemote.Text = UiText("upd_remote_checking", currentUiLang);
                txtUpdResult.Text = UiText("upd_status_checking", currentUiLang);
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
                            txtUpdBannerRemote.Text = UiText("upd_remote_unreach", currentUiLang);
                            txtUpdResult.Text = self.RemoteError;
                        }
                        else if (self.UpdateAvailable)
                        {
                            styleUpdateBanner("outdated");
                            txtUpdBannerVer.Text = FormatInstalledVersionDisplay(self) + " (" + chan.ToUpperInvariant() + ")";
                            txtUpdBannerRemote.Text = UiTextFmt("upd_remote_fmt", currentUiLang, FormatRemoteVersionDisplay(self));
                            txtUpdResult.Text = UiText("upd_status_outdated", currentUiLang);
                        }
                        else
                        {
                            styleUpdateBanner("ok");
                            txtUpdBannerVer.Text = FormatInstalledVersionDisplay(self) + " (" + chan.ToUpperInvariant() + ")";
                            txtUpdBannerRemote.Text = UiTextFmt("upd_remote_fmt", currentUiLang, FormatRemoteVersionDisplay(self));
                            txtUpdResult.Text = UiText("upd_status_ok", currentUiLang);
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
            Action refreshLegacyVarBanner = delegate
            {
                try
                {
                    List<LegacyVarMigrationItem> legacy = ScanLegacyGlobalVariables();
                    if (legacy.Count > 0)
                    {
                        string sample = legacy[0].OldKey + " → " + legacy[0].NewKey;
                        txtLegacyVarBannerMsg.Text = "⚠️ " + legacy.Count + " Legacy-Global-Variable(n) erkannt (z. B. " + sample + "). Einheitliche Migration auf sbot_<plugin>_* empfohlen!";
                        bdLegacyVarBanner.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        bdLegacyVarBanner.Visibility = Visibility.Collapsed;
                    }
                }
                catch { bdLegacyVarBanner.Visibility = Visibility.Collapsed; }
            };

            btnMigrateLegacyVars.Click += delegate
            {
                List<LegacyVarMigrationItem> legacy = ScanLegacyGlobalVariables();
                if (legacy.Count == 0)
                {
                    bdLegacyVarBanner.Visibility = Visibility.Collapsed;
                    MessageBox.Show(win, "Keine Legacy-Global-Variablen mehr vorhanden.", "Variablen-Migration", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var sb = new StringBuilder();
                sb.AppendLine("Es wurden " + legacy.Count + " Legacy-Global-Variablen gefunden (User-Points & Währungen bleiben unangetastet):");
                sb.AppendLine();
                for (int i = 0; i < Math.Min(12, legacy.Count); i++)
                    sb.AppendLine("• " + legacy[i].OldKey + "  →  " + legacy[i].NewKey);
                if (legacy.Count > 12) sb.AppendLine("… und " + (legacy.Count - 12) + " weitere.");
                sb.AppendLine();
                sb.Append("Vor der Migration wird automatisch ein JSON-Backup angelegt.\n\n• JA = Migrieren UND alte Legacy-Keys entfernen\n• NEIN = Migrieren, aber alte Legacy-Keys zur Sicherheit behalten\n• ABBRECHEN = Nichts ändern");

                MessageBoxResult choice = MessageBox.Show(win, sb.ToString(), "Legacy-Global-Variablen migrieren", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel) return;

                bool removeOld = (choice == MessageBoxResult.Yes);
                bool ok = MigrateLegacyGlobalVariables(removeOld, out _, out string migMsg);
                refreshLegacyVarBanner();
                txtStatus.Text = ok ? "🔄 Legacy-Global-Variablen migriert." : ("❌ " + migMsg);
                MessageBox.Show(win, migMsg, "Variablen-Migration", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Error);
            };

            cmbUninstallMode.SelectionChanged += delegate
            {
                if (isBindingUi) return;
                working.UninstallCleanupMode = idxToUninstallMode(cmbUninstallMode.SelectedIndex);
            };
            chkDeleteUserVars.Click += delegate
            {
                if (isBindingUi) return;
                if (chkDeleteUserVars.IsChecked == true)
                {
                    MessageBoxResult warnRes = MessageBox.Show(win,
                        "⚠️ GEFAHRENBEREICH — EXTRA-BESTÄTIGUNG\n\n"
                        + "Wenn diese Option aktiv ist, kann beim Deinstallieren eines Plugins das Löschen technischer User-Variablen für ALLE Zuschauer angeboten werden.\n\n"
                        + "User-Points & Währungen (points, rupees, coins, xp, rank, …) bleiben weiterhin strikt geschützt.\n\n"
                        + "Option im Gefahrenbereich wirklich aktivieren?",
                        "Gefahrenbereich aktivieren?", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (warnRes != MessageBoxResult.Yes)
                    {
                        isBindingUi = true;
                        chkDeleteUserVars.IsChecked = false;
                        isBindingUi = false;
                        working.DeleteUserVarsOnUninstall = false;
                        return;
                    }
                    working.DeleteUserVarsOnUninstall = true;
                }
                else
                {
                    working.DeleteUserVarsOnUninstall = false;
                }
            };

            Action refreshLiveStatus = delegate
            {
                int instCount = 0;
                int updCount = 0;
                int privCount = 0;
                int customCount = 0;
                for (int i = 0; i < catalogItems.Count; i++)
                {
                    if (catalogItems[i].IsInstalled) instCount++;
                    if (catalogItems[i].IsInstalled && catalogItems[i].UpdateAvailable) updCount++;
                    if (catalogItems[i].IsPrivate) privCount++;
                    if (catalogItems[i].IsCustomSource) customCount++;
                }
                var sb = new StringBuilder();
                sb.AppendLine("Plugin Center Version:  v" + ScriptVersion + " (" + working.UpdateChannel.ToUpperInvariant() + ")");
                sb.AppendLine("Streamer.bot Version:   v" + DetectStreamerBotVersion());
                sb.AppendLine("Plugins gesamt:         " + catalogItems.Count + " (" + privCount + " privat/lokal 🔒, " + customCount + " per Link)");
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
                lock (CacheLock) { CachedPublicRepos = null; RemoteStatusCache.Clear(); HttpCache.Clear(); }
                string cp = Path.Combine(GetPluginDataDir(GitHubRepoName), CatalogCacheFileName);
                try { if (File.Exists(cp)) File.Delete(cp); } catch { }
                txtStatus.Text = "🧹 Katalog-Cache geleert — lade neu...";
                refreshCatalogAsync(true);
            };

            // Tab 6: Changelog
            loadChangelogAsync = delegate
            {
                pnlChangelogList.Children.Clear();
                txtChangelogMeta.Text = UiText("chg_loading", currentUiLang);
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
                            string srcErr = mode == "dev" ? "neoshadow02/sbot_plugin_center (Branch: dev)" : "neoshadow02/sbot_plugin_center (Releases)";
                            txtChangelogMeta.Text = "Quelle: " + srcErr + "  •  Fehler beim Laden";
                            pnlChangelogList.Children.Add(new Border { Background = brush(54, 25, 31), BorderBrush = brush(142, 42, 54), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Child = new TextBlock { Text = "Changelog konnte nicht geladen werden: " + err, Foreground = brush(255, 180, 180), TextWrapping = TextWrapping.Wrap, FontSize = 12.5 } });
                            return;
                        }
                        string srcLabel = mode == "dev" ? "neoshadow02/sbot_plugin_center (Branch: dev)" : "neoshadow02/sbot_plugin_center (Releases)";
                        txtChangelogMeta.Text = "Quelle: " + srcLabel + "  •  " + entries.Count + " Einträge  •  Stand: " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                        for (int i = 0; i < entries.Count; i++)
                        {
                            string shaOrTag = entries[i].Item1 ?? "";
                            string dateStr = entries[i].Item2 ?? "";
                            string title = entries[i].Item3 ?? "";
                            bool isDev = mode == "dev";
                            string badgeText = isDev ? "COMMIT" : "RELEASE";
                            string lowerT = title.ToLowerInvariant();
                            if (isDev)
                            {
                                if (lowerT.StartsWith("fix") || lowerT.Contains("bugfix") || lowerT.Contains("hotfix")) badgeText = "FIX";
                                else if (lowerT.StartsWith("feat") || lowerT.StartsWith("add ")) badgeText = "FEAT";
                                else if (lowerT.StartsWith("chore") || lowerT.StartsWith("refactor") || lowerT.StartsWith("docs")) badgeText = "CHORE";
                            }
                            SolidColorBrush bBg = brush(34, 34, 46);
                            SolidColorBrush bBd = brush(78, 78, 102);
                            SolidColorBrush bFg = brush(210, 210, 228);
                            if (badgeText == "FIX") { bBg = brush(20, 50, 34); bBd = brush(34, 197, 94); bFg = brush(74, 222, 128); }
                            else if (badgeText == "FEAT" || badgeText == "RELEASE") { bBg = brush(46, 34, 72); bBd = brush(145, 70, 255); bFg = brush(196, 155, 255); }

                            var row = new Border { Background = brush(23, 23, 30), BorderBrush = brush(50, 50, 66), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8) };
                            var stack = new StackPanel();
                            var topDock = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 6) };

                            string openUrl = isDev ? GitHubDevCommitsWebUrl : GitHubReleasesWebUrl;
                            var btnOpen = new Button { Content = "↗ GitHub", Style = (Style)win.FindResource("DarkButton"), Padding = new Thickness(10, 3, 10, 3), FontSize = 11.5 };
                            btnOpen.Click += delegate { openUrlSafe(openUrl); };
                            DockPanel.SetDock(btnOpen, Dock.Right);
                            topDock.Children.Add(btnOpen);

                            var leftMeta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                            var badge = new Border { Background = bBg, BorderBrush = bBd, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 8, 0) };
                            badge.Child = new TextBlock { Text = badgeText, Foreground = bFg, FontSize = 10.5, FontWeight = FontWeights.Bold };
                            leftMeta.Children.Add(badge);
                            if (!string.IsNullOrEmpty(shaOrTag))
                                leftMeta.Children.Add(new TextBlock { Text = shaOrTag, Foreground = brush(167, 139, 250), FontFamily = new FontFamily("Consolas"), FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                            if (!string.IsNullOrEmpty(dateStr))
                                leftMeta.Children.Add(new TextBlock { Text = dateStr, Foreground = brush(140, 140, 165), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
                            DockPanel.SetDock(leftMeta, Dock.Left);
                            topDock.Children.Add(leftMeta);

                            stack.Children.Add(topDock);
                            stack.Children.Add(new TextBlock { Text = title, Foreground = brush(240, 240, 248), FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                            row.Child = stack;
                            pnlChangelogList.Children.Add(row);
                        }
                    }));
                });
            };
            Action styleLogModeButtons = delegate
            {
                bool isDev = currentChangelogMode == "dev";
                btnLogDev.BorderBrush = isDev ? brush(145, 70, 255) : brush(62, 62, 84);
                btnLogDev.Foreground = isDev ? brush(215, 194, 255) : brush(236, 236, 245);
                btnLogStable.BorderBrush = !isDev ? brush(34, 197, 94) : brush(62, 62, 84);
                btnLogStable.Foreground = !isDev ? brush(74, 222, 128) : brush(236, 236, 245);
            };
            styleLogModeButtons();
            btnLogDev.Click += delegate { currentChangelogMode = "dev"; styleLogModeButtons(); loadChangelogAsync(); };
            btnLogStable.Click += delegate { currentChangelogMode = "stable"; styleLogModeButtons(); loadChangelogAsync(); };
            btnLogRefresh.Click += delegate { loadChangelogAsync(); };
            btnLogOpenGitHub.Click += delegate { openUrlSafe(currentChangelogMode == "dev" ? GitHubDevCommitsWebUrl : GitHubReleasesWebUrl); };

            applyGuiLanguage = delegate (string lang)
            {
                currentUiLang = ResolveGuiLanguage(lang);
                ApplyGuiLanguageToTree(win, currentUiLang);
                applyChanBadge(working.UpdateChannel);
                refreshLiveStatus();
                loadSelectedMsg();
            };

            // Bind UI from settings
            Action<PluginCenterSettings> bindToUi = delegate (PluginCenterSettings s)
            {
                isBindingUi = true;
                try
                {
                    cmbDefaultInstallChan.SelectedIndex = string.Equals(s.DefaultInstallChannel, "dev", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    chkAutoCloseImport.IsChecked = s.AutoCloseOnImportCopy;
                    cmbLang.SelectedItem = NormalizeLanguage(s.Language);
                    if (cmbLang.SelectedIndex < 0) cmbLang.SelectedIndex = 0;
                    if (listMsgs.SelectedIndex < 0 && listMsgs.Items.Count > 0) listMsgs.SelectedIndex = 0;

                    bool isDev = string.Equals(s.UpdateChannel, "dev", StringComparison.OrdinalIgnoreCase);
                    rbChanDev.IsChecked = isDev;
                    rbChanStable.IsChecked = !isDev;
                    bdChanDev.BorderBrush = isDev ? brush(145, 70, 255) : brush(50, 50, 66);
                    bdChanStable.BorderBrush = !isDev ? brush(145, 70, 255) : brush(50, 50, 66);
                    chkAutoUpd.IsChecked = s.CheckForUpdates;
                    chkNotifyChat.IsChecked = s.UpdateNotifyChat;
                    chkDebug.IsChecked = s.DebugMode;
                    cmbUninstallMode.SelectedIndex = uninstallModeToIdx(s.UninstallCleanupMode);
                    chkDeleteUserVars.IsChecked = s.DeleteUserVarsOnUninstall;
                    applyGuiLanguage(s.Language);
                    refreshTokenStatus();
                    refreshVarsList();
                    refreshLegacyVarBanner();
                }
                finally { isBindingUi = false; }
            };

            btnReloadSettings.Click += delegate
            {
                working = GetLoadedSettings(forceDiskReload: true).Clone();
                lastKnownSettingsWriteUtc = File.Exists(GetSettingsFilePath()) ? File.GetLastWriteTimeUtc(GetSettingsFilePath()) : DateTime.MinValue;
                bindToUi(working);
                txtStatus.Text = UiText("status_reloaded", currentUiLang);
            };

            btnCancel.Click += delegate { win.Close(); };
            btnDefaults.Click += delegate
            {
                if (MessageBox.Show(win, UiText("msg_defaults_confirm", currentUiLang), UiText("msg_defaults_title", currentUiLang), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                working = PluginCenterSettings.CreateDefaults();
                working.Language = NormalizeLanguage(working.Language);
                SaveSettingsWithBackup(working, createBackup: true);
                lastKnownSettingsWriteUtc = File.Exists(GetSettingsFilePath()) ? File.GetLastWriteTimeUtc(GetSettingsFilePath()) : DateTime.MinValue;
                bindToUi(working);
                txtStatus.Text = UiText("status_defaults_saved", currentUiLang);
            };
            btnSave.Click += delegate
            {
                working.DefaultInstallChannel = cmbDefaultInstallChan.SelectedIndex == 1 ? "dev" : "stable";
                working.AutoCloseOnImportCopy = chkAutoCloseImport.IsChecked == true;
                working.Language = NormalizeLanguage(cmbLang.SelectedItem != null ? cmbLang.SelectedItem.ToString() : "");
                working.UpdateChannel = rbChanDev.IsChecked == true ? "dev" : "stable";
                working.CheckForUpdates = chkAutoUpd.IsChecked == true;
                working.UpdateNotifyChat = chkNotifyChat.IsChecked == true;
                working.DebugMode = chkDebug.IsChecked == true;
                working.UninstallCleanupMode = idxToUninstallMode(cmbUninstallMode.SelectedIndex);
                working.DeleteUserVarsOnUninstall = chkDeleteUserVars.IsChecked == true;
                working.Normalize();
                SaveSettingsWithBackup(working, createBackup: true);
                lastKnownSettingsWriteUtc = File.Exists(GetSettingsFilePath()) ? File.GetLastWriteTimeUtc(GetSettingsFilePath()) : DateTime.MinValue;
                applyGuiLanguage(working.Language);
                txtStatus.Text = UiTextFmt("status_saved", currentUiLang, FormatChatSafePath(GetSettingsFilePath()));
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
                    if (tabPanels[4].IsVisible && win.WindowState != WindowState.Minimized) refreshLiveStatus();
                }
                catch { }
            };

            win.Closed += delegate
            {
                isWindowClosed = true;
                try { if (liveTimer != null) liveTimer.Stop(); } catch { }
                lock (UiLock) { if (ActiveSettingsWindow == win) ActiveSettingsWindow = null; }
                try { Dispatcher.CurrentDispatcher.InvokeShutdown(); } catch { }
            };

            selectMainTab(0);
            selectTab1Sub(0);
            bindToUi(working);
            liveTimer.Start();
            runSelfUpdateCheckAsync(working.UpdateChannel, false);
            refreshCatalogAsync(false);

            LogDebug("Opening Plugin Center settings window.");
            win.Show();
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} GUI thread error: {SanitizeLogText(ex.Message)}");
            lock (UiLock) { if (ActiveSettingsWindow == win) ActiveSettingsWindow = null; }
        }
    }

    // -------------------------------------------------------------------------
    // Responsives Masonry-Kachel-Panel (3 -> 2 -> 1 Spalte, 100% Height)
    // -------------------------------------------------------------------------
    private sealed class MasonryPanel : Panel
    {
        public double MinColumnWidth { get; set; }
        public int MaxColumns { get; set; }
        public double Spacing { get; set; }

        public MasonryPanel()
        {
            MinColumnWidth = 340.0;
            MaxColumns = 3;
            Spacing = 14.0;
        }

        private int GetColumnCount(double availableWidth, int visibleCount)
        {
            int maxAllowed = MaxColumns < 1 ? 1 : MaxColumns;
            if (visibleCount > 0 && visibleCount < maxAllowed)
                maxAllowed = visibleCount;
            if (double.IsInfinity(availableWidth) || double.IsNaN(availableWidth) || availableWidth <= 0)
                return maxAllowed;
            double step = (MinColumnWidth > 1.0 ? MinColumnWidth : 340.0) + Spacing;
            int cols = (int)Math.Floor((availableWidth + Spacing) / step);
            if (cols < 1) cols = 1;
            if (cols > maxAllowed) cols = maxAllowed;
            return cols;
        }

        private static int FindShortestColumn(double[] heights)
        {
            int best = 0;
            double bestVal = heights[0];
            for (int i = 1; i < heights.Length; i++)
            {
                if (heights[i] < bestVal)
                {
                    bestVal = heights[i];
                    best = i;
                }
            }
            return best;
        }

        private static double FindMaxHeight(double[] heights)
        {
            double maxVal = 0.0;
            for (int i = 0; i < heights.Length; i++)
            {
                if (heights[i] > maxVal)
                    maxVal = heights[i];
            }
            return maxVal;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            int visibleCount = 0;
            for (int i = 0; i < InternalChildren.Count; i++)
                if (InternalChildren[i].Visibility != Visibility.Collapsed)
                    visibleCount++;

            int cols = GetColumnCount(availableSize.Width, visibleCount);
            bool infW = double.IsInfinity(availableSize.Width) || double.IsNaN(availableSize.Width);
            double colWidth = infW
                ? MinColumnWidth
                : Math.Floor((availableSize.Width - Spacing * (cols - 1)) / cols);
            if (colWidth < 120.0) colWidth = 120.0;

            double[] colHeights = new double[cols];
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                UIElement child = InternalChildren[i];
                if (child.Visibility == Visibility.Collapsed)
                    continue;
                child.Measure(new Size(colWidth, double.PositiveInfinity));
                int shortest = FindShortestColumn(colHeights);
                if (colHeights[shortest] > 0.0)
                    colHeights[shortest] += Spacing;
                colHeights[shortest] += child.DesiredSize.Height;
            }

            double totalW = infW ? cols * colWidth + Spacing * (cols - 1) : availableSize.Width;
            return new Size(totalW, FindMaxHeight(colHeights));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            int visibleCount = 0;
            for (int i = 0; i < InternalChildren.Count; i++)
                if (InternalChildren[i].Visibility != Visibility.Collapsed)
                    visibleCount++;

            int cols = GetColumnCount(finalSize.Width, visibleCount);
            double colWidth = Math.Floor((finalSize.Width - Spacing * (cols - 1)) / cols);
            if (colWidth < 120.0) colWidth = 120.0;

            var colItems = new List<UIElement>[cols];
            for (int c = 0; c < cols; c++)
                colItems[c] = new List<UIElement>();

            double[] colHeights = new double[cols];
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                UIElement child = InternalChildren[i];
                if (child.Visibility == Visibility.Collapsed)
                    continue;
                int shortest = FindShortestColumn(colHeights);
                if (colHeights[shortest] > 0.0)
                    colHeights[shortest] += Spacing;
                colHeights[shortest] += child.DesiredSize.Height;
                colItems[shortest].Add(child);
            }

            double maxColHeight = FindMaxHeight(colHeights);
            double targetHeight = maxColHeight;
            if (!double.IsInfinity(finalSize.Height) && !double.IsNaN(finalSize.Height) && finalSize.Height > targetHeight)
                targetHeight = finalSize.Height;

            for (int c = 0; c < cols; c++)
            {
                List<UIElement> list = colItems[c];
                if (list.Count == 0)
                    continue;
                double x = c * (colWidth + Spacing);
                double y = 0.0;
                double extra = targetHeight - colHeights[c];
                if (extra < 0.0) extra = 0.0;

                for (int k = 0; k < list.Count; k++)
                {
                    UIElement child = list[k];
                    double h = child.DesiredSize.Height;
                    if (k == list.Count - 1)
                        h += extra;
                    child.Arrange(new Rect(x, y, colWidth, h));
                    y += h + Spacing;
                }
            }

            return new Size(finalSize.Width, targetHeight);
        }
    }

    private static MasonryPanel ReplaceWrapPanelWithMasonry(ScrollViewer sv, WrapPanel wp, double minColumnWidth = 340.0, int maxColumns = 3, double spacing = 14.0)
    {
        if (sv == null || wp == null)
            return null;

        var masonry = new MasonryPanel
        {
            MinColumnWidth = minColumnWidth,
            MaxColumns = maxColumns,
            Spacing = spacing,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 0, 4, 8)
        };

        var items = new List<UIElement>();
        for (int i = 0; i < wp.Children.Count; i++)
            items.Add(wp.Children[i]);
        wp.Children.Clear();

        for (int i = 0; i < items.Count; i++)
        {
            FrameworkElement fe = items[i] as FrameworkElement;
            if (fe != null)
            {
                fe.Width = double.NaN;
                fe.VerticalAlignment = VerticalAlignment.Stretch;
                fe.Margin = new Thickness(0);
            }
            masonry.Children.Add(items[i]);
        }

        sv.Content = masonry;
        return masonry;
    }
}