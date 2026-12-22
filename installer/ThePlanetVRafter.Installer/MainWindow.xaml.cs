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

        private string _compatibilityWarning;
        private int _compatCheckSeq;
        private bool _isBusy;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            string detected = InstallerService.TryDetectGameFolder();
            if (!string.IsNullOrEmpty(detected))
            {
                GamePathBox.Text = detected;
            }
            RefreshStatusAndCheckCompat();
        }

        private void GamePathBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded)
            {
                RefreshStatusAndCheckCompat();
            }
        }

        private void RefreshStatusAndCheckCompat()
        {
            InstallStatus status = InstallerService.InspectStatus(GamePathBox.Text);
            RefreshStatus();
            CheckCompatibilityAsync(GamePathBox.Text, status.GameVersion);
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

        private void RefreshStatus()
        {
            InstallStatus status = InstallerService.InspectStatus(GamePathBox.Text);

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

            if (status.ModHealthy)
            {
                string ver = string.IsNullOrEmpty(status.ModVersion) ? "" : $" v{status.ModVersion}";
                SetRow(ModStatusDot, ModStatusText, OkBrush, $"Installed{ver}");
            }
            else if (status.ModPartiallyInstalled)
            {
                SetRow(ModStatusDot, ModStatusText, WarnBrush, status.ModIssueSummary);
            }
            else
            {
                SetRow(ModStatusDot, ModStatusText, WarnBrush, "Not installed");
            }

            SetRow(RuntimeStatusDot, RuntimeStatusText,
                status.OpenXrOk ? OkBrush : WarnBrush,
                status.OpenXrSummary);

            // Show boot.config warning ONLY when there is an actual problem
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
                InstallButton.IsEnabled = status.GameFound;
                InstallButton.Content = (status.ModHealthy || status.ModPartiallyInstalled) ? "Update / Repair" : "Install VR Mod";
                UninstallButton.IsEnabled = status.GameFound && (status.ModHealthy || status.ModPartiallyInstalled);
                LaunchButton.IsEnabled = status.GameFound && status.ModHealthy && status.BepInExInstalled;
            }
        }

        private static void SetRow(System.Windows.Shapes.Ellipse dot, TextBlock text, Brush brush, string message)
        {
            dot.Fill = brush;
            text.Text = message;
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            GamePathBox.IsEnabled = !busy;
            BrowseButton.IsEnabled = !busy;
            InstallButton.IsEnabled = !busy;
            UninstallButton.IsEnabled = !busy;
            LaunchButton.IsEnabled = !busy;
            ShortcutCheckBox.IsEnabled = !busy;
            RemoveBepInExCheckBox.IsEnabled = !busy;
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

        private async void InstallButton_Click(object sender, RoutedEventArgs e)
        {
            string gameDir = GamePathBox.Text.Trim();
            bool createShortcut = ShortcutCheckBox.IsChecked == true;

            SetBusy(true);
            ActionProgress.Value = 0;

            var statusProgress = new Progress<string>(msg => StatusLogText.Text = msg);
            var barProgress = new Progress<double>(pct => ActionProgress.Value = pct);

            try
            {
                await InstallerService.InstallOrUpdateAsync(gameDir, createShortcut, statusProgress, barProgress);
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
                RefreshStatus();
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
                RefreshStatus();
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
    }
}