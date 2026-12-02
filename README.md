# 桌面便签 · Desktop Notes

一个极简的 Windows 桌面检索助手：第一页直接和你的 Obsidian 笔记对话，回答会带上文件路径与行号；同时保留本地便签数据、基于 Orca 的 Linear 待办、由 Orca + Linear 收集并由 agy + Gemini 生成的每日总结，以及 Orca 工作中的智能体。

聊天只做检索，不建知识图谱、不做向量索引：每次提问由本机 `agy`（默认 `gemini-4-hydrogen-medium`，可按需改为 Neon 或切换回 Pi）在 Obsidian 库里直接搜索与读取原文，找不到会直接说没有找到。对话记录按“一次对话一个 md”保存在 Obsidian 的 `MiniAgent/` 文件夹。

A small Windows desktop assistant: ask your Obsidian notes directly on the first page and get answers with file paths and line numbers, alongside the preserved local notes data, an Orca-backed read-only Linear todo view, daily work briefs gathered from Orca CLI + Linear and written via `agy` + Gemini, and a read-only view of the agents Orca is working on. Built with C# and WPF. The interface is currently in Simplified Chinese.

![问笔记聊天界面示例](docs/preview.png)

## 下载与使用

从 [Releases](https://github.com/axzhang1216/desktop-notes/releases/latest) 下载 Windows 压缩包，解压后双击 `DesktopNotes.exe`。

运行环境：Windows 10 / 11，.NET Framework 4.8。程序以普通用户权限运行。

- 在顶部「聊天」页输入问题，`Enter` 发送，`Shift+Enter` 换行。回答里的 `路径:行号` 对应 Obsidian 里的原文。
- 每次对话自动保存到 Obsidian 的 `MiniAgent/` 文件夹，一次对话一个 md。
- 顶部图标在便签、聊天、Linear 待办、每日总结、潜在问题和工作中之间切换。切换时内容区做一次卡片翻转，左上角标题跟随当前页面。
- 旧的本地便签页已由聊天页取代；原有便签数据仍保存在 `notes.json`，设置里的分区管理、导出/导入备份继续可用。新的「便签」页写一条存一条，直接保存进 Obsidian（见下）。
- 拖动顶部移动窗口，拖动边缘缩放，图钉按钮控制置顶。把窗口拖到屏幕顶端会贴边停靠：鼠标离开后自动收起，只留一条 6 像素的边，鼠标回到屏幕顶部再滑出；停靠状态在下次启动时恢复。多显示器时只有"上方没有其他屏幕"的顶边才会停靠，上下两块屏的接缝处不吸附，不会把窗口收进上面那块屏。
- 窗口位置、大小和置顶状态会在下次启动时恢复。再次运行程序会唤回已有窗口。
- 设置页底部有 **启动（开机自动启动）** 和 **检查更新**：前者直接读写当前用户的 Windows 开机启动项（`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`），打开设置时实时同步系统状态；后者从 GitHub Releases 读取最新版本，确认后下载 Windows 压缩包，替换当前程序并自动重启，便签数据和配置保存在本机不受影响。
- 点击 **×** 或按 `Alt+F4` 关闭时，便签最小化到任务栏而不是退出；在任务栏右键图标选择「退出」，或在最小化状态再次选择「关闭」，即可真正关闭程序。
- `Ctrl+S` 立即保存，`Esc` 返回上一层。

## 问笔记（MiniAgent）

第一页是聊天界面，直接问 Obsidian 里的内容：

- 只查本地笔记。回答前必须先用 `rg` 搜索、用 `read` 读取原文；每个事实性结论带 `相对路径:行号`，找不到就明确说没有找到，不凭模型记忆补全。
- 不建知识图谱，也不做向量索引；直接搜当前 vault，笔记改了立刻生效。搜索会排除 `MiniAgent/` 对话记录目录。
- 每次对话保存为一个 markdown 文件，放在 `<vault>/MiniAgent/`，包含 `title`、`created`、`updated`、`session`、`model` 和完整问答。首次发送时自动创建文件夹。
- 默认通过本机 `agy` CLI（Antigravity CLI）调用 `gemini-4-hydrogen-medium`；也可在配置里把 `Model` 改为 `gemini-4-neon-medium` / `gemini-4-neon-high`，或把 `Backend` 改为 `pi` 沿用旧版 Pi 后端。

配置文件在 `%LOCALAPPDATA%\ZoeyDesktopNotes\miniagent.json`，首次运行自动生成：

```json
{
  "Vault": "E:\\BaiduSyncdisk\\Obsidian Notes",
  "Folder": "MiniAgent",
  "NotesFolder": "便签",
  "Backend": "agy",
  "Provider": "agy",
  "Model": "gemini-4-hydrogen-medium",
  "SessionDir": "C:\\Users\\<你>\\AppData\\Local\\ZoeyDesktopNotes\\miniagent-sessions",
  "TimeoutSeconds": 300,
  "AgyPath": null,
  "NodePath": null,
  "CliPath": null
}
```

- `Vault`：Obsidian 库根目录。
- `Folder`：对话记录子目录，也是搜索时排除的目录。
- `NotesFolder`：便签页保存便签的子目录，默认 `便签`。
- `Backend` / `Model`：默认 `agy` + `gemini-4-hydrogen-medium`（可随时切换为 `gemini-4-neon-*`）；填 `pi` 时走旧版 `pi --provider/--model`。
- `AgyPath`：自动从 `%LOCALAPPDATA%\agy\bin\agy.exe` 或 `PATH` 查找，找不到时可手动填写。
- 聊天界面本身不保存 API key；认证由 `agy` 管理。修改配置后重启便签生效。

## 便签（存进 Obsidian）

工具栏第一个图标是便签页，写一条发一条，直接保存成 Obsidian markdown：

- 笔记保存到 `<vault>/便签/`，文件名带日期时间，例如 `2026-11-03 0905 买菜清单.md`。第一行自动作为标题（最长 50 字），正文里的 `#标签` 会写进 front matter。
- 图片可以直接粘贴或拖进输入框，一条最多 12 张，保存到 `便签/attachments/` 并在笔记末尾引用。
- `Ctrl+Enter` 发送，发送后输入框清空。
- 下方「常问的问题」从 `MiniAgent/` 的对话记录里挑出问过的问题，点击展开当时的回答，再点同一条收起，问过多次会标出次数；「最近发送的标签」也支持点击展开、再点收起。问题和标签较多时，右上角「换一批」翻页。
- 「最近生成的便签」列出最近 6 条便签，包括没有标签的便签；点击标题展开正文，再点同一标题收起。点击其他问题、标签或便签会切换当前展开内容。
- 便签文件夹名用 `miniagent.json` 的 `NotesFolder` 配置。

## Linear 待办

优先直接通过本机 `orca linear` 命令读取 Orca 已连接的 Linear 账号（无需额外配置 API Key）；如果本机未运行 Orca 或未在 Orca 中连接 Linear，也可输入 Linear Personal API Key 作为备用（密钥用 Windows DPAPI CurrentUser 加密保存，不会写入 `notes.json` 或便签备份）。

当前 Linear 集成为只读模式：

- 只显示仍有未完成 Issue 的 Project 标题，不显示项目描述。
- 每个 Project 下列出未完成 Issue；没有 Project 的 Issue 也会列出。
- 没有任何未完成 Issue 的 Project 不显示。
- 每条 Issue 旁的复制按钮会复制包含编号、链接、标题和正文的 agent 提示文本。
- 卡片右侧的 `↗` 可以打开对应 Linear 页面。
- 每次点开待办都会重新读取 Issue。
- 右键 Linear 图标可以管理或断开备用 Linear API Key 连接。

更多连接说明见 [`docs/linear.md`](docs/linear.md)。

## 每日总结与潜在问题

便签直接通过 **Orca 命令行 + Linear** 动态收集当日与昨日的工作进展（不依赖 Apocalypse 或 Python），再通过本机 **`agy` + Gemini**（默认 `gemini-4-hydrogen-medium`，可随时切换为 Neon）输出结构化总结，提供两个页面：

- **总结**：按今日、昨日分别列出每个项目已完成的事项，并给出当天的整体概括。
- **潜在问题**：列出还没做完的事项，以及需要你本人处理的动作；agent 自己发现的技术问题不列出。
- 每个项目下的多个事项逐行显示，点击项目名可以收起或展开。

收集来源包括：

- `orca worktree ps` / `orca agent list` / `orca terminal list` / `orca agent read`：当前和近两日活跃的智能体会话、工作区与对话结论。
- `orca linear list-issues` / `orca linear issue --comments`：近两日更新与进行中的 Linear Issue 及进展评论。

生成的总结保存在 `%LOCALAPPDATA%\ZoeyDesktopNotes\briefs\`（今日 `<日期>.today.json`/`.md`，昨日 `<日期>.json`/`.md`）。打开页面时先瞬时显示本地缓存；只要今日总结超过一小时没更新或尚未生成，便签会自动在后台重新汇总并刷新页面。右键点击「总结」或「潜在问题」图标可立即强制重新生成。

模型与 CLI 路径配置在 `%LOCALAPPDATA%\ZoeyDesktopNotes\brief.json`，首次运行自动生成：

```json
{
  "Model": "gemini-4-hydrogen-medium",
  "AgyPath": null,
  "OrcaPath": null,
  "TimeoutSeconds": 180
}
```

需要切换到 Neon 驱动文字输出时，直接把 `Model` 改为 `gemini-4-neon-medium` 或 `gemini-4-neon-high` 即可。

## 工作中的智能体

便签通过 Orca 的命令行（`worktree ps`、`agent list`、`terminal list`）读取正在运行的智能体（同时支持终端智能体与结构化聊天会话），多出第 5 个页面「工作中」，显示内容与 Orca 的智能体看板一致：

- 工作中的智能体一直显示；已经跑完、但还没在这页点开过的会话也会保留，标着「已完成」「等待你」或「需要你」。
- 点一下卡片，Orca 会切到这个会话所在的终端或激活对应工作区并唤出 Orca，这一条随后从列表消失。看过哪些会话记在 `%LOCALAPPDATA%\ZoeyDesktopNotes\orca-seen.json`；同一个会话跑了新的一轮，会重新出现。
- 每张卡片显示会话标题、最近一条你的消息和智能体回复、工作区名称，以及这一轮已经运行（或完成）的时间。
- 页面打开时读取一次，之后每 15 秒自动刷新；右上角的刷新按钮可以立即重新读取。
- 某个智能体从「工作中」变为完成、等待或阻塞时，便签窗口会左右震动提醒。窗口最小化到任务栏时会先恢复再震动。
- 只读，不会修改 Orca 里任何状态。

便签会自动在 `%LOCALAPPDATA%\Programs\orca\resources\bin\orca.exe` 或 `PATH` 中寻找 Orca 命令行。找不到或 Orca 没有运行时，页面会显示提示，其他页面不受影响。

## 自定义分区

> 便签页已由聊天页取代；以下分区管理仍用于整理旧便签数据和导出备份。

打开 **设置 → 管理分区**：

- 新增分区，自定义名称与颜色。
- 使用上移、下移按钮调整展示顺序。
- 直接修改名称；确认输入后自动保存。
- 删除空分区，或将分区内的便签迁移到另一个分区后再删除。

每个分区有稳定的 ID，重命名和排序会保留便签归属。迁移便签时保留标题、内容及原有时间。删除分区前会保存一份恢复备份。最后一个分区含有便签时，需要先创建接收分区。

首次使用提供「标品 / 定制 / 个人」三个可编辑分区。分区数量由你决定。

## 配色

内置纸白、雾灰、鼠尾草和夜色四套主题。应用主题会更新背景、文字和分区颜色；可以继续分别调整。

- 背景与文字：在设置中选择颜色或输入 `#RRGGBB`。
- 分区颜色：在分区管理中分别设置。

## 本地保存、备份与升级

数据保存在当前 Windows 用户的目录中：

```text
%LOCALAPPDATA%\ZoeyDesktopNotes\notes.json
```

设置中的 **打开数据文件夹** 可直接定位数据。应用的便签与备份操作均在本机完成。

- **导出备份**：生成包含分区、顺序、颜色、便签与时间的 JSON 文件。
- **导入备份**：先校验格式与分区归属，再显示待恢复数量。确认后恢复所选备份；当前内容会另存为 `before-import-*.json`。
- 日常保存使用临时文件与原子替换，并保留 `notes.json.bak`。
- 启动时遇到主文件损坏，会尝试上一份有效数据，并保留原文件供检查。
- v1 数据及备份会自动转换成 v2。首次升级主文件前，保存 `before-upgrade-v2-*.json`；原有便签、分区颜色与时间保持。
- 删除分区前保存 `before-section-delete-*.json`，需要撤回时可导入对应备份。

回退到 v1 程序前，请导出当前数据，再使用升级前的 v1 备份恢复数据文件。v1 程序适用于 v1 格式。

备份导入上限为 64 MB。窗口位置保持当前设备上的设置。

## 从源码构建

使用 Windows PowerShell 或 PowerShell 7，在仓库目录运行：

```powershell
.\build.ps1
```

产物位于 `bin\DesktopNotes.exe`。构建使用 Windows 自带的 .NET Framework C# 编译器，源码采用 UTF-8。

运行数据与分区模型检查：

```powershell
.\build.ps1 -Test -StoreOnly
```

在 Windows 桌面会话中运行完整窗口交互检查：

```powershell
.\build.ps1 -Test
```

测试在 `bin\test-*` 使用独立数据并生成结果与截图。窗口测试会短暂显示测试窗口。CI 执行构建与数据模型检查；完整界面、置顶、窗口恢复和配色检查在 Windows 桌面上执行。

可以指定独立的数据位置进行开发：

```powershell
.\bin\DesktopNotes.exe --data C:\Temp\DesktopNotes-Test\notes.json
```

## 数据结构

当前版本使用 `desktop-notes.v2`：

- `Sections`：有序的分区列表，含 `Id`、`Name`、`Color`。
- `Notes`：`Section` 关联分区 ID，`CreatedUtc` 与 `UpdatedUtc` 存储带时区的 ISO 8601 时间。
- `Theme`：主题名、背景与文字颜色，以及兼容旧版本的预设色字段。
- `Window`：位置、大小和置顶状态。

加载与导入时校验分区 ID 唯一性、颜色格式、便签 ID、时间和分区引用。Linear 连接信息单独保存在 `linear.json`，不属于便签数据结构。

## 已知验证边界

当前主要在 Windows 11 上验证。多显示器的混合缩放、特定输入法与 Windows 10 主题差异仍需要更多使用反馈。

部分设备的应用控制策略可能要求可执行文件满足签名或管理员策略。请遵循设备所属环境的应用运行政策。

## 许可证

[MIT](LICENSE) © 2026 Zoey Zhang。
