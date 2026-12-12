<p align="center">
  <img src="assets/prismdiff-icon.png" alt="PrismDiff Icon" width="128" height="128" />
</p>

<h1 align="center">PrismDiff</h1>

<p align="center">
  <strong>对标 Beyond Compare 的原生 Windows 本地文件、目录、表格、二进制与图片对比合并工具</strong><br/>
  基于 .NET 8 + WPF + 独立比较引擎，支持图形界面与 CLI 自动化，纯本地运行、零云端依赖。
</p>

<p align="center">
  <img alt=".NET 8" src="https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white" />
  <img alt="Platform" src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?logo=windows&logoColor=white" />
  <img alt="License" src="https://img.shields.io/badge/License-MIT-22C55E" />
</p>

---

## 核心特性

PrismDiff 将核心比较引擎与 WPF 桌面交互彻底解耦，提供六大高频对比/合并会话与独立命令行工具：

| 模块 | WPF 桌面端 (`PrismDiff.exe`) | 命令行端 (`PrismDiff.Cli.exe`) |
|---|---|---|
| **文件夹对比** | 对齐目录树、7 种状态筛选、时间戳+大小 / 仅大小 / CRC32 (Slicing-by-8) / 二进制 / 文本规则、通配符排除、单向镜像与双向同步预览执行、双击文件直开子会话 | `folder` 并发扫描、统计、HTML / JSON 报告 |
| **文本对比** | Auto / Myers / Patience 算法、相似行二次配对、行内字符级高亮、差异缩略图导航条（Minimap）、底部逐字对照栏、双侧实时编辑与撤销/重做、编码/BOM/换行符保真安全写盘 | `text` 比较、忽略空白/大小写/换行符、HTML / JSON 报告 |
| **三方合并** | 经典四窗格（Mine / Base / Theirs + 可编辑 Output）、自动合并无冲突区块、冲突逐处/批量采纳（取左/取右/取左+右/取右+左/取基准）、严格退出码协议 | `merge` 自动合并，支持 `--strategy fail\|ours\|theirs` |
| **表格 / CSV 对比** | RFC 4180 解析、自动分隔符检测、支持多行注释前置头（`--header-row`）与无表头模式（`--no-header`）、单列/复合主键对齐、重复键检测、数值容差、按行/单元格复制与写回 | `table` 比较、主键、容差、`--no-header` / `--header-row`、HTML / JSON |
| **十六进制对比** | 流式分页读取大文件、16/32 字节行宽、Hex + ASCII 并排差异高亮、差异块跳转、MD5 与 SHA-256 校验 | `hex` 流式字节差异与 JSON 输出 |
| **图片对比** | 并排对比、差异热图、卷帘滑动对比（Swipe）、叠加透明对比（Blend）、像素容差调节、缩放和平移 | 自动识别图片按字节校验 |
| **工作区体验** | 多标签页、Home 启动页、已保存与最近会话（置顶/搜索）、浅色/深色双主题、拖放打开、内置 Git / TortoiseGit 一键配置向导 | 独立无头执行，适配脚本与 CI |

---

## 快速开始

### 环境要求

- Windows 10 / 11 (x64)
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（编译构建）或 .NET 8.0 Desktop Runtime（运行 Release 产物）

### 编译与测试

```powershell
# 克隆仓库
git clone https://github.com/StopCodeToTrain/PrismDiff.git
cd PrismDiff

# 还原并编译 Release
dotnet build LocalCompare.sln -c Release

# 运行全部单元测试（208 个 xUnit 用例）
dotnet test LocalCompare.sln -c Release --no-build
```

### 运行桌面端

```powershell
$app = ".\src\LocalCompare.Desktop\bin\Release\net8.0-windows\PrismDiff.exe"

# 打开 Home 启动页
& $app

# 自动识别类型并对比两个文件或目录
& $app "D:\old_version" "D:\new_version"
& $app "D:\old\config.csv" "D:\new\config.csv" --header-row 3 --keys item_id --tolerance 0.001

# 文本对比（指定 Patience 算法与只读模式）
& $app text "D:\old\main.cs" "D:\new\main.cs" --algo patience --ignore-eol --left-readonly

# 启动三方合并（兼容 Git / TortoiseGit 退出码）
& $app --merge "D:\merge\mine.txt" "D:\merge\theirs.txt" "D:\merge\base.txt" "D:\merge\output.txt"
```

### 运行命令行工具（CLI）

```powershell
$cli = ".\src\LocalCompare.Cli\bin\Release\net8.0\PrismDiff.Cli.exe"

# 文本对比并导出自包含 HTML 差异报告
& $cli text .\old.txt .\new.txt --algo patience --ignore-ws --html .\diff.html

# 目录 CRC32 内容比对并输出结构化 JSON
& $cli folder .\dir_a .\dir_b --mode crc --exclude ".git;bin;obj;node_modules" --json .\folder.json

# 带注释前置行的 CSV 按主键列对比
& $cli table .\old.csv .\new.csv --header-row 3 --keys item_id --tolerance 0.01 --html .\table.html
& $cli table .\old.csv .\new.csv --no-header --keys 1 --json .\table.json

# 二进制大文件流式比对与校验和
& $cli hex .\old.bin .\new.bin --json .\hex.json

# 自动三方合并（存在未解决冲突时默认返回退出码 1 且不覆盖目标文件）
& $cli merge .\mine.txt .\theirs.txt .\base.txt .\output.txt --strategy fail
```

> **CLI 退出码规范**：`0` = 完全相同或合并成功；`1` = 存在差异或未解决冲突；`2` = 参数错误、文件读取失败或比较未完成。

---

## 常用快捷键

| 快捷键 | 功能 |
|---|---|
| `F7` / `Shift+F7` | 跳转到下一处 / 上一处差异或冲突 |
| `F5` | 重新读取并刷新对比 |
| `Ctrl+S` | 保存当前修改 / 保存合并输出 |
| `Ctrl+F` | 查找文本 / 搜索会话 / 定位十六进制偏移 |
| `Ctrl+T` / `Ctrl+W` | 新建会话页 / 关闭当前标签页 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 切换标签页 |
| `Ctrl+R` / `Ctrl+L` | 文本差异块复制到右 / 左（加 `Shift` 仅复制当前行） |
| `Ctrl+Z` / `Ctrl+Y` | 文本编辑撤销 / 重做 |

---

## Git 与 TortoiseGit 集成

在桌面端菜单点击 **「工具 → Git / TortoiseGit 集成配置…」**，程序会自动根据当前 `PrismDiff.exe` 路径生成可直接复制的配置命令。

### Git（Git Bash）

```bash
git config --global diff.tool prismdiff
git config --global difftool.prismdiff.cmd '"C:/Tools/PrismDiff/PrismDiff.exe" diff --wait --read-only -- "$LOCAL" "$REMOTE"'
git config --global merge.tool prismdiff
git config --global mergetool.prismdiff.cmd '"C:/Tools/PrismDiff/PrismDiff.exe" --merge --wait -- "$LOCAL" "$REMOTE" "$BASE" "$MERGED"'
git config --global mergetool.prismdiff.trustExitCode true
```

### TortoiseGit

- **Diff Viewer（差异查看器）**：
  ```text
  "C:\Tools\PrismDiff\PrismDiff.exe" diff --wait --left-readonly --left %base --right %mine --left-title %bname --right-title %yname
  ```
- **Merge Tool（合并工具）**：
  ```text
  "C:\Tools\PrismDiff\PrismDiff.exe" --merge --wait --left %mine --right %theirs --base %base --out %merged --left-title %yname --right-title %tname --base-title %bname --output-title %mname
  ```

> **合并退出码保护**：仅当外部启动指定的合并结果成功写回、未解决冲突数为 `0` 且无后续未保存改动时，`PrismDiff.exe` 才返回退出码 `0`；取消关闭或仍有冲突返回 `1`，避免 Git / TortoiseGit 误将未解决文件标记为已解决。

---

## 项目结构

```text
PrismDiff/
├── LocalCompare.sln                  # .NET 8 解决方案
├── assets/                           # 品牌图标资源（PNG / SVG）
├── docs/
│   └── market_research.md            # 文件对比工具市场调研与架构设计报告
├── src/
│   ├── LocalCompare.Core/            # 统一领域模型、规则选项、会话持久化
│   ├── LocalCompare.Engine/          # 独立比较引擎（Myers/Patience/Inline/Diff3/Folder/Table/Hex/Report）
│   ├── LocalCompare.Desktop/         # WPF 桌面应用（输出 PrismDiff.exe）
│   └── LocalCompare.Cli/             # 命令行工具（输出 PrismDiff.Cli.exe）
└── tests/
    └── LocalCompare.Engine.Tests/    # xUnit 自动化测试套件（208 用例）
```

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
