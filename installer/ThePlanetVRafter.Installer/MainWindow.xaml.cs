using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ThePlanetVRafter.Installer
{
    public partial class MainWindow : Window
    {
        private static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50));
        private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(0xD2, 0x99, 0x22));
        private static readonly Brush ErrBrush = new SolidColorBrush(Color.FromRgb(0xF8, 0x51, 0x49));

        private InstallerSettings _settings = new InstallerSettings();
        private bool _uiReady;
        private bool _isBusy;
        private string _compatibilityWarning;
        private int _compatCheckSeq;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _settings = InstallerSettings.Load();

            string initialPath = null;
            if (!string.IsNullOrWhiteSpace(_settings.GamePath) && InstallerService.IsValidGameFolder(_settings.GamePath))
            {
                initialPath = _settings.GamePath;
            }
            else
            {
                initialPath = InstallerService.TryDetectGameFolder();
            }

            if (!string.IsNullOrEmpty(initialPath))
            {
                GamePathBox.Text = initialPath;
                _settings.GamePath = initialPath;
            }

            ShortcutCheckBox.IsChecked = _settings.CreateShortcut;
            DebugChannelCheckBox.IsChecked = _settings.UseDebugBuilds;

            _uiReady = true;
            RefreshStatusAndCheckCompat();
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

            RefreshStatusAndCheckCompat();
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
                SetRow(ModStatusDot, ModStatusText, OkBrush, $"Installed{ver}");

                bool isDebugInstalled = string.Equals(status.InstalledChannel, "Debug", StringComparison.OrdinalIgnoreCase);
                if (isDebugInstalled && status.InstalledFromLocal)
                    badgeText = "DEBUG • LOCAL";
                else if (isDebugInstalled)
                    badgeText = "DEBUG";
                else if (status.InstalledFromLocal)
                    badgeText = "LOCAL";
            }
            else if (status.ModPartiallyInstalled)
            {
                SetRow(ModStatusDot, ModStatusText, WarnBrush, status.ModIssueSummary);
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
            }
        }

        private async void CheckCompatibilityAsync(string gameDir, string gameVersion)
        {
            int seq = ++_compatCheckSeq;
            _compatibilityWarning = null;

            if (string.IsNullOrEmpty(gameVersion))
                return;

            try
            {
                CompatibilityResult compat = await InstallerService.CheckLatestCompatibilityAsync(gameVersion);
                if (seq != _compatCheckSeq || !string.Equals(GamePathBox.Text.Trim(), gameDir.Trim(), StringComparison.OrdinalIgnoreCase))
                    return;

                if (compat.Status == GameCompatibility.GameNewer || compat.Status == GameCompatibility.GameOlder)
                    _compatibilityWarning = compat.Message;
                else
                    _compatibilityWarning = null;

                RefreshStatus();
            }
            catch { }
        }

        private static void SetRow(System.Windows.Shapes.Ellipse dot, TextBlock text, Brush brush, string message)
        {
            dot.Fill = brush;
            text.Text = message;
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

            SetBusy(true);
            ActionProgress.Value = 0;

            var statusProgress = new Progress<string>(msg => StatusLogText.Text = msg);
            var barProgress = new Progress<double>(pct => ActionProgress.Value = pct);

            try
            {
                await InstallerService.InstallFromLocalZipAsync(gameDir, zipPath, createShortcut, statusProgress, barProgress);
                ActionProgress.Value = 100;
                MainTabs.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                StatusLogText.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Local Install Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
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
            ActionProgress.Value = 0;

            var statusProgress = new Progress<string>(msg => StatusLogText.Text = msg);
            try
            {
                await Task.Run(() => InstallerService.Uninstall(gameDir, removeBepInEx, statusProgress));
                ActionProgress.Value = 100;
            }
            catch (Exception ex)
            {
                StatusLogText.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, "Uninstall Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshStatusAndCheckCompat();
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
