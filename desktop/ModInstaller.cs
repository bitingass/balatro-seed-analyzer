using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace BalatroAssistant
{
    public enum PatchInstallState
    {
        Unavailable,
        Missing,
        Outdated,
        UpToDate
    }

    public class ModPatchStatus
    {
        public PatchInstallState State;
        public string TargetPath;
        public string EmbeddedVersion;
        public string InstalledVersion;
        public bool GameDirFound;
        public bool LovelyDllDetected;
        public bool LiveStateExists;
    }

    public static class ModPatchInstaller
    {
        public const string LovelyReleasesUrl = "https://github.com/ethangreen-dev/lovely-injector/releases";
        private static readonly Regex VersionRegex = new Regex(@"^\s*version\s*=\s*""([^""]+)""", RegexOptions.Multiline);

        public static string GetTargetPath(string appDataDir)
        {
            return Path.Combine(appDataDir, "Mods", "SeedHistory", "lovely.toml");
        }

        public static string LoadEmbeddedPatchText()
        {
            var asm = typeof(ModPatchInstaller).Assembly;
            using (var stream = asm.GetManifestResourceStream("lovely.toml"))
            {
                if (stream != null)
                {
                    using (var sr = new StreamReader(stream, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
            }
            string fallback = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mod", "SeedHistory", "lovely.toml");
            if (File.Exists(fallback)) return File.ReadAllText(fallback, Encoding.UTF8);
            return null;
        }

        public static string ParseVersion(string tomlText)
        {
            if (string.IsNullOrEmpty(tomlText)) return null;
            var m = VersionRegex.Match(tomlText);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        private static string NormalizeText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length > 0 && s[0] == '\uFEFF') s = s.Substring(1);
            return s.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        public static ModPatchStatus Inspect(string appDataDir, string balatroExePath)
        {
            var status = new ModPatchStatus
            {
                TargetPath = GetTargetPath(appDataDir),
                LiveStateExists = File.Exists(Path.Combine(appDataDir, "live_state.json"))
            };

            if (!string.IsNullOrEmpty(balatroExePath) && File.Exists(balatroExePath))
            {
                string gameDir = Path.GetDirectoryName(balatroExePath);
                if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
                {
                    status.GameDirFound = true;
                    status.LovelyDllDetected =
                        File.Exists(Path.Combine(gameDir, "winmm.dll")) ||
                        File.Exists(Path.Combine(gameDir, "version.dll"));
                }
            }

            string embedded = LoadEmbeddedPatchText();
            if (string.IsNullOrEmpty(embedded))
            {
                status.State = PatchInstallState.Unavailable;
                return status;
            }
            status.EmbeddedVersion = ParseVersion(embedded);

            if (!File.Exists(status.TargetPath))
            {
                status.State = PatchInstallState.Missing;
                return status;
            }

            try
            {
                string existing = File.ReadAllText(status.TargetPath, Encoding.UTF8);
                status.InstalledVersion = ParseVersion(existing);
                status.State = string.Equals(NormalizeText(existing), NormalizeText(embedded), StringComparison.Ordinal)
                    ? PatchInstallState.UpToDate
                    : PatchInstallState.Outdated;
            }
            catch
            {
                status.State = PatchInstallState.Outdated;
            }
            return status;
        }

        public static bool Install(string appDataDir, out string error)
        {
            error = null;
            try
            {
                string embedded = LoadEmbeddedPatchText();
                if (string.IsNullOrEmpty(embedded))
                {
                    error = "未找到内置补丁内容";
                    return false;
                }
                string targetPath = GetTargetPath(appDataDir);
                string dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                string tmpPath = targetPath + ".tmp";
                File.WriteAllText(tmpPath, NormalizeText(embedded), new UTF8Encoding(false));
                File.Copy(tmpPath, targetPath, true);
                try { File.Delete(tmpPath); } catch { }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
