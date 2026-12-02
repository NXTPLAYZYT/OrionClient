namespace OrionClient.UI.ViewModels.Installer
{
    public class WelcomeViewModel : NotifyPropertyChangedViewModel
    {

        public string MainText => String.Format(
            Strings.Installer_Welcome_MainText,
            "[github.com/OrionClient/OrionClient](https://github.com/OrionClient/OrionClient)",
            "[OrionClient Wiki](https://github.com/OrionClient/OrionClient/wiki)"
        );

        public string VersionNotice { get; private set; } = "";

        public bool CanContinue { get; set; } = true;

        public event EventHandler? CanContinueEvent;

        public async void DoChecks()
        {
            CanContinue = true;
            OnPropertyChanged(nameof(CanContinue));
            CanContinueEvent?.Invoke(this, EventArgs.Empty);

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var check = await Features.Updates.CustomUpdateService.CheckForUpdateAsync(allowDirectExeProbe: false, cts.Token);
                if (check.UpdateAvailable)
                {
                    VersionNotice = String.Format(Strings.Installer_Welcome_UpdateNotice, App.Version, check.Version.Replace("v", ""));
                    OnPropertyChanged(nameof(VersionNotice));
                }
            }
            catch { }
        }
    }
}
