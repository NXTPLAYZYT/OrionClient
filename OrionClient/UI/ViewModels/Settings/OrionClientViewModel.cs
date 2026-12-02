using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using ICSharpCode.SharpZipLib.Zip;
using Microsoft.Win32;

namespace OrionClient.UI.ViewModels.Settings
{
    public class OrionClientViewModel : NotifyPropertyChangedViewModel
    {
        public WebEnvironment[] WebEnvironments => Enum.GetValues<WebEnvironment>();

        public bool UpdateCheckingEnabled
        {
            get => App.Settings.Prop.CheckForUpdates;
            set => App.Settings.Prop.CheckForUpdates = value;
        }

        public string UpdateSourceUrl
        {
            get => App.Settings.Prop.UpdateSourceUrl;
            set
            {
                App.Settings.Prop.UpdateSourceUrl = value?.Trim() ?? "";
                OnPropertyChanged(nameof(UpdateSourceUrl));
            }
        }

        private string _updateStatusText = $"Default source: {Features.Updates.CustomUpdateService.DefaultUpdateSourceUrl}";
        public string UpdateStatusText
        {
            get => _updateStatusText;
            set
            {
                _updateStatusText = value;
                OnPropertyChanged(nameof(UpdateStatusText));
            }
        }

        private bool _isCheckingUpdate;
        public bool IsCheckingUpdate
        {
            get => _isCheckingUpdate;
            set
            {
                _isCheckingUpdate = value;
                OnPropertyChanged(nameof(IsCheckingUpdate));
                OnPropertyChanged(nameof(CanCheckForUpdates));
            }
        }

        public bool CanCheckForUpdates => !IsCheckingUpdate;

        public ICommand CheckForUpdatesCommand => new AsyncRelayCommand(CheckAndInstallUpdateAsync);

        private async Task CheckAndInstallUpdateAsync()
        {
            if (IsCheckingUpdate) return;
            IsCheckingUpdate = true;
            UpdateStatusText = "Checking update source...";
            UI.Elements.Dialogs.SplashScreenDialog.ShowSplash("Checking for updates...");

            try
            {
                App.Settings.Save();
                var result = await Features.Updates.CustomUpdateService.CheckForUpdateAsync(allowDirectExeProbe: true);
                UpdateStatusText = result.StatusMessage;

                if (!result.UpdateAvailable)
                {
                    UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(800);
                    return;
                }

                UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(300);

                string prompt = $"Version {result.Version} is available.\n";
                if (!string.IsNullOrWhiteSpace(result.Notes))
                    prompt += $"\n{result.Notes}\n";
                prompt += "\nDownload and install the update now?";

                if (Frontend.ShowMessageBox(prompt, MessageBoxImage.Question, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;

                await Features.Updates.CustomUpdateService.PrepareAndLaunchUpdateAsync(
                    result,
                    relaunchSettings: true,
                    status => UpdateStatusText = status);
            }
            catch (Exception ex)
            {
                UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(300);
                UpdateStatusText = $"Update failed: {ex.Message}";
                Frontend.ShowMessageBox($"Failed to check or download update:\n\n{ex.Message}", MessageBoxImage.Warning);
            }
            finally
            {
                IsCheckingUpdate = false;
            }
        }

        public bool AnalyticsEnabled
        {
            get => App.Settings.Prop.EnableAnalytics;
            set => App.Settings.Prop.EnableAnalytics = value;
        }

        public WebEnvironment WebEnvironment
        {
            get => App.Settings.Prop.WebEnvironment;
            set => App.Settings.Prop.WebEnvironment = value;
        }

        public Visibility WebEnvironmentVisibility => App.Settings.Prop.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;

        public bool ShouldExportConfig { get; set; } = true;

        public bool ShouldExportLogs { get; set; } = true;

        public ICommand ExportDataCommand => new RelayCommand(ExportData);

        private void ExportData()
        {
            string timestamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'");

            var dialog = new SaveFileDialog
            {
                FileName = $"OrionClient-export-{timestamp}.zip",
                Filter = $"{Strings.FileTypes_ZipArchive}|*.zip"
            };

            if (dialog.ShowDialog() != true)
                return;

            using var memStream = new MemoryStream();
            using var zipStream = new ZipOutputStream(memStream);

            if (ShouldExportConfig)
            {
                var files = new List<string>()
                {
                    App.Settings.FileLocation,
                    App.State.FileLocation,
                    App.FastFlags.FileLocation
                };

                AddFilesToZipStream(zipStream, files, "Config/");
            }

            if (ShouldExportLogs && Directory.Exists(Paths.Logs))
            {
                var files = Directory.GetFiles(Paths.Logs)
                    .Where(x => !x.Equals(App.Logger.FileLocation, StringComparison.OrdinalIgnoreCase));

                AddFilesToZipStream(zipStream, files, "Logs/");
            }

            zipStream.CloseEntry();
            zipStream.Finish();
            memStream.Position = 0;

            using var outputStream = File.OpenWrite(dialog.FileName);
            memStream.CopyTo(outputStream);

            Process.Start("explorer.exe", $"/select,\"{dialog.FileName}\"");
        }

        private void AddFilesToZipStream(ZipOutputStream zipStream, IEnumerable<string> files, string directory)
        {
            foreach (string file in files)
            {
                if (!File.Exists(file))
                    continue;

                var entry = new ZipEntry(directory + Path.GetFileName(file));
                entry.DateTime = DateTime.Now;

                zipStream.PutNextEntry(entry);

                using var fileStream = File.OpenRead(file);
                fileStream.CopyTo(zipStream);
            }
        }
    }
}
