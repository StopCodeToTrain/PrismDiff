# PrismDiff 文件对比工具市场调研与架构设计报告

> **调研日期**　2026 年 12 月 12 日  
> **标杆产品**　Beyond Compare 5.2.8，Build 33052  
> **目标平台**　Windows 10 / 11 x64  
> **推荐技术栈**　C# + .NET + WPF + AvalonEdit  
> **产品定位**　面向程序开发、游戏配置管理、版本审查和目录同步的本地文件对比工具

---

## 目录

1. [调研结论与产品定位](#1-调研结论与产品定位)
2. [主流文件对比工具横向对比](#2-主流文件对比工具横向对比)
3. [代表性产品深度分析](#3-代表性产品深度分析)
4. [Beyond Compare 5 核心能力拆解](#4-beyond-compare-5-核心能力拆解)
5. [LocalCompare 技术栈选型](#5-localcompare-技术栈选型)
6. [总体架构设计](#6-总体架构设计)
7. [核心算法与数据结构设计](#7-核心算法与数据结构设计)
8. [UI 与交互设计](#8-ui-与交互设计)
9. [Git、TortoiseGit 与既有工具集成](#9-gittortoisegit-与既有工具集成)
10. [性能、大文件与数据安全设计](#10-性能大文件与数据安全设计)
11. [MVP 至完整版实施路线](#11-mvp-至完整版实施路线)
12. [工程组织、编译与交付方案](#12-工程组织编译与交付方案)
13. [测试与验收标准](#13-测试与验收标准)
14. [最终建议](#14-最终建议)

---

# 1. 调研结论与产品定位

## 1.1 核心结论

综合产品能力、Windows 开发环境、现有 Git 工作流以及后续维护成本，建议将 LocalCompare 定位为一款 **Windows 原生、多会话、支持结构化数据比较、能够独立承担 Git 差异查看与冲突合并工作的桌面应用**。

推荐实施方案如下。

| 决策项 | 推荐方案 |
|---|---|
| 桌面框架 | WPF |
| 开发语言 | C# |
| 首版目标框架 | `net8.0-windows`，适配现有开发环境 |
| 正式维护版本 | .NET 10 LTS |
| 架构模式 | MVVM + 独立比较引擎 + 文件访问抽象 |
| 文本编辑器 | AvalonEdit |
| 行级比较 | Patience + Myers 混合算法 |
| 行内比较 | Token Diff + 字符级 Diff |
| 三方合并 | 基于共同祖先的 Diff3 |
| 文件夹比较 | 分层枚举、并发内容校验、增量刷新 |
| 表格比较 | CSV/TSV 解析、复合主键对齐、字段级差异 |
| 二进制比较 | 分块读取、字节对齐、虚拟化 Hex 视图 |
| 图片比较 | 像素差异图、容差、叠加、卷帘 |
| 配置持久化 | JSON |
| Git 集成 | 独立 EXE + 命令行参数 + 等待及退出码协议 |
| 报告导出 | 自包含 HTML、JSON、统一 Diff |
| 首版发布 | Windows x64，免安装目录包 |
| 网络依赖 | 核心比较过程完全离线 |

微软公布的 .NET 8 支持期已于 **2026 年 11 月 10 日**结束。.NET 10 LTS 支持至 2028 年 11 月 14 日。因此，现有 .NET 8 SDK 适合作为首版可编译基线，正式发布前应升级到 .NET 10 LTS。[微软 .NET 生命周期](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)

## 1.2 Beyond Compare 的核心竞争力

Beyond Compare 的优势可以归纳为五点。

1. **统一的比较工作流**  
   在同一个窗口中完成目录筛选、文件定位、差异阅读、修改、保存和继续审查。

2. **可复用的比较规则**  
   可以为源代码、配置表、日志、发布目录分别保存比较方式。

3. **优秀的差异定位效率**  
   差异缩略图、同步滚动、差异块跳转、双向复制共同降低审查成本。

4. **丰富的文件类型支持**  
   文本、表格、图片、二进制、压缩包可以采用不同的比较方式。

5. **足够成熟的文件操作能力**  
   比较结果可以直接用于编辑、合并、复制、同步和报告输出。

LocalCompare 应优先实现这五项能力中使用频率最高的部分，再逐步扩展其他比较类型。

## 1.3 自研的价值判断

Beyond Compare 官方当前公布的单用户价格为 Standard 35 美元、Pro 70 美元，采用一次性购买授权。[官方价格](https://www.scootersoftware.com/shop/pricing)

单纯为了节省软件授权费而重做全部能力，投入产出比有限。

自研的主要价值集中在现有通用工具无法充分满足的业务需求。

| 自研方向 | 实际价值 |
|---|---|
| 游戏配置表按 ID 比较 | 避免排序变化造成大量无效差异 |
| 复合主键及重复键检测 | 提前发现配置覆盖、重复 ID 等问题 |
| 中文编码兼容 | 处理 UTF-8、GBK、GB18030、UTF-16 等混合环境 |
| 配置字段语义 | 支持奖励列表、数值容差、JSON 字段等专用规则 |
| 外部工作流集成 | 将人工差异审查无缝接入 Git / 自动化冲突处理流程 |
| 本地自动化 | 供脚本、开发工具和 AI Agent 调用比较引擎 |
| 可复现报告 | 输出结构化差异和审查证据 |
| 目录同步保护 | 对高风险修改提供预览、确认及恢复能力 |

**建议首版重点解决文本、目录、配置表和 Git 合并四个工作场景。**

---

# 2. 主流文件对比工具横向对比

## 2.1 调研方法与证据范围

本报告主要依据厂商官方网站、用户手册、公开源码与 Git 官方文档进行梳理与核对。

性能信息区分以下三类。

- **官方限制**：厂商明确公布的容量、算法和功能限制。
- **实现依据**：可以通过公开源码或配置参数确认的行为。
- **设计目标**：为 LocalCompare 提出的性能目标，需要通过后续基准测试验收。

本次未逐个安装全部竞品，因此不提供缺乏统一测试条件的性能排名。

## 2.2 产品定位、平台及授权

| 产品 | Windows | macOS | Linux | 授权模式 | 主要定位 |
|---|:---:|:---:|:---:|---|---|
| **Beyond Compare 5** | ✓ | ✓ | ✓ | 商业买断，Standard / Pro | 综合文件比较、合并、同步 |
| **WinMerge** | ✓ | — | — | GPL-2.0-or-later | Windows 开源综合比较工具 |
| **Meld** | ✓ | △ | ✓ | GPL-2.0-or-later | 开源代码比较与三方合并 |
| **KDiff3** | ✓ | ✓ | ✓ | GPL-2.0-or-later | 三方比较、自动合并 |
| **Araxis Merge** | ✓ | ✓ | — | 商业买断，Standard / Professional | 专业代码审查、合并 |
| **Kaleidoscope** | — | ✓ | — | 商业订阅 | macOS 高质量差异审查 |
| **ExamDiff Pro** | ✓ | — | — | 商业买断，Standard / Master | Windows 专业文件比较 |
| **DeltaWalker Classic** | ✓ | ✓ | ✓ | Free / Pro / Oro | 跨平台文件比较与同步 |
| **P4Merge** | ✓ | ✓ | ✓ | 免费使用，Perforce 提供 | 版本控制冲突合并 |
| **VS Code Diff** | ✓ | ✓ | ✓ | 微软发行版免费，Code-OSS 为 MIT | 编辑器内置代码比较 |
| **GitLens** | ✓ | ✓ | ✓ | Community 免费，Pro 商业授权 | Git 历史追踪与版本比较 |
| **JetBrains Diff** | ✓ | ✓ | ✓ | 随 IDE 提供，具体授权依产品 | IDE 内置比较与合并 |

Meld 的 macOS 构建目前属于半官方支持。JetBrains 以 IntelliJ IDEA 为代表，其核心功能免费，高级功能采用 Ultimate 订阅模式。[Meld 官方说明](https://meldmerge.org/) · [IntelliJ IDEA 安装与授权](https://www.jetbrains.com/help/idea/installation-guide.html) · [GitLens 授权](https://help.gitkraken.com/gitlens/gitlens-community-vs-gitlens-pro/)

## 2.3 核心比较模式矩阵

符号说明：

- **●** 原生专用支持
- **◐** 有限支持、依赖版本或特定环境
- **扩** 通过插件、转换器或外部工具实现
- **—** 本次未确认具有相应的专用能力

| 产品 | 文本 | 文件夹 | 三方合并 | 表格数据 | Hex | 图片 | 归档 |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| **Beyond Compare 5** | ● | ● | ● Pro | ● | ● | ● | ● |
| **WinMerge** | ● | ● | ● | ● | ● | ● | 扩 |
| **Meld** | ● | ● | ● | — | — | — | — |
| **KDiff3** | ● | ● | ● | — | — | — | ◐ |
| **Araxis Merge** | ● | ● | ● Pro | 扩 | ● | ● | ◐ |
| **Kaleidoscope** | ● | ● | ● | — | 扩 | ● | 扩 |
| **ExamDiff Pro** | ● | ● | ● Master | ● Master | ● | — | 扩 |
| **DeltaWalker** | ● | ● | ● Pro | 扩 | ● | ● | ● |
| **P4Merge** | ● | ◐ | ● | — | — | ● | — |
| **VS Code Diff** | ● | 扩 | ● | 扩 | 扩 | ◐ | 扩 |
| **GitLens** | ◐ | ◐ | ◐ | — | — | — | — |
| **JetBrains Diff** | ● | ● | ● | ◐ | 扩 | ◐ | ◐ |
| **LocalCompare 目标** | ● | ● | ● | ● | ● | ● | ● |

需要特别注意几项能力之间的区别。

- 能够判断两个二进制文件是否相同，不一定具备十六进制差异编辑器。
- 能够将 Excel 提取为文本，不一定具备按键列进行表格对齐的能力。
- 能够比较三个输入文件，不一定具备独立合并输出区及冲突管理能力。
- 能够将 CSV 显示为表格，不一定支持主键、重复键、数值容差和字段级同步。
- 能够打开压缩包，不一定允许修改压缩包内部的文件。

以上矩阵以各产品公开能力为准。部分专有格式和第三方插件的具体效果需要安装后验证。

## 2.4 算法、性能与大文件表现

| 产品 | 比较算法或实现特征 | 性能与大文件表现 |
|---|---|---|
| Beyond Compare 5 | Standard、Myers、Patience、无对齐模式 | Standard 支持渐进显示，官方文本上限 500 MB，Hex 上限 700 MB |
| WinMerge | Default、Minimal、Patience、Histogram 等 | 目录比较可按文件大小自动切换比较方式，支持多线程 |
| Meld | Myers 系列实现 | 目录启用文本过滤时可能将整个文本文件加载到内存 |
| KDiff3 | Myers O(ND) 基础算法及启发式优化 | 支持更深入的配对计算，复杂大文件耗时增加 |
| Araxis Merge | 相似行配对、复杂度阈值控制 | 官方列举 100 MB 以上文件场景，复杂块可降级计算 |
| Kaleidoscope | 专有比较算法 | 7.1 重构布局与渲染，官方展示超过 30 万行的文件比较 |
| ExamDiff Pro | 改进 Myers、Minimal、Patience、Histogram | 多算法可选，文件容量主要受资源和差异复杂度制约 |
| DeltaWalker | 专有算法、目录分级比较 | 目录大文本可切换为逐字节比较 |
| P4Merge | 专有文本与图片比较 | 未查到统一的官方大文件容量保证 |
| VS Code Diff | 动态规划、Myers、启发式优化、WASM 实现 | 当前源码中默认计算时限 5 秒，文件大小设置为 50 MB，可调整 |
| GitLens | Git 数据查询及宿主编辑器比较 | 大仓库性能受 Git 查询、提交历史和文件数量影响 |
| JetBrains Diff | Myers、Patience 回退与其他优化 | 存在复杂度保护及大文件降级机制 |

主要依据：

- [Beyond Compare 算法设置](https://www.scootersoftware.com/v5help/sessiontextalignment.html) · [官方容量限制](https://www.scootersoftware.com/kb/maxfilev3)
- [WinMerge 比较配置](https://manual.winmerge.org/en/Configuration.html) · [默认阈值源码](https://raw.githubusercontent.com/WinMerge/winmerge/master/Src/OptionsInit.cpp)
- [Meld 比较源码](https://sources.debian.org/src/meld/3.22.0-2/meld/matchers/myers.py) · [Meld 内存限制](https://meldmerge.org/help/preferences.html)
- [KDiff3 核心算法](https://raw.githubusercontent.com/KDE/kdiff3/master/src/gnudiff_analyze.cpp) · [高级选项](https://docs.kde.org/stable_kf6/en/kdiff3/kdiff3/options.html)
- [Araxis 行配对算法](https://www.araxis.com/merge/windows/dialog-options-text-comparisons-line-pairing-advanced.en)
- [Kaleidoscope 7.1 性能说明](https://kaleidoscope.app/blog/2026/11/19/kaleidoscope-7-1-colors-and-performance)
- [ExamDiff Pro 算法说明](https://www.prestosoft.com/ps.asp?page=htmlhelp/edp/compare_advanced_options)
- [DeltaWalker 目录比较设置](https://deltawalker.com/preferences/folder-comparisons)
- [VS Code 比较算法源码](https://github.com/microsoft/vscode/blob/main/src/vs/editor/common/diff/defaultLinesDiffComputer/defaultLinesDiffComputer.ts) · [默认配置](https://github.com/microsoft/vscode/blob/main/src/vs/editor/common/config/diffEditor.ts) · [WASM 算法更新](https://code.visualstudio.com/updates/v1_148)
- [JetBrains Diff 源码](https://raw.githubusercontent.com/JetBrains/intellij-community/master/platform/util/diff/src/com/intellij/util/diff/Diff.kt)

这里有一个重要的工程结论。**大文件性能由数据加载、对齐、行内计算、编辑器布局和屏幕绘制共同决定。**

单独更换 Diff 算法，无法解决大量 WPF 控件、全文字符串复制或同步 UI 计算造成的卡顿。

## 2.5 Git 与 TortoiseGit 集成能力

主流 Git for Windows 发行版已内置以下工具的适配脚本。

```text
araxis
bc
deltawalker
examdiff
kdiff3
meld
p4merge
vscode
winmerge
```

| 产品 | Git difftool | Git mergetool | TortoiseGit | 集成特点 |
|---|---|---|---|---|
| Beyond Compare | 内置适配 | 内置适配 | 官方参数示例 | 集成成熟，支持等待 |
| WinMerge | 内置适配 | 内置适配 | 官方参数示例 | 可通过输出路径启用合并结果区 |
| Meld | 内置适配 | 内置适配 | 自定义外部参数 | 支持自动合并参数 |
| KDiff3 | 内置适配 | 内置适配 | 官方参数示例 | 擅长自动处理非冲突修改 |
| Araxis Merge | 内置适配 | 内置适配 | 官方参数示例 | 支持 `-wait` |
| Kaleidoscope | `ksdiff` | `ksdiff` | 不适用 | macOS 原生集成 |
| ExamDiff Pro | 内置适配 | Master | 支持外部调用 | 支持目录 Diff |
| DeltaWalker | 内置适配 | 内置适配 | 可配置，需联调 | 注意不同版本的退出码行为 |
| P4Merge | 内置适配 | 内置适配 | 官方参数示例 | 四文件参数顺序较特殊 |
| VS Code | 内置适配 | 内置适配 | 可自定义调用 | `--wait`、`--diff`、`--merge` |
| GitLens | 宿主 Git 集成 | 宿主合并编辑器 | 无独立程序 | 强于历史追踪 |
| JetBrains | 自定义 CLI | 自定义 CLI | 可自定义调用 | 依赖对应 IDE 启动器 |

参考 [Git difftool 官方文档](https://git-scm.com/docs/git-difftool)、[Git mergetool 官方文档](https://git-scm.com/docs/git-mergetool) 和 [TortoiseGit 外部程序设置](https://tortoisegit.org/docs/tortoisegit/tgit-dug-settings.html)。

---

# 3. 代表性产品深度分析

## 3.1 Beyond Compare 5

**定位：综合能力标杆。**

Beyond Compare 5 的最大优势在于多个专用比较模块之间形成了完整工作流。

用户可以先比较两个项目目录，缩小到发生变化的文件，再根据文件类型进入文本、图片或表格比较。完成修改后直接返回上级目录，继续审查其他文件。

### 核心优势

- 标签页及会话管理成熟。
- 文件夹、文件比较无缝切换。
- 双侧编辑与差异块复制操作高效。
- 可按语言和文件格式定义重要差异。
- 专用表格比较能力突出。
- 支持本地文件、压缩包和远程资源。
- 命令行、脚本及报告导出能力全面。

### 主要不足

- 部分高级功能需要 Pro 授权。
- 高级规则分散在程序设置、会话设置和文件格式设置中。
- 超大文本和二进制文件仍存在明确容量边界。
- 特定业务数据结构需要额外转换或自定义规则。
- 表格比较无法直接承担复杂 Excel 工作簿的完整语义审查。

### LocalCompare 应借鉴

会话体系、父子会话、目录比较、差异导航、双向操作和持久化规则。

[官方功能矩阵](https://www.scootersoftware.com/kb/feature_compare) · [Standard 与 Pro 区别](https://www.scootersoftware.com/kb/editions)

---

## 3.2 WinMerge

**定位：Windows 环境下最值得研究的开源综合比较工具。**

WinMerge 已经具备相当全面的比较能力，包括文本、三方比较、目录、表格、图片和 Hex 编辑。

当前版本的用户手册还明确描述了独立 Merge Result 窗格，可通过输出文件路径和相应设置启用。

### 核心优势

- 开源免费。
- Windows 集成成熟。
- 支持多种 Diff 算法。
- 支持 CSV/TSV 表格显示。
- 图片支持差异标记和 Alpha 叠加。
- Hex 模式支持编辑。
- 插件体系丰富。

### 性能机制

其公开源码中，目录比较的默认阈值包括：

| 配置 | 默认值 |
|---|---:|
| Quick Contents 切换阈值 | 4 MiB |
| Binary Contents 切换阈值 | 64 MiB |
| 比较线程数 | 根据处理器数量初始化 |

这些数值表示比较方式的切换阈值，并非文件打开上限。

当目录比较为了节省时间使用快速模式，而文件打开后使用完整规则比较时，两处结论可能不同。

### 主要不足

- Windows 平台为主。
- 部分高级能力依赖插件。
- 表格语义比较能力与 Beyond Compare 仍有差异。
- 功能较多，部分设置入口复杂。

### LocalCompare 应借鉴

- 多算法选择。
- 大文件自动降级。
- 目录比较线程调度。
- 开放的文件类型扩展机制。
- 合并结果区设计。

[WinMerge 官方网站](https://winmerge.org/) · [文本合并说明](https://manual.winmerge.org/en/Compare_files.html) · [表格比较](https://manual.winmerge.org/en/Compare_table.html) · [图片比较](https://manual.winmerge.org/en/Compare_images.html) · [快速比较差异说明](https://manual.winmerge.org/en/Faq.html)

---

## 3.3 Meld

**定位：轻量、易于理解的代码及目录比较工具。**

Meld 同时提供文本比较、目录比较和版本控制视图。

其交互设计值得重点研究，尤其是差异块连接区域和方向明确的采纳操作。

### 核心优势

- 开源、跨平台。
- 双方和三方文本比较。
- 支持目录比较和三方目录视图。
- 视觉结构简洁。
- 支持 Git、SVN 等版本控制系统。

### 主要不足

- 缺少丰富的专用文件格式比较视图。
- 超大文本启用过滤规则时可能产生较高内存占用。
- Windows 环境的原生体验及扩展能力有限。

### LocalCompare 应借鉴

差异块连接线、轻量化工具栏、三方输入文件之间的视觉关联。

[Meld 官方网站](https://meldmerge.org/) · [使用手册](https://meldmerge.org/help/)

---

## 3.4 KDiff3

**定位：三方自动合并的重点参考对象。**

KDiff3 将输入文件和合并结果明确分离。在自动合并后，用户主要处理程序无法确定的冲突。

### 核心优势

- 共同祖先三方合并。
- 自动处理非冲突修改。
- 可手动指定对齐位置。
- 支持目录合并。
- 提供更深入的差异搜索选项。
- 开源、跨平台。

### 主要不足

- 界面布局和操作方式偏传统。
- 高级选项具有一定学习成本。
- 针对复杂大文件启用深度计算时，耗时可能明显上升。
- 专用图片、表格和 Hex 比较能力有限。

### LocalCompare 应借鉴

- 合并输出独立建模。
- 冲突区块状态管理。
- 自动合并优先。
- 单独跳转未解决冲突。
- 合并结果的来源标识。

[KDiff3 官方介绍](https://apps.kde.org/kdiff3/) · [Git 集成](https://docs.kde.org/stable_kf6/en/kdiff3/kdiff3/git.html)

---

## 3.5 Araxis Merge

**定位：高质量专业代码比较与合并工具。**

Araxis Merge 在专业代码审查、相似行配对、合并和报告方面具有明显优势。

### 值得研究的算法设计

Araxis 将一个较大的替换块继续拆解为可能对应的修改行。

例如：

```diff
- totalPrice = price * count;
- totalTax = totalPrice * taxRate;
+ finalPrice = price * quantity;
+ totalTax = finalPrice * taxRate;
```

直接按删除和插入处理，会把整个区域标记为删除和新增。

相似行配对能够保留两行之间的对应关系，仅突出变量名称的修改。

Araxis 官方说明中，大块最优行配对的计算成本与左右候选行数乘积相关。当复杂度超过阈值时，程序切换到更高效的配对方式。

### 核心优势

- 专业三方文件及文件夹合并。
- 相似行配对。
- 图片像素级比较。
- 二进制比较。
- HTML 审查报告和注释。
- Windows 和 macOS 共用授权。

### 主要不足

- 商业授权成本较高。
- 三方合并需要 Professional。
- Excel 等数据主要通过提取和转换处理。
- 归档比较存在平台差异。

### LocalCompare 应借鉴

**差异块内部的相似行二次对齐，以及按计算复杂度进行降级的机制。**

[Araxis 功能矩阵](https://www.araxis.com/merge/features.en) · [相似行配对机制](https://www.araxis.com/merge/windows/dialog-options-text-comparisons-line-pairing-advanced.en)

---

## 3.6 Kaleidoscope

**定位：差异审查视觉设计与交互体验标杆。**

Kaleidoscope 主要面向 macOS 用户，突出代码、图片、文件夹以及 Git 历史审查体验。

### 核心优势

- 差异颜色和编辑主题统一。
- 图片审查体验优秀。
- 版本历史与差异查看结合紧密。
- 目录比较支持定向复制。
- 最新版本重点优化大文件布局和滚动性能。

官方 7.1 更新说明展示了超过 30 万行文本的比较场景，但该示例不能直接作为稳定性能上限。

### 主要不足

- 仅支持 macOS。
- 采用订阅模式。
- 二进制和部分归档比较需要借助外部转换流程。

### LocalCompare 应借鉴

- 高信息密度下保持视觉清晰。
- 差异背景色与行内色分级。
- 全局配色一致。
- 大文件折叠与虚拟化渲染。
- 图片切换、叠加和审查体验。

[Kaleidoscope 官方网站](https://kaleidoscope.app/) · [版本与授权](https://kaleidoscope.app/help) · [7.1 性能更新](https://kaleidoscope.app/blog/2026/11/19/kaleidoscope-7-1-colors-and-performance)

---

## 3.7 ExamDiff Pro

**定位：Windows 上算法选择丰富的专业比较工具。**

### 核心优势

- 多种比较算法。
- 移动区块识别。
- 相似行对齐。
- 目录同步。
- Master 版本支持三方合并及专用表格比较。
- CSV/TSV 支持多列排序、跳过表头和忽略指定列。

其 Classic 算法源自对 Myers 的改进，同时提供 Myers、Minimal、Patience、Histogram 等策略。

### 主要不足

- Windows 平台限定。
- 表格比较和合并需要高级版本。
- 部分文档及压缩包通过插件转换。
- 缺少专用图片比较能力。

### LocalCompare 应借鉴

提供可切换的比较算法，同时保留一个适合绝大多数场景的自动选择模式。

[官方功能对照](https://www.prestosoft.com/edp_vs_beyond_compare.asp) · [CSV 对比教程](https://www.prestosoft.com/edp_tutorial_tables.asp) · [Git 接入](https://www.prestosoft.com/edp_tutorial_git.asp)

---

## 3.8 DeltaWalker

**定位：多平台综合比较与目录同步工具。**

DeltaWalker Classic 当前提供免费、Pro 和 Oro 三种授权层级。免费版可以进行基础文件、目录和二进制比较，三方比较、自动合并、脚本等功能属于付费版本。

### 核心优势

- 跨平台。
- 图片和二进制比较。
- 归档内容浏览。
- 目录比较支持根据文件大小切换检查方式。
- 高级版本支持脚本自动化。

### 主要不足

- 归档文件按只读方式打开。
- Office 文档提取后的内容无法直接写回原格式。
- 自动化和三方合并依赖付费授权。

### LocalCompare 应借鉴

文件类型自动识别、比较视图切换、读取和保存能力明确区分。

[授权说明](https://www.deltawalker.com/purchase/new) · [二进制比较](https://www.deltawalker.com/compare-files/binary-comparison) · [归档比较](https://www.deltawalker.com/compare-files/archive-comparison) · [Office 文档比较](https://www.deltawalker.com/compare-files/office-pdf-documents)

---

## 3.9 P4Merge

**定位：面向版本控制的冲突解决工具。**

### 核心优势

- 免费使用。
- 三方输入加独立结果区。
- 图片比较与叠加。
- 支持在版本控制系统中作为外部工具调用。
- 合并内容和来源关系清晰。

### 主要不足

- 产品重心集中在版本控制流程。
- 官方目录比较介绍主要针对 P4 环境。
- 通用结构化配置表和 Hex 比较能力有限。

### LocalCompare 应借鉴

四区域合并布局和输入文件来源颜色标记。

[P4 Merge 官方介绍](https://www.perforce.com/products/p4/p4-merge) · [P4Merge 使用文档](https://help.perforce.com/helix-core/server-apps/p4merge/current/Content/P4Merge/diff-merge.p4merge.html)

---

## 3.10 VS Code、GitLens 与 JetBrains Diff

这三类产品代表了编辑器内置差异审查的发展方向。

### VS Code Diff

值得重点研究其公开的比较引擎。

在 TypeScript 实现中，可以看到动态规划、Myers、差异区块优化、移动文本分析和计算超时机制。较新的版本还引入了 Rust 编译为 WebAssembly 的比较实现。

优点集中在：

- 编辑器内直接查看和修改差异。
- 行内与并排布局切换。
- 折叠未修改区域。
- Git 冲突解决。
- 可配置计算时限。
- 丰富的扩展生态。

局限主要是通用目录同步和专用数据比较需要额外扩展。

[VS Code Diff 源码](https://github.com/microsoft/vscode/blob/main/src/vs/editor/common/diff/defaultLinesDiffComputer/defaultLinesDiffComputer.ts) · [合并编辑器](https://code.visualstudio.com/docs/sourcecontrol/merge-conflicts)

### GitLens

GitLens 的核心价值是回答：

- 某一行由谁修改。
- 某个文件经历过哪些版本。
- 两个分支之间增加了什么。
- 当前修改与历史提交有什么差异。

它能够提供提交历史、文件历史、分支比较和修改来源信息，具体文本 Diff 通常仍由宿主编辑器完成。

LocalCompare 后续可以提供类似的文件历史入口，但首版无需承担完整 Git 客户端职责。

[GitLens 功能文档](https://help.gitkraken.com/gitlens/gitlens-docs-home/)

### JetBrains Diff

JetBrains 的优势集中在代码语义环境和合并操作。

- 支持双文件、三文件及目录比较。
- 支持自动采纳无冲突变化。
- 支持比较剪贴板、局部文本和历史文件。
- 提供命令行 Diff 和 Merge。
- 底层实现包含 Myers 和 Patience 回退策略。

值得借鉴的是对复杂差异的处理方式，以及编辑、比较和版本控制操作之间的关联。

[JetBrains 文件与目录比较](https://www.jetbrains.com/help/idea/comparing-files-and-folders.html) · [冲突解决](https://www.jetbrains.com/help/idea/resolve-conflicts.html) · [Diff 算法源码](https://raw.githubusercontent.com/JetBrains/intellij-community/master/platform/util/diff/src/com/intellij/util/diff/Diff.kt)

---

## 3.11 竞品研究优先级

| 优先级 | 产品 | 重点研究内容 |
|---|---|---|
| P0 | Beyond Compare | 整体工作流、会话、目录、表格、交互 |
| P0 | WinMerge | Windows 工程实现、多格式、性能降级 |
| P0 | KDiff3 | Diff3、冲突状态及自动合并 |
| P0 | VS Code | 文本算法、编辑器、超时机制 |
| P1 | Araxis Merge | 相似行配对、专业报告 |
| P1 | Meld | 差异块连接和简洁交互 |
| P1 | Kaleidoscope | 视觉设计、图片审查 |
| P1 | JetBrains | 编辑与合并工作流 |
| P2 | ExamDiff Pro | 多算法和表格排序 |
| P2 | DeltaWalker | 多平台抽象、格式转换 |
| P2 | P4Merge | 四窗格及来源标记 |
| P2 | GitLens | Git 历史审查 |

---

# 4. Beyond Compare 5 核心能力拆解

根据官方发布页，本次调研对应版本为 Beyond Compare 5.2.8，2026 年 11 月 10 日发布。[官方版本页](https://www.scootersoftware.com/download)

## 4.1 完整能力体系

```mermaid
flowchart TD
    A[Beyond Compare 5] --> B[会话与工作区]
    A --> C[文件比较]
    A --> D[文件夹操作]
    A --> E[外部资源]
    A --> F[自动化与集成]

    B --> B1[Home]
    B --> B2[最近与命名会话]
    B --> B3[多窗口与标签页]
    B --> B4[比较规则与文件格式]

    C --> C1[文本比较]
    C --> C2[文本合并]
    C --> C3[表格比较]
    C --> C4[Hex 比较]
    C --> C5[图片比较]
    C --> C6[注册表与版本信息]
    C --> C7[媒体元数据与补丁]

    D --> D1[文件夹比较]
    D --> D2[文件夹同步]
    D --> D3[文件夹合并]
    D --> D4[目录快照]
    D --> D5[过滤与批量操作]

    E --> E1[压缩包]
    E --> E2[FTP 与 SFTP]
    E --> E3[WebDAV 与云存储]
    E --> E4[远程版本库]

    F --> F1[Git 与版本控制]
    F --> F2[命令行]
    F --> F3[脚本]
    F --> F4[HTML 报告]
```

其中高级版本的重要能力边界如下。

| 功能 | Standard | Pro |
|---|:---:|:---:|
| 文本比较与双向复制 | ✓ | ✓ |
| 文件夹比较 | ✓ | ✓ |
| 文件夹同步 | ✓ | ✓ |
| 表格比较 | ✓ | ✓ |
| Hex 比较 | ✓ | ✓ |
| 图片比较 | ✓ | ✓ |
| 报告输出 | ✓ | ✓ |
| 命令行和脚本 | ✓ | ✓ |
| 独立文本合并会话 | — | ✓ |
| 三方文件夹合并 | — | ✓ |
| 高级文本替换规则 | — | ✓ |
| 自定义文件夹对齐规则 | — | ✓ |
| Windows 注册表比较 | — | ✓ |
| 内置 SFTP、FTPS | — | ✓ |
| WebDAV、部分云存储 | — | ✓ |

具体平台限制以 [官方版本差异](https://www.scootersoftware.com/kb/editions) 为准。

---

## 4.2 会话体系

### 4.2.1 Home 启动页

Home 集中了日常比较任务的入口。

- 新建文件夹比较。
- 新建文本比较。
- 新建合并。
- 新建表格、图片或 Hex 比较。
- 打开最近会话。
- 打开已保存会话。
- 搜索和管理会话。
- 拖入文件或文件夹。

这使用户不需要在每次启动时重复填写路径和比较规则。

[Home 官方说明](https://www.scootersoftware.com/v5help/viewhome.html)

### 4.2.2 会话、规则和工作区

Beyond Compare 将三个概念分别管理。

| 概念 | 保存内容 |
|---|---|
| Session | 文件路径、比较类型、当前规则 |
| File Format | 编码、语法、文件识别和转换方式 |
| Workspace | 多个窗口、标签页及打开会话的组织关系 |

例如可以分别维护：

```text
项目目录比较
    左侧    E:\Project\release
    右侧    E:\Project\patch
    排除    .git、bin、obj、日志

配置表审查
    文件类型    CSV
    主键        id
    编码        UTF-8
    忽略列      更新时间

日志比较
    忽略内容    时间戳、线程编号
    显示模式    仅差异及上下文
```

最近会话自动保存，命名会话可长期保留，还可以锁定以防止误修改。

[会话管理](https://www.scootersoftware.com/v5help/managing_sessions.html) · [会话与工作区](https://www.scootersoftware.com/v5help/using_bc.html)

### 4.2.3 多标签页及路径栏

关键体验包括：

- 同时打开多个比较任务。
- 标签页在窗口间移动。
- 快速交换左右文件。
- 选择父目录进行比较。
- 重新加载或重新比较。
- 从文件夹比较打开子会话。

### 4.2.4 对 LocalCompare 的启示

每个标签页应该对应独立的 `CompareSession`，拥有独立的路径、规则、文档、比较结果、编辑状态及取消令牌。

切换标签页不能触发完整重新比较。

---

## 4.3 文件夹比较

### 4.3.1 并排树形结构

典型布局如下。

```text
┌──────────────────────────────────────────────────────────────────┐
│ E:\Project\release             ⇄             E:\Project\patch     │
├──────────────────────────────────────────────────────────────────┤
│ 全部   差异   相同   仅左侧   仅右侧               过滤    刷新  │
├───────────────────────────────┬────┬─────────────────────────────┤
│ 名称          大小     时间   │状态│ 名称          大小    时间  │
├───────────────────────────────┼────┼─────────────────────────────┤
│ ▼ config                      │ ≠  │ ▼ config                    │
│   ├─ item.csv   32 KB         │ ≠  │   ├─ item.csv   33 KB       │
│   ├─ hero.csv   12 KB         │ =  │   ├─ hero.csv   12 KB       │
│   └─ old.csv     5 KB         │ →  │                             │
│                               │ ←  │   └─ new.csv     6 KB       │
│ ▶ images                      │ ≠  │ ▶ images                    │
│ ▶ scripts                     │ =  │ ▶ scripts                   │
└───────────────────────────────┴────┴─────────────────────────────┘
```

关键工程点在于两侧共享逻辑行。即使某侧缺失文件，也保留对应的空白位置，从而保证目录阅读关系稳定。

### 4.3.2 比较规则

| 比较方式 | 工作原理 | 性能 | 适用场景 |
|---|---|---|---|
| 时间戳 | 比较最后修改时间 | 极快 | 快速筛选近期变化 |
| 文件大小 | 比较字节长度 | 极快 | 识别明显变化 |
| 时间戳 + 大小 | 联合快速判断 | 极快 | 日常目录扫描 |
| CRC32 | 计算校验值 | 中等 | 快照、文件校验 |
| 二进制比较 | 逐字节读取比较 | 取决于 I/O | 确认内容完全一致 |
| 基于规则比较 | 根据文件格式解析内容 | 较慢 | 忽略空白、注释等差异 |
| 版本信息比较 | 比较 EXE、DLL 等版本字段 | 较快 | Windows 发布目录 |

Beyond Compare 可以先执行快速测试，再根据设置决定是否继续检查内容。

需要注意，若启用了快速测试相同即跳过内容比较，同时间戳、同大小但实际内容不同的文件可能漏检。

[文件夹比较规则](https://www.scootersoftware.com/v5help/sessiondircomparison.html)

### 4.3.3 文件状态设计

Beyond Compare 使用颜色标记新旧、缺失和内容差异。

| 传统状态 | 常见颜色 |
|---|---|
| 相同 | 黑色或默认文字色 |
| 较新或不同 | 红色 |
| 较旧 | 灰色 |
| 单侧存在 | 紫色 |
| 被临时取消过滤的内容 | 青绿色 |

[官方目录显示说明](https://www.scootersoftware.com/v5help/dir_understanding_the_display.html)

LocalCompare 应在此基础上提供更明确的状态。

```csharp
public enum EntryState
{
    Pending,
    MetadataMatch,
    BinaryEqual,
    RulesEqual,
    Different,
    LeftOnly,
    RightOnly,
    TypeConflict,
    Inaccessible,
    ChangedDuringScan,
    Failed
}
```

尤其要区分：

- 元数据相同。
- 二进制完全相同。
- 忽略规则后相同。
- 无法读取。
- 尚未比较。

对于需要严格审查的发布目录，只有完成内容验证后才能标记为已确认相同。

### 4.3.4 过滤体系

Beyond Compare 的过滤应分为三个层次。

| 层次 | 功能 |
|---|---|
| 文件过滤 | 控制参与比较的文件及文件夹 |
| 状态过滤 | 控制显示相同、不同、单侧存在等结果 |
| 目录显示过滤 | 控制父目录、空目录及目录结构展示 |

常见筛选模式：

```text
All             全部
Diffs           有差异
Same            相同
Left Orphans    仅左侧
Right Orphans   仅右侧
Left Newer      左侧较新
Right Newer     右侧较新
```

Beyond Compare 支持通配符及排除规则，例如：

```text
*.csv;*.xlsx;-*.bak
```

文件夹复制、移动及删除默认可能受到当前过滤条件影响。

LocalCompare 的批量操作预览必须明确列出实际参与操作的文件，避免隐藏项造成误判。

[过滤机制](https://www.scootersoftware.com/v5help/dir_filtering_the_view.html)

### 4.3.5 单向与双向同步

| 操作 | 行为 | 风险 |
|---|---|---|
| Update Right | 左侧较新及左侧独有文件复制到右侧 | 中 |
| Update Left | 右侧较新及右侧独有文件复制到左侧 | 中 |
| Update Both | 双向复制较新及单侧独有文件 | 中高 |
| Mirror to Right | 使右侧与左侧一致，删除右侧独有内容 | 高 |
| Mirror to Left | 使左侧与右侧一致，删除左侧独有内容 | 高 |

[官方同步说明](https://www.scootersoftware.com/v5help/dir_sync_how_to_sync.html)

双向更新需要特别注意删除语义。

假设用户主动删除了左侧文件，而右侧仍然存在该文件。仅根据当前目录状态判断，程序无法确定用户希望传播删除操作，还是希望恢复缺失的文件。

完整版若要实现可靠的双向同步，需要保存上次成功同步后的状态快照。

### 4.3.6 父子会话

```mermaid
flowchart LR
    A[文件夹比较] --> B{文件类型}
    B -->|源代码| C[文本比较]
    B -->|CSV TSV| D[表格比较]
    B -->|PNG JPG| E[图片比较]
    B -->|二进制| F[Hex 比较]
    B -->|ZIP| G[归档目录比较]

    C --> H[保存或关闭]
    D --> H
    E --> H
    F --> H
    G --> H

    H --> I[更新父目录状态]
    I --> J[下一组有差异文件]
```

这是 LocalCompare 首版需要实现的关键流程之一。

---

## 4.4 文本比较

### 4.4.1 多级差异模型

成熟的文本比较至少包含三个层次。

| 层次 | 表达内容 |
|---|---|
| 文件级 | 文件是否存在差异 |
| 行级 | 哪些行被新增、删除或修改 |
| 行内级 | 对应行内哪些字符发生变化 |

例如：

```diff
- reward_count = 100
+ reward_count = 150
```

行级比较将其识别为修改。

行内比较仅需突出 `100` 与 `150` 中变化的部分。

### 4.4.2 BC5 实际支持的对齐算法

Beyond Compare 5 官方提供以下选择。

| 算法 | 特点 |
|---|---|
| Standard | 分段逐步缩小范围，允许提前显示部分结果 |
| Myers O(ND) | 求取较优的公共序列和编辑路径 |
| Patience Diff | 利用独特行作为对齐锚点 |
| Unaligned | 依照原始行位置直接比较 |

Myers 在部分大规模插入和重复文本中能提供更好的对齐结果，但 Beyond Compare 官方明确指出，其全局比较方式可能需要更长时间。

此外，BC5 还允许手动对齐指定行。

[官方对齐参数](https://www.scootersoftware.com/v5help/sessiontextalignment.html)

### 4.4.3 差异缩略图 Minimap

差异缩略图的核心功能包括：

- 显示整份文档的差异分布。
- 以矩形标记当前视口。
- 点击差异位置跳转。
- 区分新增、删除、修改和次要差异。
- 配合滚动同步更新。

Beyond Compare 的文本视图允许在左侧显示该缩略图。

[文本比较视图](https://www.scootersoftware.com/v5help/viewtext.html)

LocalCompare 应通过单个自绘控件完成绘制，避免为每一行创建独立的 WPF 图形对象。

### 4.4.4 快捷键与差异导航

需要纠正一个容易混淆的操作细节。

公开的 Beyond Compare 5 Windows 快捷键资料显示，文本比较中默认使用 `Ctrl+N / Ctrl+P` 跳转差异段，`F7` 用于手动对齐。用户可通过程序设置修改快捷键。

建议 LocalCompare 同时支持用户提出的 F7 导航习惯。

| 功能 | BC5 常见快捷键 | LocalCompare 推荐 |
|---|---|---|
| 下一差异块 | Ctrl+N | F7 / Ctrl+N |
| 上一差异块 | Ctrl+P | Shift+F7 / Ctrl+P |
| 下一个行内差异 | Ctrl+Shift+N | Ctrl+Shift+N |
| 上一个行内差异 | Ctrl+Shift+P | Ctrl+Shift+P |
| 复制到右侧 | Ctrl+R | Ctrl+R |
| 复制到左侧 | Ctrl+L | Ctrl+L |
| 只复制当前行到右侧 | Ctrl+Shift+R | Ctrl+Shift+R |
| 只复制当前行到左侧 | Ctrl+Shift+L | Ctrl+Shift+L |
| 下一组差异文件 | Ctrl+M | Ctrl+M |
| 上一组差异文件 | Ctrl+Shift+M | Ctrl+Shift+M |
| 保存 | Ctrl+S | Ctrl+S |
| 重新比较 | Ctrl+F5 | Ctrl+F5 |

以上 BC5 默认快捷键依据第三方快捷键汇总及官方命令说明核对。

特别需要防范的是，BC5 中部分组合键在文件夹比较和文本比较中的含义不同。例如目录的镜像操作具有删除目标侧独有文件的风险。LocalCompare 首版不建议为镜像操作分配默认快捷键。

[BC5 快捷键资料](https://defkey.com/beyond-compare-5-shortcuts) · [官方命令设置](https://www.scootersoftware.com/v5help/optionscommand.html) · [差异导航说明](https://www.scootersoftware.com/v5help/walking_through_differences.html)

### 4.4.5 左右复制与实时编辑

文本比较中的核心操作包括：

- 左侧差异块复制到右侧。
- 右侧差异块复制到左侧。
- 复制选中部分。
- 仅复制当前行。
- 鼠标点击中间箭头采纳。
- 编辑任一可写侧。
- 撤销、重做、保存。
- 编辑后自动重新计算差异。

需要区分三种复制语义。

| 原始差异 | 左侧复制到右侧的行为 |
|---|---|
| 左侧存在，右侧缺失 | 向右侧插入 |
| 左右均存在且不同 | 替换右侧对应内容 |
| 左侧缺失，右侧存在 | 删除右侧对应内容 |

因此，复制按钮内部实际需要生成一个编辑操作，明确其插入、删除或替换范围。

### 4.4.6 编码与换行符

建议支持：

| 分类 | 支持内容 |
|---|---|
| Unicode | UTF-8、UTF-8 BOM、UTF-16 LE/BE |
| 中文编码 | GBK、GB18030 |
| 其他编码 | 按需支持 Big5、Shift-JIS 等 |
| 换行符 | CRLF、LF、CR、混合换行 |
| 文件结尾 | 保留最后一行是否含换行符 |
| BOM | 保留原始 BOM 状态 |

文件保存时默认保持目标文件原编码、BOM 和换行规则。

### 4.4.7 重要差异与次要差异

这是 Beyond Compare 最值得借鉴的能力之一。

同一份文件可以同时包含业务内容变化、空白变化、注释变化及格式变化。

```diff
- int reward = 100;  // old
+ int reward = 150;  // new
```

若设置注释为次要差异：

- `100 → 150` 仍属于重要变化。
- `old → new` 属于次要变化。
- 用户可以仅隐藏次要差异。

建议规则模型：

```text
TextComparisonRules
├── IgnoreLeadingWhitespace
├── IgnoreTrailingWhitespace
├── IgnoreEmbeddedWhitespace
├── IgnoreCase
├── IgnoreLineEndings
├── IgnoreBlankLines
├── IgnoreComments
├── IgnoreEncoding
├── IgnoredRegexPatterns
└── LanguageGrammar
```

BC5 对行首、行中、行尾空白以及语法元素可分别定义重要性。[文本重要性设置](https://www.scootersoftware.com/v5help/sessiontextimportance.html)

注释识别应结合文件类型。直接用正则删除 `//` 后的所有内容，会误伤字符串中的网址和其他有效数据。

### 4.4.8 差异显示模式

| 模式 | 行为 |
|---|---|
| All | 显示全部内容 |
| Differences | 仅显示差异行 |
| Context | 显示差异及上下文 |
| Same | 显示相同行 |
| Minor | 显示次要差异 |
| Ignore Unimportant | 隐藏次要差异 |

LocalCompare 推荐默认使用完整视图，支持一键切换上下文模式，默认保留差异前后各 3 行。

隐藏区域显示为：

```text
──────────── 已折叠 186 行 ────────────
```

点击可以展开，展开不会影响源文档。

---

## 4.5 三方合并

### 4.5.1 四窗格布局

```text
┌────────────────────┬────────────────────┬────────────────────┐
│ LEFT / LOCAL       │ BASE               │ RIGHT / REMOTE     │
│ 我的修改           │ 共同祖先           │ 对方修改           │
├────────────────────┼────────────────────┼────────────────────┤
│ reward = 150       │ reward = 100       │ reward = 200       │
│                    │                    │                    │
├────────────────────┴────────────────────┴────────────────────┤
│ 采用左侧    采用基础    采用右侧    左后右    右后左           │
├──────────────────────────────────────────────────────────────┤
│ OUTPUT / MERGED                                              │
│                                                              │
│ reward = 150                                                 │
│                                                              │
├──────────────────────────────────────────────────────────────┤
│ 冲突 1 / 3                          上一处  下一处  保存结果  │
└──────────────────────────────────────────────────────────────┘
```

Beyond Compare 的三方输入窗格只读，输出窗格可编辑，并允许将输出区分离到另一个窗口。

需要注意，官方说明中原有输出文件内容不会参与合并计算，保存合并结果会覆盖原输出文件。因此 LocalCompare 必须增加输出文件变化检测。

[Text Merge 总览](https://www.scootersoftware.com/v5help/viewtextmerge.html)

### 4.5.2 自动合并决策

| Base | Left | Right | 自动处理 |
|---|---|---|---|
| A | A | A | 保留 A |
| A | B | A | 采用 B |
| A | A | C | 采用 C |
| A | B | B | 采用 B |
| A | B | C | 产生冲突 |
| 存在 | 删除 | 未修改 | 删除 |
| 存在 | 删除 | 修改 | 产生冲突 |
| 不存在 | 新增 B | 新增 B | 合并为一份 B |
| 不存在 | 新增 B | 新增 C | 产生冲突 |

实际运算需要基于共同祖先的编辑区间完成，不能直接把三份文件的相同行号放在一起比较。

Beyond Compare 会对相同位置或邻近位置的变化采取较保守的冲突识别方式，官方帮助提到两行范围内的不同修改也可能被划为冲突。

[官方自动合并规则](https://www.scootersoftware.com/v5help/using_text_merge.html)

### 4.5.3 冲突处理操作

| 操作 | 行为 |
|---|---|
| Take Left | 采用左侧 |
| Take Center | 恢复共同祖先 |
| Take Right | 采用右侧 |
| Take Left Then Right | 先左后右 |
| Take Right Then Left | 先右后左 |
| Manual Edit | 手工编辑 |
| Mark Resolved | 标记已经解决 |
| Next Conflict | 跳转下一处未解决冲突 |
| Show Conflicts | 仅显示冲突 |

[BC5 合并命令](https://www.scootersoftware.com/v5help/commandstextmerge.html)

### 4.5.4 合并状态管理

```csharp
public enum MergeResolution
{
    Unresolved,
    AutoAcceptedLeft,
    AutoAcceptedRight,
    AutoAcceptedBoth,
    AcceptedBase,
    AcceptedLeft,
    AcceptedRight,
    LeftThenRight,
    RightThenLeft,
    ManuallyResolved
}
```

每个冲突块都应保留来源、当前结果和解决状态，使撤销、重新选择和报告导出具备可靠依据。

---

## 4.6 表格与结构化数据比较

### 4.6.1 支持范围

Beyond Compare 5 原生 Table Compare 支持：

- CSV。
- Tab 分隔文件。
- 自定义分隔符。
- Excel 工作表。
- 多工作表 Excel 文件。
- HTML 表格。
- 多个 HTML 表格。
- 自定义列对齐。
- 数值、日期容差。

BC5 已原生支持多工作表比较。此前 BC3/4 仅能直接比较单工作表的限制不能继续套用到 BC5。

[多工作表支持](https://www.scootersoftware.com/kb/multisheetexcel) · [工作表对齐](https://www.scootersoftware.com/v5help/sessiontablesheets.html)

Excel 比较主要基于提取后的内容，仍需注意公式、格式、嵌入对象和原工作簿完整回写的限制。[表格转换说明](https://www.scootersoftware.com/v5help/formattableconversion.html)

### 4.6.2 键列对齐

左表：

| id | name | price |
|---:|---|---:|
| 1001 | 木材 | 10 |
| 1002 | 石材 | 20 |
| 1003 | 铁矿 | 30 |

右表：

| id | name | price |
|---:|---|---:|
| 1003 | 铁矿 | 35 |
| 1001 | 木材 | 10 |
| 1004 | 金矿 | 50 |

按行比较会受到排序影响。

按 `id` 对齐后：

| id | 左侧 | 右侧 | 状态 |
|---:|---|---|---|
| 1001 | 木材 / 10 | 木材 / 10 | 相同 |
| 1002 | 石材 / 20 | — | 删除 |
| 1003 | 铁矿 / 30 | 铁矿 / 35 | 修改 |
| 1004 | — | 金矿 / 50 | 新增 |

### 4.6.3 本次合成数据验证

为量化键列对齐的价值，本次使用 Python 3.12.10 在内存中生成两份各含 10,000 条数据的 CSV。

实验条件如下：

- 左表按 ID 升序。
- 右表整体倒序。
- 删除 ID `00075`。
- 新增 ID `10001`。
- ID `00042` 的价格变化 `10.00 → 10.01`。
- ID `08000` 的数量变化 `5 → 6`。
- 使用 `id + region` 复合主键。
- 价格容差设为 `0.01`。
- 包含带逗号的引号字段。

计算结果如下。

| 指标 | 结果 |
|---|---:|
| 逐行最长公共子序列长度，含表头 | 2 |
| 最短行编辑路径中的删除行数 | 9,999 |
| 最短行编辑路径中的插入行数 | 9,999 |
| 按键对齐后完全相同 | 9,997 |
| 容差内修改 | 1 |
| 重要字段修改 | 1 |
| 左侧独有 | 1 |
| 右侧独有 | 1 |

最终需要重点审查的记录只有 3 条，另有 1 条容差内变化。

本实验验证的是比较语义与差异数量，未测量各商业软件的运行性能。

### 4.6.4 LocalCompare 的表格增强方向

建议将表格比较作为自研工具的核心竞争能力。

| 功能 | MVP | 完整版 |
|---|:---:|:---:|
| CSV / TSV | ✓ | ✓ |
| 自定义分隔符 | ✓ | ✓ |
| 单主键 | ✓ | ✓ |
| 复合主键 | ✓ | ✓ |
| 重复键检测 | ✓ | ✓ |
| 忽略列 | ✓ | ✓ |
| 数值容差 | ✓ | ✓ |
| 单元格高亮 | ✓ | ✓ |
| 原始行号追踪 | ✓ | ✓ |
| 单元格复制 | ✓ | ✓ |
| 列名自动对齐 | ✓ | ✓ |
| Excel 多 Sheet | — | ✓ |
| JSON 结构化字段 | — | ✓ |
| 列表、集合类型比较 | — | ✓ |
| 三方表格合并 | — | ✓ |
| 跨表引用校验 | — | ✓ |
| 批量配置审查报告 | — | ✓ |

---

## 4.7 十六进制比较

### 4.7.1 功能结构

```text
Offset      00 01 02 03 04 05 06 07    ASCII
00000000    50 4B 03 04 14 00 00 00    PK......
00000008    08 00 21 00 3A 7D 00 00    ..!.:}..
00000010    00 00 00 00 10 00 00 00    ........
```

Beyond Compare 支持：

- 十六进制及字符显示。
- 字节级差异。
- 搜索和替换。
- 编辑。
- 差异过滤。
- 多种字节对齐方式。

| 模式 | 特点 |
|---|---|
| Complete | 更复杂、更精细的字节对齐 |
| Fast | 简化对齐，降低大文件计算成本 |
| None | 严格按偏移逐字节比较 |

[Hex 比较设置](https://www.scootersoftware.com/v5help/sessionhexcomparison.html)

### 4.7.2 工程难点

假设文件 A 为：

```text
01 02 03 04 05 06
```

文件 B 为：

```text
01 02 FF 03 04 05 06
```

简单按偏移比较会将 `FF` 后面的字节几乎全部标记为不同。

正确对齐应识别为一次插入：

```text
A    01 02 -- 03 04 05 06
B    01 02 FF 03 04 05 06
```

因此，Hex 引擎需要同时支持固定偏移比较和插入删除对齐比较。

---

## 4.8 图片比较

Beyond Compare 的图片比较具有以下主要模式。

| 模式 | 功能 |
|---|---|
| Side by Side | 左右并排查看 |
| Tolerance | 根据像素差异容差分类 |
| Mismatch Range | 根据差异程度显示强度 |
| Blend | 按比例混合两张图片 |
| Blend Toggle | 切换显示左右图片 |
| Offset | 修正裁剪或位置偏差 |
| Rotate / Scale | 旋转和缩放 |

[图片比较方式](https://www.scootersoftware.com/v5help/pix_how_to_compare.html)

BC5 官方说明当前主要比较 32 bpp 图像，不支持完整的 HDR、广色域等比较流程。[图片格式限制](https://www.scootersoftware.com/v5help/viewpix.html)

本次没有从官方 BC5 帮助中确认独立的拖动分割线卷帘模式。建议 LocalCompare 将卷帘作为增强功能明确实现。

### LocalCompare 图片比较布局

```text
┌─────────────────────────────────────────────────────────────┐
│ 并排   差异图   叠加   卷帘   闪烁       容差  5    缩放 100% │
├────────────────────────────┬────────────────────────────────┤
│                            │                                │
│          左图              │            右图                │
│                            │                                │
├────────────────────────────┴────────────────────────────────┤
│ 1920 × 1080       差异像素 1,286       差异比例 0.062%       │
└─────────────────────────────────────────────────────────────┘
```

对于游戏开发场景，图片比较可以用于：

- UI 资源修改审查。
- 图标更新检查。
- 美术资源误替换检查。
- 不同版本界面截图比较。
- 多地区界面布局差异。
- 图片压缩造成的变化分析。

---

## 4.9 压缩包、快照及其他格式

### 4.9.1 归档文件

BC5 允许将 ZIP 等压缩文件视作目录。

可选模式包括：

- 始终按普通文件比较。
- 打开后按目录比较。
- 始终按目录比较。

归档内部可以进一步打开文本、表格及图片比较会话。写入能力取决于具体格式。

[归档支持说明](https://www.scootersoftware.com/v5help/archive_files.html)

### 4.9.2 目录快照

BC5 支持将目录内容列表保存为快照，包含文件名、大小、日期和可选 CRC。

快照适合：

- 比较发布前后的目录。
- 检查文件清单。
- 检测资源是否发生变化。
- 保留历史目录状态。

快照不包含实际文件正文，无法用于恢复原始文件。

[目录快照说明](https://www.scootersoftware.com/v5help/snapshots.html)

### 4.9.3 其他能力

完整版功能规划还应考虑：

- Windows 注册表比较。
- EXE、DLL 版本信息比较。
- 音频文件元数据比较。
- Word、PDF 文本提取。
- Unix Patch 查看。
- 剪贴板比较。
- 独立文本编辑器。
- FTP、SFTP、WebDAV。
- 外部格式转换器。
- 脚本自动化。

这些能力可以通过扩展模块逐步增加，无需进入首版核心依赖。

---

## 4.10 HTML 差异报告

Beyond Compare 可以生成彩色 HTML、纯文本和打印报告，目录报告还可以链接各个文件的详细比较结果。

[报告功能说明](https://www.scootersoftware.com/v5help/dlgreport.html) · [脚本参考](https://www.scootersoftware.com/v5help/scripting_reference.html)

建议 LocalCompare 支持以下报告。

| 报告类型 | 内容 |
|---|---|
| 文本报告 | 行号、左右内容、行内变化 |
| 目录报告 | 文件列表、状态、大小、统计 |
| 表格报告 | 主键、字段、旧值、新值 |
| 图片报告 | 原图、差异图、差异比例 |
| 合并报告 | 冲突数量、解决方式、最终结果 |
| JSON 报告 | 供脚本及 AI Agent 读取 |
| Unified Diff | 供版本控制和补丁流程使用 |

推荐本地 HTML 报告结构：

```text
report.html
├── 比较对象及规则
├── 汇总统计
├── 文件目录
├── 差异详情
├── 重要差异
├── 次要差异
└── 跳过及失败项目
```

默认生成自包含 HTML，不依赖 CDN、远程字体或网络服务。

---

# 5. LocalCompare 技术栈选型

## 5.1 目标开发环境与运行时要求

| 环境 | 推荐要求 |
|---|---|
| 操作系统 | Windows 10 / 11 (x64) |
| .NET SDK | .NET 8.0 SDK 及以上 |
| .NET Windows Desktop Runtime | .NET 8.0 Desktop Runtime |
| WPF 支持 | Microsoft.WindowsDesktop.App.WPF |
| 构建工具 | `dotnet CLI` 或 Visual Studio 2022+ |
| 版本控制集成 | Git for Windows / TortoiseGit |

## 5.2 技术栈对比

| 维度 | .NET WPF | Electron / Web | Python Qt |
|---|---|---|---|
| Windows 原生体验 | 优秀 | 良好 | 良好 |
| 跨平台 | Windows | 优秀 | 优秀 |
| 冷启动潜力 | 高 | 中 | 中 |
| 内存控制 | 优秀 | 中等 | 良好 |
| 大文件处理 | 优秀 | 可通过原生模块增强 | 依赖实现及扩展 |
| 文本编辑器 | AvalonEdit | Monaco Editor | QPlainTextEdit / QScintilla |
| 虚拟化列表 | 原生支持 | 需前端虚拟化 | Qt Model/View |
| 自绘能力 | DrawingVisual、DirectX 扩展 | Canvas、WebGL | QPainter、OpenGL |
| Windows 文件系统 | 直接访问 | Node 主进程处理 | Python / Qt |
| 多线程计算 | Task、Channel、Parallel | Worker、子进程 | 多进程或原生扩展 |
| Git 外部工具集成 | 优秀 | 良好 | 良好 |
| 与现有 C# 工具协同 | 优秀 | 需要进程通信 | 需要进程通信 |
| UI 开发效率 | 良好 | 优秀 | 良好 |
| 安装及发布 | 较简单 | Chromium 运行时较大 | 需要打包解释器及 Qt |
| 第三方授权管理 | 相对简单 | npm 依赖较多 | Qt 授权及模块需核对 |
| 长期维护 | 优秀 | 良好 | 良好 |

## 5.3 加权评分

以下评分针对当前 Windows 项目需求，采用 5 分制，是工程决策评分，不属于实测性能结果。

| 指标 | 权重 | WPF | Electron | Python Qt |
|---|---:|---:|---:|---:|
| Windows 系统集成 | 20% | 5.0 | 4.0 | 4.0 |
| 比较引擎和大文件处理 | 20% | 5.0 | 4.0 | 3.0 |
| 文本编辑与 UI | 15% | 4.5 | 5.0 | 4.0 |
| 启动与资源占用 | 15% | 4.5 | 3.0 | 3.5 |
| 现有环境复用 | 15% | 5.0 | 4.0 | 4.0 |
| 发布与维护 | 10% | 4.5 | 3.5 | 3.5 |
| 跨平台 | 5% | 1.0 | 5.0 | 5.0 |
| **加权总分** | **100%** | **4.60** | **4.00** | **3.73** |

## 5.4 推荐 WPF 的原因

### 文件比较工具属于高频启动的本地应用

用户可能从资源管理器、TortoiseGit 或命令行连续打开多个文件。

桌面工具需要：

- 快速创建窗口。
- 顺畅处理路径和拖放。
- 支持只读文件。
- 正确处理中文输入法。
- 精确控制文件锁及保存过程。
- 将进程退出状态交给调用方。

WPF 配合 .NET 在这些方面具备直接优势。

### 高性能自绘与虚拟化

WPF 提供 `VirtualizingStackPanel`、容器回收和自绘能力。

微软官方也明确区分了 UI 虚拟化和数据虚拟化，两者需要分别考虑。[WPF 性能优化](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-controls)

LocalCompare 可以将编辑器、差异缩略图、目录树、差异连接区分别优化。

### .NET 桌面工程体系成熟

在 Windows 桌面开发场景中，.NET 8 + WPF 可以直接利用以下成熟能力：

- Windows 进程调用与标准退出码控制。
- 路径规范化与长路径支持。
- `System.Text.Json` 轻量配置持久化。
- Git 参数约定与拖放交互。
- Windows 资源管理器集成。

## 5.5 Electron 的适用条件

若未来明确要求 Windows、macOS、Linux 同步发布，可以重新评估：

```text
Electron
├── React / TypeScript
├── Monaco Editor
├── Web Worker
├── Rust / WASM Diff Engine
└── Native File Service
```

Electron 的主要优势是 Monaco Editor、前端组件和跨平台开发效率。

主要成本来自多进程架构、进程间数据传输和 Chromium 运行时。大文件场景需避免将完整文件内容反复跨进程复制。

[Electron 进程模型](https://www.electronjs.org/docs/latest/tutorial/process-model)

## 5.6 Python Qt 的适用条件

Python Qt 特别适合：

- CSV、Excel 处理原型。
- 专用数据转换。
- 算法实验。
- 比较结果验证。
- 内部自动化工具。

若作为大型桌面比较应用的主要实现，需要进一步处理 Python 热点计算、多进程数据交换及打包发布问题。

PySide6 提供 LGPLv3/GPLv3 社区版本及商业授权，实际分发需根据采用的模块核对相关条件。[Qt for Python 授权](https://doc.qt.io/qtforpython-6/commercial/index.html)

**建议 Python 保留为测试、数据生成和可选格式转换工具，核心运行时使用 C#。**

---

# 6. 总体架构设计

## 6.1 架构原则

1. 比较引擎独立于 WPF。
2. 所有比较结果使用统一数据模型。
3. 源文件、比较结果和显示投影分别管理。
4. 耗时计算支持取消。
5. 文件写操作有明确目标和可验证结果。
6. GUI、CLI、自动化接口共享同一套比较逻辑。
7. 插件按能力扩展，核心功能不依赖外部服务。

## 6.2 分层架构

```mermaid
flowchart TB
    subgraph Presentation["表现层"]
        UI[WPF Desktop]
        CLI[Command Line]
        AUTO[自动化与 Agent 接口]
    end

    subgraph Application["应用层"]
        SM[Session Manager]
        CS[Compare Coordinator]
        MS[Merge Service]
        SS[Sync Service]
        RS[Report Service]
    end

    subgraph Domain["领域与比较引擎"]
        TE[Text Diff]
        FE[Folder Diff]
        ME[Diff3 Merge]
        TA[Table Diff]
        HE[Hex Diff]
        IE[Image Diff]
        RULE[Rules Engine]
    end

    subgraph Infrastructure["基础设施层"]
        FS[Local File System]
        EN[Encoding Service]
        SC[Scan Scheduler]
        AR[Archive Provider]
        CF[Configuration]
        SAVE[Safe File Writer]
    end

    UI --> SM
    CLI --> CS
    AUTO --> CS
    SM --> CS
    SM --> MS
    SM --> SS
    SM --> RS

    CS --> TE
    CS --> FE
    CS --> TA
    CS --> HE
    CS --> IE
    MS --> ME
    ME --> TE

    TE --> RULE
    FE --> RULE
    TA --> RULE

    Application --> Infrastructure
    Infrastructure --> FS
```

## 6.3 工程模块划分

| 模块 | 职责 | 主要依赖 |
|---|---|---|
| `LocalCompare.Core` | 基础类型、比较结果、规则模型 | .NET |
| `LocalCompare.Engine` | 文本、目录、表格、合并算法 | Core |
| `LocalCompare.Application` | 会话、比较调度、操作协调 | Core、Engine |
| `LocalCompare.Infrastructure` | 文件系统、编码、缓存、保存 | Core、Application |
| `LocalCompare.Desktop` | WPF 界面及 ViewModel | Application、Infrastructure |
| `LocalCompare.Cli` | 命令行及机器可读输出 | Application、Infrastructure |
| `LocalCompare.Tests` | 单元、集成及回归测试 | 各被测模块 |

首版可以将 `Core` 和 `Engine` 合并为一个类库，减少初始工程数量。后续模块增加时再拆分。

## 6.4 统一会话模型

```csharp
public enum SessionType
{
    Home,
    FolderCompare,
    FolderSync,
    FolderMerge,
    TextCompare,
    TextMerge,
    TableCompare,
    HexCompare,
    ImageCompare,
    ArchiveCompare
}
```

```csharp
public sealed class CompareSession
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public required SessionType Type { get; init; }

    public required string Name { get; set; }

    public string? LeftPath { get; set; }

    public string? BasePath { get; set; }

    public string? RightPath { get; set; }

    public string? OutputPath { get; set; }

    public Guid? ParentSessionId { get; set; }

    public string? RuleProfileId { get; set; }

    public bool IsReadOnly { get; set; }

    public bool HasUnsavedChanges { get; set; }
}
```

运行中的文档对象、任务、取消令牌和计算缓存不直接写入会话 JSON。

## 6.5 比较引擎接口

```csharp
public interface ICompareEngine<TRequest, TResult>
{
    Task<TResult> CompareAsync(
        TRequest request,
        IProgress<CompareProgress>? progress,
        CancellationToken cancellationToken);
}
```

```csharp
public sealed record CompareProgress(
    long Processed,
    long? Total,
    string Stage,
    string? CurrentPath);
```

通过统一接口实现：

```text
TextCompareEngine
FolderCompareEngine
TableCompareEngine
HexCompareEngine
ImageCompareEngine
ThreeWayMergeEngine
```

对于目录扫描等渐进式任务，可以进一步提供：

```csharp
public interface IFolderScanner
{
    IAsyncEnumerable<FolderEntryResult> ScanAsync(
        FolderCompareRequest request,
        CancellationToken cancellationToken);
}
```

目录无需等待所有文件完成才能显示第一批结果。

## 6.6 文件系统抽象

```csharp
public interface IFileProvider
{
    Task<Stream> OpenReadAsync(
        string path,
        CancellationToken cancellationToken);

    IAsyncEnumerable<FileEntry> EnumerateAsync(
        string path,
        CancellationToken cancellationToken);

    Task<FileMetadata> GetMetadataAsync(
        string path,
        CancellationToken cancellationToken);
}
```

后续可以扩展：

```text
IFileProvider
├── LocalFileProvider
├── ZipFileProvider
├── SnapshotFileProvider
├── GitRevisionFileProvider
├── SftpFileProvider
└── WebDavFileProvider
```

写入能力建议使用单独的 `IWritableFileProvider` 接口表达。

对于快照、Git 历史内容和只读归档，UI 可以直接根据实际能力禁用保存操作。

## 6.7 规则配置

示例配置：

```json
{
  "schemaVersion": 1,
  "name": "配置表审查",
  "folder": {
    "comparison": "RulesBased",
    "include": [
      "*.csv",
      "*.tsv"
    ],
    "exclude": [
      ".git/**",
      "bin/**",
      "obj/**"
    ],
    "followReparsePoints": false
  },
  "text": {
    "algorithm": "Auto",
    "ignoreCase": false,
    "ignoreTrailingWhitespace": true,
    "ignoreLineEndings": true,
    "ignoreComments": false,
    "contextLines": 3
  },
  "table": {
    "keyColumns": [
      "id",
      "region"
    ],
    "ignoreColumns": [
      "update_time"
    ],
    "numericTolerance": {
      "price": "0.01"
    },
    "duplicateKeyPolicy": "ReportConflict"
  }
}
```

应提供以下规则优先级。

```text
当前会话临时规则
        ↓
命名会话规则
        ↓
文件类型规则
        ↓
全局默认规则
```

报告中记录实际生效的规则和版本，保证结论可复现。

---

# 7. 核心算法与数据结构设计

## 7.1 文本比较总体流程

```mermaid
flowchart TD
    A[打开左右文件] --> B[检测编码与二进制特征]
    B --> C[构建原始文档和行索引]
    C --> D[生成比较用规范化行]
    D --> E[裁剪公共前缀及后缀]
    E --> F[Patience 寻找稳定锚点]
    F --> G[Myers 计算区块差异]
    G --> H[合并相邻操作]
    H --> I[相似行二次配对]
    I --> J[Token 与字符级差异]
    J --> K[重要性分类]
    K --> L[生成可视行映射]
    L --> M[渲染与导航]
```

## 7.2 Myers Diff

### 基本原理

Myers 算法将两个序列的比较转换为编辑图上的最短路径问题。

设：

- `N` 为两个序列长度之和。
- `D` 为从左序列转换为右序列所需的最少插入和删除次数。

其经典时间复杂度为：

```text
O(ND)
```

当两个文件高度相似时，`D` 通常较小，Myers 具有很好的性能。

当两个文件几乎完全不同时，计算量可能接近平方级。

[Myers 原始论文](https://neil.fraser.name/writing/diff/myers.pdf)

### 实现建议

- 先裁剪公共前缀和后缀。
- 使用数组追踪各条对角线的最远位置。
- 小区块保留回溯路径。
- 大区块采用线性空间分治策略。
- 支持最大计算预算和取消操作。
- 避免无上限保存每一轮完整路径数组。

### 适合场景

- 源代码小范围修改。
- 配置文件增删。
- 日志局部变化。
- 文本编辑后重新比较。

---

## 7.3 Patience Diff

### 基本原理

Patience Diff 优先寻找在两侧都只出现一次的相同行，以这些行作为稳定锚点。

例如：

```text
左侧                 右侧

function A()         function B()
{                    {
    ...                  ...
}                    }

function B()         function A()
{                    {
    ...                  ...
}                    }
```

大量重复的 `{`、`}` 和空行容易造成不自然的对齐。

利用函数声明等稳定锚点，往往能够提升代码审查的可读性。

### 算法流程

1. 统计左右两侧每一行出现次数。
2. 找出两侧各出现一次的相同行。
3. 按左侧行号排列候选项。
4. 对右侧行号求最长递增子序列。
5. 将结果确定为稳定锚点。
6. 递归比较锚点之间的区间。
7. 缺乏有效锚点时回退 Myers。

[Git Patience 实现](https://kernel.googlesource.com/pub/scm/git/git.git/%2B/74137b733e59faaf3f3c6428af34c3798ce92757/xdiff/xpatience.c)

## 7.4 混合算法选择

推荐默认策略：

| 数据特征 | 推荐算法 |
|---|---|
| 普通小文本 | Myers |
| 源代码 | Patience + Myers |
| 大量重复内容 | Histogram 或频次锚点 |
| 大文件少量变化 | 分块锚点 + 局部 Myers |
| 指定行号比较 | Position |
| CSV、TSV | 主键对齐 |
| 二进制文件 | 分块字节比较 |
| 极高差异密度 | 粗粒度区块 + 按需展开 |

参考实现：

```csharp
public enum DiffAlgorithm
{
    Auto,
    Myers,
    Patience,
    Histogram,
    Position
}
```

初始算法调度可以采用下面的伪代码。

```text
Compare(left, right)
    裁剪公共前后缀

    如果区间较小
        使用 Myers

    如果存在足够稳定的唯一行
        使用 Patience 切分
        对子区间递归比较

    如果重复内容密集
        尝试低频行锚点

    如果达到计算预算
        返回粗粒度差异区块
        标记结果尚未完成精细对齐

    否则
        使用线性空间 Myers
```

Patience 与 Myers 组合可以改善阅读体验，但不保证整个文件获得全局最短编辑脚本。因此应保留纯 Myers 模式供用户选择。

---

## 7.5 行级数据模型

```csharp
public enum DiffKind
{
    Equal,
    Insert,
    Delete,
    Modify,
    Unimportant,
    Conflict
}
```

```csharp
public readonly record struct LineRange(
    int Start,
    int Count);
```

```csharp
public sealed record DiffBlock(
    LineRange Left,
    LineRange Right,
    DiffKind Kind);
```

可视行映射：

```csharp
public readonly record struct AlignedRow(
    int? LeftLine,
    int? RightLine,
    DiffKind Kind,
    int BlockId);
```

示例：

```text
可视行       LeftLine      RightLine      类型

0               0              0          Equal
1               1              1          Modify
2             null             2          Insert
3               2              3          Equal
4               3            null         Delete
```

这里的 `null` 表示仅供显示的空白位置。

**禁止将用于对齐的空白占位行写入真实源文件。**

对于百万行文件，建议使用连续区间映射替代每行独立对象，减少对象数量和内存开销。

---

## 7.6 相似行二次配对

处理一个替换区块时，应进一步判断左右行的对应关系。

示例：

```diff
- int count = 10;
- int price = 100;
+ int totalCount = 10;
+ int unitPrice = 100;
+ int tax = 20;
```

合理结果为：

| 左侧 | 右侧 | 状态 |
|---|---|---|
| `int count = 10;` | `int totalCount = 10;` | 修改 |
| `int price = 100;` | `int unitPrice = 100;` | 修改 |
| 空 | `int tax = 20;` | 新增 |

建议采用以下流程：

1. 对每行进行 Token 分词。
2. 计算 Token 相似度。
3. 通过小规模动态规划寻找保持顺序的配对。
4. 低于相似度阈值的行分别保留新增、删除状态。
5. 超出区块复杂度预算时使用局部窗口或低成本启发式方法。

初始参数建议：

| 参数 | 初始值 |
|---|---:|
| 最低相似度 | 0.45 |
| 最大候选组合 | 40,000 |
| 最大搜索窗口 | 前后 50 行 |
| 行内精细计算长度 | 8,192 个字符以内 |

这些数值属于待验证参数，应通过真实语料调优。

---

## 7.7 行内字符级 Diff

不建议直接将所有修改行拆成单个 UTF-16 `char` 进行全量比较。

推荐三级处理。

```text
修改行
  ↓
Token 分词
  ↓
Token 级 Myers
  ↓
存在变化的 Token
  ↓
Unicode 文本元素级 Diff
```

例如：

```diff
- reward_item = "1001,10;1002,20"
+ reward_item = "1001,15;1002,20"
```

最终仅突出：

```text
10 → 15
```

对于中文、Emoji 和组合字符，建议使用 `StringInfo` 处理文本元素，避免破坏代理对和组合字符。

[.NET StringInfo](https://learn.microsoft.com/en-us/dotnet/api/system.globalization.stringinfo)

### 性能优化

- 优先计算当前视口内的行。
- 预计算上下少量可见区域。
- 后台处理剩余修改行。
- 缓存已经计算过的行内差异。
- 超长单行先显示修改区域，再按需细化。

---

## 7.8 Diff3 三方合并算法

### 运算流程

```mermaid
flowchart TD
    B[Base] --> L[Base 与 Left 比较]
    B --> R[Base 与 Right 比较]
    L --> LE[左侧编辑区间]
    R --> RE[右侧编辑区间]
    LE --> M[按 Base 坐标合并编辑区间]
    RE --> M
    M --> Q{变化是否重叠}
    Q -->|否| A[自动合并]
    Q -->|是| EQ{结果是否相同}
    EQ -->|是| A
    EQ -->|否| C[冲突区块]
    C --> U[用户处理]
    A --> O[生成合并文档]
    U --> O
```

共同祖先合并机制可参考 [GNU Diff3 文档](https://www.gnu.org/software/diffutils/manual/html_node/diff3-Merging.html)。

### 编辑区间结构

```csharp
public sealed record BaseEdit(
    int BaseStart,
    int BaseLength,
    IReadOnlyList<string> Replacement);
```

合并时统一以 Base 坐标处理两侧编辑区间。

```text
对于同一组重叠编辑区间：

如果 Left == Right
    接受共同修改

如果 Left == Base
    接受 Right

如果 Right == Base
    接受 Left

否则
    创建冲突
```

还需要覆盖：

- 同一位置同时插入不同内容。
- 删除与修改冲突。
- 一侧替换区间包含另一侧多个区间。
- 连续重叠区间的传递合并。
- 文件末尾新增。
- 空文件。
- 缺少共同祖先。
- 最后一行没有换行符。

合并结果使用原始文本计算。用户设置的忽略空白和注释规则可以辅助审查，但默认不能据此静默丢弃输入变化。

---

## 7.9 表格主键对齐算法

### 数据结构

```csharp
public sealed record TableColumn(
    string Name,
    int Index,
    bool IsKey,
    bool Ignore,
    decimal? NumericTolerance);
```

```csharp
public sealed record TableRow(
    int SourceRowNumber,
    IReadOnlyList<string> Cells);
```

### 比较流程

```text
读取文件
  ↓
判断编码、分隔符、引号规则
  ↓
解析列定义及记录
  ↓
对齐左右列名
  ↓
构建复合主键索引
  ↓
检查空键和重复键
  ↓
对键集合做全外连接
  ↓
逐字段比较
  ↓
生成新增、删除、修改及冲突记录
```

### 复杂度

若左右分别有 `N`、`M` 条记录，平均字段数为 `C`：

| 操作 | 复杂度 |
|---|---|
| 构建哈希索引 | 平均 O(N + M) |
| 按主键查找 | 平均 O(1) |
| 逐字段比较 | O((N + M) × C) |
| 可选排序 | O((N + M) log(N + M)) |

### 必须处理的边界情况

#### 重复主键

```csv
id,name
1001,A
1001,B
```

禁止直接使用字典覆盖之前的记录。

应保留所有记录，标记为重复键冲突。

#### 字符串 ID

```text
00123
123
```

默认为不同字符串。只有显式指定数值类型后才按数值语义比较。

#### 数值容差

```csharp
Math.Abs(leftValue - rightValue) <= tolerance
```

配置金额、概率等字段优先使用 `decimal`。

#### 复合主键

使用结构化键或具有明确比较器的字段数组，避免简单通过分隔符拼接产生碰撞。

#### CSV 特殊字符

必须正确处理：

- 引号中的逗号。
- 转义双引号。
- 跨行文本。
- 空字段。
- 尾部空列。
- 不同换行符。

CSV 解析可以采用成熟的解析库，并参考 [RFC 4180](https://www.rfc-editor.org/rfc/rfc4180)。

---

## 7.10 目录并发扫描算法

### 总体流程

```mermaid
flowchart LR
    L[枚举左目录] --> I[相对路径索引]
    R[枚举右目录] --> I
    I --> F[过滤和配对]
    F --> M[元数据比较]
    M --> Q[有界任务队列]
    Q --> B[内容校验]
    Q --> T[规则比较]
    B --> A[结果汇总]
    T --> A
    A --> U[批量更新 UI]
```

### 关键实现

使用：

```csharp
Channel.CreateBounded<FilePair>(1024)
```

构建生产者与消费者队列。

推荐初始并发：

| 存储类型 | 并发内容读取 |
|---|---:|
| 机械硬盘 | 1～2 |
| SATA SSD | 2～4 |
| NVMe SSD | 4～8 |
| 网络共享 | 2～4 |
| CPU 密集型文本分析 | 根据可用 CPU 调整 |

有界队列可以限制待处理任务积压，避免一次性创建几十万个 `Task`。

[.NET Channels 官方文档](https://learn.microsoft.com/en-us/dotnet/core/extensions/channels)

### 增量刷新

首次扫描之后：

- 文件保存时只重新检查对应文件。
- 子会话关闭时回写父目录状态。
- 目录变化时通过事件收集待刷新项。
- 事件过多或监听溢出时执行局部或完整重扫。
- 使用扫描版本号丢弃过期结果。

### Windows 特殊情况

- 文件名大小写规则。
- NTFS 目录联接和符号链接。
- 长路径。
- 重解析点循环。
- 文件和同名目录冲突。
- 文件锁定。
- 无访问权限。
- 扫描过程中被修改或删除的文件。

默认不跟随目录联接，访问异常必须显式记录。使用 `EnumerationOptions` 时应注意其 `IgnoreInaccessible` 默认值会影响是否静默跳过项目。[微软文档](https://learn.microsoft.com/en-us/dotnet/api/system.io.enumerationoptions.ignoreinaccessible)

---

## 7.11 Hex 与图片算法

### Hex 比较

建议分三层实现。

| 阶段 | 算法 |
|---|---|
| 基础版 | 按固定偏移逐字节比较 |
| 增强版 | 分块校验、快速跳过相同区域 |
| 完整版 | 滚动哈希寻找锚点、局部字节 Diff |

对超大二进制文件采用 `FileStream` 分块读取，必要时引入 `MemoryMappedFile`。

### 图片比较

基础像素差异可以采用：

```text
D = max(
    abs(R1 - R2),
    abs(G1 - G2),
    abs(B1 - B2),
    abs(A1 - A2)
)
```

分类：

```text
D == 0             完全相同
0 < D <= T         容差内差异
D > T              重要差异
```

其中 `T` 为用户设置的容差。

差异比例计算：

```text
差异比例 = 重要差异像素数 / 比较区域总像素数
```

需要统一处理透明像素、尺寸不同、EXIF 方向、颜色配置及边界区域。

对于透明图片，建议提供“忽略完全透明区域 RGB 差异”选项，避免不可见像素被误判为重要变化。

---

# 8. UI 与交互设计

## 8.1 设计目标

LocalCompare 应采用高信息密度、低干扰的 Windows 桌面工具布局。

核心原则：

- 有效比较区域占据主要空间。
- 避免无功能的横幅、标语及介绍文字。
- 常用操作直接可见。
- 不常用的高级配置收纳进规则设置。
- 颜色和图形共同表达状态。
- 鼠标与键盘均可完成完整审查流程。
- 高 DPI、中文输入及深色模式可用。

## 8.2 主窗口

```text
┌────────────────────────────────────────────────────────────────────────┐
│ LocalCompare                                                  ─ □ ×   │
├────────────────────────────────────────────────────────────────────────┤
│ 文件    编辑    会话    比较    操作    视图    工具    帮助            │
├────────────────────────────────────────────────────────────────────────┤
│ 首页 │ release ↔ patch │ item.csv × │ player.cs * × │              ＋  │
├────────────────────────────────────────────────────────────────────────┤
│ 全部   差异   上下文  │  ↑  ↓  │  ←  →  │ 规则   交换   刷新   导出     │
├───────────────────────────────────┬────────────────────────────────────┤
│ E:\release\player.cs          …   │ E:\patch\player.cs             …  │
├───────────────────────────────────┴────────────────────────────────────┤
│                                                                        │
│                            当前比较视图                                │
│                                                                        │
├────────────────────────────────────────────────────────────────────────┤
│ 差异 12    次要 3    当前 4 / 12               UTF-8   CRLF   行 86    │
└────────────────────────────────────────────────────────────────────────┘
```

### 窗口结构

```text
MainWindow
├── MainMenu
├── SessionTabControl
├── ContextToolbar
├── PathBar
├── CompareViewHost
└── StatusBar
```

工具栏跟随会话类型切换，避免将表格、图片和文本操作同时展示。

## 8.3 Home 页面

```text
┌─────────────────────────────────────────────────────────────────┐
│ 首页                                                        ＋  │
├───────────────────────┬─────────────────────────────────────────┤
│ 已保存会话            │                                         │
│                       │  文件夹比较     文本比较     文本合并    │
│  ▾ 项目               │                                         │
│    release ↔ patch    │  表格比较       图片比较     Hex 比较    │
│    client ↔ server    │                                         │
│                       ├─────────────────────────────────────────┤
│  ▾ 配置               │  最近打开                               │
│    item.csv           │                                         │
│    reward.csv         │  player.cs                   今天 14:20  │
│                       │  config ↔ config             今天 11:35  │
│                       │  item.csv                    昨天 18:02  │
└───────────────────────┴─────────────────────────────────────────┘
```

交互要求：

- 拖入两个文件自动比较。
- 拖入两个目录自动进入目录比较。
- 拖入一个文件后允许补充另一侧。
- 支持粘贴路径。
- 支持固定常用会话。
- 点击最近记录直接恢复比较。
- 不可用路径允许重新定位。

## 8.4 文本比较视图

```text
┌──┬──────┬─────────────────────────┬─────┬──────┬─────────────────────────┐
│  │ 行号 │ Left                    │     │ 行号 │ Right                   │
├──┼──────┼─────────────────────────┼─────┼──────┼─────────────────────────┤
│░ │  120 │ public void Start()     │     │  120 │ public void Start()     │
│░ │  121 │ {                       │     │  121 │ {                       │
│█ │  122 │   int count = 100;      │ ← → │  122 │   int count = 150;      │
│█ │      │                         │ ← → │  123 │   InitReward();         │
│░ │  123 │   Update();             │     │  124 │   Update();             │
│░ │  124 │ }                       │     │  125 │ }                       │
│  │      │                         │     │      │                         │
└──┴──────┴─────────────────────────┴─────┴──────┴─────────────────────────┘
```

### 推荐控件结构

```text
TextCompareView
├── DiffOverviewControl
├── LeftEditorHost
├── DiffGutterControl
├── RightEditorHost
└── LineDetailPanel
```

### AvalonEdit 集成方案

AvalonEdit 是支持 WPF 的 MIT 授权文本编辑组件，可通过 NuGet 安装，适合作为编辑、撤销、选择、语法高亮和输入法处理的基础。

[GitHub 项目](https://github.com/icsharpcode/avalonedit) · [NuGet 包](https://www.nuget.org/packages/AvalonEdit/)

建议：

- 左右文件使用独立 `TextDocument`。
- 行号、选择和编辑保持原始文档坐标。
- 通过独立对齐映射计算显示位置。
- 差异背景通过自定义渲染器绘制。
- 差异连接区通过 `OnRender` 或 `DrawingVisual` 绘制。
- 差异块按钮按可见区生成。
- 空白占位通过布局层表达。
- 初版默认关闭自动换行，简化精确同步。
- 编辑后经过短暂防抖重新计算。

### 一个需要提前验证的技术风险

AvalonEdit 提供成熟的文本编辑能力，但并未直接提供 Beyond Compare 式双编辑器空白占位和完全同步的对齐布局。

这是整个桌面工程中优先级最高的技术验证项。

建议在首个开发阶段完成原型：

1. 两个独立编辑器。
2. 左侧 100 行、右侧 120 行。
3. 中间存在多处插入和删除。
4. 同步滚动。
5. 点击箭头复制差异块。
6. 编辑后重新对齐。
7. 保存后确认没有写入占位空行。

若该技术原型效果不足，应采用共享虚拟行视图配合局部编辑器，避免后期重构整个文本比较界面。

## 8.5 文件夹比较视图

推荐使用一份扁平化树形数据源，映射为左右两组列。

```text
FolderCompareView
├── FolderToolbar
├── LeftPathBox
├── RightPathBox
├── VirtualizedTreeGrid
│   ├── LeftName
│   ├── LeftSize
│   ├── LeftTime
│   ├── Status
│   ├── RightName
│   ├── RightSize
│   └── RightTime
└── ScanStatusBar
```

不建议使用两棵完全独立的 `TreeView`。大量节点的展开、排序、滚动和过滤很难保持一致。

单份数据源可以天然保持两侧行位置同步。

## 8.6 表格比较视图

```text
┌──────────────────────────────────────────────────────────────────────┐
│ 主键  id + region    忽略列  update_time    差异行    规则    导出     │
├───────┬──────────────┬──────────────┬──────────────┬─────────────────┤
│ 状态  │ ID           │ 字段         │ 左侧         │ 右侧            │
├───────┼──────────────┼──────────────┼──────────────┼─────────────────┤
│ 修改  │ 1001         │ name         │ 木材         │ 高级木材        │
│ 修改  │ 1001         │ count        │ 100          │ 150             │
│ 新增  │ 1002         │              │              │ 石材            │
│ 删除  │ 1003         │              │ 铁矿         │                 │
│ 冲突  │ 1004         │ 主键重复     │ 2 条记录     │ 1 条记录        │
└───────┴──────────────┴──────────────┴──────────────┴─────────────────┘
```

提供两种视图：

1. **左右网格视图**，用于查看完整数据及上下文。
2. **字段变化清单**，用于快速审查具体修改内容。

字段变化清单对于包含几十列甚至上百列的配置表尤其重要，可以直接降低横向滚动成本。

## 8.7 颜色规范

| 状态 | 浅色背景建议 | 辅助标识 |
|---|---|---|
| 新增 | `#DCFCE7` | `+` |
| 删除 | `#FEE2E2` | `−` |
| 修改 | `#DBEAFE` | `≠` |
| 当前差异 | `#FEF3C7` | 边框及定位箭头 |
| 冲突 | `#FECACA` | `!` |
| 次要差异 | `#E0E7FF` | 虚线或淡色 |
| 缺失位置 | `#F3F4F6` | 斜纹 |
| 已解决 | `#D1FAE5` | `✓` |

最终颜色应根据文字对比度、深色模式和色觉可访问性测试调整。

---

# 9. Git、TortoiseGit 与既有工具集成

## 9.1 Beyond Compare 5 接入 Git

以下配置为 Git 接入参考示例。

### Git for Windows 配置

Beyond Compare 官方推荐使用 `BComp.exe` 进行版本控制集成。

```powershell
git config --global diff.tool bc

git config --global difftool.bc.path `
  "C:/Program Files/Beyond Compare 5/BComp.exe"

git config --global merge.tool bc

git config --global mergetool.bc.path `
  "C:/Program Files/Beyond Compare 5/BComp.exe"
```

日常使用：

```powershell
git difftool -- "src/Player.cs"
```

比较两个提交：

```powershell
git difftool HEAD~1 HEAD
```

目录比较：

```powershell
git difftool --dir-diff HEAD~1 HEAD
```

解决冲突：

```powershell
git mergetool -- "src/Player.cs"
```

若仅在当前项目使用，可以将 `--global` 改为 `--local`，避免影响其他仓库。

[BC 官方 Git 集成说明](https://www.scootersoftware.com/kb/vcs)

### BCompare.exe、BComp.exe 与 BComp.com 的区别

| 程序 | 用途 |
|---|---|
| `BCompare.exe` | 主 GUI 程序，已有实例时可能转交任务后立即退出 |
| `BComp.exe` | Windows GUI 版本控制调用入口 |
| `BComp.com` | 控制台等待比较完成的入口 |

[BC5 命令行参考](https://www.scootersoftware.com/v5help/command_line_reference.html)

集成 Git 时需要保证调用进程能够等待用户完成比较或合并。

## 9.2 Beyond Compare 接入 TortoiseGit

打开：

```text
TortoiseGit
└── Settings
    └── External Programs
        ├── Diff Viewer
        └── Merge Tool
```

### Diff Viewer

选择 External，并填写：

```text
"C:\Program Files\Beyond Compare 5\BComp.exe" %base %mine /title1=%bname /title2=%yname /leftreadonly
```

### Merge Tool

选择 External，并填写：

```text
"C:\Program Files\Beyond Compare 5\BComp.exe" %mine %theirs %base %merged /title1=%yname /title2=%tname /title3=%bname /title4=%mname
```

图片等文件可能存在独立扩展名关联，需要通过 Advanced 设置覆盖。

以上参数与 [Scooter Software 官方 TortoiseGit 配置](https://www.scootersoftware.com/kb/vcs) 一致。

## 9.3 合并参数映射

| 含义 | Git | TortoiseGit | LocalCompare |
|---|---|---|---|
| 己方版本 | `$LOCAL` | `%mine` | `--left` |
| 共同祖先 | `$BASE` | `%base` | `--base` |
| 对方版本 | `$REMOTE` | `%theirs` | `--right` |
| 合并结果 | `$MERGED` | `%merged` | `--out` |
| 己方标题 | 自定义 | `%yname` | `--left-title` |
| 基础标题 | 自定义 | `%bname` | `--base-title` |
| 对方标题 | 自定义 | `%tname` | `--right-title` |

普通双文件 Diff 中，Git 的 `$LOCAL` 和 `$REMOTE` 表示本次比较的两个输入文件，其含义与冲突合并场景不完全相同。

不同外部工具的合并参数顺序也不统一。在 Git 内置 `mergetools` 适配脚本中可以看到：

```text
Beyond Compare    LOCAL REMOTE BASE
P4Merge           BASE REMOTE LOCAL MERGED
VS Code           REMOTE LOCAL BASE MERGED
```

LocalCompare 应使用命名参数消除这类歧义。

## 9.4 LocalCompare 命令行设计

### 双文件比较

```powershell
LocalCompare.exe diff `
  --left "E:\Old\Player.cs" `
  --right "E:\New\Player.cs"
```

### 文件夹比较

```powershell
LocalCompare.exe folder `
  --left "E:\release" `
  --right "E:\patch" `
  --profile "CodeReview"
```

### 三方合并

```powershell
LocalCompare.exe merge `
  --left "local.cs" `
  --base "base.cs" `
  --right "remote.cs" `
  --out "merged.cs" `
  --wait
```

### 表格比较

```powershell
LocalCompare.exe table `
  --left "old.csv" `
  --right "new.csv" `
  --key "id,region" `
  --ignore-columns "update_time"
```

### 无界面报告

```powershell
LocalCompare.Cli.exe compare `
  --left "E:\release" `
  --right "E:\patch" `
  --profile "CodeReview" `
  --format json `
  --output "result.json"
```

### 通用选项

| 参数 | 功能 |
|---|---|
| `--wait` | 等待指定比较会话完成 |
| `--read-only` | 两侧只读 |
| `--left-readonly` | 左侧只读 |
| `--right-readonly` | 右侧只读 |
| `--profile` | 比较规则配置 |
| `--encoding` | 指定文件编码 |
| `--algorithm` | 指定比较算法 |
| `--ignore-space` | 忽略空白 |
| `--ignore-case` | 忽略大小写 |
| `--output` | 报告文件 |
| `--out` | 合并输出文件 |
| `--no-history` | 不记录最近会话 |
| `--new-window` | 独立窗口 |

## 9.5 LocalCompare 的 Git 配置模板

假设安装路径为：

```text
C:\Tools\LocalCompare\LocalCompare.exe
```

推荐配置模板：

```ini
[diff]
    tool = localcompare

[difftool "localcompare"]
    cmd = \"C:/Tools/LocalCompare/LocalCompare.exe\" diff --wait --read-only --left \"$LOCAL\" --right \"$REMOTE\"

[merge]
    tool = localcompare

[mergetool "localcompare"]
    cmd = \"C:/Tools/LocalCompare/LocalCompare.exe\" merge --wait --left \"$LOCAL\" --base \"$BASE\" --right \"$REMOTE\" --out \"$MERGED\"
    trustExitCode = true
```

以上配置文本符合 Git 标准 `gitconfig` 语法规范。

`trustExitCode = true` 应在实际合并保存、取消、异常退出等测试通过后启用。LocalCompare 应保证退出码为零时合并输出已经成功保存并完成确认。

## 9.6 LocalCompare 的 TortoiseGit 配置模板

### Diff Viewer

```text
"C:\Tools\LocalCompare\LocalCompare.exe" diff --wait --left-readonly --left %base --right %mine --left-title %bname --right-title %yname
```

### Merge Tool

```text
"C:\Tools\LocalCompare\LocalCompare.exe" merge --wait --left %mine --base %base --right %theirs --out %merged --left-title %yname --base-title %bname --right-title %tname
```

### TortoiseGit 外部工具调用机制

参考 TortoiseGit 上游开源仓库中的外部比较/合并调用逻辑（`src/TortoiseProc/AppUtils.cpp` 的 `StartExtMerge` 与 `StartExtDiff`）：

1. TortoiseGit 会展开 `%base`、`%mine`、`%theirs`、`%merged` 等占位符。
2. 外部程序参数具有独立的转义和引号处理。
3. 可设置等待外部合并程序退出。
4. 启用退出码信任后，返回 `0` 可触发自动标记解决。
5. 对应逻辑会调用 Git 将合并结果加入暂存区。

这意味着合并窗口的“取消关闭”和“成功完成合并”必须具有不同的返回退出码。

## 9.7 退出码协议

建议将 GUI 比较、合并及自动化检查分开定义。

### GUI 合并

| 退出码 | 含义 |
|---:|---|
| 0 | 用户确认合并完成，输出成功保存 |
| 1 | 用户取消 |
| 2 | 存在未解决冲突 |
| 3 | 输入参数错误 |
| 4 | 文件读取失败 |
| 5 | 输出保存失败 |
| 6 | 文件在比较期间被其他程序修改 |
| 7 | 应用内部错误 |

### 无界面比较

| 退出码 | 含义 |
|---:|---|
| 0 | 比较完成，无重要差异 |
| 1 | 比较完成，发现重要差异 |
| 2 | 比较未完成或存在错误 |

常规 GUI Diff 成功关闭时返回 `0`，不应因文件存在差异而让 Git 误认为工具执行失败。

## 9.8 单实例与等待机制

首版建议采用简单可靠的方式。

```text
普通桌面启动
    → 主窗口、多标签页

Git / TortoiseGit --wait
    → 独立进程
    → 独立比较或合并会话
    → 用户完成
    → 返回退出码
```

后续可以通过 Windows Named Pipe 实现单实例复用。

```text
调用进程
    ↓
发送 CompareRequest
    ↓
已有主窗口创建标签页
    ↓
等待指定 SessionId 完成
    ↓
返回对应退出码
```

不能在任务交给已有进程后立即退出，否则 Git 可能提前释放临时文件或进行错误的解决状态判断。

## 9.9 外部自动化工作流集成

作为独立本地对比/合并引擎，PrismDiff 可以通过命令行与任意 Git GUI 客户端、CI/CD 流水线或冲突处理脚本解耦协作：

```mermaid
flowchart TD
    A[外部工具检测差异或冲突] --> B{文件类型}
    B -->|CSV / TSV| C[表格对比视图]
    B -->|代码 / 文本| D[三方文本合并视图]
    B -->|图片或二进制| E[专用比较视图]

    C --> F[人工检查结果]
    D --> F
    E --> F

    F --> G{是否确认保存}
    G -->|是| H[返回退出码 0]
    G -->|否| I[返回非零退出码]
```

由上游调用方保留仓库状态管理、提交或推送职责，对比工具本身只专注比较、编辑和安全落盘。

---

# 10. 性能、大文件与数据安全设计

## 10.1 大文件分级策略

以下为首轮设计参数，应在真实开发环境中测试后调整。

| 文件规模 | 处理策略 |
|---|---|
| 0～5 MB | 完整行比较、行内差异、实时编辑 |
| 5～20 MB | 后台比较、按视口计算行内差异 |
| 20～100 MB | 行索引、分块比较、渐进显示 |
| 100～500 MB | 大文件只读模式、按需加载、分块对齐 |
| 500 MB 以上 | 流式内容检查、Hex、摘要及局部比较 |

文件大小之外，还要考虑：

- 行数。
- 单行最大长度。
- 重复行比例。
- 两边差异比例。
- 字符编码。
- 内存剩余量。
- 正在打开的会话数量。

一份 5 MB 的单行压缩 JSON，可能比 50 MB 的普通源代码更难完成精细对齐。

## 10.2 内存模型

需要避免同一份文件同时长期保存多份完整副本。

```text
原始文件字节
完整解码字符串
逐行字符串数组
规范化字符串数组
Token 字符串数组
差异结果
WPF UI 对象
```

推荐：

```text
FileBuffer
├── 原始内容或可映射文件
├── LineIndex[]
├── LineHash[]
├── DiffBlock[]
└── VisibleRangeCache
```

例如，100 万行文件如果每行使用一个 64 位起始偏移，行偏移索引约为 7.63 MiB，远低于为每一行创建复杂对象的开销。

小文件优先简化实现，大文件再启用专用缓冲结构。

## 10.3 UI 线程控制

UI 线程承担：

- 输入事件。
- 视口布局。
- 可见差异渲染。
- 状态更新。
- 用户操作确认。

后台线程承担：

- 目录扫描。
- 文件读取。
- 编码检测。
- Diff 计算。
- 搜索。
- 报告生成。
- 图片像素计算。

建议对后台结果采用批量更新策略，例如每 50～100 ms 汇总一次目录变化，避免每扫描一个文件就调度一次 UI 更新。

## 10.4 编辑实时重算

```text
用户编辑
    ↓
记录 DocumentVersion
    ↓
取消上一次等待或计算
    ↓
150～300 ms 防抖
    ↓
后台运行 Diff
    ↓
检查 DocumentVersion
    ↓
仅应用仍然有效的结果
```

关键原则是旧结果不得覆盖新文档状态。

```csharp
var version = document.Version;

var result = await engine.CompareAsync(
    request,
    progress,
    cancellationToken);

if (document.Version != version)
    return;

ApplyResult(result);
```

实际实现需要对左右文档版本及规则版本同时检查。

## 10.5 编码识别与保存保护

编码检测建议采用：

1. BOM。
2. 文件类型及用户指定编码。
3. 严格 UTF-8 校验。
4. UTF-16 结构检测。
5. 本地编码候选。
6. 无法确定时提供编码选择。

对于 GBK、GB18030 等编码：

```csharp
Encoding.RegisterProvider(
    CodePagesEncodingProvider.Instance);
```

禁止在无法确定编码或无法无损编码时直接覆盖原文件。

[CodePagesEncodingProvider 文档](https://learn.microsoft.com/dotnet/api/system.text.codepagesencodingprovider)

## 10.6 安全保存机制

推荐流程：

```mermaid
flowchart TD
    A[用户保存] --> B[检查目标文件状态]
    B --> C{外部是否修改}
    C -->|是| D[提示重新比较或另存]
    C -->|否| E[生成待保存内容]
    E --> F[验证编码及换行]
    F --> G[写入目标目录临时文件]
    G --> H[Flush 并关闭]
    H --> I[再次检查目标文件]
    I --> J[同卷替换与备份]
    J --> K[验证保存结果]
    K --> L[更新文档版本及父目录状态]
```

Windows 环境可以使用 `File.Replace` 等机制替换已有文件，首次创建则采用对应的新文件写入流程。

[File.Replace 官方说明](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace)

处理网络共享、权限限制和不支持原子替换的文件系统时，应明确提示失败及保留恢复路径，避免静默降级到直接截断目标文件。

## 10.7 目录同步保护

同步操作分为计划与执行两个阶段。

```csharp
public enum SyncActionType
{
    CreateDirectory,
    CopyLeftToRight,
    CopyRightToLeft,
    ReplaceLeft,
    ReplaceRight,
    DeleteLeft,
    DeleteRight,
    Skip,
    Conflict
}
```

用户在执行前应看到：

```text
新增文件        12
覆盖文件         5
删除文件         2
存在冲突         1
跳过文件         3
预计传输       84 MB
```

默认策略：

- 首版仅开放明确方向的复制和更新。
- 镜像删除在后续阶段提供。
- 删除操作始终单独列出。
- 重新核对执行前的源文件和目标文件版本。
- 不自动跟随重解析点跨出比较范围。
- 对同一路径、嵌套目录和路径别名进行检查。
- 批量操作支持取消，并保留已完成及未完成项的准确状态。

## 10.8 归档和报告安全

- 限制归档解压后的总容量和嵌套层数。
- 校验归档内部路径是否越出指定目录。
- 默认只读打开未知归档。
- HTML 报告对文件内容进行转义。
- 禁止把源代码中的 HTML 或脚本直接作为可执行文档内容。
- 报告默认不上传外部服务。
- CLI 和日志默认不记录文件正文、密码和访问令牌。

---

# 11. MVP 至完整版实施路线

## 11.1 范围优先级

| 模块 | MVP 1.0 | 1.5 | 2.0 | 3.0 |
|---|:---:|:---:|:---:|:---:|
| Home、多标签页 | ✓ | ✓ | ✓ | ✓ |
| 最近会话和命名会话 | ✓ | ✓ | ✓ | ✓ |
| 双文件文本比较 | ✓ | ✓ | ✓ | ✓ |
| 行内差异 | ✓ | ✓ | ✓ | ✓ |
| 双向复制与编辑 | ✓ | ✓ | ✓ | ✓ |
| 差异导航和缩略图 | ✓ | ✓ | ✓ | ✓ |
| 编码与换行保护 | ✓ | ✓ | ✓ | ✓ |
| 目录比较 | ✓ | ✓ | ✓ | ✓ |
| 快速及二进制比较 | ✓ | ✓ | ✓ | ✓ |
| 过滤及双击子会话 | ✓ | ✓ | ✓ | ✓ |
| 单向文件复制 | ✓ | ✓ | ✓ | ✓ |
| 三方文本合并 | ✓ | ✓ | ✓ | ✓ |
| CSV/TSV 主键比较 | ✓ | ✓ | ✓ | ✓ |
| Git / TortoiseGit | ✓ | ✓ | ✓ | ✓ |
| 基础 HTML 报告 | ✓ | ✓ | ✓ | ✓ |
| CLI JSON 输出 | ✓ | ✓ | ✓ | ✓ |
| 高级语法规则 | — | ✓ | ✓ | ✓ |
| 双向同步及镜像 | — | ✓ | ✓ | ✓ |
| Hex 比较 | — | ✓ | ✓ | ✓ |
| 图片比较 | — | ✓ | ✓ | ✓ |
| ZIP 只读比较 | — | ✓ | ✓ | ✓ |
| Excel 多 Sheet | — | — | ✓ | ✓ |
| 三方表格合并 | — | — | ✓ | ✓ |
| 文件夹三方合并 | — | — | ✓ | ✓ |
| Git 历史比较 | — | — | ✓ | ✓ |
| 高级大文件模式 | — | — | ✓ | ✓ |
| 远程文件系统 | — | — | — | ✓ |
| 插件 SDK | — | — | — | ✓ |
| 注册表及媒体元数据 | — | — | — | ✓ |

---

## 11.2 阶段 0：可运行工程与技术验证

**预计 3～5 个开发人日。**

交付内容：

- 创建 .NET WPF 工程。
- 初始化分层目录。
- 接入 AvalonEdit。
- 双文件加载。
- 基础 Myers。
- 两侧编辑器同步滚动。
- 处理插入、删除空白占位。
- 命令行直接打开文件。
- 保存及原始文件完整性测试。

验收条件：

```text
dotnet build 成功
    ↓
启动 LocalCompare.exe
    ↓
打开两个文件
    ↓
显示对齐差异
    ↓
左右复制
    ↓
保存
    ↓
再次比较并确认结果
```

此阶段需要尽快解决编辑器对齐和保存安全两项工程风险。

## 11.3 阶段 1：完整文本比较

**预计 7～10 个开发人日。**

- Home 和标签页。
- 文件拖放。
- 路径输入及交换。
- Myers + Patience。
- 行内差异。
- 差异块导航。
- F7 / Shift+F7。
- Ctrl+R / Ctrl+L。
- 差异缩略图。
- 只看差异和上下文。
- 忽略空白、大小写、换行符。
- 实时编辑。
- 撤销和重做。
- 编码切换及保存保护。
- 最近会话。

验收目标是可以独立替代日常双文件比较任务。

## 11.4 阶段 2：目录比较

**预计 6～9 个开发人日。**

- 左右目录并排树。
- 异步枚举。
- 时间、大小、二进制比较。
- 状态过滤。
- 文件和目录排除规则。
- 进度、取消、重新扫描。
- 选中文件复制。
- 双击打开子会话。
- 子会话保存后刷新。
- 下一组差异文件。
- 基础目录报告。

## 11.5 阶段 3：三方合并及版本控制

**预计 7～10 个开发人日。**

- 三输入一输出布局。
- Diff3。
- 自动采纳非冲突变更。
- 冲突块导航。
- 采用左侧、右侧、基础及组合。
- 手工编辑输出。
- 合并状态撤销。
- 输出路径保护。
- Git CLI。
- TortoiseGit 外部工具。
- 退出码和等待机制。
- 无共同祖先情况下的人工处理。

## 11.6 阶段 4：CSV/TSV 与报告

**预计 5～8 个开发人日。**

- CSV/TSV 解析。
- 主键和复合主键。
- 重复键、空键检测。
- 字段级比较。
- 数值容差和忽略列。
- 列对齐。
- 单元格定向复制。
- 字段差异清单。
- HTML 和 JSON 报告。
- 无界面比较命令。

## 11.7 阶段 5：稳定性及首版发布

**预计 5～8 个开发人日。**

- 大文件性能调优。
- 中文编码回归。
- 文件锁及异常测试。
- Git 实际冲突联调。
- 多会话内存释放。
- 高 DPI 验证。
- 快捷键冲突检查。
- 发布包及使用说明。

### MVP 总工作量估算

| 阶段 | 工作量 |
|---|---:|
| 工程及技术验证 | 3～5 人日 |
| 文本比较 | 7～10 人日 |
| 文件夹比较 | 6～9 人日 |
| 三方合并及 Git | 7～10 人日 |
| 表格及报告 | 5～8 人日 |
| 稳定性及发布 | 5～8 人日 |
| **合计** | **33～50 人日** |

以一名熟悉 C# 桌面开发的开发者全职投入估算，约为 7～10 个工作周。该估算假定复用成熟编辑组件，未包含复杂企业部署、代码签名和大规模兼容性测试。

## 11.8 后续版本计划

### 1.5 文件操作增强版

预计增加 20～35 人日。

- 图片比较。
- Hex 比较。
- ZIP/JAR 比较。
- 完整同步预览。
- 镜像操作。
- 目录快照。
- 高级语言规则。
- 多种 HTML 报告布局。

### 2.0 专业版本

预计增加 35～60 人日。

- Excel 工作簿多 Sheet。
- 三方配置表合并。
- 目录三方合并。
- 高级大文件模式。
- Git 历史版本浏览。
- 结构化 JSON/XML 比较。
- 业务规则扩展。
- 外部脚本与插件生态扩展。

### 3.0 扩展版本

根据实际需求排期。

- SFTP、WebDAV。
- 更多归档格式。
- 外部转换器。
- 插件 SDK。
- 注册表比较。
- 可编程批量审查。
- 远程资源同步。

不建议以完全复刻 BC5 所有外围能力作为项目完成标准。应根据真实使用频率逐步投入。

---

# 12. 工程组织、编译与交付方案

## 12.1 推荐目录结构

```text
LocalCompare/
├── LocalCompare.sln
├── Directory.Build.props
├── Directory.Packages.props
├── README.md
│
├── docs/
│   ├── market_research.md
│   ├── architecture.md
│   ├── comparison-rules.md
│   └── git-integration.md
│
├── src/
│   ├── LocalCompare.Core/
│   │   ├── Models/
│   │   ├── Rules/
│   │   ├── Sessions/
│   │   └── Contracts/
│   │
│   ├── LocalCompare.Engine/
│   │   ├── Text/
│   │   │   ├── MyersDiff.cs
│   │   │   ├── PatienceDiff.cs
│   │   │   ├── LineMatcher.cs
│   │   │   ├── InlineDiff.cs
│   │   │   └── AlignmentMap.cs
│   │   ├── Folder/
│   │   ├── Merge/
│   │   ├── Table/
│   │   ├── Binary/
│   │   └── Image/
│   │
│   ├── LocalCompare.Application/
│   │   ├── Sessions/
│   │   ├── Comparison/
│   │   ├── Synchronization/
│   │   └── Reporting/
│   │
│   ├── LocalCompare.Infrastructure/
│   │   ├── FileSystem/
│   │   ├── Encoding/
│   │   ├── Persistence/
│   │   ├── Archives/
│   │   └── FileOperations/
│   │
│   ├── LocalCompare.Desktop/
│   │   ├── App.xaml
│   │   ├── MainWindow.xaml
│   │   ├── Views/
│   │   ├── ViewModels/
│   │   ├── Controls/
│   │   ├── Commands/
│   │   ├── Themes/
│   │   └── Resources/
│   │
│   └── LocalCompare.Cli/
│
└── tests/
    ├── LocalCompare.Engine.Tests/
    ├── LocalCompare.Integration.Tests/
    ├── LocalCompare.UI.Tests/
    └── Fixtures/
```

## 12.2 首版依赖选择

| 组件 | 推荐方案 |
|---|---|
| UI | WPF |
| 文本编辑 | AvalonEdit |
| MVVM | CommunityToolkit.Mvvm 或轻量自实现 |
| JSON | System.Text.Json |
| 任务调度 | System.Threading.Channels |
| CSV | CsvHelper 或经过完整测试的解析器 |
| 文件访问 | System.IO |
| ZIP | System.IO.Compression |
| 超大文件 | System.IO.MemoryMappedFiles |
| 图片解码 | WPF BitmapDecoder / WIC |
| 图片计算 | Span、SIMD |
| Excel | 后续评估 Open XML SDK |
| 单元测试 | xUnit |
| 性能测试 | BenchmarkDotNet |

建议尽量控制首版 NuGet 依赖数量，锁定实际验证过的版本，并保留第三方许可证说明。

开源竞品源码可以用于理解算法和设计。若产品希望保持独立授权，应避免直接复制 GPL 项目中的受许可约束实现，优先根据论文独立实现算法或使用授权兼容的组件。

## 12.3 WPF 项目文件

首版桌面项目建议使用 SDK 风格工程。

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>

    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>

    <PlatformTarget>x64</PlatformTarget>
    <AssemblyName>LocalCompare</AssemblyName>
    <RootNamespace>LocalCompare.Desktop</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference
        Include="AvalonEdit"
        Version="6.3.1.120" />
  </ItemGroup>

</Project>
```

AvalonEdit 6.3.1.120 的 NuGet 页面明确列出了 .NET 8 Windows 目标兼容性。[AvalonEdit NuGet](https://www.nuget.org/packages/AvalonEdit/)

WPF 项目设置依据 [Microsoft.NET.Sdk.Desktop 官方文档](https://learn.microsoft.com/en-us/dotnet/core/project-sdk/msbuild-props-desktop)。

## 12.4 工程初始化

下列命令用于项目进入开发阶段后的初始化。

```powershell
dotnet new sln -n LocalCompare

dotnet new classlib `
  -n LocalCompare.Core `
  -o src/LocalCompare.Core `
  -f net8.0

dotnet new classlib `
  -n LocalCompare.Engine `
  -o src/LocalCompare.Engine `
  -f net8.0

dotnet new wpf `
  -n LocalCompare.Desktop `
  -o src/LocalCompare.Desktop `
  -f net8.0

dotnet new console `
  -n LocalCompare.Cli `
  -o src/LocalCompare.Cli `
  -f net8.0

dotnet new xunit `
  -n LocalCompare.Engine.Tests `
  -o tests/LocalCompare.Engine.Tests `
  -f net8.0
```

添加工程引用：

```powershell
dotnet add src/LocalCompare.Engine reference `
  src/LocalCompare.Core

dotnet add src/LocalCompare.Desktop reference `
  src/LocalCompare.Core `
  src/LocalCompare.Engine

dotnet add src/LocalCompare.Cli reference `
  src/LocalCompare.Engine

dotnet add tests/LocalCompare.Engine.Tests reference `
  src/LocalCompare.Engine
```

安装编辑器并加入解决方案：

```powershell
dotnet add src/LocalCompare.Desktop package `
  AvalonEdit --version 6.3.1.120

dotnet sln LocalCompare.sln add `
  src/LocalCompare.Core `
  src/LocalCompare.Engine `
  src/LocalCompare.Desktop `
  src/LocalCompare.Cli `
  tests/LocalCompare.Engine.Tests
```

首轮可以先使用上述五个工程，后续再拆出 Application 和 Infrastructure。

## 12.5 编译及运行

工程实现完成后，应满足以下命令可直接执行。

```powershell
dotnet restore LocalCompare.sln
```

```powershell
dotnet build LocalCompare.sln `
  -c Release `
  --no-restore
```

```powershell
dotnet test LocalCompare.sln `
  -c Release `
  --no-build
```

```powershell
dotnet run `
  --project src/LocalCompare.Desktop `
  -c Release
```

带参数启动：

```powershell
dotnet run `
  --project src/LocalCompare.Desktop `
  -c Release `
  -- diff `
  --left "E:\Old\Test.cs" `
  --right "E:\New\Test.cs"
```

首轮 NuGet 恢复需要可用的包源或预先准备的本地包缓存。比较工具安装完成后，核心功能无需联网。

## 12.6 发布方式

### 框架依赖发布

适用于已经安装对应 Windows Desktop Runtime 的开发机。

```powershell
dotnet publish src/LocalCompare.Desktop `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -o publish/win-x64
```

### 自包含发布

适用于不希望额外安装运行时的用户。

```powershell
dotnet publish src/LocalCompare.Desktop `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:PublishTrimmed=false `
  -o publish/win-x64-selfcontained
```

建议先验证普通目录发布，再评估单文件打包的启动开销和组件兼容性。

正式发布版本应使用受支持的 .NET 10 SDK 和运行时重新编译测试。

## 12.7 配置文件目录

```text
%LOCALAPPDATA%\LocalCompare\
├── settings.json
├── sessions.json
├── recent.json
├── profiles/
├── cache/
├── backups/
└── logs/
```

配置文件应支持：

- 版本号。
- 自动迁移。
- 恢复默认值。
- 导入导出。
- 最近记录清除。
- 禁用历史记录。
- 异常损坏恢复。

运维日志应控制容量，默认记录操作类型、结果、耗时和错误原因，避免记录完整文件内容。

## 12.8 AI Agent 与自动化兼容

LocalCompare 应提供稳定的机器可读输出。

示例返回：

```json
{
  "schemaVersion": 1,
  "status": "completed",
  "mode": "table",
  "summary": {
    "equal": 9997,
    "modified": 1,
    "inserted": 1,
    "deleted": 1,
    "unimportant": 1,
    "conflicts": 0,
    "errors": 0
  },
  "changes": [
    {
      "key": {
        "id": "08000",
        "region": "CN"
      },
      "column": "count",
      "oldValue": "5",
      "newValue": "6",
      "importance": "important"
    }
  ]
}
```

建议提供以下能力：

- `--format json` 输出标准结构。
- `--output` 指定文件。
- `--dry-run` 生成操作计划。
- `--no-history` 临时比较。
- `--profile` 加载明确规则。
- 支持取消和超时。
- 区分比较成功、发现变化、比较失败。
- 对大结果提供摘要、筛选和分页输出。

WPF 控件同时设置稳定的 `AutomationId`，使自动化测试和桌面辅助工具能够准确定位按钮及输入区域。

---

# 13. 测试与验收标准

## 13.1 文本比较正确性

| 编号 | 测试内容 | 预期结果 |
|---|---|---|
| T01 | 完全相同文件 | 零差异 |
| T02 | 单行新增 | 精确定位插入 |
| T03 | 单行删除 | 精确定位删除 |
| T04 | 单字符修改 | 行内突出正确位置 |
| T05 | 中文文本 | 无乱码 |
| T06 | Emoji 与组合字符 | 不拆分非法字符 |
| T07 | LF 与 CRLF | 根据规则确定重要程度 |
| T08 | UTF-8 BOM 与无 BOM | 正确保留格式差异 |
| T09 | GBK 文件保存 | 编码保持一致 |
| T10 | 末尾无换行 | 保存后保持 |
| T11 | 仅空白不同 | 可标记为次要差异 |
| T12 | 重复代码区块 | 不出现严重错位 |
| T13 | 连续输入 | 旧结果不覆盖新结果 |
| T14 | 超长单行 | 可取消并正确降级 |
| T15 | 对齐占位 | 不写入真实文档 |

应增加一个关键的属性测试：

```text
ApplyDiff(Left, Diff(Left, Right)) == Right
```

无论输入内容如何变化，按完整差异结果转换后的文本都必须与目标文档一致。该属性测试采用严格比较模式。

## 13.2 三方合并正确性

| 编号 | 测试内容 | 预期结果 |
|---|---|---|
| M01 | 仅左侧修改 | 自动采纳左侧 |
| M02 | 仅右侧修改 | 自动采纳右侧 |
| M03 | 双方修改相同 | 自动合并 |
| M04 | 双方修改不同区间 | 自动合并 |
| M05 | 双方修改同一区间 | 冲突 |
| M06 | 一侧删除，另一侧修改 | 冲突 |
| M07 | 同位置新增不同内容 | 冲突 |
| M08 | 保留共同祖先 | 输出正确 |
| M09 | 组合采纳 | 顺序正确 |
| M10 | 撤销冲突处理 | 恢复原始状态 |
| M11 | 用户取消 | 不覆盖输出并返回非零 |
| M12 | 保存失败 | 返回非零且保留原文件 |
| M13 | 输出文件被外部修改 | 阻止静默覆盖 |
| M14 | 缺少 Base | 进入明确的双方处理流程 |

## 13.3 目录及同步测试

| 编号 | 测试内容 | 预期结果 |
|---|---|---|
| F01 | 目录完全相同 | 正确统计 |
| F02 | 同时间同大小、内容不同 | 严格模式识别差异 |
| F03 | 单侧存在文件 | 正确标记 |
| F04 | 同名文件与文件夹 | 类型冲突 |
| F05 | 无权限文件 | 显示无法读取 |
| F06 | 目录联接循环 | 不发生无限扫描 |
| F07 | 中文及空格路径 | 正常打开 |
| F08 | 扫描期间文件变化 | 重新检查或标记状态变化 |
| F09 | 取消目录扫描 | UI 迅速恢复 |
| F10 | 同步计划预览 | 操作数量与实际一致 |
| F11 | 筛选后批量复制 | 范围与预览一致 |
| F12 | 源目标目录相同 | 阻止无效写入 |

## 13.4 表格比较测试

| 编号 | 测试内容 | 预期结果 |
|---|---|---|
| D01 | 行顺序完全改变 | 主键相同记录保持对齐 |
| D02 | 列顺序改变 | 按列名正确匹配 |
| D03 | 重复主键 | 明确报告冲突 |
| D04 | 空主键 | 显示错误或待处理记录 |
| D05 | 数值容差 | 正确分类 |
| D06 | 前导零 ID | 保留字符串身份 |
| D07 | 引号内逗号 | 不错误分列 |
| D08 | 跨行字段 | 不错误分行 |
| D09 | 新增列 | 识别结构变化 |
| D10 | 10,000 行倒序样本 | 与本报告验证结果一致 |
| D11 | 修改单个单元格 | 未修改字段保持原始值 |
| D12 | 保存后重新读取 | 行列及记录完整 |

## 13.5 性能验收目标

以下属于建议的 MVP 性能门槛，尚未实际达到或完成基准测试。

参考环境为 Windows x64、8 核 CPU、16 GB 内存、NVMe SSD、Release 构建。

| 场景 | 目标 |
|---|---:|
| 冷启动至显示主窗口 | ≤ 2 秒 |
| 热启动 | ≤ 1 秒 |
| 1 MB 普通代码，少量修改 | ≤ 300 ms |
| 5 MB 普通代码，少量修改 | ≤ 1 秒 |
| 10 MB 文本首屏 | ≤ 1 秒 |
| 10 MB 文本完成比较，低差异密度 | ≤ 3 秒 |
| 10 万条目录项首批显示 | ≤ 1 秒 |
| 10 万条目录项元数据扫描 | ≤ 10 秒 |
| 10 万行、20 列 CSV 主键比较 | ≤ 5 秒 |
| 可见区域滚动 | 目标接近 60 FPS |
| 后台任务取消响应 | ≤ 300 ms |
| 普通编辑重算防抖 | 150～300 ms |
| 空闲主窗口内存 | 目标 ≤ 150 MB |

所有性能指标都应记录对应文件规模、实际差异密度和冷热缓存状态。

建议额外覆盖极端输入：

- 100 万行重复文本。
- 两份完全不同的大文件。
- 数十 MB 的单行 JSON。
- 10 万行乱序配置表。
- 100 万文件元数据清单。
- 4K 和 8K 图片。
- 数 GB 二进制文件。

极端输入的最低验收要求是应用不崩溃、界面保持响应、任务可取消、降级行为明确。

## 13.6 Git 集成验收

建议在独立测试仓库中执行。

| 测试 | 预期 |
|---|---|
| `git difftool` | 正确打开两个输入 |
| `git difftool --dir-diff` | 正确打开两个临时目录 |
| `git mergetool` | 参数对应正确 |
| TortoiseGit Diff | 标题及路径正确 |
| TortoiseGit Merge | 四个路径正确 |
| 包含空格及中文路径 | 无参数截断 |
| 已有 LocalCompare 实例 | 等待指定会话 |
| 取消合并 | Git 保持未解决状态 |
| 保存成功 | 正确写入 MERGED |
| 保存失败 | 不返回成功 |
| 无共同祖先 | 不错误自动合并 |
| 输出路径与输入重合 | 明确保护源文件 |

## 13.7 首版发布必须满足的条件

- [ ] 全新工作目录可恢复依赖并编译。
- [ ] 运行程序可直接打开 Home。
- [ ] 拖入两份文件正确比较。
- [ ] 拖入两个目录正确比较。
- [ ] F7 和 Shift+F7 导航可用。
- [ ] 差异块可双向复制。
- [ ] 源文件编辑、撤销、保存正常。
- [ ] 编码及换行符不会意外改变。
- [ ] 三方合并可自动处理安全的非冲突修改。
- [ ] 未解决冲突不会返回成功。
- [ ] CSV 复合主键对齐正确。
- [ ] 能够导出 HTML 和 JSON。
- [ ] Git、TortoiseGit 完成实机联调。
- [ ] 大文件运行期间 UI 可响应。
- [ ] 程序关闭时检查未保存修改。
- [ ] 不依赖外部服务器即可完成核心工作。

---

# 14. 最终建议

## 14.1 推荐产品方案

LocalCompare 建议按照以下组合开发。

```text
LocalCompare
│
├── Windows 原生桌面
│   ├── C#
│   ├── WPF
│   ├── AvalonEdit
│   └── MVVM
│
├── 独立比较引擎
│   ├── Myers
│   ├── Patience
│   ├── Inline Diff
│   ├── Diff3
│   ├── Folder Scanner
│   └── Table Key Matcher
│
├── 高频比较模式
│   ├── 文本比较
│   ├── 文件夹比较
│   ├── 三方合并
│   └── 配置表比较
│
├── 后续扩展
│   ├── Hex
│   ├── 图片
│   ├── Excel
│   ├── ZIP
│   └── 高级同步
│
└── 外部集成
    ├── Git
    ├── TortoiseGit
    ├── HTML / JSON
    └── 自动化 CLI
```

## 14.2 功能开发顺序

```mermaid
flowchart LR
    A[WPF 工程] --> B[双文件文本比较]
    B --> C[行内差异与编辑]
    C --> D[目录比较]
    D --> E[三方合并]
    E --> F[Git 集成]
    F --> G[配置表比较]
    G --> H[报告与稳定性]
    H --> I[MVP 1.0]
    I --> J[图片 Hex ZIP]
    J --> K[Excel 与表格合并]
    K --> L[专业完整版]
```

## 14.3 最重要的五项工程决策

### 第一，比较引擎和桌面交互必须分离

未来无论是 Windows 桌面、命令行、自动化脚本还是 AI Agent，都可以复用同一份比较逻辑及结果模型。

### 第二，优先解决对齐、编辑与保存三个问题

真正决定用户体验的是差异能否正确阅读、快速采纳以及安全保存。双编辑器虚拟对齐应该在第一个技术原型中完成验证。

### 第三，表格比较是最有价值的差异化方向

普通源代码比较已经存在大量成熟工具，而游戏配置场景中的复合主键、重复键、复杂字段、数值容差和三方业务合并仍具有较大的自研价值。

### 第四，Git 合并的正确性优先于自动化程度

只有完成合并、写入目标文件并确认结果后，才能向 Git 或 TortoiseGit 返回成功。用户取消、未解决冲突和保存失败都需要保持准确的状态。

### 第五，始终保证原始数据可追溯

过滤掉的差异、用于显示的占位行、规范化后的字符串、数据排序及容差判断，均不能意外改变原始文件内容。

---

## 14.4 结论

**建议正式采用 C# + WPF + 独立 .NET 比较引擎的 LocalCompare 技术路线。**

首版以当前可用的 .NET 8 环境建立工程，并将升级至 .NET 10 LTS 纳入正式发布计划。

交互上重点参考 Beyond Compare 的会话及目录工作流、WinMerge 的多文件类型支持、KDiff3 的合并机制、VS Code 的差异计算，以及 Araxis 的相似行处理。

首版完成后，LocalCompare 应能够独立承担以下工作：

- 日常源代码差异审查。
- 两个版本目录的文件变更检查。
- 左右差异块复制、编辑和保存。
- Git 与 TortoiseGit 外部差异查看。
- 三方代码冲突解决。
- CSV/TSV 游戏配置表按主键审查。
- HTML 审查报告和 JSON 自动化输出。

本报告为 **PrismDiff** 的前期市场调研与架构设计文档；项目主体引擎、WPF 桌面应用、CLI 及自动化测试已依据该方案完成落地实现。