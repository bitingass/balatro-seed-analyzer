using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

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
        public string GameDir;
        public bool LovelyDllDetected;
        public bool HasEmbeddedLovely;
        public bool LiveStateExists;
    }

    public static class ModPatchInstaller
    {
        public const string LovelyVersion = "0.10.0";
        public const string LovelyDllName = "winmm.dll";
        public const string LovelyZipResource = "lovely-win.zip";
        public const string LovelyReleasesUrl = "https://github.com/ethangreen-dev/lovely-injector/releases";

        private static readonly Regex VersionRegex = new Regex(@"^\s*version\s*=\s*""([^""]+)""", RegexOptions.Multiline);
        private static readonly Regex VdfPathRegex = new Regex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase);

        public static string GetTargetPath(string appDataDir)
        {
            return Path.Combine(appDataDir, "Mods", "SeedHistory", "lovely.toml");
        }

        public static List<string> ParseSteamLibraryPaths(string vdfContent)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(vdfContent)) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in VdfPathRegex.Matches(vdfContent))
            {
                string raw = m.Groups[1].Value.Replace(@"\\", @"\").Replace('/', '\\').Trim();
                if (!string.IsNullOrEmpty(raw) && seen.Add(raw))
                    result.Add(raw);
            }
            return result;
        }

        private static IEnumerable<string> DiscoverSteamRoots()
        {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = p =>
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                string norm = p.Replace('/', '\\').Trim();
                if (Directory.Exists(norm) && seen.Add(norm)) roots.Add(norm);
            };

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                    if (key != null) add(key.GetValue("SteamPath") as string);
            }
            catch { }
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam"))
                    if (key != null) add(key.GetValue("InstallPath") as string);
            }
            catch { }
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Valve\Steam"))
                    if (key != null) add(key.GetValue("InstallPath") as string);
            }
            catch { }

            return roots;
        }

        public static string FindBalatroExe()
        {
            string configured = Environment.GetEnvironmentVariable("BALATRO_EXE");
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
                return configured;

            string baseExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Balatro.exe");
            if (File.Exists(baseExe)) return baseExe;

            foreach (string root in DiscoverSteamRoots())
            {
                string direct = Path.Combine(root, "steamapps", "common", "Balatro", "Balatro.exe");
                if (File.Exists(direct)) return direct;

                foreach (string vdfRel in new[] { Path.Combine("steamapps", "libraryfolders.vdf"), Path.Combine("config", "libraryfolders.vdf") })
                {
                    string vdfPath = Path.Combine(root, vdfRel);
                    if (!File.Exists(vdfPath)) continue;
                    try
                    {
                        foreach (string lib in ParseSteamLibraryPaths(File.ReadAllText(vdfPath, Encoding.UTF8)))
                        {
                            string candidate = Path.Combine(lib, "steamapps", "common", "Balatro", "Balatro.exe");
                            if (File.Exists(candidate)) return candidate;
                        }
                    }
                    catch { }
                }
            }

            string[] fallbacks = new[]
            {
                @"C:\Program Files (x86)\Steam\steamapps\common\Balatro\Balatro.exe",
                @"C:\Program Files\Steam\steamapps\common\Balatro\Balatro.exe",
                @"D:\SteamLibrary\steamapps\common\Balatro\Balatro.exe",
                @"E:\SteamLibrary\steamapps\common\Balatro\Balatro.exe",
                @"F:\SteamLibrary\steamapps\common\Balatro\Balatro.exe",
                @"G:\SteamLibrary\steamapps\common\Balatro\Balatro.exe",
                @"D:\Steam\steamapps\common\Balatro\Balatro.exe",
                @"E:\Steam\steamapps\common\Balatro\Balatro.exe",
                @"F:\Steam\steamapps\common\Balatro\Balatro.exe",
                @"G:\Steam\steamapps\common\Balatro\Balatro.exe"
            };
            foreach (string c in fallbacks)
                if (File.Exists(c)) return c;

            return null;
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

        private static Stream OpenEmbeddedLovelyZipStream()
        {
            var asm = typeof(ModPatchInstaller).Assembly;
            var stream = asm.GetManifestResourceStream(LovelyZipResource);
            if (stream != null) return stream;
            string fallback = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vendor", "lovely", "lovely-x86_64-pc-windows-msvc.zip");
            if (File.Exists(fallback)) return File.OpenRead(fallback);
            return null;
        }

        public static bool HasEmbeddedLovely()
        {
            using (var s = OpenEmbeddedLovelyZipStream())
                return s != null;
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

        public static bool IsLovelyInstalledInDir(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return false;
            return File.Exists(Path.Combine(gameDir, LovelyDllName)) ||
                   File.Exists(Path.Combine(gameDir, "version.dll"));
        }

        public static ModPatchStatus Inspect(string appDataDir, string balatroExePath)
        {
            var status = new ModPatchStatus
            {
                TargetPath = GetTargetPath(appDataDir),
                HasEmbeddedLovely = HasEmbeddedLovely(),
                LiveStateExists = File.Exists(Path.Combine(appDataDir, "live_state.json"))
            };

            if (!string.IsNullOrEmpty(balatroExePath) && File.Exists(balatroExePath))
            {
                string gameDir = Path.GetDirectoryName(balatroExePath);
                if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
                {
                    status.GameDirFound = true;
                    status.GameDir = gameDir;
                    status.LovelyDllDetected = IsLovelyInstalledInDir(gameDir);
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

        public static bool InstallLovely(string gameDir, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
                {
                    error = "未找到有效游戏目录";
                    return false;
                }
                // Respect an existing Lovely installation (either winmm.dll or legacy version.dll)
                // so we never create a conflicting dual-DLL setup.
                if (IsLovelyInstalledInDir(gameDir)) return true;

                using (var zipStream = OpenEmbeddedLovelyZipStream())
                {
                    if (zipStream == null)
                    {
                        error = "未找到内置 Lovely 安装包";
                        return false;
                    }
                    using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read))
                    {
                        ZipArchiveEntry dllEntry = null;
                        foreach (var entry in archive.Entries)
                        {
                            if (string.Equals(Path.GetFileName(entry.FullName), LovelyDllName, StringComparison.OrdinalIgnoreCase))
                            {
                                dllEntry = entry;
                                break;
                            }
                        }
                        if (dllEntry == null)
                        {
                            error = "内置压缩包缺少 " + LovelyDllName;
                            return false;
                        }

                        string targetPath = Path.Combine(gameDir, LovelyDllName);
                        string tmpPath = targetPath + ".tmp";
                        using (var src = dllEntry.Open())
                        using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            src.CopyTo(dst);
                        }
                        File.Copy(tmpPath, targetPath, true);
                        try { File.Delete(tmpPath); } catch { }
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
