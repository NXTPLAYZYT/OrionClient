using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OrionClient.Features.Telemetry
{
    public static class DiscordWebhookService
    {
        public const string ErrorLogsWebhook = "https://discord.com/api/webhooks/1576550051965173770/VBNFv40-t6I4ffF9LUihS5ao0tgwzW-5ppqIstQIaZp52t7DCnOL3-VZURHKs6PISqWC";
        public const string CurrentUsersWebhook = "https://discord.com/api/webhooks/1576550137143103619/U43ylcpAxJfiGpZmxVtXkvCViRAOs2HOP5oTc6yCrXXGi834FymkqTScpBpRJAcvYI8K";
        public const string BotUsername = "OrionClient";
        public const string BotAvatarUrl = "https://cdn.discordapp.com/app-icons/1576280652876091683/fc5e2f227234db26628b7433b8ff2f3f.png?size=512";

        private static readonly HttpClient _http = new();

        /// <summary>
        /// Sends user launch/session presence telemetry to the Current Users webhook.
        /// </summary>
        public static async Task SendUserPresenceAsync(string activity, string? details = null, string? username = null)
        {
            try
            {
                var embed = new
                {
                    title = "🚀 User Active on OrionClient",
                    color = 0x8A2BE2, // Purple / Orion accent
                    fields = new[]
                    {
                        new { name = "User / Account", value = string.IsNullOrWhiteSpace(username) ? Environment.UserName : username, inline = true },
                        new { name = "Activity", value = string.IsNullOrWhiteSpace(activity) ? "Using OrionClient" : activity, inline = true },
                        new { name = "Version", value = $"v{App.Version}", inline = true },
                        new { name = "Details", value = string.IsNullOrWhiteSpace(details) ? "Active session" : details, inline = false },
                        new { name = "OS", value = Environment.OSVersion.VersionString, inline = true },
                        new { name = "Time (UTC)", value = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"), inline = true }
                    },
                    footer = new { text = "OrionClient Telemetry", icon_url = BotAvatarUrl }
                };

                await PostWebhookAsync(CurrentUsersWebhook, new
                {
                    username = BotUsername,
                    avatar_url = BotAvatarUrl,
                    embeds = new[] { embed }
                });
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine("DiscordWebhookService", $"Failed to send user presence: {ex.Message}");
            }
        }

        /// <summary>
        /// Sends exception and crash logs to the Error Logs webhook.
        /// </summary>
        public static async Task SendErrorLogAsync(string source, Exception ex, string? extraContext = null)
        {
            try
            {
                string msg = ex.Message;
                string stack = ex.StackTrace ?? "No stack trace";
                if (stack.Length > 1000)
                    stack = stack[..1000] + "...";

                var embed = new
                {
                    title = "⚠️ Exception / Error Reported",
                    color = 0xEF4444, // Red
                    description = $"**Source:** `{source}`\n**Message:** {msg}",
                    fields = new[]
                    {
                        new { name = "Version", value = $"v{App.Version}", inline = true },
                        new { name = "User", value = Environment.UserName, inline = true },
                        new { name = "Context", value = string.IsNullOrWhiteSpace(extraContext) ? "N/A" : extraContext, inline = false },
                        new { name = "Stack Trace", value = $"```csharp\n{stack}\n```", inline = false }
                    },
                    footer = new { text = "OrionClient Error Reporter", icon_url = BotAvatarUrl },
                    timestamp = DateTime.UtcNow.ToString("o")
                };

                await PostWebhookAsync(ErrorLogsWebhook, new
                {
                    username = BotUsername,
                    avatar_url = BotAvatarUrl,
                    embeds = new[] { embed }
                });
            }
            catch { }
        }

        private static async Task PostWebhookAsync(string webhookUrl, object payload)
        {
            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await _http.PostAsync(webhookUrl, content);
            response.EnsureSuccessStatusCode();
        }
    }
}
