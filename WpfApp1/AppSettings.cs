using System.Text.Json;
using System.IO;

namespace WpfApp1
{
    public class AppSettings
    {
        public string LocalBenchPath { get; set; } = "~/frappe-bench";
        public string DockerComposePath { get; set; } = ".devcontainer-v15/docker-compose.yml";
        public string DockerContainerName { get; set; } = "devcontainer-v15-frappe-1";
        public string DockerBenchPath { get; set; } = "frappe-bench";
        public string SudoPassword { get; set; } = "";
        public string Notes { get; set; } = "";
        public List<string> SavedFiles { get; set; } = new();

        private static string GetSettingsPath()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "FrappeBenchController");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, "settings.json");
        }
        
        public static string GetSettingsFilePath() => GetSettingsPath();

        public static AppSettings Load()
        {
            try
            {
                var path = GetSettingsPath();
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                    // Ensure SavedFiles is never null
                    loaded.SavedFiles ??= new List<string>();
                    return loaded;
                }
            }
            catch { }
            return new AppSettings();
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                // Ensure SavedFiles is never null before saving
                settings.SavedFiles ??= new List<string>();
                
                var path = GetSettingsPath();
                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            catch { }
        }
    }
}
