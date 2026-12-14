using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace BalatroAssistant
{
    public static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static string LoadEmbeddedGameDataJson()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream("gamedata.json"))
            {
                if (stream != null)
                {
                    using (var sr = new StreamReader(stream, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
            }
            string fallback = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "gamedata.json");
            return File.ReadAllText(fallback, Encoding.UTF8);
        }

        private static string FindBalatroExe()
        {
            var configured = Environment.GetEnvironmentVariable("BALATRO_EXE");
            if (!string.IsNullOrWhiteSpace(configured)) return configured;
            string[] candidates = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Balatro.exe"),
                @"F:\steam\steamapps\common\Balatro\Balatro.exe",
                @"C:\Program Files (x86)\Steam\steamapps\common\Balatro\Balatro.exe",
                @"D:\SteamLibrary\steamapps\common\Balatro\Balatro.exe",
                @"E:\SteamLibrary\steamapps\common\Balatro\Balatro.exe",
                @"F:\SteamLibrary\steamapps\common\Balatro\Balatro.exe",
                @"G:\SteamLibrary\steamapps\common\Balatro\Balatro.exe"
            };
            foreach (string c in candidates)
                if (File.Exists(c)) return c;
            return candidates[0];
        }

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            string json = LoadEmbeddedGameDataJson();
            var db = GameDatabase.LoadFromJson(json);
            string appData = Environment.GetEnvironmentVariable("BALATRO_APPDATA");
            if (string.IsNullOrWhiteSpace(appData))
                appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Balatro");
            string balatroExe = FindBalatroExe();

            if (args != null && args.Length >= 2 && args[0] == "--verify")
            {
                RunSelfTest(db, appData, args[1]);
                return;
            }

            var app = new Application();
            var win = new MainWindow(db, appData, balatroExe);
            app.Run(win);
        }

        private static void RunSelfTest(GameDatabase db, string appData, string outPath)
        {
            var sb = new StringBuilder();
            int profileNum;
            HashSet<string> unlocked;
            HashSet<string> discovered;
            RunTelemetry activeRun;
            List<HistoryEntry> history;
            LocalStateReader.LoadLocalTelemetry(appData, db, out profileNum, out unlocked, out discovered, out activeRun, out history);

            var analyzer = new DecisionAnalyzer(db);
            var liveRep = analyzer.BuildReport(activeRun, profileNum, unlocked, discovered, history, DecisionAnalyzer.ForecastLastAnte);
            if (activeRun == null)
                sb.AppendLine(liveRep.SourceLabel);
            else
                sb.AppendLine("LIVE RUN: " + liveRep.Seed + " | " + liveRep.Deck.NameZh + " | " + liveRep.Stake.NameZh + " | " + liveRep.SourceLabel);
            if (liveRep.Antes.Count > 0)
            {
                var a1 = liveRep.Antes[0];
                sb.AppendLine("  Targets: " + string.Join(" | ", a1.IdolTargetZh, a1.MailTargetZh, a1.AncientTargetZh, a1.CastleTargetZh));
                sb.AppendLine("  Boss: " + (a1.Boss != null ? a1.Boss.NameZh : "-"));
                sb.AppendLine("  Voucher: " + (a1.Voucher != null ? a1.Voucher.NameZh : "-"));
                if (a1.SmallTagOutcome != null)
                    sb.AppendLine("  SmallTag: " + FormatTagForVerify(a1.SmallTagOutcome));
                if (a1.BigTagOutcome != null)
                    sb.AppendLine("  BigTag: " + FormatTagForVerify(a1.BigTagOutcome));
                sb.AppendLine("  Shop 1..5: " + string.Join(", ", a1.ShopQueue.Take(5).Select(c => c.NameZh)));
            }

            // Explicitly verify VL9HS5G1 Voucher Tag!
            var vlRun = new RunTelemetry
            {
                Source = "live_state.json",
                InRun = true,
                Seed = "VL9HS5G1",
                BackKey = "b_ghost",
                Stake = 4,
                Ante = 1,
                Round = 0,
                UsedJokers = new HashSet<string> { "c_hex" },
                OwnedConsumableKeys = new List<string> { "c_hex" }
            };
            var vlRep = analyzer.BuildReport(vlRun, profileNum, unlocked, discovered, history, 4);
            var vlA1 = vlRep.Antes[0];
            sb.AppendLine("VL9HS5G1 Check:");
            sb.AppendLine("  Voucher: " + vlA1.Voucher.NameZh);
            sb.AppendLine("  SmallTag: " + FormatTagForVerify(vlA1.SmallTagOutcome));
            sb.AppendLine("  BigTag: " + FormatTagForVerify(vlA1.BigTagOutcome));

            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
        }

        private static string FormatTagForVerify(SkipTagOutcome t)
        {
            if (t == null) return "-";
            var extra = new List<string>();
            if (!string.IsNullOrEmpty(t.SummaryZh)) extra.Add(t.SummaryZh);
            if (t.RewardVoucher != null) extra.Add(t.RewardVoucher.NameZh);
            if (t.RewardCards.Count > 0) extra.Add(string.Join("/", t.RewardCards.Select(c => c.NameZh)));
            return t.TagDef.NameZh + (extra.Count > 0 ? (" -> " + string.Join(" ", extra)) : "");
        }
    }
}
