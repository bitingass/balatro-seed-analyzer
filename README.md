# 小丑牌决策助手（Balatro Seed Assistant）

适配 **Balatro `1.0.1o-FULL`** 的 Windows 原生桌面决策助手。

与传统的静态种子解析网站不同，本工具专注于**实战辅助决策**：**无需手动输入种子、勾选牌组或反复模拟操作**，自动读取当前对局状态，随着你在游戏内买卖小丑、使用消耗牌、修改牌组、购买优惠券或跳过盲注，**实时重算**后续预测。

---

## 核心功能

- **零配置自动同步**：自动检测当前存档解锁进度、牌组、赌注、持有牌与优惠券、牌组增强门控以及特殊规则状态（马戏团演员、六六大顺、卡文迪什进池、秘密牌型等），默认预测 **1–50 底注**。
- **商店与补充包预测**：精准推演当前商店重掷队列、后续商店商品、普通/标签额外优惠券、在售及后续补充包内容（含灵魂传奇、占卜变点数等），并用 `⚡` 标出因局内状态变化而改写的卡牌。
- **跳过盲注收益解析**：提前展示跳过小盲/大盲标签的实际结果，包括额外上架优惠券、免费稀有/罕见小丑、免费版本附魔目标、赠包完整牌面、轨道升级牌型、Boss 重掷结果等。
- **手牌与抽牌顺序**：展示小盲、大盲、Boss 以及秘术/幻灵包（含跳盲赠包）的起手与抽牌序列，清晰标注增强、蜡封、版本与石头牌，点击任意盲注行即可展开完整牌堆。
- **随机事件与目标序列**：集中查看命运之轮、灵气、审判、皇帝、女祭司、幻灵、灵魂、幸运牌、玻璃牌碎裂、大麦克灭绝序列，以及神像、邮件、远古、城堡当前目标。
- **重点卡牌雷达 & 历史种子**：自动汇总蓝图、脑力风暴、男爵、灵魂、负片等关键卡牌出现位置；自动记录每次对局种子，支持随时回看历史对局与关键词高亮搜索。
- **轻量原版视觉**：直接读取游戏原版高清贴图，单文件即开即用，支持窗口置顶、透明度切换、10 底注分组跳转与中键拖拽滚动。

---

## 快速上手

### 1. 下载并运行

前往 [Releases](https://github.com/bitingass/balatro-seed-analyzer/releases) 下载 `BalatroAssistant.exe` 双击运行即可。

- 程序会自动查找 Steam 中的 Balatro 游戏目录并加载原版高清卡图（也可以直接放在 `Balatro.exe` 同目录）。
- 首次从 GitHub 下载运行如弹出 Windows「未知发布者」安全提示，点 **「更多信息 → 仍要运行」**（或右键文件 → 属性 → 勾选 **解除锁定**）即可；未购买商业 CA 代码签名证书的开源桌面程序都会出现此提示。

### 2. 一键开启实时同步与历史记录（推荐）

直接运行也能通过游戏原版存档工作，但只在切回合等存档时机刷新，且不会保存打过的历史种子。

打开 `BalatroAssistant.exe` 后，程序会自动检测是否缺少实时同步组件（[Lovely](https://github.com/ethangreen-dev/lovely-injector) `v0.10.0` 与同步补丁）：

1. 点击顶部提示条中的 **「一键安装全部」**（若之前已装过 Lovely 或其他小丑牌 Mod，会自动跳过 Lovely，只安装同步补丁）。
   - 纯离线写入，无需联网下载；内嵌的静音版 Lovely `v0.10.0` 默认**不会弹出黑色控制台窗口**（如需调试可加启动项 `--console`）；若未自动定位到游戏目录，会弹窗让你选择一次 `Balatro.exe`。
2. **重启 Balatro 即可生效**。补丁仅在本地读取对局状态与记录历史种子，不改动游戏玩法，也不影响原版存档。

### 3. 界面操作说明

| 操作 | 作用 |
| --- | --- |
| 顶栏搜索框 | 输入牌名、英文名或版本（如 `蓝图`、`灵魂`、`负片`）高亮过滤 |
| 顶栏 `历史` 下拉 | 随时回看记录过的历史种子，点击 `🟢 实时` 或开新局自动切回实时跟随 |
| 顶栏 `100%` / `📌 置顶` | 切换窗口透明度（100% / 86%）与总在最前 |
| 底注导航条 | 每 10 个底注一组快速跳转，点击绿色 `底注 N` 回到当前底注 |
| 左键点击抽牌行 | 展开/收起小盲、大盲、Boss 或开包的完整剩余牌堆 |
| 鼠标滚轮 / 按住中键拖动 | 流畅上下浏览时间线 |
| 鼠标悬停卡片 / Boss / 优惠券 / 顶部横幅 | 查看完整效果说明、当前持有占池与已解锁项统计 |

---

## 推演规则与边界

- **牌堆颜色**：抽牌行中浅色牌为当前手牌或预计起手，蓝色牌从下一张待抽牌开始按顺序排列；打牌与开包中以游戏实际牌序为准。
- **开包与连开**：秘术包、幻灵包及对应跳盲赠包会预览发牌队列；开包后自动聚焦到当前底注的“当前包”行。同店连开默认按从左到右、暂不改牌、默认点数排序推演，关包时手牌回到底部。
- **跳盲与跨底注商店**：跳过的盲注不消耗洗牌次数；跳大盲后击败 Boss 进入下一底注商店，该商店的优惠券、标签奖励、商品与补充包会归属在下一底注栏下，避免重复显示。
- **商店与队列假设**：商店队列默认按不购买直接重掷推演，补充包按展示顺序依次打开；实际操作后会在下一次快照自动重算。
- **已过底注与兼容性**：已过底注按初始牌组回推；动态增删牌、特殊小丑效果、挑战模式或其他修改池子的 Mod 在下一次快照前可能产生偏差。

---

## 开发与构建说明

### 目录结构

```text
.
├── BalatroAssistant.exe          # 预编译好的 Windows 可执行文件
├── desktop/                      # Windows WPF 桌面端源码（C# 5 / .NET Framework 4.8）
│   ├── AssemblyInfo.cs           # Win32 版本与产品元数据
│   ├── app.ico                   # 多分辨率程序图标
│   ├── app.manifest              # Windows 兼容与 asInvoker 权限清单
│   ├── BalatroEngine.cs          # LuaJIT PRNG 复现、存档/快照读取、决策预测引擎
│   ├── DrawPredictor.cs          # 盲注与补充包手牌/抽牌队列推演
│   ├── MainWindow.cs             # WPF 界面、贴图裁剪与虚拟化时间线
│   ├── ModInstaller.cs           # Steam 路径查找、内嵌 Lovely v0.10.0 与补丁一键安装
│   └── Program.cs                # 入口与 --verify 自检模式
├── mod/SeedHistory/lovely.toml   # Lovely 实时快照与种子历史补丁
├── vendor/lovely/                # 静音版 Lovely v0.10.0 Windows 发行包及 MIT 许可证
├── .github/workflows/            # 静音版 Lovely 的可复现自动构建工作流
├── data/gamedata.json            # 从游戏客户端提取的基础数据与中英文本地化
├── scripts/
│   ├── build.sh                  # 编译、运行回归测试并输出 EXE
│   └── extract_gamedata.py       # 从 Balatro.exe 提取 gamedata.json
└── tests/DesktopTests.cs         # 核心算法与状态同步回归测试
```

### 编译与测试

在 WSL 环境下于仓库根目录执行：

```bash
bash scripts/build.sh
```

脚本会通过 WSL 互操作调用 Windows `.NET Framework 4.8` 的 `csc.exe` 与 WPF 程序集，将 `data/gamedata.json`、`mod/SeedHistory/lovely.toml` 与 `vendor/lovely/lovely-x86_64-pc-windows-msvc.zip` 嵌入程序集，并在全部回归测试通过后自动更新根目录的 `BalatroAssistant.exe`。

### 提取游戏基础数据

当游戏版本更新需要重新提取牌库与本地化数据时，运行：

```bash
python3 scripts/extract_gamedata.py --exe <Balatro.exe路径> --output data/gamedata.json
```

### 环境变量

桌面程序支持通过 Windows 环境变量自定义路径：

- `BALATRO_APPDATA`：指定 Balatro 存档目录（默认 `%APPDATA%\Balatro`）
- `BALATRO_EXE`：指定 `Balatro.exe` 路径（用于读取内置原版贴图与安装 Lovely）

### 第三方组件许可

本程序内置了基于官方 [lovely-injector](https://github.com/ethangreen-dev/lovely-injector) `v0.10.0`（MIT 许可证，详见 [vendor/lovely/LICENSE](vendor/lovely/LICENSE)）编译的静音版 `winmm.dll`，仅修改了 `crates/lovely-win/src/lib.rs` 中默认关闭控制台窗口的一行判断（可通过 `.github/workflows/build-silent-lovely.yml` 复现构建）。
