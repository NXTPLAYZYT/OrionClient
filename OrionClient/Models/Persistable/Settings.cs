using System.Collections.ObjectModel;

namespace OrionClient.Models.Persistable
{
    public class Settings
    {

        public BootstrapperStyle BootstrapperStyle { get; set; } = BootstrapperStyle.FluentDialog;
        public BootstrapperIcon BootstrapperIcon { get; set; } = BootstrapperIcon.IconOrionClient;
        public string BootstrapperTitle { get; set; } = App.ProjectName;
        public string BootstrapperIconCustomLocation { get; set; } = "";
        public Theme Theme { get; set; } = Theme.Default;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool DeveloperMode { get; set; } = false;
        public bool CheckForUpdates { get; set; } = true;
        public string UpdateSourceUrl { get; set; } = "";
        public bool ConfirmLaunches { get; set; } = false;
        public string Locale { get; set; } = "nil";
        public bool UseFastFlagManager { get; set; } = true;
        public bool WPFSoftwareRender { get; set; } = false;
        public bool EnableAnalytics { get; set; } = true;
        public bool BackgroundUpdatesEnabled { get; set; } = false;
        public bool DebugDisableVersionPackageCleanup { get; set; } = false;
        public string? SelectedCustomTheme { get; set; } = null;
        public WebEnvironment WebEnvironment { get; set; } = WebEnvironment.Production;
        public RobloxChannel Channel { get; set; } = RobloxChannel.Production;

        public bool MultiInstanceLaunching { get; set; } = true;
        public bool OpenDashboardOnStartup { get; set; } = true;
        public PreferredBinary PreferredBinary { get; set; } = PreferredBinary.Player;
        public bool EnableCustomInGameUI { get; set; } = true;

        public string? PinnedVersionGuid { get; set; } = null;
        public bool AllowVersionDowngrade { get; set; } = false;

        public bool EnableActivityTracking { get; set; } = true;

        public bool AutoRejoinEnabled { get; set; } = false;
        public bool AutoRejoinOnKick { get; set; } = false;

        public bool UseDiscordRichPresence { get; set; } = true;
        public string DiscordApplicationId { get; set; } = "";
        public bool HideRPCButtons { get; set; } = true;
        public bool ShowAccountOnRichPresence { get; set; } = false;
        public bool ShowServerDetails { get; set; } = false;
        public ObservableCollection<CustomIntegration> CustomIntegrations { get; set; } = new();
    }
}
