using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BalatroAssistant
{
    public class SpriteAtlasManager
    {
        private readonly Dictionary<string, BitmapImage> sheets = new Dictionary<string, BitmapImage>();
        private readonly Dictionary<string, ImageSource> cropCache = new Dictionary<string, ImageSource>();

        public SpriteAtlasManager(string balatroExePath)
        {
            Load(balatroExePath);
        }

        public bool HasSheets
        {
            get { return sheets.Count > 0; }
        }

        public void Load(string balatroExePath)
        {
            if (string.IsNullOrEmpty(balatroExePath) || !File.Exists(balatroExePath)) return;
            try
            {
                sheets.Clear();
                cropCache.Clear();
                LoadSheetsFromExeZip(balatroExePath);
            }
            catch { }
        }

        private void LoadSheetsFromExeZip(string exePath)
        {
            string[] wanted = new[]
            {
                "Jokers.png", "Tarots.png", "Vouchers.png", "Enhancers.png",
                "8BitDeck.png", "boosters.png", "tags.png", "BlindChips.png", "chips.png"
            };
            var wantedSet = new HashSet<string>(wanted);

            using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long fileLen = fs.Length;
                int tailSize = (int)Math.Min(65557L, fileLen);
                byte[] tail = new byte[tailSize];
                fs.Seek(fileLen - tailSize, SeekOrigin.Begin);
                fs.Read(tail, 0, tailSize);

                int eocd = -1;
                for (int i = tailSize - 22; i >= 0; i--)
                {
                    if (BitConverter.ToUInt32(tail, i) == 0x06054b50u) { eocd = i; break; }
                }
                if (eocd == -1) return;

                ushort cdEntries = BitConverter.ToUInt16(tail, eocd + 10);
                uint cdSize = BitConverter.ToUInt32(tail, eocd + 12);
                uint cdOffsetInZip = BitConverter.ToUInt32(tail, eocd + 16);
                long eocdAbs = fileLen - tailSize + eocd;
                long cdAbsStart = eocdAbs - cdSize;
                long zipBase = cdAbsStart - cdOffsetInZip;

                byte[] cdBuf = new byte[cdSize];
                fs.Seek(cdAbsStart, SeekOrigin.Begin);
                fs.Read(cdBuf, 0, (int)cdSize);

                int p = 0;
                for (int i = 0; i < cdEntries && p + 46 <= cdBuf.Length; i++)
                {
                    if (BitConverter.ToUInt32(cdBuf, p) != 0x02014b50u) break;
                    ushort method = BitConverter.ToUInt16(cdBuf, p + 10);
                    uint compSize = BitConverter.ToUInt32(cdBuf, p + 20);
                    ushort nameLen = BitConverter.ToUInt16(cdBuf, p + 28);
                    ushort extraLen = BitConverter.ToUInt16(cdBuf, p + 30);
                    ushort commentLen = BitConverter.ToUInt16(cdBuf, p + 32);
                    uint localRel = BitConverter.ToUInt32(cdBuf, p + 42);
                    string entryName = Encoding.UTF8.GetString(cdBuf, p + 46, nameLen);
                    p += 46 + nameLen + extraLen + commentLen;

                    if (!entryName.StartsWith("resources/textures/2x/")) continue;
                    string baseName = entryName.Substring("resources/textures/2x/".Length);
                    if (!wantedSet.Contains(baseName)) continue;

                    long localAbs = zipBase + localRel;
                    byte[] lhdr = new byte[30];
                    fs.Seek(localAbs, SeekOrigin.Begin);
                    fs.Read(lhdr, 0, 30);
                    if (BitConverter.ToUInt32(lhdr, 0) != 0x04034b50u) continue;
                    ushort lNameLen = BitConverter.ToUInt16(lhdr, 26);
                    ushort lExtraLen = BitConverter.ToUInt16(lhdr, 28);

                    byte[] compData = new byte[compSize];
                    fs.Seek(localAbs + 30 + lNameLen + lExtraLen, SeekOrigin.Begin);
                    fs.Read(compData, 0, (int)compSize);

                    byte[] pngBytes = null;
                    if (method == 0) pngBytes = compData;
                    else if (method == 8)
                    {
                        using (var msIn = new MemoryStream(compData))
                        using (var ds = new DeflateStream(msIn, CompressionMode.Decompress))
                        using (var msOut = new MemoryStream())
                        {
                            ds.CopyTo(msOut);
                            pngBytes = msOut.ToArray();
                        }
                    }

                    if (pngBytes != null)
                    {
                        var bmp = new BitmapImage();
                        using (var ms = new MemoryStream(pngBytes))
                        {
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                        }
                        sheets[baseName] = bmp;
                    }
                }
            }
        }

        public ImageSource GetCrop(string sheetName, int cellW, int cellH, SpritePos pos)
        {
            if (pos == null) return null;
            BitmapImage bmp;
            if (!sheets.TryGetValue(sheetName, out bmp)) return null;

            string key = string.Format("{0}:{1}:{2}", sheetName, pos.X, pos.Y);
            ImageSource cached;
            if (cropCache.TryGetValue(key, out cached)) return cached;

            int px = pos.X * cellW;
            int py = pos.Y * cellH;
            if (px < 0 || py < 0 || px + cellW > bmp.PixelWidth || py + cellH > bmp.PixelHeight)
                return null;

            var crop = new CroppedBitmap(bmp, new Int32Rect(px, py, cellW, cellH));
            crop.Freeze();
            cropCache[key] = crop;
            return crop;
        }

        public FrameworkElement CreateCardVisual(CenterDef center, PlayingCardProto playingCard, string sealKey, double width, double height)
        {
            var grid = new Grid { Width = width, Height = height };

            if (playingCard != null)
            {
                var bgPos = (center != null && center.Pos != null) ? center.Pos : new SpritePos(1, 0);
                AddImgLayer(grid, GetCrop("Enhancers.png", 142, 190, bgPos));
                if (center == null || center.Key != "m_stone")
                    AddImgLayer(grid, GetCrop("8BitDeck.png", 142, 190, playingCard.Pos));
                if (!string.IsNullOrEmpty(sealKey))
                {
                    SpritePos sPos = sealKey == "Gold" ? new SpritePos(2, 0)
                        : sealKey == "Purple" ? new SpritePos(4, 4)
                        : sealKey == "Red" ? new SpritePos(5, 4)
                        : sealKey == "Blue" ? new SpritePos(6, 4) : null;
                    AddImgLayer(grid, GetCrop("Enhancers.png", 142, 190, sPos));
                }
                return grid;
            }

            if (center == null || center.Pos == null) return grid;
            string sheet = null;
            if (center.Set == "Joker") sheet = "Jokers.png";
            else if (center.Set == "Tarot" || center.Set == "Planet" || center.Set == "Spectral") sheet = "Tarots.png";
            else if (center.Set == "Voucher") sheet = "Vouchers.png";
            else if (center.Set == "Booster") sheet = "boosters.png";
            else if (center.Set == "Back" || center.Set == "Enhanced") sheet = "Enhancers.png";

            if (sheet != null)
            {
                AddImgLayer(grid, GetCrop(sheet, 142, 190, center.Pos));
                if (center.SoulPos != null)
                    AddImgLayer(grid, GetCrop(sheet, 142, 190, center.SoulPos));
            }
            return grid;
        }

        public FrameworkElement CreateSquareIcon(string kind, CenterDef def, double size)
        {
            var grid = new Grid { Width = size, Height = size };
            if (def == null || def.Pos == null) return grid;
            if (kind == "Blind")
                AddImgLayer(grid, GetCrop("BlindChips.png", 68, 68, new SpritePos(0, def.Pos.Y)));
            else if (kind == "Tag")
                AddImgLayer(grid, GetCrop("tags.png", 68, 68, def.Pos));
            else if (kind == "Stake")
                AddImgLayer(grid, GetCrop("chips.png", 58, 58, def.Pos));
            return grid;
        }

        private static void AddImgLayer(Grid host, ImageSource src)
        {
            if (src == null) return;
            var img = new Image { Source = src, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            host.Children.Add(img);
        }
    }

    public class MainWindow : Window
    {
        private static readonly Dictionary<string, Brush> BrushCache =
            new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase);
        private static readonly Brush BgDeep = BrushHex("#10161F");
        private static readonly Brush BgPanel = BrushHex("#192330");
        private static readonly Brush BgCard = BrushHex("#121A24");
        private static readonly Brush BgSub = BrushHex("#0D131B");
        private static readonly Brush BorderSubtle = BrushHex("#2B3A4E");
        private static readonly Brush TextMain = BrushHex("#F1F5F9");
        private static readonly Brush TextMuted = BrushHex("#94A3B8");
        private static readonly Brush AccentGold = BrushHex("#F5B851");
        private static readonly Brush AccentGreen = BrushHex("#4BC292");
        private static readonly Brush AccentBlue = BrushHex("#38BDF8");
        private static readonly Brush AccentRed = BrushHex("#FE5F55");
        private static readonly Brush AccentPurple = BrushHex("#C084FC");
        private static readonly Brush AccentCyan = BrushHex("#22D3EE");

        private readonly GameDatabase db;
        private readonly DecisionAnalyzer analyzer;
        private readonly SpriteAtlasManager sprites;
        private readonly string appDataDir;
        private string balatroExePath;

        private readonly DispatcherTimer pollTimer;
        private readonly DispatcherTimer searchDebounceTimer;
        private string lastFileSignature = "";
        private string lastHistorySignature = "";
        private string lastBannerKey = "";
        private string searchFilter = "";
        private HistoryEntry pinnedHistoryOverride = null;
        private int refreshSeq;
        private bool refreshRunning;
        private bool refreshQueued;
        private bool refreshQueuedForce;

        private TextBlock statusDotText;
        private Button btnTopmost;
        private Button btnOpacity;
        private Button btnDock;
        private Button btnBackToLive;
        private WindowDocker docker;
        private System.Windows.Forms.NotifyIcon trayIcon;
        private double targetOpacity = 1.0;
        private ComboBox historyCombo;
        private TextBox searchBox;
        private StackPanel mainContentStack;
        private StackPanel overviewStack;
        private Border patchNoticeBar;
        private ScrollViewer timeline;
        private DecisionReport displayedReport;
        private List<AnteDecision> anteRows = new List<AnteDecision>();
        private int visibleIndex;
        private const int AnteGroupSize = 10;
        private const double EstimatedAnteHeight = 1800;
        private bool middleDragging;
        private double lastDragY;
        private double dragOffset;
        private readonly HashSet<string> expanded = new HashSet<string>();
        private string lastLocation = "";
        private bool wasInHandPack;
        private string displaySeed = "";
        private bool updatingHistoryCombo;

        public MainWindow(GameDatabase database, string balatroAppData, string balatroExe)
        {
            db = database;
            analyzer = new DecisionAnalyzer(db);
            appDataDir = balatroAppData;
            balatroExePath = balatroExe;
            sprites = new SpriteAtlasManager(balatroExe);

            Title = "小丑牌决策助手";
            var appIcon = LoadAppIcon();
            if (appIcon != null) Icon = appIcon;
            Width = 640;
            Height = Math.Min(960, SystemParameters.WorkArea.Height - 30);
            MinWidth = 380;
            MinHeight = 240;
            Background = BgDeep;
            Foreground = TextMain;
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
            Topmost = true;

            // Place neatly on the right side of the primary work area so it sits beside Balatro
            var workArea = SystemParameters.WorkArea;
            Left = Math.Max(20, workArea.Right - Width - 18);
            Top = Math.Max(20, (workArea.Height - Height) / 2);

            BuildShell();
            RefreshPatchNotice(false, null);

            docker = new WindowDocker(
                this,
                UiPreferences.LoadDockMode(),
                () => searchBox != null && searchBox.IsKeyboardFocusWithin,
                () => patchNoticeBar != null && patchNoticeBar.Visibility == Visibility.Visible,
                () => targetOpacity,
                isOverlay => UpdateDockButtonVisual());
            UpdateDockButtonVisual();
            SetupTrayIcon();
            Closed += (s, e) => DisposeTrayIcon();

            searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            searchDebounceTimer.Tick += (s, e) =>
            {
                searchDebounceTimer.Stop();
                if (displayedReport != null) RenderNearby(false, true);
            };
            RefreshTelemetry(true);

            pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            pollTimer.Tick += (s, e) => RefreshTelemetry(false);
            pollTimer.Start();
        }

        private void BuildShell()
        {
            var root = new DockPanel();

            // Top Control Strip (Ultra clean: status + search + history peek + Always-On-Top)
            var topBar = new Border
            {
                Background = BrushHex("#0C1118"),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 8, 12, 8)
            };
            DockPanel.SetDock(topBar, Dock.Top);

            var topGrid = new DockPanel();

            var rightControls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightControls, Dock.Right);
            topGrid.SizeChanged += (s, e) =>
                DockPanel.SetDock(rightControls, e.NewSize.Width < 560 ? Dock.Bottom : Dock.Right);

            btnBackToLive = MakeToolbarButton("🟢 实时", true);
            btnBackToLive.Visibility = Visibility.Collapsed;
            btnBackToLive.Margin = new Thickness(0, 0, 6, 0);
            btnBackToLive.Click += (s, e) =>
            {
                pinnedHistoryOverride = null;
                btnBackToLive.Visibility = Visibility.Collapsed;
                updatingHistoryCombo = true;
                historyCombo.SelectedIndex = 0;
                updatingHistoryCombo = false;
                RefreshTelemetry(true);
            };
            rightControls.Children.Add(btnBackToLive);

            searchBox = new TextBox
            {
                Width = 92,
                Height = 26,
                Background = BgPanel,
                Foreground = TextMain,
                CaretBrush = TextMain,
                BorderBrush = BorderSubtle,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 12,
                ToolTip = "搜索牌名/版本"
            };
            searchBox.TextChanged += (s, e) =>
            {
                searchFilter = (searchBox.Text ?? "").Trim();
                searchDebounceTimer.Stop();
                searchDebounceTimer.Start();
            };
            rightControls.Children.Add(new TextBlock { Text = "🔍", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), FontSize = 12 });
            rightControls.Children.Add(searchBox);

            historyCombo = new ComboBox
            {
                Width = 86,
                Foreground = Brushes.Black,
                Height = 26,
                Margin = new Thickness(6, 0, 6, 0),
                FontSize = 11.5,
                ToolTip = "历史种子"
            };
            historyCombo.SelectionChanged += (s, e) =>
            {
                if (updatingHistoryCombo) return;
                var item = historyCombo.SelectedItem as ComboBoxItem;
                if (item != null && item.Tag is HistoryEntry)
                {
                    pinnedHistoryOverride = (HistoryEntry)item.Tag;
                    btnBackToLive.Visibility = Visibility.Visible;
                    RefreshTelemetry(true);
                }
            };
            rightControls.Children.Add(historyCombo);

            btnDock = MakeToolbarButton("▶ 靠右", true);
            btnDock.ToolTip = "绑定游戏窗口：靠右 / 靠左 / 自由（全屏时按 Q 弹出或收起）";
            btnDock.Margin = new Thickness(0, 0, 6, 0);
            btnDock.Click += (s, e) =>
            {
                if (docker == null) return;
                DockMode next = docker.Mode == DockMode.Right ? DockMode.Left
                    : docker.Mode == DockMode.Left ? DockMode.Free : DockMode.Right;
                docker.SetMode(next);
                UpdateDockButtonVisual();
            };
            rightControls.Children.Add(btnDock);

            btnOpacity = MakeToolbarButton("100%", false);
            btnOpacity.ToolTip = "窗口透明度";
            btnOpacity.Margin = new Thickness(0, 0, 6, 0);
            btnOpacity.Click += (s, e) =>
            {
                if (targetOpacity > 0.95) { targetOpacity = 0.86; btnOpacity.Content = "86%"; }
                else { targetOpacity = 1.0; btnOpacity.Content = "100%"; }
                Opacity = targetOpacity;
            };
            rightControls.Children.Add(btnOpacity);

            btnTopmost = MakeToolbarButton("📌 置顶", true);
            btnTopmost.Click += (s, e) =>
            {
                Topmost = !Topmost;
                btnTopmost.Content = Topmost ? "📌 置顶" : "置顶";
                btnTopmost.Background = Topmost ? BrushHex("#1E463A") : BgPanel;
            };
            rightControls.Children.Add(btnTopmost);

            topGrid.Children.Add(rightControls);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            statusDotText = new TextBlock
            {
                Text = "读取中…",
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = AccentGreen
            };
            titleStack.Children.Add(statusDotText);
            topGrid.Children.Add(titleStack);

            topBar.Child = topGrid;
            root.Children.Add(topBar);

            patchNoticeBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 6, 12, 6),
                Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(patchNoticeBar, Dock.Top);
            root.Children.Add(patchNoticeBar);

            overviewStack = new StackPanel { Margin = new Thickness(12, 8, 12, 0) };
            DockPanel.SetDock(overviewStack, Dock.Top);
            root.Children.Add(overviewStack);
            timeline = new ScrollViewer
            {
                Background = Brushes.Transparent,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(12, 0, 12, 18)
            };
            timeline.PreviewMouseDown += BeginMiddleDrag;
            timeline.PreviewMouseMove += ContinueMiddleDrag;
            timeline.PreviewMouseUp += (s, e) =>
            {
                if (!middleDragging || e.ChangedButton != MouseButton.Middle) return;
                EndMiddleDrag();
                e.Handled = true;
            };
            timeline.LostMouseCapture += (s, e) =>
            {
                if (!timeline.IsMouseCaptured) EndMiddleDrag();
            };
            Deactivated += (s, e) => EndMiddleDrag();
            mainContentStack = new StackPanel();
            timeline.Content = mainContentStack;
            timeline.ScrollChanged += TimelineScrolled;
            root.Children.Add(timeline);

            Content = root;
        }

        private void RefreshPatchNotice(bool justInstalled, string errorMsg)
        {
            var st = ModPatchInstaller.Inspect(appDataDir, balatroExePath);
            bool needPatch = st.State == PatchInstallState.Missing || st.State == PatchInstallState.Outdated;
            bool needLovely = st.GameDirFound ? !st.LovelyDllDetected : !st.LiveStateExists;

            if (!justInstalled && string.IsNullOrEmpty(errorMsg) && !needPatch && !needLovely)
            {
                patchNoticeBar.Visibility = Visibility.Collapsed;
                return;
            }
            if (st.State == PatchInstallState.Unavailable && !needLovely && string.IsNullOrEmpty(errorMsg))
            {
                patchNoticeBar.Visibility = Visibility.Collapsed;
                return;
            }

            if (!string.IsNullOrEmpty(errorMsg))
            {
                patchNoticeBar.Background = BrushHex("#2B161A");
                patchNoticeBar.BorderBrush = BrushHex("#7F1D1D");
            }
            else if (justInstalled && !needPatch && !needLovely)
            {
                patchNoticeBar.Background = BrushHex("#152D24");
                patchNoticeBar.BorderBrush = BrushHex("#2E6B55");
            }
            else
            {
                patchNoticeBar.Background = BrushHex("#262013");
                patchNoticeBar.BorderBrush = BrushHex("#6B5524");
            }

            var bar = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);

            if (needPatch || (needLovely && st.HasEmbeddedLovely))
            {
                string btnLabel;
                if (needPatch && needLovely && st.HasEmbeddedLovely)
                    btnLabel = "一键安装全部";
                else if (needPatch)
                    btnLabel = st.State == PatchInstallState.Outdated ? "一键更新补丁" : "一键安装补丁";
                else
                    btnLabel = st.GameDirFound ? "一键安装 Lovely" : "选择游戏安装 Lovely";

                var btnInstall = MakeToolbarButton(btnLabel, true);
                btnInstall.Height = 24;
                btnInstall.Margin = new Thickness(8, 0, 0, 0);
                btnInstall.ToolTip = needLovely && st.HasEmbeddedLovely
                    ? string.Format("Lovely v{0} ({1}) + 同步补丁", ModPatchInstaller.LovelyVersion, ModPatchInstaller.LovelyDllName)
                    : ("写入到 " + st.TargetPath);
                btnInstall.Click += (s, e) => RunOneClickInstall(st, needPatch, needLovely && st.HasEmbeddedLovely);
                actions.Children.Add(btnInstall);
            }

            if (needLovely && !st.HasEmbeddedLovely)
            {
                var btnLovely = MakeToolbarButton("下载 Lovely", false);
                btnLovely.Height = 24;
                btnLovely.Margin = new Thickness(6, 0, 0, 0);
                btnLovely.ToolTip = ModPatchInstaller.LovelyReleasesUrl;
                btnLovely.Click += (s, e) =>
                {
                    try { Process.Start(new ProcessStartInfo(ModPatchInstaller.LovelyReleasesUrl) { UseShellExecute = true }); }
                    catch { }
                };
                actions.Children.Add(btnLovely);
            }

            var btnClose = MakeToolbarButton("×", false);
            btnClose.Height = 24;
            btnClose.Padding = new Thickness(7, 0, 7, 0);
            btnClose.Margin = new Thickness(6, 0, 0, 0);
            btnClose.ToolTip = "关闭提示";
            btnClose.Click += (s, e) => patchNoticeBar.Visibility = Visibility.Collapsed;
            actions.Children.Add(btnClose);

            bar.Children.Add(actions);

            string msg;
            Brush msgFg;
            if (!string.IsNullOrEmpty(errorMsg))
            {
                msg = "安装失败: " + errorMsg;
                msgFg = BrushHex("#FECACA");
            }
            else if (justInstalled && !needPatch && !needLovely)
            {
                msg = "✅ 安装完成，重启 Balatro 生效";
                msgFg = AccentGreen;
            }
            else if (justInstalled && needLovely)
            {
                msg = "✅ 补丁已写入，还需选择 Balatro.exe 安装 Lovely";
                msgFg = BrushHex("#FDE68A");
            }
            else if (st.State == PatchInstallState.Missing)
            {
                msg = needLovely
                    ? string.Format("未安装实时同步组件（Lovely v{0} + 补丁）", ModPatchInstaller.LovelyVersion)
                    : "未安装实时同步补丁";
                msgFg = BrushHex("#FDE68A");
            }
            else if (st.State == PatchInstallState.Outdated)
            {
                string ver = !string.IsNullOrEmpty(st.EmbeddedVersion) ? (" v" + st.EmbeddedVersion) : "";
                msg = needLovely
                    ? ("补丁可更新" + ver + "，且未检测到 Lovely")
                    : ("实时补丁可更新" + ver);
                msgFg = BrushHex("#FDE68A");
            }
            else
            {
                msg = st.GameDirFound
                    ? string.Format("未安装 Lovely（v{0}）", ModPatchInstaller.LovelyVersion)
                    : "未找到游戏目录，可手动选择以安装 Lovely";
                msgFg = BrushHex("#FDE68A");
            }

            bar.Children.Add(new TextBlock
            {
                Text = msg,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = msgFg,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });

            patchNoticeBar.Child = bar;
            patchNoticeBar.Visibility = Visibility.Visible;
        }

        private void RunOneClickInstall(ModPatchStatus st, bool installPatch, bool installLovely)
        {
            bool anyOk = false;
            string err = null;

            if (installPatch)
            {
                if (!ModPatchInstaller.Install(appDataDir, out err))
                {
                    RefreshPatchNotice(false, err);
                    return;
                }
                anyOk = true;
            }

            if (installLovely)
            {
                string gameDir = st.GameDir;
                if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = "请选择 Balatro.exe（用于安装 Lovely）",
                        Filter = "Balatro.exe|Balatro.exe|所有程序 (*.exe)|*.exe",
                        FileName = "Balatro.exe",
                        CheckFileExists = true
                    };
                    bool? picked = dlg.ShowDialog(this);
                    if (picked != true || string.IsNullOrEmpty(dlg.FileName))
                    {
                        RefreshPatchNotice(anyOk, null);
                        return;
                    }
                    balatroExePath = dlg.FileName;
                    gameDir = Path.GetDirectoryName(balatroExePath);
                    if (!sprites.HasSheets)
                    {
                        sprites.Load(balatroExePath);
                        lastBannerKey = "";
                        if (displayedReport != null) RenderReport(displayedReport);
                    }
                }

                if (!ModPatchInstaller.InstallLovely(gameDir, out err))
                {
                    RefreshPatchNotice(anyOk, err);
                    return;
                }
                anyOk = true;
            }

            RefreshPatchNotice(anyOk, null);
        }

        private void BeginMiddleDrag(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle || timeline.ScrollableHeight <= 0) return;
            if (!timeline.CaptureMouse()) return;
            middleDragging = true;
            lastDragY = e.GetPosition(timeline).Y;
            dragOffset = timeline.VerticalOffset;
            timeline.Cursor = Cursors.SizeNS;
            timeline.ForceCursor = true;
            e.Handled = true;
        }

        private void ContinueMiddleDrag(object sender, MouseEventArgs e)
        {
            if (!middleDragging) return;
            if (e.MiddleButton != MouseButtonState.Pressed)
            {
                EndMiddleDrag();
                return;
            }
            DragTimelineTo(e.GetPosition(timeline).Y);
            e.Handled = true;
        }

        private void DragTimelineTo(double y)
        {
            // WPF queues scroll commands. Accumulate movement independently of layout.
            dragOffset = Math.Max(0, Math.Min(timeline.ScrollableHeight, dragOffset + lastDragY - y));
            lastDragY = y;
            timeline.ScrollToVerticalOffset(dragOffset);
        }

        private void EndMiddleDrag()
        {
            if (!middleDragging) return;
            middleDragging = false;
            timeline.ForceCursor = false;
            timeline.ClearValue(CursorProperty);
            if (timeline.IsMouseCaptured) timeline.ReleaseMouseCapture();
        }

        private string ComputeFilesSignature()
        {
            string[] paths = new[]
            {
                Path.Combine(appDataDir, "live_state.json"),
                Path.Combine(appDataDir, "seed_history.txt"),
                Path.Combine(appDataDir, "settings.jkr"),
                Path.Combine(appDataDir, "1", "save.jkr"),
                Path.Combine(appDataDir, "2", "save.jkr"),
                Path.Combine(appDataDir, "3", "save.jkr"),
                Path.Combine(appDataDir, "1", "meta.jkr"),
                Path.Combine(appDataDir, "2", "meta.jkr"),
                Path.Combine(appDataDir, "3", "meta.jkr")
            };
            var sb = new StringBuilder();
            foreach (string p in paths)
            {
                if (File.Exists(p))
                {
                    var fi = new FileInfo(p);
                    sb.Append(fi.LastWriteTimeUtc.Ticks).Append(':').Append(fi.Length).Append('|');
                }
                else sb.Append("0|");
            }
            return sb.ToString();
        }

        private void RefreshTelemetry(bool force)
        {
            string sig;
            try
            {
                sig = ComputeFilesSignature();
                if (!force && sig == lastFileSignature) return;
            }
            catch (IOException)
            {
                lastFileSignature = "";
                return;
            }
            catch (UnauthorizedAccessException)
            {
                statusDotText.Text = "无法读取存档目录";
                lastFileSignature = "";
                return;
            }

            if (refreshRunning)
            {
                refreshQueued = true;
                if (force) refreshQueuedForce = true;
                return;
            }

            refreshRunning = true;
            int mySeq = ++refreshSeq;
            var overrideSnap = pinnedHistoryOverride;
            string snapSig = sig;
            bool snapForce = force;

            Task.Factory.StartNew(() =>
            {
                int profileNum = 1;
                HashSet<string> unlocked = null;
                HashSet<string> discovered = null;
                RunTelemetry activeRun = null;
                List<HistoryEntry> history = null;
                DecisionReport report = null;
                bool snappedBackToLive = false;
                Exception error = null;

                try
                {
                    LocalStateReader.LoadLocalTelemetry(appDataDir, db, out profileNum, out unlocked, out discovered, out activeRun, out history);

                    var effectiveOverride = overrideSnap;
                    if (effectiveOverride != null && activeRun != null && !snapForce)
                    {
                        if (activeRun.Source == "live_state.json" && activeRun.Round == 0 && activeRun.Seed != effectiveOverride.Seed)
                        {
                            effectiveOverride = null;
                            snappedBackToLive = true;
                        }
                    }

                    if (effectiveOverride != null)
                    {
                        activeRun = new RunTelemetry
                        {
                            Source = "历史种子回看",
                            InRun = true,
                            Seed = effectiveOverride.Seed,
                            BackKey = effectiveOverride.BackKey,
                            Stake = effectiveOverride.Stake,
                            Ante = 1,
                            Round = 0
                        };
                    }

                    report = analyzer.BuildReport(activeRun, profileNum, unlocked, discovered, history, DecisionAnalyzer.ForecastLastAnte);
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    refreshRunning = false;
                    if (error is IOException)
                    {
                        lastFileSignature = "";
                    }
                    else if (error is UnauthorizedAccessException)
                    {
                        statusDotText.Text = "无法读取存档目录";
                        lastFileSignature = "";
                    }
                    else if (error == null && mySeq == refreshSeq)
                    {
                        lastFileSignature = snapSig;
                        if (snappedBackToLive)
                        {
                            pinnedHistoryOverride = null;
                            btnBackToLive.Visibility = Visibility.Collapsed;
                        }
                        UpdateHistoryDropdown(history);
                        RenderReport(report);
                    }

                    if (refreshQueued)
                    {
                        bool nextForce = refreshQueuedForce;
                        refreshQueued = false;
                        refreshQueuedForce = false;
                        RefreshTelemetry(nextForce);
                    }
                }));
            });
        }

        private void UpdateHistoryDropdown(List<HistoryEntry> history)
        {
            if (history == null) return;
            var signature = "history:" + string.Join("\n", history.Take(25).Select(h =>
                string.Join("|", h.Timestamp, h.Event, h.Seed, h.BackKey, h.Stake.ToString())));
            if (lastHistorySignature == signature) return;
            lastHistorySignature = signature;
            updatingHistoryCombo = true;
            historyCombo.Items.Clear();
            historyCombo.Items.Add(new ComboBoxItem { Content = "历史", IsEnabled = false });
            historyCombo.SelectedIndex = 0;
            foreach (var h in history.Take(25))
            {
                string shortTs = h.Timestamp.Length >= 16 ? h.Timestamp.Substring(5, 11) : h.Timestamp;
                var item = new ComboBoxItem
                {
                    Content = string.Format("{0} · {1} ({2})", h.Seed, h.DeckNameZh, shortTs),
                    Tag = h
                };
                historyCombo.Items.Add(item);
            }
            updatingHistoryCombo = false;
        }

        private void RenderReport(DecisionReport rep)
        {
            statusDotText.Text = pinnedHistoryOverride != null
                ? ("📜 " + rep.Seed)
                : rep.SourceLabel;
            statusDotText.Foreground = pinnedHistoryOverride != null ? AccentGold : AccentGreen;

            if (string.IsNullOrEmpty(rep.Seed))
            {
                overviewStack.Children.Clear();
                mainContentStack.Children.Clear();
                anteRows.Clear();
                displayedReport = null;
                displaySeed = "";
                lastBannerKey = "";
                lastLocation = "";
                wasInHandPack = false;
                expanded.Clear();
                statusDotText.Foreground = TextMuted;
                mainContentStack.Children.Add(new TextBlock
                {
                    Text = "暂无对局",
                    Foreground = TextMuted, Margin = new Thickness(10, 20, 10, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            if (displaySeed != rep.Seed)
            {
                expanded.Clear();
                mainContentStack.Children.Clear();
                lastBannerKey = "";
            }
            displaySeed = rep.Seed;
            displayedReport = rep;
            anteRows = rep.EarlierAntes.Concat(rep.Antes).ToList();
            string bannerKey = string.Join("|", rep.Seed, rep.Deck.Key, rep.StakeLevel.ToString(),
                rep.CurrentAnte.ToString(), rep.CurrentRound.ToString(), rep.Dollars.ToString(),
                rep.DeckCount.ToString(), rep.BannerToolTip ?? "",
                string.Join(";", rep.ActiveEffectsPills));
            if (bannerKey != lastBannerKey || overviewStack.Children.Count == 0)
            {
                lastBannerKey = bannerKey;
                if (overviewStack.Children.Count > 0) overviewStack.Children.RemoveAt(0);
                overviewStack.Children.Insert(0, BuildRunBanner(rep));
            }
            string location = rep.Seed + "|" + rep.CurrentAnte + "|" + (pinnedHistoryOverride != null);
            bool inHandPack = rep.Antes.Any(a => a.ActivePackDraw != null);
            bool follow = lastLocation != location || (inHandPack && !wasInHandPack);
            lastLocation = location;
            wasInHandPack = inHandPack;

            // Keep one slot per ante so the timeline is continuous. Distant slots
            // need only their last measured height, not hundreds of card controls.
            var slots = mainContentStack.Children;
            while (slots.Count < anteRows.Count) slots.Add(new Border { Height = EstimatedAnteHeight });
            if (slots.Count > anteRows.Count) slots.RemoveRange(anteRows.Count, slots.Count - anteRows.Count);
            visibleIndex = follow ? rep.CurrentAnte - 1 : Math.Min(visibleIndex, anteRows.Count - 1);
            RenderNearby(follow, true);
            UpdateNavigation();
            if (follow)
            {
                // Only a new run, ante or pack takes over the user's scroll position.
                var panel = (FrameworkElement)((Border)slots[visibleIndex]).Child;
                SizeChangedEventHandler firstLayout = null;
                firstLayout = (s, e) =>
                {
                    panel.SizeChanged -= firstLayout;
                    if (panel.Parent is Border) ScrollToSection((Border)panel.Parent);
                };
                panel.SizeChanged += firstLayout;
            }
        }

        private void TimelineScrolled(object sender, ScrollChangedEventArgs e)
        {
            if (e.OriginalSource != timeline || anteRows.Count == 0 || e.VerticalChange == 0) return;
            // The offset uses pixels, including while dragging with the middle mouse button.
            int index = anteRows.Count - 1;
            while (index > 0 && VisualTreeHelper.GetOffset(mainContentStack.Children[index]).Y > e.VerticalOffset + 0.5)
                index--;
            if (index == visibleIndex) return;
            visibleIndex = index;
            RenderNearby(false, false);
            UpdateNavigation();
        }

        private void RenderNearby(bool follow, bool newReport)
        {
            var slots = mainContentStack.Children;
            double correction = 0;
            bool atEnd = timeline.ScrollableHeight > 0 && timeline.VerticalOffset >= timeline.ScrollableHeight - 0.5;
            for (int i = 0; i < slots.Count; ++i)
            {
                var slot = (Border)slots[i];
                if (i < visibleIndex - 1 || i > visibleIndex + 2)
                {
                    if (slot.Child != null)
                    {
                        slot.Height = slot.ActualHeight > 0 ? slot.ActualHeight : EstimatedAnteHeight;
                        slot.Child = null;
                        slot.Tag = null;
                    }
                    continue;
                }
                if (!newReport && slot.Child != null) continue;
                var ad = anteRows[i];
                string key = SectionKey(displayedReport, ad);
                if (key.Equals(slot.Tag)) continue;
                double oldHeight = slot.ActualHeight;
                slot.Height = double.NaN;
                slot.Child = BuildAntePanel(displayedReport, ad);
                slot.Tag = key;
                // When a placeholder above the viewport changes height, keep the
                // first visible ante at the same position on screen.
                if (!follow && (i < visibleIndex || atEnd) && oldHeight > 0 && mainContentStack.ActualWidth > 0)
                {
                    slot.Measure(new Size(mainContentStack.ActualWidth, double.PositiveInfinity));
                    correction += slot.DesiredSize.Height - oldHeight;
                }
            }
            if (Math.Abs(correction) > 0.5)
            {
                if (middleDragging) dragOffset += correction;
                timeline.ScrollToVerticalOffset(middleDragging ? dragOffset : timeline.VerticalOffset + correction);
            }
        }

        private void UpdateNavigation()
        {
            int current = displayedReport.CurrentAnte;
            int start = visibleIndex / AnteGroupSize * AnteGroupSize;
            string key = current + "|" + visibleIndex + "|" + anteRows.Count;
            if (overviewStack.Children.Count > 1)
            {
                if (key.Equals(((FrameworkElement)overviewStack.Children[1]).Tag)) return;
                overviewStack.Children.RemoveAt(1);
            }

            var nav = new DockPanel { Margin = new Thickness(0, 0, 0, 9), Tag = key };
            var home = MakeToolbarButton("底注 " + current, true);
            home.Foreground = AccentGreen;
            home.Padding = new Thickness(6, 0, 6, 0);
            home.Click += (s, e) => JumpToIndex(current - 1);
            nav.Children.Add(home);
            var groups = new ComboBox
            {
                Width = 74, Height = 26, Margin = new Thickness(5, 0, 1, 0),
                Foreground = Brushes.Black, FontSize = 11.5, ToolTip = "底注区间"
            };
            for (int i = 0; i < anteRows.Count; i += AnteGroupSize)
                groups.Items.Add((i + 1) + " – " + Math.Min(i + AnteGroupSize, anteRows.Count));
            groups.SelectedIndex = start / AnteGroupSize;
            groups.SelectionChanged += (s, e) => JumpToIndex(groups.SelectedIndex * AnteGroupSize);
            nav.Children.Add(groups);

            var numbers = new UniformGrid { Rows = 1, Columns = AnteGroupSize };
            for (int i = start; i < Math.Min(start + AnteGroupSize, anteRows.Count); ++i)
            {
                int index = i;
                var jump = MakeToolbarButton((i + 1).ToString(), i + 1 == current);
                jump.Padding = new Thickness(0);
                jump.Margin = new Thickness(4, 0, 0, 0);
                jump.Foreground = i + 1 == current ? AccentGreen : i + 1 < current ? TextMuted : TextMain;
                if (i == visibleIndex) jump.BorderBrush = AccentBlue;
                jump.Click += (s, e) => JumpToIndex(index);
                numbers.Children.Add(jump);
            }
            nav.Children.Add(numbers);
            overviewStack.Children.Add(nav);
        }

        private void JumpToIndex(int index)
        {
            if (index >= 0 && index < anteRows.Count)
                ScrollToSection((FrameworkElement)mainContentStack.Children[index]);
        }

        private string SectionKey(DecisionReport rep, AnteDecision ad)
        {
            int currentAnte = rep.CurrentAnte;
            var key = new StringBuilder(searchFilter);
            key.Append('|').Append(ad.Ante).Append('|').Append(ad.IsCurrentAnte).Append('|').Append(ad.Ante < currentAnte)
                .Append('|').Append(ad.InShop).Append('|').Append(ad.HasIncomingShop).Append('|').Append(ad.ShopAnte)
                .Append('|').Append(ad.ShopSize).Append('|').Append(ad.Boss == null ? "" : ad.Boss.Key)
                .Append('|').Append(ad.DirectorCutRerollBoss == null ? "" : ad.DirectorCutRerollBoss.Key)
                .Append('|').Append(ad.Voucher == null ? "" : ad.Voucher.Key)
                .Append('|').Append(ad.IdolTargetZh).Append('|').Append(ad.MailTargetZh)
                .Append('|').Append(ad.AncientTargetZh).Append('|').Append(ad.CastleTargetZh);
            if (ad.IsCurrentAnte) key.Append('|').Append(rep.SceneZh);
            foreach (var v in ad.BonusTagVouchers) key.Append('|').Append(v.Key);
            Action<PredictedCard> appendCard = c => key.Append('|').Append(c.Key).Append(c.NameZh).Append(c.Edition)
                .Append(c.Seal).Append(c.TagNote).Append(c.Eternal).Append(c.Perishable).Append(c.Rental).Append(c.BaselineNameZh);
            Action<DrawQueue> appendDraw = q =>
            {
                if (q == null) return;
                key.Append('|').Append(q.Live).Append(q.Status).Append(q.Hand.Count).Append('/').Append(q.Remaining.Count);
                foreach (var c in q.Hand.Concat(q.Remaining))
                    key.Append('|').Append(c.SortId).Append(c.Suit).Append(c.Value).Append(c.Center)
                       .Append(c.Edition).Append(c.Seal).Append(c.Debuffed).Append(c.FaceDown).Append(c.Forced);
            };
            appendDraw(ad.ActivePackDraw);
            if (ad.IsCurrentAnte)
            {
                foreach (var qt in rep.PendingQueuedTags)
                {
                    key.Append("|QT:").Append(qt.TagDef.Key).Append(qt.SummaryZh);
                    if (qt.RewardVoucher != null) key.Append(qt.RewardVoucher.Key);
                    foreach (var c in qt.RewardCards) appendCard(c);
                    appendDraw(qt.OpeningDraw);
                }
                foreach (var c in ad.OnTableCards) appendCard(c);
                foreach (var p in ad.OnTableBoosters)
                {
                    key.Append("|OB:").Append(p.PackCenter.Key);
                    foreach (var c in p.Cards) appendCard(c);
                    appendDraw(p.OpeningDraw);
                }
                key.Append("|RH:").Append(rep.RadarHits.Count);
                foreach (var h in rep.RadarHits.Take(18))
                    key.Append('|').Append(h.Ante).Append(h.WhereZh).Append(h.Card.Key).Append(h.Card.Edition).Append(h.IsSoul);
            }
            foreach (var tag in new[] { ad.SmallTagOutcome, ad.BigTagOutcome })
            {
                if (tag == null) continue;
                key.Append("|TG:").Append(tag.BlindLabel).Append(tag.TagDef.Key).Append(tag.SummaryZh);
                if (tag.RewardVoucher != null) key.Append(tag.RewardVoucher.Key);
                foreach (var c in tag.RewardCards) appendCard(c);
                appendDraw(tag.OpeningDraw);
            }
            foreach (var c in ad.ShopQueue) appendCard(c);
            foreach (var p in ad.Packs)
            {
                key.Append("|PK:").Append(p.PackCenter.Key);
                foreach (var c in p.Cards) appendCard(c);
                appendDraw(p.OpeningDraw);
            }
            foreach (var q in ad.DrawQueues) appendDraw(q);
            var o = ad.Oracle;
            if (o != null)
            {
                key.Append("|OR:").Append(o.ProbNormal);
                foreach (var c in o.Judgements.Concat(o.Wraiths).Concat(o.Souls)) appendCard(c);
                foreach (var line in o.WheelSequence.Concat(o.AuraSequence).Concat(o.Emperors).Concat(o.Priestesses)
                    .Concat(o.LuckySequence).Concat(o.GlassSequence).Concat(o.MichelSequence)) key.Append('|').Append(line);
            }
            return key.ToString();
        }

        private void ScrollToSection(FrameworkElement section)
        {
            EndMiddleDrag();
            if (mainContentStack.Children.Contains(section))
                timeline.ScrollToVerticalOffset(section.TranslatePoint(new Point(), mainContentStack).Y);
        }

        private UIElement BuildRunBanner(DecisionReport rep)
        {
            var box = MakePanelBorder(BrushHex("#162231"), AccentBlue);
            if (!string.IsNullOrEmpty(rep.BannerToolTip)) box.ToolTip = rep.BannerToolTip;
            var stack = new StackPanel();

            var topRow = new DockPanel();
            var deckVis = sprites.CreateCardVisual(rep.Deck, null, null, 40, 54);
            deckVis.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(deckVis, Dock.Left);
            topRow.Children.Add(deckVis);

            var seedBtn = MakeToolbarButton(rep.Seed, false);
            seedBtn.ToolTip = "点击复制种子";
            seedBtn.FontWeight = FontWeights.Bold;
            seedBtn.Foreground = AccentGold;
            DockPanel.SetDock(seedBtn, Dock.Right);
            seedBtn.Click += (s, e) =>
            {
                try { Clipboard.SetText(rep.Seed); seedBtn.Content = "✅ " + rep.Seed; }
                catch { }
            };
            topRow.Children.Add(seedBtn);

            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line1 = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            line1.Children.Add(new TextBlock
            {
                Text = string.Format("{0} · {1}", rep.Deck.NameZh, rep.Stake.NameZh),
                FontSize = 15.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            var stakeIcon = sprites.CreateSquareIcon("Stake", rep.Stake, 20);
            stakeIcon.Margin = new Thickness(6, 0, 0, 0);
            line1.Children.Add(stakeIcon);
            infoStack.Children.Add(line1);

            infoStack.Children.Add(new TextBlock
            {
                Text = string.Format("底注 {0} · 回合 {1} · ${2} · {3}张",
                    rep.CurrentAnte, rep.CurrentRound, rep.Dollars, rep.DeckCount),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = TextMuted,
                Margin = new Thickness(0, 3, 0, 0)
            });
            topRow.Children.Add(infoStack);
            stack.Children.Add(topRow);

            if (rep.ActiveEffectsPills.Count > 0)
            {
                var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                foreach (string p in rep.ActiveEffectsPills)
                {
                    wrap.Children.Add(MakePill(p, BrushHex("#1F3147"), BrushHex("#7DD3FC")));
                }
                stack.Children.Add(wrap);
            }

            box.Child = stack;
            return box;
        }

        private UIElement BuildRadarPanel(List<RadarHit> hits)
        {
            var box = MakePanelBorder(BrushHex("#1B1D2E"), AccentPurple);
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = "重点卡牌",
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushHex("#E9D5FF"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            var wrap = new WrapPanel();
            foreach (var h in hits.Take(18))
            {
                string ed = !string.IsNullOrEmpty(h.Card.Edition) ? ("[" + DecisionAnalyzer.EditionZh(h.Card.Edition) + "]") : "";
                string text = string.Format("底注{0} {1} {2}{3}",
                    h.Ante, h.WhereZh,
                    h.IsSoul ? ("灵魂→" + h.Card.NameZh) : h.Card.NameZh,
                    ed);
                Brush bg = h.IsSoul ? BrushHex("#4C1D95") : (h.Card.Edition == "negative" ? BrushHex("#164E63") : BrushHex("#3B2F1E"));
                Brush fg = h.IsSoul ? BrushHex("#F3E8FF") : (h.Card.Edition == "negative" ? BrushHex("#CFFAFE") : BrushHex("#FDE68A"));
                wrap.Children.Add(MakePill(text, bg, fg));
            }
            stack.Children.Add(wrap);
            box.Child = stack;
            return box;
        }

        private FrameworkElement BuildAntePanel(DecisionReport rep, AnteDecision ad)
        {
            bool past = ad.Ante < rep.CurrentAnte;
            var box = MakePanelBorder(BgPanel, ad.IsCurrentAnte ? AccentGreen : BorderSubtle);
            var stack = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            header.Children.Add(new TextBlock
            {
                Text = "底注 " + ad.Ante.ToString("00"),
                Foreground = ad.IsCurrentAnte ? AccentGreen : AccentGold,
                FontSize = 17, FontWeight = FontWeights.Bold
            });
            string rightTag = past ? "已过" : ad.IsCurrentAnte ? rep.SceneZh : "";
            if (!string.IsNullOrEmpty(rightTag))
            {
                header.Children.Add(new TextBlock
                {
                    Text = rightTag,
                    ToolTip = past ? "按初始牌组回推" : null,
                    Foreground = TextMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
            }
            stack.Children.Add(header);

            var drawHead = MakeSectionSubHeader("抽牌");
            drawHead.ToolTip = "左键展开牌堆，中键拖动滚动";
            stack.Children.Add(drawHead);
            if (ad.ActivePackDraw != null)
                stack.Children.Add(BuildDrawRow(ad.Ante + "|ActivePack", "当前包", ad.ActivePackDraw));
            foreach (var q in ad.DrawQueues)
            {
                string name = q.Blind == "Small" ? "小盲" : q.Blind == "Big" ? "大盲" : "Boss";
                stack.Children.Add(BuildDrawRow(ad.Ante + "|" + q.Blind, name, q));
            }

            if (ad.IsCurrentAnte)
            {
                foreach (var qt in rep.PendingQueuedTags)
                    stack.Children.Add(BuildTagOutcomeBanner(ad.Ante, qt, true));
            }

            // B. Blind Skip Decisions & Boss Warning
            if (ad.SmallTagOutcome != null)
                stack.Children.Add(BuildTagOutcomeBanner(ad.Ante, ad.SmallTagOutcome, false));
            if (ad.BigTagOutcome != null)
                stack.Children.Add(BuildTagOutcomeBanner(ad.Ante, ad.BigTagOutcome, false));

            if (ad.Boss != null)
            {
                var bossRow = new Border
                {
                    Background = BrushHex("#26171C"),
                    BorderBrush = BrushHex("#7F1D1D"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(9, 6, 9, 6),
                    Margin = new Thickness(0, 0, 0, 8),
                    ToolTip = ad.Boss.NameZh + "\n" + ad.Boss.DescZh +
                        (ad.DirectorCutRerollBoss != null
                            ? ("\n\n重掷: " + ad.DirectorCutRerollBoss.NameZh + "\n" + ad.DirectorCutRerollBoss.DescZh)
                            : "")
                };
                var dp = new DockPanel();
                var bIcon = sprites.CreateSquareIcon("Blind", ad.Boss, 28);
                bIcon.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(bIcon, Dock.Left);
                dp.Children.Add(bIcon);

                string rerollNote = ad.DirectorCutRerollBoss != null
                    ? ("  →  重掷: " + ad.DirectorCutRerollBoss.NameZh)
                    : "";
                dp.Children.Add(new TextBlock
                {
                    Text = "Boss · " + ad.Boss.NameZh + rerollNote,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = BrushHex("#FECACA"),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                });
                bossRow.Child = dp;
                stack.Children.Add(bossRow);
            }

            if (ad.ShopAnte != ad.Ante)
            {
                stack.Children.Add(MakeOracleLine("Boss 后商店见底注 " + ad.ShopAnte, AccentGold));
            }
            else
            {
                // A Boss projection belongs in the next section. Never show two competing shop queues.
                var shop = ad;
                if (shop.Voucher != null || shop.BonusTagVouchers.Count > 0)
                {
                    var vouchers = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                    if (shop.Voucher != null)
                        vouchers.Children.Add(BuildVoucherMiniCard(shop.Voucher, false));
                    foreach (var voucher in shop.BonusTagVouchers)
                        vouchers.Children.Add(BuildVoucherMiniCard(voucher, true));
                    stack.Children.Add(vouchers);
                }
                if (shop.OnTableCards.Count > 0)
                {
                    var sale = new WrapPanel();
                    sale.Children.Add(DrawLabel("在售"));
                    foreach (var card in shop.OnTableCards)
                        sale.Children.Add(MakePill("#" + card.SlotIndex + " " + FormatOffer(card), BgSub, AccentGreen));
                    stack.Children.Add(sale);
                }
                string shopTitle = shop.InShop ? "重掷" : ad.HasIncomingShop ? "Boss后商店" : "商店";
                if (shop.ShopSize != 2) shopTitle += " (" + shop.ShopSize + "格)";
                stack.Children.Add(MakeSectionSubHeader(shopTitle));
                var queue = new WrapPanel();
                foreach (var card in shop.ShopQueue) queue.Children.Add(BuildVisualCardTile(card, true));
                stack.Children.Add(queue);
                if (shop.OnTableBoosters.Count > 0)
                {
                    stack.Children.Add(MakeSectionSubHeader("在售包"));
                    foreach (var pack in shop.OnTableBoosters) stack.Children.Add(BuildPackRow(ad.Ante, pack, true));
                }
                if (shop.Packs.Count > 0)
                {
                    stack.Children.Add(MakeSectionSubHeader("补充包 (" + shop.Packs.Count + ")"));
                    foreach (var pack in shop.Packs) stack.Children.Add(BuildPackRow(ad.Ante, pack, false));
                }
            }
            if (ad.Oracle != null) stack.Children.Add(BuildOraclePanel(ad.Oracle, ad));
            if (ad.IsCurrentAnte && rep.RadarHits.Count > 0) stack.Children.Add(BuildRadarPanel(rep.RadarHits));
            box.Child = stack;
            return box;
        }

        private static string FormatOffer(PredictedCard card)
        {
            var parts = new List<string> { card.NameZh };
            if (card.Edition != null) parts.Add(DecisionAnalyzer.EditionZh(card.Edition));
            if (card.Eternal) parts.Add("永恒");
            if (card.Rental) parts.Add("租用");
            if (card.Perishable) parts.Add("易腐");
            return string.Join(" · ", parts);
        }

        private UIElement BuildTagOutcomeBanner(int ante, SkipTagOutcome outcome, bool isPendingQueued)
        {
            var border = new Border
            {
                Background = isPendingQueued ? BrushHex("#2D2412") : BgSub,
                BorderBrush = isPendingQueued ? AccentGold : BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 6),
                ToolTip = outcome.RerollBoss != null
                    ? (outcome.RerollBoss.NameZh + "\n" + outcome.RerollBoss.DescZh)
                    : (outcome.TagDef.NameZh + "\n" + outcome.TagDef.DescZh)
            };

            var stack = new StackPanel();
            var top = new DockPanel();
            var icon = sprites.CreateSquareIcon("Tag", outcome.TagDef, 26);
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            top.Children.Add(icon);

            string summaryText = string.IsNullOrEmpty(outcome.SummaryZh)
                ? string.Format("{0} · {1}", outcome.BlindLabel, outcome.TagDef.NameZh)
                : string.Format("{0} · {1} · {2}", outcome.BlindLabel, outcome.TagDef.NameZh, outcome.SummaryZh);
            var tb = new TextBlock
            {
                Text = summaryText,
                FontSize = 12,
                FontWeight = isPendingQueued ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = isPendingQueued ? BrushHex("#FDE68A") : TextMain,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            top.Children.Add(tb);
            stack.Children.Add(top);

            if (outcome.RewardVoucher != null)
            {
                var vWrap = new WrapPanel { Margin = new Thickness(34, 4, 0, 0) };
                vWrap.Children.Add(BuildVoucherMiniCard(outcome.RewardVoucher, true));
                stack.Children.Add(vWrap);
            }
            else if (outcome.RewardCards.Count > 0)
            {
                var cWrap = new WrapPanel { Margin = new Thickness(34, 4, 0, 0) };
                foreach (var c in outcome.RewardCards)
                    cWrap.Children.Add(BuildVisualCardTile(c, false));
                stack.Children.Add(cWrap);
            }
            if (outcome.OpeningDraw != null)
                stack.Children.Add(BuildDrawRow(ante + "|Tag|" + outcome.BlindLabel, "开包", outcome.OpeningDraw));

            border.Child = stack;
            return border;
        }

        private UIElement BuildVoucherMiniCard(CenterDef v, bool highlightGold)
        {
            var b = new Border
            {
                Background = highlightGold ? BrushHex("#2B2313") : BgSub,
                BorderBrush = highlightGold ? AccentGold : BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(7, 4, 9, 4),
                Margin = new Thickness(0, 0, 8, 4),
                ToolTip = v.NameZh + " (" + v.NameEn + ")\n" + v.DescZh
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var vis = sprites.CreateCardVisual(v, null, null, 30, 40);
            vis.Margin = new Thickness(0, 0, 7, 0);
            sp.Children.Add(vis);

            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (highlightGold)
                txt.Children.Add(new TextBlock { Text = "标签", FontSize = 10, Foreground = AccentGold });
            txt.Children.Add(new TextBlock { Text = v.NameZh, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
            sp.Children.Add(txt);
            b.Child = sp;
            return b;
        }

        private UIElement BuildOraclePanel(OracleReport o, AnteDecision curAnte)
        {
            var box = MakePanelBorder(BgPanel, BorderSubtle);
            var stack = new StackPanel();

            stack.Children.Add(new TextBlock
            {
                Text = o.ProbNormal > 1 ? ("随机 · ×" + o.ProbNormal) : "随机",
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = AccentBlue,
                Margin = new Thickness(0, 0, 0, 6)
            });

            if (curAnte != null)
            {
                string targets = string.Format("神像 {0}  ·  邮件 {1}  ·  远古 {2}  ·  城堡 {3}",
                    curAnte.IdolTargetZh, curAnte.MailTargetZh, curAnte.AncientTargetZh, curAnte.CastleTargetZh);
                stack.Children.Add(MakeOracleLine(targets, BrushHex("#FDE68A")));
            }

            stack.Children.Add(MakeOracleLine("命运之轮  " + string.Join("  ", o.WheelSequence), TextMain));
            stack.Children.Add(MakeOracleLine("灵气  " + string.Join("  ", o.AuraSequence), TextMain));
            stack.Children.Add(MakeOracleLine("审判  " + string.Join(" → ", o.Judgements.Select(x => x.NameZh)), BrushHex("#A7F3D0")));
            stack.Children.Add(MakeOracleLine("皇帝  " + string.Join("  |  ", o.Emperors), TextMain));
            stack.Children.Add(MakeOracleLine("女祭司  " + string.Join("  |  ", o.Priestesses), TextMain));
            stack.Children.Add(MakeOracleLine(
                "幻灵  " + string.Join(" → ", o.Wraiths.Select(x => x.NameZh)) +
                "  |  灵魂  " + string.Join(" → ", o.Souls.Select(x => x.NameZh)),
                BrushHex("#E9D5FF")));
            stack.Children.Add(MakeOracleLine("幸运  " + string.Join("  ", o.LuckySequence), TextMuted));
            stack.Children.Add(MakeOracleLine(
                "玻璃  " + string.Join(" ", o.GlassSequence) +
                "  |  大麦克  " + string.Join(" ", o.MichelSequence),
                TextMuted));

            box.Child = stack;
            return box;
        }

        private UIElement BuildDrawRow(string id, string name, DrawQueue q)
        {
            var row = new Border
            {
                Background = q.Live ? BrushHex("#163830") : BgSub, CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 5)
            };
            var stack = new StackPanel();
            row.Child = stack;
            var head = new DockPanel();
            stack.Children.Add(head);
            bool available = q.Hand.Count + q.Remaining.Count > 0;
            var title = new TextBlock
            {
                Width = 52, Text = name, Foreground = q.Live ? AccentGreen : TextMain,
                VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold
            };
            head.Children.Add(title);
            if (!available)
            {
                head.Children.Add(new TextBlock { Text = q.Status, Foreground = TextMuted });
                return row;
            }
            var toggle = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = AccentBlue, FontSize = 11.5 };
            DockPanel.SetDock(toggle, Dock.Right);
            head.Children.Add(toggle);
            var strip = new WrapPanel();
            head.Children.Add(strip);
            strip.Children.Add(DrawLabel((q.Live ? "手牌 " : q.Blind == null ? "发牌 " : "起手 ") + q.Hand.Count));
            foreach (var card in q.Hand) strip.Children.Add(DrawTile(card, q.Live, false, 0));
            if (q.Remaining.Count > 0)
            {
                strip.Children.Add(DrawLabel("→"));
                foreach (var card in q.Remaining.Take(3)) strip.Children.Add(DrawTile(card, false, true, 0));
            }
            var pile = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            stack.Children.Add(pile);
            Action update = () =>
            {
                bool open = expanded.Contains(id);
                toggle.Text = q.Remaining.Count == 0 ? "完" : "余 " + q.Remaining.Count + (open ? " ▴" : " ▾");
                pile.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (open && pile.Children.Count == 0)
                    for (int i = 0; i < q.Remaining.Count; ++i)
                        pile.Children.Add(DrawTile(q.Remaining[i], false, true, i + 1));
            };
            update();
            if (q.Remaining.Count > 0)
            {
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (s, e) =>
                {
                    if (!expanded.Add(id)) expanded.Remove(id);
                    update();
                    e.Handled = true;
                };
            }
            return row;
        }

        private static TextBlock DrawLabel(string label)
        {
            return new TextBlock
            {
                Text = label, FontSize = 11, Foreground = TextMuted, Margin = new Thickness(2, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static Border DrawBadge(string text, string background, string foreground)
        {
            return new Border
            {
                Background = BrushHex(background),
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(1, 0, 1, 1),
                Child = new TextBlock
                {
                    Text = text, TextAlignment = TextAlignment.Center,
                    FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                    Foreground = BrushHex(foreground), TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
        }

        private UIElement DrawTile(DeckCardState card, bool inHand, bool next, int index)
        {
            bool stone = card.Center == "m_stone";
            string suit = DecisionAnalyzer.SuitZh(card.Suit);
            string rank = DecisionAnalyzer.RankShort(card.Value);
            string text = stone ? "石头" : suit.Substring(0, 1) + rank;
            var ink = stone ? "#475569" : card.Suit == "Hearts" ? "#B81F42" : card.Suit == "Diamonds" ? "#BB5008" :
                card.Suit == "Clubs" ? "#00695E" : "#172638";
            var notes = new List<string>();
            if (!stone) notes.Add(suit + rank);
            var face = new TextBlock
            {
                Text = (index > 0 ? "#" + index + "\n" : "") + text, FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = BrushHex(ink), FontSize = index > 0 ? 11 : 12
            };
            var tile = new Border
            {
                Width = index > 0 ? 46 : 33, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 3, 1), CornerRadius = new CornerRadius(4),
                Background = next ? BrushHex("#CBE2F5") : BrushHex("#F1F5F9"),
                MinHeight = index > 0 ? 38 : 27,
                Opacity = inHand && (card.Debuffed || card.FaceDown) ? 0.72 : 1
            };
            var effects = new List<Border>(3);
            CenterDef def;
            if (!string.IsNullOrEmpty(card.Center) && card.Center != "c_base")
            {
                string full = db.Centers.TryGetValue(card.Center, out def) ? def.NameZh : card.Center;
                notes.Add("增强  " + full);
                // Stone cards have no suit or rank. Their face already names the enhancement.
                if (!stone) effects.Add(DrawBadge(full.TrimEnd('牌'), "#C5F3DE", "#085D45"));
            }
            if (!string.IsNullOrEmpty(card.Seal))
            {
                string label = DecisionAnalyzer.SealZh(card.Seal);
                notes.Add("蜡封  " + (db.Seals.TryGetValue(card.Seal, out def) ? def.NameZh : card.Seal));
                string bg = card.Seal == "Red" ? "#AB3044" : card.Seal == "Blue" ? "#225DA4" :
                    card.Seal == "Purple" ? "#713BA6" : card.Seal == "Gold" ? "#895816" : "#475569";
                effects.Add(DrawBadge(label.Length > 0 ? label : card.Seal, bg, "#FFFFFF"));
            }
            if (!string.IsNullOrEmpty(card.Edition) && card.Edition != "base")
            {
                string label = db.Centers.TryGetValue("e_" + card.Edition, out def) ? def.NameZh : card.Edition;
                notes.Add("版本  " + label);
                if (card.Edition == "negative") effects.Add(DrawBadge(label, "#172135", "#88EEFF"));
                else if (card.Edition == "foil") effects.Add(DrawBadge(label, "#CAD6ED", "#253E6D"));
                else if (card.Edition == "holo") effects.Add(DrawBadge(label, "#E0D7FF", "#55399D"));
                else effects.Add(DrawBadge(label, "#FFD4E9", "#90275D"));
            }
            if (inHand && card.Debuffed) notes.Add("被削弱");
            if (inHand && card.FaceDown) notes.Add("背面朝上");
            if (inHand && card.Forced)
            {
                notes.Add("强制选中");
                tile.BorderBrush = AccentRed;
                tile.BorderThickness = new Thickness(2);
            }
            if (effects.Count == 0) tile.Child = face;
            else
            {
                var content = new StackPanel();
                face.Margin = new Thickness(0, 2, 0, 2);
                content.Children.Add(face);
                foreach (var effect in effects) content.Children.Add(effect);
                tile.Child = content;
            }
            tile.ToolTip = string.Join("\n", notes);
            return tile;
        }

        private UIElement BuildPackRow(int ante, PredictedPack pack, bool highlightOnTable)
        {
            var b = new Border
            {
                Background = highlightOnTable ? BrushHex("#152A26") : BgSub,
                BorderBrush = highlightOnTable ? AccentGreen : BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };

            var dp = new DockPanel();
            var leftInfo = new StackPanel
            {
                Width = 104,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            leftInfo.Children.Add(sprites.CreateCardVisual(pack.PackCenter, null, null, 38, 51));
            leftInfo.Children.Add(new TextBlock
            {
                Text = string.Format("#{0} {1}", pack.PackIndex, pack.PackCenter.NameZh),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
            leftInfo.Children.Add(new TextBlock
            {
                Text = string.Format("{0}选{1}", pack.Size, pack.Choose),
                FontSize = 10.5,
                Foreground = TextMuted
            });
            DockPanel.SetDock(leftInfo, Dock.Left);
            dp.Children.Add(leftInfo);

            var cardsWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in pack.Cards)
                cardsWrap.Children.Add(BuildVisualCardTile(c, false));
            dp.Children.Add(cardsWrap);

            if (pack.OpeningDraw == null)
                b.Child = dp;
            else
            {
                var content = new StackPanel();
                content.Children.Add(dp);
                string id = ante + (highlightOnTable ? "|Table|" : "|Pack|") + pack.PackIndex;
                content.Children.Add(BuildDrawRow(id, "开包", pack.OpeningDraw));
                b.Child = content;
            }
            return b;
        }

        private UIElement BuildVisualCardTile(PredictedCard card, bool showSlot)
        {
            bool isMatch = !string.IsNullOrEmpty(searchFilter) && MatchesSearch(card, searchFilter);
            bool isDim = !string.IsNullOrEmpty(searchFilter) && !isMatch;

            Brush borderBrush = BorderSubtle;
            if (isMatch) borderBrush = BrushHex("#FDE047");
            else if (card.Edition == "negative") borderBrush = AccentCyan;
            else if (card.Edition == "polychrome") borderBrush = BrushHex("#F472B6");
            else if (card.Edition == "holo") borderBrush = AccentGreen;
            else if (card.Edition == "foil") borderBrush = AccentBlue;
            else if (card.Key == "c_soul" || card.Rarity == 4) borderBrush = AccentPurple;
            else if (card.Rarity == 3) borderBrush = AccentRed;
            else if (card.Rarity == 2) borderBrush = BrushHex("#34D399");

            var tile = new Border
            {
                Width = 74,
                Background = card.Edition == "negative" ? BrushHex("#070B11") : BgCard,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(isMatch ? 2.5 : 1.2),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(4, 4, 4, 5),
                Margin = new Thickness(0, 0, 5, 5),
                Opacity = isDim ? 0.25 : 1.0
            };

            var tt = new StringBuilder();
            tt.AppendLine(card.NameZh);
            if (!string.IsNullOrEmpty(card.DescZh)) tt.AppendLine(card.DescZh);
            if (card.ChangedByLiveState && !string.IsNullOrEmpty(card.BaselineNameZh))
                tt.AppendLine("⚡ 原为: " + card.BaselineNameZh);
            tile.ToolTip = tt.ToString().Trim();

            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

            var topBadges = new DockPanel();
            if (showSlot && card.SlotIndex > 0)
            {
                topBadges.Children.Add(new TextBlock
                {
                    Text = "#" + card.SlotIndex,
                    FontSize = 9.5,
                    Foreground = TextMuted
                });
            }
            if (card.ChangedByLiveState)
            {
                var diffTxt = new TextBlock
                {
                    Text = "⚡",
                    FontSize = 9.5,
                    Foreground = AccentGold,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                DockPanel.SetDock(diffTxt, Dock.Right);
                topBadges.Children.Add(diffTxt);
            }
            if (topBadges.Children.Count > 0) sp.Children.Add(topBadges);

            var visTarget = card.SoulLegendary != null ? card.SoulLegendary.Center : card.Center;
            sp.Children.Add(sprites.CreateCardVisual(visTarget, card.PlayingCard, card.Seal, 46, 62));

            sp.Children.Add(new TextBlock
            {
                Text = card.NameZh,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });

            var badgeParts = new List<string>();
            if (!string.IsNullOrEmpty(card.Edition)) badgeParts.Add(DecisionAnalyzer.EditionZh(card.Edition));
            if (card.Eternal) badgeParts.Add("永恒");
            if (card.Perishable) badgeParts.Add("易腐");
            if (card.Rental) badgeParts.Add("租用");
            if (!string.IsNullOrEmpty(card.Seal)) badgeParts.Add(DecisionAnalyzer.SealZh(card.Seal));
            if (!string.IsNullOrEmpty(card.TagNote)) badgeParts.Add(card.TagNote);

            if (badgeParts.Count > 0)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = string.Join("·", badgeParts),
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = card.Edition == "negative" ? AccentCyan : AccentGold,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            tile.Child = sp;
            return tile;
        }

        private static bool MatchesSearch(PredictedCard c, string q)
        {
            string ql = q.ToLowerInvariant();
            if (c.NameZh != null && c.NameZh.ToLowerInvariant().Contains(ql)) return true;
            if (c.Key != null && c.Key.ToLowerInvariant().Contains(ql)) return true;
            if (!string.IsNullOrEmpty(c.Edition) && DecisionAnalyzer.EditionZh(c.Edition).Contains(ql)) return true;
            if (c.Center != null && c.Center.NameEn != null && c.Center.NameEn.ToLowerInvariant().Contains(ql)) return true;
            return false;
        }

        private static Border MakePanelBorder(Brush bg, Brush border)
        {
            return new Border
            {
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 9, 11, 9),
                Margin = new Thickness(0, 0, 0, 10)
            };
        }

        private static Border MakePill(string text, Brush bg, Brush fg)
        {
            return new Border
            {
                Background = bg,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2.5, 7, 2.5),
                Margin = new Thickness(0, 0, 6, 4),
                Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = fg }
            };
        }

        private static TextBlock MakeSectionSubHeader(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = TextMuted,
                Margin = new Thickness(0, 4, 0, 4)
            };
        }

        private static Border MakeOracleLine(string text, Brush fg)
        {
            return new Border
            {
                Background = BgSub,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 0, 4),
                Child = new TextBlock { Text = text, FontSize = 11.5, Foreground = fg, TextWrapping = TextWrapping.Wrap }
            };
        }

        private static Button MakeToolbarButton(string text, bool active)
        {
            return new Button
            {
                Content = text,
                Height = 26,
                Padding = new Thickness(9, 0, 9, 0),
                Background = active ? BrushHex("#1E463A") : BgPanel,
                Foreground = TextMain,
                BorderBrush = BorderSubtle,
                FontSize = 11.5,
                Cursor = Cursors.Hand
            };
        }

        private void UpdateDockButtonVisual()
        {
            if (btnDock == null || docker == null) return;
            string label = docker.Mode == DockMode.Right ? "▶ 靠右"
                : docker.Mode == DockMode.Left ? "◀ 靠左" : "自由";
            if (docker.IsOverlayMode && docker.Mode != DockMode.Free)
                label += " · Q";
            btnDock.Content = label;
            btnDock.Background = docker.Mode != DockMode.Free ? BrushHex("#1E463A") : BgPanel;
        }

        private void SetupTrayIcon()
        {
            try
            {
                var asm = typeof(MainWindow).Assembly;
                System.Drawing.Icon drawingIcon = null;
                using (var stream = asm.GetManifestResourceStream("app.ico"))
                {
                    if (stream != null)
                        drawingIcon = new System.Drawing.Icon(stream);
                }

                var menu = new System.Windows.Forms.ContextMenuStrip();
                var itemToggle = new System.Windows.Forms.ToolStripMenuItem("显示 / 隐藏 (Q)");
                itemToggle.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (docker != null) docker.ToggleOverlayFromUser();
                }));
                var itemRight = new System.Windows.Forms.ToolStripMenuItem("靠右吸附");
                itemRight.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (docker != null) { docker.SetMode(DockMode.Right); UpdateDockButtonVisual(); }
                }));
                var itemLeft = new System.Windows.Forms.ToolStripMenuItem("靠左吸附");
                itemLeft.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (docker != null) { docker.SetMode(DockMode.Left); UpdateDockButtonVisual(); }
                }));
                var itemFree = new System.Windows.Forms.ToolStripMenuItem("自由窗口");
                itemFree.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (docker != null) { docker.SetMode(DockMode.Free); UpdateDockButtonVisual(); }
                }));
                var itemExit = new System.Windows.Forms.ToolStripMenuItem("退出");
                itemExit.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => Close()));

                menu.Items.Add(itemToggle);
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                menu.Items.Add(itemRight);
                menu.Items.Add(itemLeft);
                menu.Items.Add(itemFree);
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                menu.Items.Add(itemExit);

                trayIcon = new System.Windows.Forms.NotifyIcon
                {
                    Icon = drawingIcon ?? System.Drawing.SystemIcons.Application,
                    Text = "小丑牌决策助手（全屏按 Q 弹出/收起）",
                    ContextMenuStrip = menu,
                    Visible = true
                };
                trayIcon.MouseClick += (s, e) =>
                {
                    if (e.Button == System.Windows.Forms.MouseButtons.Left)
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (docker != null) docker.ToggleOverlayFromUser();
                        }));
                    }
                };
            }
            catch { }
        }

        private void DisposeTrayIcon()
        {
            if (trayIcon == null) return;
            try
            {
                trayIcon.Visible = false;
                if (trayIcon.Icon != null) trayIcon.Icon.Dispose();
                trayIcon.Dispose();
            }
            catch { }
            trayIcon = null;
        }

        private static ImageSource LoadAppIcon()
        {
            try
            {
                var asm = typeof(MainWindow).Assembly;
                using (var stream = asm.GetManifestResourceStream("app.ico"))
                {
                    if (stream == null) return null;
                    using (var ms = new MemoryStream())
                    {
                        stream.CopyTo(ms);
                        ms.Position = 0;
                        var decoder = new IconBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        if (decoder.Frames.Count > 0)
                        {
                            var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
                            frame.Freeze();
                            return frame;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static Brush BrushHex(string hex)
        {
            Brush cached;
            if (BrushCache.TryGetValue(hex, out cached)) return cached;
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            BrushCache[hex] = b;
            return b;
        }
    }
}
