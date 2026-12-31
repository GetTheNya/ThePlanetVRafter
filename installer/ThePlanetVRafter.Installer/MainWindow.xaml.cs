using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using DocList = System.Windows.Documents.List;

namespace ThePlanetVRafter.Installer
{
    public partial class MainWindow : Window
    {
        private static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50));
        private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(0xD2, 0x99, 0x22));
        private static readonly Brush ErrBrush = new SolidColorBrush(Color.FromRgb(0xF8, 0x51, 0x49));

        private static readonly Brush MdHeadingBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xF6, 0xFC));
        private static readonly Brush MdSectionBrush = new SolidColorBrush(Color.FromRgb(0x58, 0xA6, 0xFF));
        private static readonly Brush MdBodyBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xD9));
        private static readonly Brush MdMutedBrush = new SolidColorBrush(Color.FromRgb(0x8B, 0x94, 0x9E));
        private static readonly Brush MdCodeBgBrush = new SolidColorBrush(Color.FromRgb(0x21, 0x26, 0x2D));
        private static readonly Brush MdCodeFgBrush = new SolidColorBrush(Color.FromRgb(0x79, 0xC0, 0xFF));
        private static readonly FontFamily MonoFont = new FontFamily("Consolas");
        private static readonly Regex MdInlineRegex = new Regex(@"(\*\*[^*]+\*\*|`[^`]+`)", RegexOptions.Compiled);

        private InstallerSettings _settings = new InstallerSettings();
        private InstallerUpdateInfo _availableInstallerUpdate;
        private bool _uiReady;
        private bool _isBusy;
        private bool _releasesLoadedOnce;
        private bool _loadingReleases;
        private string _compatibilityWarning;
        private string _latestModTag;
        private int _compatCheckSeq;
        private int _releaseMetaSeq;

        private GameLogSnapshot _currentLogSnapshot;
        private List<GameLogRow> _allLogRows = new List<GameLogRow>();
        private List<GameLogRow> _visibleLogRows = new List<GameLogRow>();
        private int _logLoadSeq;
        private bool _isLoadingLog;
        private bool _hasLoadedLogForCurrentPath;
        private string _lastLogPath;
        private bool _lastLogExists;
        private long _lastLogLength = -1;
        private DateTime _lastLogWriteUtc = DateTime.MinValue;
        private DispatcherTimer _logRefreshTimer;
        private DispatcherTimer _logSearchTimer;

        private sealed class GameLogRow
        {
            private static readonly Brush FatalAccent = CreateFrozenBrush(0xFF, 0x4D, 0x6A);
            private static readonly Brush FatalRowBg = CreateFrozenBrush(0x2B, 0x12, 0x18);
            private static readonly Brush FatalBadgeBg = CreateFrozenBrush(0xA4, 0x0E, 0x26);
            private static readonly Brush FatalBadgeBorder = CreateFrozenBrush(0xF8, 0x51, 0x49);
            private static readonly Brush FatalBadgeFg = Brushes.White;
            private static readonly Brush FatalMsgFg = CreateFrozenBrush(0xFF, 0xD2, 0xCF);

            private static readonly Brush ErrorAccent = CreateFrozenBrush(0xF8, 0x51, 0x49);
            private static readonly Brush ErrorRowBg = CreateFrozenBrush(0x1E, 0x12, 0x15);
            private static readonly Brush ErrorBadgeBg = CreateFrozenBrush(0x3D, 0x16, 0x1A);
            private static readonly Brush ErrorBadgeBorder = CreateFrozenBrush(0xF8, 0x51, 0x49);
            private static readonly Brush ErrorBadgeFg = CreateFrozenBrush(0xFF, 0x7B, 0x72);
            private static readonly Brush ErrorMsgFg = CreateFrozenBrush(0xFF, 0xA1, 0x98);

            private static readonly Brush WarnAccent = CreateFrozenBrush(0xD2, 0x99, 0x22);
            private static readonly Brush WarnRowBg = CreateFrozenBrush(0x1D, 0x19, 0x0F);
            private static readonly Brush WarnBadgeBg = CreateFrozenBrush(0x3A, 0x2D, 0x12);
            private static readonly Brush WarnBadgeBorder = CreateFrozenBrush(0xD2, 0x99, 0x22);
            private static readonly Brush WarnBadgeFg = CreateFrozenBrush(0xF0, 0xC6, 0x74);
            private static readonly Brush WarnMsgFg = CreateFrozenBrush(0xE3, 0xB3, 0x41);

            private static readonly Brush MsgAccent = CreateFrozenBrush(0x2E, 0xA0, 0x43);
            private static readonly Brush MsgBadgeBg = CreateFrozenBrush(0x12, 0x2B, 0x1B);
            private static readonly Brush MsgBadgeBorder = CreateFrozenBrush(0x2E, 0xA0, 0x43);
            private static readonly Brush MsgBadgeFg = CreateFrozenBrush(0x56, 0xD3, 0x64);
            private static readonly Brush MsgMsgFg = CreateFrozenBrush(0xE6, 0xED, 0xF3);

            private static readonly Brush InfoBadgeBg = CreateFrozenBrush(0x13, 0x23, 0x3A);
            private static readonly Brush InfoBadgeBorder = CreateFrozenBrush(0x38, 0x8B, 0xFD);
            private static readonly Brush InfoBadgeFg = CreateFrozenBrush(0x79, 0xC0, 0xFF);
            private static readonly Brush InfoMsgFg = CreateFrozenBrush(0xC9, 0xD1, 0xD9);

            private static readonly Brush DebugBadgeBg = CreateFrozenBrush(0x21, 0x26, 0x2D);
            private static readonly Brush DebugBadgeBorder = CreateFrozenBrush(0x48, 0x4F, 0x58);
            private static readonly Brush DebugBadgeFg = CreateFrozenBrush(0x8B, 0x94, 0x9E);
            private static readonly Brush DebugMsgFg = CreateFrozenBrush(0x8B, 0x94, 0x9E);

            private static readonly Brush OtherBadgeBg = CreateFrozenBrush(0x16, 0x1B, 0x22);
            private static readonly Brush OtherBadgeBorder = CreateFrozenBrush(0x30, 0x36, 0x3D);
            private static readonly Brush OtherBadgeFg = CreateFrozenBrush(0x6E, 0x76, 0x81);
            private static readonly Brush OtherMsgFg = CreateFrozenBrush(0x8B, 0x94, 0x9E);

            private static readonly Brush SourceModBrush = CreateFrozenBrush(0x56, 0xD4, 0xEC);
            private static readonly Brush SourceUnityBrush = CreateFrozenBrush(0xBC, 0x8C, 0xFF);
            private static readonly Brush SourceBepInExBrush = CreateFrozenBrush(0x8B, 0x94, 0x9E);
            private static readonly Brush SourceOtherBrush = CreateFrozenBrush(0x79, 0xC0, 0xFF);

            public GameLogRow(GameLogEntry entry)
            {
                Entry = entry;
                Message = entry.Message ?? string.Empty;
                SourceDisplay = !entry.IsContinuation && !string.IsNullOrEmpty(entry.Source)
                    ? $"[{entry.Source}] "
                    : string.Empty;
                BadgeVisibility = entry.IsContinuation ? Visibility.Collapsed : Visibility.Visible;
                MessageFontWeight = entry.Level == GameLogLevel.Fatal && !entry.IsContinuation
                    ? FontWeights.SemiBold
                    : FontWeights.Normal;

                switch (entry.Level)
                {
                    case GameLogLevel.Fatal:
                        RowAccentBrush = FatalAccent;
                        RowBackground = FatalRowBg;
                        BadgeBackground = FatalBadgeBg;
                        BadgeBorderBrush = FatalBadgeBorder;
                        BadgeForeground = FatalBadgeFg;
                        BadgeText = "FATAL";
                        MessageBrush = FatalMsgFg;
                        break;
                    case GameLogLevel.Error:
                        RowAccentBrush = ErrorAccent;
                        RowBackground = ErrorRowBg;
                        BadgeBackground = ErrorBadgeBg;
                        BadgeBorderBrush = ErrorBadgeBorder;
                        BadgeForeground = ErrorBadgeFg;
                        BadgeText = "ERROR";
                        MessageBrush = ErrorMsgFg;
                        break;
                    case GameLogLevel.Warning:
                        RowAccentBrush = WarnAccent;
                        RowBackground = WarnRowBg;
                        BadgeBackground = WarnBadgeBg;
                        BadgeBorderBrush = WarnBadgeBorder;
                        BadgeForeground = WarnBadgeFg;
                        BadgeText = "WARN";
                        MessageBrush = WarnMsgFg;
                        break;
                    case GameLogLevel.Message:
                        RowAccentBrush = MsgAccent;
                        RowBackground = Brushes.Transparent;
                        BadgeBackground = MsgBadgeBg;
                        BadgeBorderBrush = MsgBadgeBorder;
                        BadgeForeground = MsgBadgeFg;
                        BadgeText = "MSG";
                        MessageBrush = MsgMsgFg;
                        break;
                    case GameLogLevel.Info:
                        RowAccentBrush = Brushes.Transparent;
                        RowBackground = Brushes.Transparent;
                        BadgeBackground = InfoBadgeBg;
                        BadgeBorderBrush = InfoBadgeBorder;
                        BadgeForeground = InfoBadgeFg;
                        BadgeText = "INFO";
                        MessageBrush = InfoMsgFg;
                        break;
                    case GameLogLevel.Debug:
                        RowAccentBrush = Brushes.Transparent;
                        RowBackground = Brushes.Transparent;
                        BadgeBackground = DebugBadgeBg;
                        BadgeBorderBrush = DebugBadgeBorder;
                        BadgeForeground = DebugBadgeFg;
                        BadgeText = "DEBUG";
                        MessageBrush = DebugMsgFg;
                        break;
                    default:
                        RowAccentBrush = Brushes.Transparent;
                        RowBackground = Brushes.Transparent;
                        BadgeBackground = OtherBadgeBg;
                        BadgeBorderBrush = OtherBadgeBorder;
                        BadgeForeground = OtherBadgeFg;
                        BadgeText = "LOG";
                        MessageBrush = OtherMsgFg;
                        break;
                }

                string src = entry.Source ?? string.Empty;
                if (GameLogService.IsModSource(src))
                    SourceBrush = SourceModBrush;
                else if (string.Equals(src, "Unity Log", StringComparison.OrdinalIgnoreCase))
                    SourceBrush = SourceUnityBrush;
                else if (src.StartsWith("BepInEx", StringComparison.OrdinalIgnoreCase))
                    SourceBrush = SourceBepInExBrush;
                else
                    SourceBrush = SourceOtherBrush;
            }

            public GameLogEntry Entry { get; }
            public string BadgeText { get; }
            public string SourceDisplay { get; }
            public string Message { get; }
            public Visibility BadgeVisibility { get; }
            public FontWeight MessageFontWeight { get; }
            public Brush RowBackground { get; }
            public Brush RowAccentBrush { get; }
            public Brush BadgeBackground { get; }
            public Brush BadgeBorderBrush { get; }
            public Brush BadgeForeground { get; }
            public Brush SourceBrush { get; }
            public Brush MessageBrush { get; }

            private static Brush CreateFrozenBrush(byte r, byte g, byte b)
            {
                var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
                brush.Freeze();
                return brush;
            }
        }

        public MainWindow()
        {
            InitializeComponent();

            _logRefreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1500)
            };
            _logRefreshTimer.Tick += LogRefreshTimer_Tick;

            _logSearchTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _logSearchTimer.Tick += LogSearchTimer_Tick;

            Loaded += MainWindow_Loaded;
        }

        protected override void OnClosed(EventArgs e)
        {
            _logRefreshTimer?.Stop();
            _logSearchTimer?.Stop();
            base.OnClosed(e);
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _settings = InstallerSettings.Load();

            string initialPath = !string.IsNullOrWhiteSpace(_settings.GamePath) && InstallerService.IsValidGameFolder(_settings.GamePath)
                ? _settings.GamePath
                : InstallerService.TryDetectGameFolder();

            if (!string.IsNullOrEmpty(initialPath))
            {
                GamePathBox.Text = initialPath;
                _settings.GamePath = initialPath;
            }

            ShortcutCheckBox.IsChecked = _settings.CreateShortcut;
            DebugChannelCheckBox.IsChecked = _settings.UseDebugBuilds;

            _uiReady = true;
            RefreshBackups();
            RefreshStatusAndCheckCompat();
            InstallerVersionText.Text = "v" + InstallerUpdateService.GetCurrentVersionString();
            _ = CheckInstallerUpdateAsync();
        }

        private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady || e.Source != MainTabs)
                return;

            if (MainTabs.SelectedItem == ReleasesTab)
            {
                _logRefreshTimer.Stop();
                RefreshBackups();
                if (!_releasesLoadedOnce)
                    _ = LoadReleasesAsync(forceRefresh: false);
            }
            else if (MainTabs.SelectedItem == DiagnosticsTab)
            {
                _logRefreshTimer.Stop();
                RefreshDiagnostics();
            }
            else if (MainTabs.SelectedItem == GameLogTab)
            {
                bool firstLoad = !_hasLoadedLogForCurrentPath;
                _ = LoadGameLogAsync(forceReload: firstLoad, scrollToEndIfAtBottom: true, forceScrollToEnd: firstLoad);
                UpdateLogRefreshTimer();
            }
            else
            {
                _logRefreshTimer.Stop();
            }
        }

        private void GamePathBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady)
                return;

            string path = GamePathBox.Text.Trim();
            if (InstallerService.IsValidGameFolder(path))
            {
                _settings.GamePath = path;
                _settings.Save();
            }

            _hasLoadedLogForCurrentPath = false;
            _lastLogPath = null;
            _lastLogExists = false;
            _lastLogLength = -1;
            _lastLogWriteUtc = DateTime.MinValue;

            RefreshStatusAndCheckCompat();

            if (MainTabs.SelectedItem == GameLogTab)
            {
                _ = LoadGameLogAsync(forceReload: true, scrollToEndIfAtBottom: true, forceScrollToEnd: true);
            }
        }

        private void ShortcutCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady)
                return;

            _settings.CreateShortcut = ShortcutCheckBox.IsChecked == true;
            _settings.Save();
        }

        private void DebugChannelCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady)
                return;

            _settings.UseDebugBuilds = DebugChannelCheckBox.IsChecked == true;
            _settings.Save();
            RefreshStatus();
            UpdateReleaseActionState();
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Planet Crafter.exe",
                Filter = "The Planet Crafter (Planet Crafter.exe)|Planet Crafter.exe|Executable (*.exe)|*.exe",
                CheckFileExists = true
            };

            if (Directory.Exists(GamePathBox.Text))
            {
                dlg.InitialDirectory = GamePathBox.Text;
            }

            if (dlg.ShowDialog(this) == true)
            {
                GamePathBox.Text = Path.GetDirectoryName(dlg.FileName);
            }
        }

        private void RefreshStatusAndCheckCompat()
        {
            InstallStatus status = InstallerService.InspectStatus(GamePathBox.Text);
            RefreshStatus(status);
            CheckCompatibilityAsync(GamePathBox.Text, status.GameVersion);
        }

        private void RefreshStatus()
        {
            RefreshStatus(InstallerService.InspectStatus(GamePathBox.Text));
        }

        private void RefreshStatus(InstallStatus status)
        {
            string gameLabel = !status.GameFound
                ? "Not found — select Planet Crafter.exe"
                : string.IsNullOrEmpty(status.GameVersion)
                    ? "Found"
                    : $"Found (v{status.GameVersion})";

            SetRow(GameStatusDot, GameStatusText,
                status.GameFound ? OkBrush : ErrBrush,
                gameLabel);

            SetRow(BepInExStatusDot, BepInExStatusText,
                status.BepInExInstalled ? OkBrush : WarnBrush,
                status.BepInExInstalled ? "Installed" : "Not installed (will download automatically)");

            string badgeText = null;
            if (status.ModHealthy)
            {
                string ver = string.IsNullOrEmpty(status.ModVersion) ? "" : $" v{status.ModVersion}";
                if (status.ModHashMismatch)
                {
                    SetRow(ModStatusDot, ModStatusText, WarnBrush, $"Installed{ver} (modified — SHA256 mismatch)");
                    badgeText = "MODIFIED";
                }
                else
                {
                    SetRow(ModStatusDot, ModStatusText, OkBrush, $"Installed{ver}");

                    bool isDebugInstalled = string.Equals(status.InstalledChannel, "Debug", StringComparison.OrdinalIgnoreCase);
                    if (isDebugInstalled && status.InstalledFromLocal)
                        badgeText = "DEBUG • LOCAL";
                    else if (isDebugInstalled)
                        badgeText = "DEBUG";
                    else if (status.InstalledFromLocal)
                        badgeText = "LOCAL";
                }
            }
            else if (status.ModPartiallyInstalled)
            {
                SetRow(ModStatusDot, ModStatusText, status.ModCorrupted ? ErrBrush : WarnBrush, status.ModIssueSummary);
            }
            else
            {
                SetRow(ModStatusDot, ModStatusText, WarnBrush, "Not installed");
            }

            if (!string.IsNullOrEmpty(badgeText))
            {
                ModBadgeBorder.Visibility = Visibility.Visible;
                ModBadgeText.Text = badgeText;
            }
            else
            {
                ModBadgeBorder.Visibility = Visibility.Collapsed;
                ModBadgeText.Text = string.Empty;
            }

            string installedVerForCompare = !string.IsNullOrEmpty(status.ModVersion) ? status.ModVersion : status.InstalledTag;
            bool modUpdateAvailable = status.ModHealthy && IsNewerVersion(_latestModTag, installedVerForCompare);
            if (modUpdateAvailable)
            {
                ModUpdateBadgeBorder.Visibility = Visibility.Visible;
                ModUpdateBadgeText.Text = $"UPDATE {_latestModTag}";
            }
            else
            {
                ModUpdateBadgeBorder.Visibility = Visibility.Collapsed;
                ModUpdateBadgeText.Text = string.Empty;
            }

            SetRow(RuntimeStatusDot, RuntimeStatusText,
                status.OpenXrOk ? OkBrush : WarnBrush,
                status.OpenXrSummary);

            if (!string.IsNullOrEmpty(status.BootConfigProblem))
            {
                BootWarningBorder.Visibility = Visibility.Visible;
                BootWarningText.Text = status.BootConfigProblem;
            }
            else if (!string.IsNullOrEmpty(_compatibilityWarning))
            {
                BootWarningBorder.Visibility = Visibility.Visible;
                BootWarningText.Text = _compatibilityWarning;
            }
            else
            {
                BootWarningBorder.Visibility = Visibility.Collapsed;
                BootWarningText.Text = string.Empty;
            }

            if (!_isBusy)
            {
                bool useDebug = DebugChannelCheckBox.IsChecked == true;
                string installText = "Install VR Mod";

                if (status.ModHealthy || status.ModPartiallyInstalled)
                {
                    if (status.ModHealthy && !status.InstalledFromLocal)
                    {
                        bool installedDebug = string.Equals(status.InstalledChannel, "Debug", StringComparison.OrdinalIgnoreCase);
                        bool installedRelease = string.Equals(status.InstalledChannel, "Release", StringComparison.OrdinalIgnoreCase);

                        if (useDebug && installedRelease)
                            installText = "Switch to Debug";
                        else if (!useDebug && installedDebug)
                            installText = "Switch to Release";
                        else if (modUpdateAvailable)
                            installText = useDebug ? $"Update Debug ({_latestModTag})" : $"Update to {_latestModTag}";
                        else
                            installText = useDebug ? "Update Debug" : "Update / Repair";
                    }
                    else
                    {
                        installText = useDebug ? "Update / Switch (Debug)" : "Update / Repair";
                    }
                }
                else if (useDebug)
                {
                    installText = "Install Debug Mod";
                }

                InstallButton.IsEnabled = status.GameFound;
                InstallButton.Content = installText;
                InstallZipButton.IsEnabled = status.GameFound;
                UninstallButton.IsEnabled = status.GameFound && (status.ModHealthy || status.ModPartiallyInstalled);
                LaunchButton.IsEnabled = status.GameFound && status.ModHealthy && status.BepInExInstalled;
                UpdateReleaseActionState();
                UpdateBackupActionState();
            }
        }

        private async void CheckCompatibilityAsync(string gameDir, string gameVersion)
        {
            int seq = ++_compatCheckSeq;
            _compatibilityWarning = null;

            try
            {
                CompatibilityResult compat = await InstallerService.CheckLatestCompatibilityAsync(gameVersion);
                if (seq != _compatCheckSeq || !string.Equals(GamePathBox.Text.Trim(), gameDir.Trim(), StringComparison.OrdinalIgnoreCase))
                    return;

                if (!string.IsNullOrWhiteSpace(compat.ModTag))
                    _latestModTag = compat.ModTag;

                _compatibilityWarning =
                    (compat.Status == GameCompatibility.GameNewer || compat.Status == GameCompatibility.GameOlder)
                        ? compat.Message
                        : null;

                RefreshStatus();
            }
            catch { }
        }

        private async Task LoadReleasesAsync(bool forceRefresh)
        {
            if (_loadingReleases)
                return;

            _loadingReleases = true;
            RefreshReleasesButton.IsEnabled = false;
            InstallSelectedButton.IsEnabled = false;
            ReleaseMetaText.Text = "Loading releases from GitHub...";

            try
            {
                IReadOnlyList<ModReleaseInfo> releases = await InstallerService.GetModReleaseListAsync(forceRefresh);
                _releasesLoadedOnce = true;

                string previousTag = (ReleaseComboBox.SelectedItem as ModReleaseInfo)?.TagName;
                ReleaseComboBox.ItemsSource = releases;

                if (releases.Count == 0)
                {
                    ReleaseMetaText.Text = "No published releases found on GitHub.";
                    ShowPlainChangelog("No published releases found.");
                    return;
                }

                int selectIndex = 0;
                if (!string.IsNullOrEmpty(previousTag))
                {
                    for (int i = 0; i < releases.Count; i++)
                    {
                        if (string.Equals(releases[i].TagName, previousTag, StringComparison.OrdinalIgnoreCase))
                        {
                            selectIndex = i;
                            break;
                        }
                    }
                }

                ReleaseComboBox.SelectedIndex = selectIndex;
                ShowSelectedRelease();
            }
            catch (Exception ex)
            {
                ReleaseMetaText.Text = "Failed to load releases: " + ex.Message;
                ShowPlainChangelog("Could not load changelog from GitHub.\n" + ex.Message);
            }
            finally
            {
                _loadingReleases = false;
                if (!_isBusy)
                {
                    RefreshReleasesButton.IsEnabled = true;
                    UpdateReleaseActionState();
                }
            }
        }

        private void ReleaseComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady)
                return;

            ShowSelectedRelease();
        }

        private async void ShowSelectedRelease()
        {
            ModReleaseInfo release = ReleaseComboBox.SelectedItem as ModReleaseInfo;
            if (release == null)
            {
                UpdateReleaseActionState();
                return;
            }

            ChangelogViewer.Document = BuildChangelogDocument(release.Body);
            UpdateReleaseActionState();

            string channels =
                release.HasReleaseAsset && release.HasDebugAsset ? "Release & Debug" :
                release.HasReleaseAsset ? "Release only" :
                release.HasDebugAsset ? "Debug only" :
                "No mod zip found";

            int seq = ++_releaseMetaSeq;
            ReleaseMetaText.Text = $"Published: {release.FormatPublishedDate()}  •  Target game: checking...  •  Assets: {channels}";

            string supported = await InstallerService.GetSupportedGameVersionAsync(release.TagName, release.Body);
            if (seq != _releaseMetaSeq)
                return;

            string targetGame = string.IsNullOrEmpty(supported) ? "not specified" : $"v{supported}";
            ReleaseMetaText.Text = $"Published: {release.FormatPublishedDate()}  •  Target game: {targetGame}  •  Assets: {channels}";
        }

        private void UpdateReleaseActionState()
        {
            if (_isBusy)
            {
                InstallSelectedButton.IsEnabled = false;
                RefreshReleasesButton.IsEnabled = false;
                ReleaseComboBox.IsEnabled = false;
                return;
            }

            RefreshReleasesButton.IsEnabled = !_loadingReleases;
            ReleaseComboBox.IsEnabled = !_loadingReleases;

            ModReleaseInfo selected = ReleaseComboBox.SelectedItem as ModReleaseInfo;
            bool gameFound = InstallerService.IsValidGameFolder(GamePathBox.Text);
            bool useDebug = DebugChannelCheckBox.IsChecked == true;
            bool hasAsset = selected != null && (useDebug ? selected.HasDebugAsset : selected.HasReleaseAsset);

            InstallSelectedButton.IsEnabled = gameFound && hasAsset;
            InstallSelectedButton.Content = useDebug ? "Install Selected (Debug)" : "Install Selected";
        }

        private void RefreshBackups()
        {
            IReadOnlyList<LocalBackupInfo> backups = InstallerService.ListLocalBackups();
            string previousId = (BackupComboBox.SelectedItem as LocalBackupInfo)?.Id;

            BackupComboBox.ItemsSource = backups;
            if (backups.Count > 0)
            {
                int idx = 0;
                if (!string.IsNullOrEmpty(previousId))
                {
                    for (int i = 0; i < backups.Count; i++)
                    {
                        if (string.Equals(backups[i].Id, previousId, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                BackupComboBox.SelectedIndex = idx;
                BackupHintText.Text = "Automatic backups saved before updating or switching versions (up to 2 kept).";
            }
            else
            {
                BackupComboBox.SelectedIndex = -1;
                BackupHintText.Text = "No local backups yet — one is saved automatically before each update.";
            }

            UpdateBackupActionState();
        }

        private void UpdateBackupActionState()
        {
            bool hasBackup = BackupComboBox.SelectedItem is LocalBackupInfo;
            bool gameFound = InstallerService.IsValidGameFolder(GamePathBox.Text);

            BackupComboBox.IsEnabled = !_isBusy && hasBackup;
            RestoreBackupButton.IsEnabled = !_isBusy && gameFound && hasBackup;
            DeleteBackupButton.IsEnabled = !_isBusy && hasBackup;
        }

        private async void RefreshReleasesButton_Click(object sender, RoutedEventArgs e)
        {
            await LoadReleasesAsync(forceRefresh: true);
        }

        private async void InstallSelectedButton_Click(object sender, RoutedEventArgs e)
        {
            ModReleaseInfo selected = ReleaseComboBox.SelectedItem as ModReleaseInfo;
            if (selected == null)
                return;

            string gameDir = GamePathBox.Text.Trim();
            bool createShortcut = ShortcutCheckBox.IsChecked == true;
            bool useDebug = DebugChannelCheckBox.IsChecked == true;

            MainTabs.SelectedIndex = 0;
            SetBusy(true);
            ActionProgress.Value = 0;

            var statusProgress = new Progress<string>(msg => StatusLogText.Text = msg);
            var barProgress = new Progress<double>(pct => ActionProgress.Value = pct);

            try
            {
                await InstallerService.InstallReleaseAsync(gameDir, selected.TagName, createShortcut, statusProgress, barProgress, useDebug);
                ActionProgress.Value = 100;
            }
            catch (Exception ex)
            {
                StatusLogText.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Installation Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshBackups();
                RefreshStatusAndCheckCompat();
            }
        }

        private async void RestoreBackupButton_Click(object sender, RoutedEventArgs e)
        {
            LocalBackupInfo backup = BackupComboBox.SelectedItem as LocalBackupInfo;
            if (backup == null)
                return;

            if (MessageBox.Show(this, $"Restore backup:\n{backup}?", "Confirm Rollback", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            string gameDir = GamePathBox.Text.Trim();
            bool createShortcut = ShortcutCheckBox.IsChecked == true;

            MainTabs.SelectedIndex = 0;
            SetBusy(true);
            ActionProgress.Value = 0;

            var statusProgress = new Progress<string>(msg => StatusLogText.Text = msg);
            var barProgress = new Progress<double>(pct => ActionProgress.Value = pct);

            try
            {
                await InstallerService.RestoreBackupAsync(gameDir, backup.Id, createShortcut, statusProgress, barProgress);
                ActionProgress.Value = 100;
            }
            catch (Exception ex)
            {
                StatusLogText.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Rollback Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshBackups();
                RefreshStatusAndCheckCompat();
            }
        }

        private void DeleteBackupButton_Click(object sender, RoutedEventArgs e)
        {
            LocalBackupInfo backup = BackupComboBox.SelectedItem as LocalBackupInfo;
            if (backup == null)
                return;

            if (MessageBox.Show(this, $"Delete local backup:\n{backup}?", "Delete Backup", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            try
            {
                InstallerService.DeleteBackup(backup.Id);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Delete Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                RefreshBackups();
            }
        }

        private void ShowPlainChangelog(string text)
        {
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0, 0, 8, 0),
                Background = Brushes.Transparent,
                Foreground = MdMutedBrush,
                FontFamily = FontFamily,
                FontSize = 12.5
            };
            doc.Blocks.Add(new Paragraph(new Run(text)) { Margin = new Thickness(0) });
            ChangelogViewer.Document = doc;
        }

        private FlowDocument BuildChangelogDocument(string markdown)
        {
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0, 0, 10, 0),
                Background = Brushes.Transparent,
                Foreground = MdBodyBrush,
                FontFamily = FontFamily,
                FontSize = 12.5
            };

            if (string.IsNullOrWhiteSpace(markdown))
            {
                doc.Blocks.Add(new Paragraph(new Run("No release notes provided for this release."))
                {
                    Foreground = MdMutedBrush,
                    Margin = new Thickness(0)
                });
                return doc;
            }

            string[] lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            DocList currentList = null;
            StringBuilder currentBullet = null;
            var currentParagraph = new StringBuilder();

            void FlushParagraph()
            {
                if (currentParagraph.Length == 0)
                    return;

                var p = new Paragraph
                {
                    Margin = new Thickness(0, 0, 0, 7),
                    LineHeight = 18
                };
                AppendMarkdownInlines(p.Inlines, currentParagraph.ToString());
                doc.Blocks.Add(p);
                currentParagraph.Clear();
            }

            void FlushBullet()
            {
                if (currentBullet == null)
                    return;

                if (currentList == null)
                {
                    currentList = new DocList
                    {
                        MarkerStyle = TextMarkerStyle.Disc,
                        Margin = new Thickness(18, 0, 0, 8),
                        Padding = new Thickness(2, 0, 0, 0)
                    };
                    doc.Blocks.Add(currentList);
                }

                var bp = new Paragraph
                {
                    Margin = new Thickness(0, 0, 0, 3),
                    LineHeight = 17.5
                };
                AppendMarkdownInlines(bp.Inlines, currentBullet.ToString());
                currentList.ListItems.Add(new ListItem(bp));
                currentBullet = null;
            }

            void CloseList()
            {
                FlushBullet();
                currentList = null;
            }

            foreach (string rawLine in lines)
            {
                string trimmed = rawLine.Trim();

                if (trimmed.Length == 0)
                {
                    FlushParagraph();
                    FlushBullet();
                    continue;
                }

                if (trimmed.StartsWith("#### "))
                {
                    FlushParagraph();
                    CloseList();
                    var p = new Paragraph
                    {
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = MdHeadingBrush,
                        Margin = new Thickness(0, doc.Blocks.Count > 0 ? 8 : 0, 0, 3)
                    };
                    AppendMarkdownInlines(p.Inlines, trimmed.Substring(5).Trim());
                    doc.Blocks.Add(p);
                    continue;
                }

                if (trimmed.StartsWith("### "))
                {
                    FlushParagraph();
                    CloseList();
                    var p = new Paragraph
                    {
                        FontSize = 13.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = MdSectionBrush,
                        Margin = new Thickness(0, doc.Blocks.Count > 0 ? 10 : 0, 0, 4)
                    };
                    AppendMarkdownInlines(p.Inlines, trimmed.Substring(4).Trim());
                    doc.Blocks.Add(p);
                    continue;
                }

                if (trimmed.StartsWith("## "))
                {
                    FlushParagraph();
                    CloseList();
                    var p = new Paragraph
                    {
                        FontSize = 14.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = MdHeadingBrush,
                        Margin = new Thickness(0, doc.Blocks.Count > 0 ? 10 : 0, 0, 5)
                    };
                    AppendMarkdownInlines(p.Inlines, trimmed.Substring(3).Trim());
                    doc.Blocks.Add(p);
                    continue;
                }

                if (trimmed.StartsWith("- ") || trimmed.StartsWith("* "))
                {
                    FlushParagraph();
                    FlushBullet();
                    currentBullet = new StringBuilder(trimmed.Substring(2).Trim());
                    continue;
                }

                if (currentBullet != null && (rawLine.StartsWith("  ") || rawLine.StartsWith("\t")))
                {
                    currentBullet.Append(' ').Append(trimmed);
                    continue;
                }

                CloseList();
                if (currentParagraph.Length > 0)
                    currentParagraph.Append(' ');
                currentParagraph.Append(trimmed);
            }

            FlushParagraph();
            CloseList();

            return doc;
        }

        private static void AppendMarkdownInlines(InlineCollection inlines, string text)
        {
            int lastIndex = 0;
            foreach (Match m in MdInlineRegex.Matches(text))
            {
                if (m.Index > lastIndex)
                    inlines.Add(new Run(text.Substring(lastIndex, m.Index - lastIndex)));

                string token = m.Value;
                if (token.StartsWith("**") && token.EndsWith("**") && token.Length > 4)
                {
                    string inner = token.Substring(2, token.Length - 4);
                    inlines.Add(new Bold(new Run(inner)) { Foreground = MdHeadingBrush });
                }
                else if (token.StartsWith("`") && token.EndsWith("`") && token.Length > 2)
                {
                    string inner = token.Substring(1, token.Length - 2);
                    inlines.Add(new Span(new Run(inner))
                    {
                        FontFamily = MonoFont,
                        FontSize = 11.8,
                        Background = MdCodeBgBrush,
                        Foreground = MdCodeFgBrush
                    });
                }
                else
                {
                    inlines.Add(new Run(token));
                }

                lastIndex = m.Index + m.Length;
            }

            if (lastIndex < text.Length)
                inlines.Add(new Run(text.Substring(lastIndex)));
        }

        private static void SetRow(System.Windows.Shapes.Ellipse dot, TextBlock text, Brush brush, string message)
        {
            dot.Fill = brush;
            text.Text = message;
        }

        private static bool IsNewerVersion(string latestTag, string installedVersion)
        {
            if (!TryParseNormalizedVersion(latestTag, out Version latest) ||
                !TryParseNormalizedVersion(installedVersion, out Version installed))
            {
                return false;
            }
            return latest > installed;
        }

        private static bool TryParseNormalizedVersion(string raw, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            Match m = Regex.Match(raw, @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success)
                return false;

            int major = int.Parse(m.Groups[1].Value);
            int minor = int.Parse(m.Groups[2].Value);
            int build = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            version = new Version(major, minor, build);
            return true;
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            MainGrid.AllowDrop = !busy;
            GamePathBox.IsEnabled = !busy;
            BrowseButton.IsEnabled = !busy;
            InstallButton.IsEnabled = !busy;
            InstallZipButton.IsEnabled = !busy;
            UninstallButton.IsEnabled = !busy;
            LaunchButton.IsEnabled = !busy;
            ShortcutCheckBox.IsEnabled = !busy;
            RemoveBepInExCheckBox.IsEnabled = !busy;
            DebugChannelCheckBox.IsEnabled = !busy;
            ReleaseComboBox.IsEnabled = !busy;
            RefreshReleasesButton.IsEnabled = !busy;
            InstallSelectedButton.IsEnabled = !busy;
            BackupComboBox.IsEnabled = !busy;
            RestoreBackupButton.IsEnabled = !busy;
            DeleteBackupButton.IsEnabled = !busy;
            CollectDiagnosticsButton.IsEnabled = !busy;
            OpenLogsButton.IsEnabled = !busy;
            RecheckDiagnosticsButton.IsEnabled = !busy;
            UpdateInstallerButton.IsEnabled = !busy;
            DismissUpdateButton.IsEnabled = !busy;
        }

        private async void InstallButton_Click(object sender, RoutedEventArgs e)
        {
            string gameDir = GamePathBox.Text.Trim();
            bool createShortcut = ShortcutCheckBox.IsChecked == true;
            bool useDebugBuild = DebugChannelCheckBox.IsChecked == true;

            SetBusy(true);
            ActionProgress.Value = 0;

            var statusProgress = new Progress<string>(msg => StatusLogText.Text = msg);
            var barProgress = new Progress<double>(pct => ActionProgress.Value = pct);

            try
            {
                await InstallerService.InstallOrUpdateAsync(gameDir, createShortcut, statusProgress, barProgress, useDebugBuild);
                ActionProgress.Value = 100;
            }
            catch (Exception ex)
            {
                StatusLogText.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Installation Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshBackups();
                RefreshStatusAndCheckCompat();
            }
        }

        private async void InstallZipButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select The Planet VRafter ZIP Archive",
                Filter = "ZIP Archives (*.zip)|*.zip",
                CheckFileExists = true
            };

            if (dlg.ShowDialog(this) == true)
            {
                await InstallLocalZipAsync(dlg.FileName);
            }
        }

        private async Task InstallLocalZipAsync(string zipPath)
        {
            string gameDir = GamePathBox.Text.Trim();
            if (!InstallerService.IsValidGameFolder(gameDir))
            {
                MessageBox.Show(this, "Please select a valid The Planet Crafter folder first.", "Game Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool createShortcut = ShortcutCheckBox.IsChecked == true;

            MainTabs.SelectedIndex = 0;
            SetBusy(true);
            ActionProgress.Value = 0;

            var statusProgress = new Progress<string>(msg => StatusLogText.Text = msg);
            var barProgress = new Progress<double>(pct => ActionProgress.Value = pct);

            try
            {
                await InstallerService.InstallFromLocalZipAsync(gameDir, zipPath, createShortcut, statusProgress, barProgress);
                ActionProgress.Value = 100;
            }
            catch (Exception ex)
            {
                StatusLogText.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Local Install Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshBackups();
                RefreshStatusAndCheckCompat();
            }
        }

        private async void UninstallButton_Click(object sender, RoutedEventArgs e)
        {
            string gameDir = GamePathBox.Text.Trim();
            bool removeBepInEx = RemoveBepInExCheckBox.IsChecked == true;

            string confirmMsg = removeBepInEx
                ? "Remove The Planet VRafter AND BepInEx from this game folder?"
                : "Remove The Planet VRafter and restore flatscreen mode? (BepInEx will be kept.)";

            if (MessageBox.Show(this, confirmMsg, "Confirm Uninstall", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            SetBusy(true);
            UninstallStatusText.Visibility = Visibility.Visible;
            UninstallStatusText.Text = "Uninstalling...";

            var statusProgress = new Progress<string>(msg => UninstallStatusText.Text = msg);
            try
            {
                await Task.Run(() => InstallerService.Uninstall(gameDir, removeBepInEx, statusProgress));
            }
            catch (Exception ex)
            {
                UninstallStatusText.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Uninstall Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshStatusAndCheckCompat();
                RefreshDiagnostics();
            }
        }

        private async void LaunchButton_Click(object sender, RoutedEventArgs e)
        {
            SetBusy(true);
            StatusLogText.Text = "Starting game...";

            try
            {
                bool started = await InstallerService.LaunchVrAndWaitAsync(
                    GamePathBox.Text.Trim(),
                    TimeSpan.FromSeconds(15));

                if (started)
                {
                    StatusLogText.Text = "Game started. Closing installer...";
                    await Task.Delay(500);
                    Application.Current.Shutdown();
                }
                else
                {
                    StatusLogText.Text = "Planet Crafter did not start or closed immediately. Check Steam and BepInEx logs.";
                    SetBusy(false);
                    RefreshStatus();
                }
            }
            catch (Exception ex)
            {
                StatusLogText.Text = "Launch error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Launch Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                SetBusy(false);
                RefreshStatus();
            }
        }

        private static string TryGetSingleZipPath(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
                return null;

            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length != 1)
                return null;

            string file = files[0];
            if (!string.IsNullOrEmpty(file) &&
                file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(file))
            {
                return file;
            }

            return null;
        }

        private async Task CheckInstallerUpdateAsync()
        {
            try
            {
                InstallerUpdateInfo update = await InstallerUpdateService.CheckForUpdateAsync();
                if (update == null)
                    return;

                _availableInstallerUpdate = update;
                InstallerUpdateText.Text = $"Installer update available: v{update.VersionString}";
                InstallerUpdateBanner.Visibility = Visibility.Visible;
            }
            catch { }
        }

        private async void UpdateInstallerButton_Click(object sender, RoutedEventArgs e)
        {
            if (_availableInstallerUpdate == null)
                return;

            SetBusy(true);
            var status = new Progress<string>(msg => InstallerUpdateSubText.Text = msg);

            try
            {
                await InstallerUpdateService.DownloadAndRestartAsync(_availableInstallerUpdate, status);
                Application.Current.Shutdown();
            }
            catch (UnauthorizedAccessException)
            {
                SetBusy(false);
                InstallerUpdateSubText.Text = "No write permission in this folder.";

                var ask = MessageBox.Show(
                    this,
                    "Cannot replace the installer in its current folder (no write permission). Save the new version to another folder and launch it?",
                    "Update Installer",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (ask != MessageBoxResult.Yes)
                    return;

                var dlg = new SaveFileDialog
                {
                    Title = "Save Updated Installer",
                    Filter = "Executable (*.exe)|*.exe",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    FileName = _availableInstallerUpdate.AssetName
                };

                if (dlg.ShowDialog(this) != true)
                    return;

                SetBusy(true);
                InstallerUpdateSubText.Text = $"Downloading {_availableInstallerUpdate.AssetName}...";
                try
                {
                    await InstallerUpdateService.DownloadToPathAndLaunchAsync(_availableInstallerUpdate, dlg.FileName);
                    Application.Current.Shutdown();
                }
                catch (Exception ex2)
                {
                    SetBusy(false);
                    InstallerUpdateSubText.Text = "Update failed: " + ex2.Message;
                    MessageBox.Show(this, ex2.Message, "Update Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                SetBusy(false);
                InstallerUpdateSubText.Text = "Update failed: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Update Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Window_PreviewDragOver(object sender, DragEventArgs e)
        {
            if (_isBusy)
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }

            string zipPath = TryGetSingleZipPath(e);
            if (!string.IsNullOrEmpty(zipPath))
            {
                DropOverlay.Visibility = Visibility.Visible;
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                DropOverlay.Visibility = Visibility.Collapsed;
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Window_DragLeave(object sender, DragEventArgs e)
        {
            Point pt = e.GetPosition(MainGrid);
            if (pt.X <= 0 || pt.Y <= 0 || pt.X >= MainGrid.ActualWidth || pt.Y >= MainGrid.ActualHeight)
            {
                DropOverlay.Visibility = Visibility.Collapsed;
            }
        }

        private void RefreshDiagnostics()
        {
            string gameDir = GamePathBox.Text.Trim();
            DiagnosticsList.ItemsSource = DiagnosticsService.RunChecks(gameDir);
        }

        private void RecheckDiagnosticsButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshDiagnostics();
            DiagnosticsStatusText.Visibility = Visibility.Visible;
            DiagnosticsStatusText.Text = $"Checks refreshed at {DateTime.Now:HH:mm:ss}.";
        }

        private void OpenLogsButton_Click(object sender, RoutedEventArgs e)
        {
            string msg = DiagnosticsService.OpenLogsFolder(GamePathBox.Text.Trim());
            DiagnosticsStatusText.Visibility = Visibility.Visible;
            DiagnosticsStatusText.Text = msg;
        }

        private async void CollectDiagnosticsButton_Click(object sender, RoutedEventArgs e)
        {
            string gameDir = GamePathBox.Text.Trim();
            if (!InstallerService.IsValidGameFolder(gameDir))
            {
                MessageBox.Show(this, "Please select a valid The Planet Crafter folder first.", "Game Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dlg = new SaveFileDialog
            {
                Title = "Save Diagnostics Archive",
                Filter = "ZIP Archive (*.zip)|*.zip",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                FileName = $"ThePlanetVRafter-Diagnostics-{DateTime.Now:yyyyMMdd_HHmmss}.zip"
            };

            if (dlg.ShowDialog(this) != true)
                return;

            SetBusy(true);
            DiagnosticsStatusText.Visibility = Visibility.Visible;
            DiagnosticsStatusText.Text = "Collecting logs and environment info (redacting user paths)...";

            try
            {
                await DiagnosticsService.ExportDiagnosticsZipAsync(gameDir, dlg.FileName);
                DiagnosticsStatusText.Text = $"Saved diagnostics archive: {Path.GetFileName(dlg.FileName)}";
                DiagnosticsService.RevealFileInExplorer(dlg.FileName);
            }
            catch (Exception ex)
            {
                DiagnosticsStatusText.Text = "Failed to export diagnostics: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Diagnostics Export Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshStatus();
            }
        }

        private void ReportBugButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DiagnosticsService.OpenUrl(DiagnosticsService.BugReportUrl);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could Not Open Browser", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RequestFeatureButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DiagnosticsService.OpenUrl(DiagnosticsService.FeatureRequestUrl);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could Not Open Browser", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateLogRefreshTimer()
        {
            if (_uiReady && MainTabs.SelectedItem == GameLogTab && LogLiveCheckBox.IsChecked == true)
                _logRefreshTimer.Start();
            else
                _logRefreshTimer.Stop();
        }

        private void LogRefreshTimer_Tick(object sender, EventArgs e)
        {
            if (MainTabs.SelectedItem != GameLogTab || LogLiveCheckBox.IsChecked != true)
            {
                _logRefreshTimer.Stop();
                return;
            }

            _ = LoadGameLogAsync(forceReload: false, scrollToEndIfAtBottom: true, forceScrollToEnd: false);
        }

        private void LogSearchTimer_Tick(object sender, EventArgs e)
        {
            _logSearchTimer.Stop();
            ApplyLogFilters(scrollToBottom: false);
        }

        private void LogLiveCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady)
                return;

            UpdateLogRefreshTimer();
            if (LogLiveCheckBox.IsChecked == true && MainTabs.SelectedItem == GameLogTab)
            {
                _ = LoadGameLogAsync(forceReload: false, scrollToEndIfAtBottom: true, forceScrollToEnd: false);
            }
        }

        private void LogFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady)
                return;

            ApplyLogFilters(scrollToBottom: false);
        }

        private void LogSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady)
                return;

            bool hasText = !string.IsNullOrEmpty(LogSearchBox.Text);
            LogSearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            ClearLogSearchButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;

            _logSearchTimer.Stop();
            _logSearchTimer.Start();
        }

        private void ClearLogSearchButton_Click(object sender, RoutedEventArgs e)
        {
            LogSearchBox.Clear();
            LogSearchBox.Focus();
        }

        private void LogWrapCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_uiReady)
                return;

            bool wrap = LogWrapCheckBox.IsChecked == true;
            GameLogListBox.Tag = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            ScrollViewer.SetHorizontalScrollBarVisibility(
                GameLogListBox,
                wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        }

        private void RefreshLogButton_Click(object sender, RoutedEventArgs e)
        {
            _ = LoadGameLogAsync(forceReload: true, scrollToEndIfAtBottom: true, forceScrollToEnd: false);
        }

        private void OpenLogFileButton_Click(object sender, RoutedEventArgs e)
        {
            string msg = GameLogService.OpenLogFile(GamePathBox.Text.Trim());
            LogFooterText.Text = msg;
        }

        private void LogBottomButton_Click(object sender, RoutedEventArgs e)
        {
            ScrollLogToBottom();
        }

        private async Task LoadGameLogAsync(bool forceReload, bool scrollToEndIfAtBottom, bool forceScrollToEnd)
        {
            if (_isLoadingLog && !forceReload)
                return;

            string gameDir = GamePathBox.Text.Trim();
            GameLogService.TryGetFileStamp(gameDir, out string stampPath, out bool stampExists, out long stampLength, out DateTime stampWriteUtc);

            if (!forceReload &&
                _hasLoadedLogForCurrentPath &&
                string.Equals(stampPath, _lastLogPath, StringComparison.OrdinalIgnoreCase) &&
                stampExists == _lastLogExists &&
                stampLength == _lastLogLength &&
                stampWriteUtc == _lastLogWriteUtc)
            {
                return;
            }

            bool wasNearBottom = forceScrollToEnd || IsLogScrolledNearBottom();
            int seq = ++_logLoadSeq;
            _isLoadingLog = true;

            try
            {
                (GameLogSnapshot snap, List<GameLogRow> rows) result = await Task.Run(() =>
                {
                    GameLogSnapshot loaded = GameLogService.LoadLog(gameDir);
                    var builtRows = new List<GameLogRow>(loaded.Entries.Count);
                    foreach (GameLogEntry entry in loaded.Entries)
                    {
                        builtRows.Add(new GameLogRow(entry));
                    }
                    return (loaded, builtRows);
                });

                if (seq != _logLoadSeq)
                    return;

                GameLogSnapshot snap = result.snap;
                _currentLogSnapshot = snap;
                _allLogRows = result.rows;
                _hasLoadedLogForCurrentPath = true;
                _lastLogPath = snap.LogFilePath ?? stampPath;
                _lastLogExists = snap.FileExists;
                _lastLogLength = snap.FileExists ? snap.FileSizeBytes : 0;
                _lastLogWriteUtc = snap.FileExists ? snap.LastWriteTimeUtc : DateTime.MinValue;

                UpdateLogMetaAndCounts(snap);
                ApplyLogFilters(scrollToBottom: scrollToEndIfAtBottom && wasNearBottom);
            }
            catch (Exception ex)
            {
                if (seq == _logLoadSeq)
                {
                    LogMetaText.Text = "Failed to load log: " + ex.Message;
                    LogEmptyText.Text = "Could not read LogOutput.log.\n" + ex.Message;
                    LogEmptyText.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                if (seq == _logLoadSeq)
                    _isLoadingLog = false;
            }
        }

        private void UpdateLogMetaAndCounts(GameLogSnapshot snap)
        {
            if (!snap.GameFolderValid)
            {
                LogMetaText.Text = "Select a valid Planet Crafter folder on Install & Play.";
            }
            else if (!snap.FileExists)
            {
                LogMetaText.Text = snap.BepInExFolderExists
                    ? @"BepInEx\LogOutput.log not created yet."
                    : "BepInEx folder not found in game directory.";
            }
            else if (!string.IsNullOrEmpty(snap.ReadError))
            {
                LogMetaText.Text = "Read error: " + snap.ReadError;
            }
            else
            {
                string size = GameLogService.FormatFileSize(snap.FileSizeBytes);
                string updated = snap.LastWriteTimeUtc != DateTime.MinValue
                    ? snap.LastWriteTimeUtc.ToLocalTime().ToString("HH:mm:ss")
                    : "unknown";
                string truncated = snap.WasTruncated
                    ? $"  •  Showing last {snap.MaxReadBytes / (1024 * 1024)} MB"
                    : string.Empty;
                LogMetaText.Text = $"LogOutput.log  •  {size}  •  Updated {updated}{truncated}";
            }

            FilterErrorToggle.Content = $"Errors ({snap.FatalCount + snap.ErrorCount})";
            FilterWarnToggle.Content = $"Warn ({snap.WarningCount})";
            FilterMsgToggle.Content = $"Msg ({snap.MessageCount})";
            FilterInfoToggle.Content = $"Info ({snap.InfoCount})";
            FilterDebugToggle.Content = $"Debug ({snap.DebugCount})";
        }

        private void ApplyLogFilters(bool scrollToBottom)
        {
            bool showError = FilterErrorToggle.IsChecked == true;
            bool showWarn = FilterWarnToggle.IsChecked == true;
            bool showMsg = FilterMsgToggle.IsChecked == true;
            bool showInfo = FilterInfoToggle.IsChecked == true;
            bool showDebug = FilterDebugToggle.IsChecked == true;
            bool modOnly = LogModOnlyCheckBox.IsChecked == true;
            string search = LogSearchBox.Text.Trim();
            bool hasSearch = search.Length > 0;

            var filtered = new List<GameLogRow>(_allLogRows.Count);
            foreach (GameLogRow row in _allLogRows)
            {
                GameLogEntry entry = row.Entry;
                bool levelMatch;
                switch (entry.Level)
                {
                    case GameLogLevel.Fatal:
                    case GameLogLevel.Error:
                        levelMatch = showError;
                        break;
                    case GameLogLevel.Warning:
                        levelMatch = showWarn;
                        break;
                    case GameLogLevel.Message:
                        levelMatch = showMsg;
                        break;
                    case GameLogLevel.Info:
                        levelMatch = showInfo;
                        break;
                    case GameLogLevel.Debug:
                        levelMatch = showDebug;
                        break;
                    default:
                        levelMatch = showInfo;
                        break;
                }

                if (!levelMatch)
                    continue;

                if (modOnly && !GameLogService.IsModSource(entry.Source))
                    continue;

                if (hasSearch)
                {
                    string raw = entry.RawText ?? string.Empty;
                    if (raw.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                }

                filtered.Add(row);
            }

            _visibleLogRows = filtered;
            GameLogListBox.ItemsSource = _visibleLogRows;

            if (_visibleLogRows.Count == 0)
            {
                if (_currentLogSnapshot == null || !_currentLogSnapshot.GameFolderValid)
                    LogEmptyText.Text = "Select a valid Planet Crafter folder on the Install & Play tab to view the game log.";
                else if (!string.IsNullOrEmpty(_currentLogSnapshot.ReadError))
                    LogEmptyText.Text = "Could not read LogOutput.log:\n" + _currentLogSnapshot.ReadError;
                else if (!_currentLogSnapshot.BepInExFolderExists)
                    LogEmptyText.Text = "BepInEx is not installed in this game folder yet.";
                else if (!_currentLogSnapshot.FileExists)
                    LogEmptyText.Text = "BepInEx\\LogOutput.log has not been generated yet.\nLaunch the game once to create it.";
                else if (_allLogRows.Count == 0)
                    LogEmptyText.Text = "LogOutput.log is currently empty.";
                else
                    LogEmptyText.Text = "No log entries match the current filters or search query.";

                LogEmptyText.Visibility = Visibility.Visible;
            }
            else
            {
                LogEmptyText.Visibility = Visibility.Collapsed;
            }

            LogFooterText.Text = $"Showing {_visibleLogRows.Count} of {_allLogRows.Count} entries";

            if (scrollToBottom && _visibleLogRows.Count > 0)
            {
                ScrollLogToBottom();
            }
        }

        private bool IsLogScrolledNearBottom()
        {
            ScrollViewer sv = FindVisualChild<ScrollViewer>(GameLogListBox);
            if (sv == null || sv.ScrollableHeight <= 1)
                return true;

            return (sv.ScrollableHeight - sv.VerticalOffset) <= 32;
        }

        private void ScrollLogToBottom()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (GameLogListBox.Items.Count == 0)
                    return;

                ScrollViewer sv = FindVisualChild<ScrollViewer>(GameLogListBox);
                if (sv != null)
                    sv.ScrollToEnd();
                else
                    GameLogListBox.ScrollIntoView(GameLogListBox.Items[GameLogListBox.Items.Count - 1]);
            }));
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
                return null;

            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typed)
                    return typed;

                T nested = FindVisualChild<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private void GameLogListBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.C &&
                (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                GameLogListBox.SelectedItems.Count > 0)
            {
                CopyLogRows(GetOrderedSelectedLogRows(), "selected");
                e.Handled = true;
            }
        }

        private void CopyLogButton_Click(object sender, RoutedEventArgs e)
        {
            if (GameLogListBox.SelectedItems.Count > 0)
                CopyLogRows(GetOrderedSelectedLogRows(), "selected");
            else
                CopyLogRows(_visibleLogRows, "visible");
        }

        private void CopySelectedLogMenu_Click(object sender, RoutedEventArgs e)
        {
            CopyLogRows(GetOrderedSelectedLogRows(), "selected");
        }

        private void CopyVisibleLogMenu_Click(object sender, RoutedEventArgs e)
        {
            CopyLogRows(_visibleLogRows, "visible");
        }

        private void CopyErrorsLogMenu_Click(object sender, RoutedEventArgs e)
        {
            List<GameLogRow> issues = _allLogRows
                .Where(r => r.Entry.Level == GameLogLevel.Fatal ||
                            r.Entry.Level == GameLogLevel.Error ||
                            r.Entry.Level == GameLogLevel.Warning)
                .ToList();
            CopyLogRows(issues, "error/warning");
        }

        private List<GameLogRow> GetOrderedSelectedLogRows()
        {
            return GameLogListBox.SelectedItems
                .OfType<GameLogRow>()
                .OrderBy(r => r.Entry.StartLineNumber)
                .ToList();
        }

        private void CopyLogRows(IReadOnlyList<GameLogRow> rows, string label)
        {
            if (rows == null || rows.Count == 0)
            {
                LogFooterText.Text = $"No {label} log entries to copy.";
                return;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0)
                    sb.AppendLine();
                sb.Append(rows[i].Entry.RawText ?? string.Empty);
            }

            try
            {
                Clipboard.SetText(sb.ToString());
                LogFooterText.Text = $"Copied {rows.Count} {label} {(rows.Count == 1 ? "entry" : "entries")} to clipboard.";
            }
            catch (Exception ex)
            {
                LogFooterText.Text = "Could not copy to clipboard: " + ex.Message;
            }
        }

        private void DismissUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            InstallerUpdateBanner.Visibility = Visibility.Collapsed;
        }

        private async void Window_PreviewDrop(object sender, DragEventArgs e)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
            if (_isBusy)
                return;

            string zipPath = TryGetSingleZipPath(e);
            if (!string.IsNullOrEmpty(zipPath))
            {
                e.Handled = true;
                await InstallLocalZipAsync(zipPath);
            }
        }
    }
}
