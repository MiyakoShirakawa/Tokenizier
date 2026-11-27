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
            get { return WorkbenchStorage.SettingsPath; }
        }

        private static string UserSettingsPath
        {
            get { return WorkbenchStorage.UserSettingsPath; }
        }

        internal static UserSettings Load()
        {
            UserSettings settings = new UserSettings();
            bool hasShared = false;
            DateTime sharedWriteUtc = DateTime.MinValue;
            try {
                string path = SettingsPath;
                if (File.Exists(path)) {
                    WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.WorkbenchRoot, path);
                    sharedWriteUtc = File.GetLastWriteTimeUtc(path);
                    hasShared = true;
                    JsonObject obj = StrictJson.ParseObject(File.ReadAllText(path, Encoding.UTF8));
                    ApplyJsonFields(settings, obj, true);
                }
            }
            catch (Exception) { }

            if (!WorkbenchStorage.IsAdministrator()) {
                try {
                    string userPath = UserSettingsPath;
                    string userDir = String.IsNullOrEmpty(userPath) ? null : Path.GetDirectoryName(userPath);
                    if (!String.IsNullOrEmpty(userDir) && File.Exists(userPath)) {
                        WorkbenchStorage.EnsureChildPathSafe(userDir, userPath);
                        FileInfo ufi = new FileInfo(userPath);
                        if (ufi.Exists && ufi.Length > 0 && ufi.Length <= 65536 && (ufi.Attributes & FileAttributes.ReparsePoint) == 0) {
                            if (!hasShared || ufi.LastWriteTimeUtc > sharedWriteUtc) {
                                JsonObject userObj = StrictJson.ParseObject(File.ReadAllText(userPath, Encoding.UTF8));
                                ApplyJsonFields(settings, userObj, false);
                            }
                        }
                    }
                }
                catch (Exception) { }
            }

            return settings;
        }

        private static void ApplyJsonFields(UserSettings settings, JsonObject obj, bool includeLastIstaPath)
        {
            if (obj == null) return;
            JsonNode lang = obj["language"];
            if (lang != null && lang.Kind == JsonKind.String) {
                settings.Language = lang.AsString() ?? String.Empty;
            }
            JsonNode watch = obj["watchEnabled"];
            if (watch != null && watch.Kind == JsonKind.Boolean) {
                settings.WatchEnabled = watch.AsBoolean() == true;
            }
            JsonNode dir = obj["watchDirectory"];
            if (dir != null && dir.Kind == JsonKind.String) {
                string rawDir = dir.AsString() ?? String.Empty;
                if (String.IsNullOrWhiteSpace(rawDir)) {
                    settings.WatchDirectory = String.Empty;
                    if (settings.WatchEnabled) settings.WatchEnabled = false;
                } else {
                    string normalized;
                    string errKey;
                    if (WorkbenchStorage.TryValidateWatchDirectory(rawDir, out normalized, out errKey)) {
                        settings.WatchDirectory = normalized;
                    } else {
                        settings.WatchDirectory = String.Empty;
                        settings.WatchEnabled = false;
                    }
                }
            }
            JsonNode autoExport = obj["autoExportToWatch"];
            if (autoExport != null && autoExport.Kind == JsonKind.Boolean) {
                settings.AutoExportToWatch = autoExport.AsBoolean() == true;
            }
            JsonNode timeout = obj["timeoutSeconds"];
            if (timeout != null && timeout.Kind == JsonKind.Integer) {
                long value = timeout.AsInt64() ?? 600;
                if (value < 60) value = 60;
                if (value > 3600) value = 3600;
                settings.TimeoutSeconds = (int)value;
            }
            if (includeLastIstaPath) {
                JsonNode ista = obj["lastIstaPath"];
                if (ista != null && ista.Kind == JsonKind.String) {
                    settings.LastIstaPath = ista.AsString() ?? String.Empty;
                }
            }
        }

        internal void Save()
        {
            try {
                if (WorkbenchStorage.IsAdministrator()) {
                    WorkbenchStorage.EnsureSharedProtectedRootForAdminWrite();
                    string path = SettingsPath;
                    WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.WorkbenchRoot, path);
                    JsonObject obj = ReadExistingOrEmpty(path);
                    PopulateJsonObject(obj, true);
                    WorkbenchStorage.WriteProtectedFileAtomic(
                        WorkbenchStorage.WorkbenchRoot,
                        path,
                        new UTF8Encoding(false).GetBytes(obj.ToIndentedString()));
                    TryDeleteUserSettingsOverlay();
                    return;
                }

                string userPath = UserSettingsPath;
                string userDir = String.IsNullOrEmpty(userPath) ? null : Path.GetDirectoryName(userPath);
                if (String.IsNullOrEmpty(userDir)) return;
                WorkbenchStorage.RejectReparseAncestors(userDir);
                if (!Directory.Exists(userDir)) {
                    Directory.CreateDirectory(userDir);
                }
                WorkbenchStorage.EnsureChildPathSafe(userDir, userPath);
                JsonObject userObj = ReadExistingOrEmpty(userPath);
                PopulateJsonObject(userObj, false);
                WorkbenchStorage.WriteProtectedFileAtomic(
                    userDir,
                    userPath,
                    new UTF8Encoding(false).GetBytes(userObj.ToIndentedString()));

                string sharedPath = SettingsPath;
                if (File.Exists(sharedPath)) {
                    try {
                        DateTime sharedUtc = File.GetLastWriteTimeUtc(sharedPath);
                        DateTime userUtc = File.GetLastWriteTimeUtc(userPath);
                        if (userUtc <= sharedUtc) {
                            File.SetLastWriteTimeUtc(userPath, sharedUtc.AddTicks(10));
                        }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        private static JsonObject ReadExistingOrEmpty(string path)
        {
            if (File.Exists(path)) {
                try {
                    return StrictJson.ParseObject(File.ReadAllText(path, Encoding.UTF8));
                }
                catch (Exception) { }
            }
            return new JsonObject();
        }

        private void PopulateJsonObject(JsonObject obj, bool includeLastIstaPath)
        {
            obj["language"] = JsonValue.FromString(Language ?? String.Empty);
            obj["watchEnabled"] = JsonValue.FromBoolean(WatchEnabled);
            string dirToSave = WatchDirectory ?? String.Empty;
            if (!String.IsNullOrWhiteSpace(dirToSave)) {
                string normalized;
                string errKey;
                if (WorkbenchStorage.TryValidateWatchDirectory(dirToSave, out normalized, out errKey)) {
                    dirToSave = normalized;
                }
            } else {
                dirToSave = String.Empty;
            }
            obj["watchDirectory"] = JsonValue.FromString(dirToSave);
            obj["autoExportToWatch"] = JsonValue.FromBoolean(AutoExportToWatch);
            int clamped = TimeoutSeconds < 60 ? 60 : (TimeoutSeconds > 3600 ? 3600 : TimeoutSeconds);
            obj["timeoutSeconds"] = JsonValue.FromInt64(clamped);
            if (includeLastIstaPath) {
                obj["lastIstaPath"] = JsonValue.FromString(LastIstaPath ?? String.Empty);
            }
        }

        private static void TryDeleteUserSettingsOverlay()
        {
            try {
                string userPath = UserSettingsPath;
                if (String.IsNullOrEmpty(userPath) || !File.Exists(userPath)) return;
                string userDir = Path.GetDirectoryName(userPath);
                if (String.IsNullOrEmpty(userDir)) return;
                WorkbenchStorage.DeleteFileSafe(userDir, userPath);
            }
            catch (Exception) { }
        }
    }
}
