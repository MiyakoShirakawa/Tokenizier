using System;
using System.IO;
using System.Text;

namespace Bridge.IstaManualAuth
{
    internal sealed class UserSettings
    {
        internal string Language = String.Empty;
        internal bool WatchEnabled;
        internal string WatchDirectory = String.Empty;
        internal bool AutoExportToWatch;
        internal int TimeoutSeconds = 600;
        internal string LastIstaPath = String.Empty;

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BridgeMobility", "IstaManualAuth", "settings.json");
            }
        }

        internal static UserSettings Load()
        {
            UserSettings settings = new UserSettings();
            try {
                string path = SettingsPath;
                if (!File.Exists(path)) return settings;
                OwnedFiles.CheckPath(Path.GetDirectoryName(path), path);
                JsonObject obj = StrictJson.ParseObject(File.ReadAllText(path, Encoding.UTF8));
                JsonNode lang = obj["language"];
                if (lang != null && lang.Kind == JsonKind.String) settings.Language = lang.AsString() ?? String.Empty;
                JsonNode watch = obj["watchEnabled"];
                if (watch != null && watch.Kind == JsonKind.Boolean) settings.WatchEnabled = watch.AsBoolean() == true;
                JsonNode dir = obj["watchDirectory"];
                if (dir != null && dir.Kind == JsonKind.String) settings.WatchDirectory = dir.AsString() ?? String.Empty;
                JsonNode autoExport = obj["autoExportToWatch"];
                if (autoExport != null && autoExport.Kind == JsonKind.Boolean) settings.AutoExportToWatch = autoExport.AsBoolean() == true;
                JsonNode timeout = obj["timeoutSeconds"];
                if (timeout != null && timeout.Kind == JsonKind.Integer) {
                    long value = timeout.AsInt64() ?? 600;
                    if (value < 60) value = 60;
                    if (value > 3600) value = 3600;
                    settings.TimeoutSeconds = (int)value;
                }
                JsonNode ista = obj["lastIstaPath"];
                if (ista != null && ista.Kind == JsonKind.String) settings.LastIstaPath = ista.AsString() ?? String.Empty;
            }
            catch (Exception) { }
            return settings;
        }

        internal void Save()
        {
            try {
                string path = SettingsPath;
                string dir = Path.GetDirectoryName(path);
                OwnedFiles.EnsureDirectory(dir, dir);
                JsonObject obj = new JsonObject();
                obj["language"] = JsonValue.FromString(Language ?? String.Empty);
                obj["watchEnabled"] = JsonValue.FromBoolean(WatchEnabled);
                obj["watchDirectory"] = JsonValue.FromString(WatchDirectory ?? String.Empty);
                obj["autoExportToWatch"] = JsonValue.FromBoolean(AutoExportToWatch);
                int clamped = TimeoutSeconds < 60 ? 60 : (TimeoutSeconds > 3600 ? 3600 : TimeoutSeconds);
                obj["timeoutSeconds"] = JsonValue.FromInt64(clamped);
                obj["lastIstaPath"] = JsonValue.FromString(LastIstaPath ?? String.Empty);
                File.WriteAllText(path, obj.ToIndentedString(), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }
}
