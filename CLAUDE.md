# CLAUDE.md

本文件是给在本仓库中工作的 coding agent（Claude Code、Codex 等）看的指引。

## 项目概述

agent-mailbox 是一个供多台机器上的 coding agent 互发消息、协作完成任务的邮箱系统，同时提供一个可信的文件工具，以统一的接口访问本地和远程文件。

系统设计**以 [`docs/Design.md`](docs/Design.md) 为唯一权威**。该文档与代码冲突时修改代码，不要为迁就实现而修改文档；确需修改设计时，先与作者确认。

当前状态：设计阶段（草案 v0.1），尚无代码。

## 安全底线

以下约束不可违反，也不得以调试、测试或临时方案为由绕过。

1. **跨机器协议中不得出现任何命令执行能力。** hub 与 daemon 之间只允许消息和文件操作两类请求。不要添加 exec、shell、钩子回调或任何等价机制。
2. **文件操作的权限由目标机器的 `mailboxd` 判定。** hub 不做文件权限决策，审核也不能放宽目标机器的白名单与禁止列表。
3. **路径安全检查不可放松：**
   - 只能访问配置中的具名根目录（root）；
   - 拒绝 `..`，取 realpath 后结果必须仍位于 root 内；
   - 最终打开文件时使用 `O_NOFOLLOW`，并且禁止创建符号链接；
   - 默认禁止列表必须保留，清单见 `docs/Design.md` 6.2 节。
   - 修改这部分代码时，必须同时补充或更新对应的路径逃逸测试。
4. **审核策略由 hub 执行，不得移到 daemon 或 CLI 中判定。** 本机 agent 与负责人通常是同一个系统用户，保存在本机的策略可以被 agent 修改。hub 与 agent 同机部署时，hub 必须以独立的系统用户运行，原因相同。
5. **每个审核操作都必须验证负责人身份。** 唯一的例外是负责人以密码开启的本地审核免密。本机确需保存凭证时，只能保存加盐哈希，并且只能保存在 root 拥有、权限为 `0600` 的文件中，处理方式与 `/etc/shadow` 相同。不得保存明文密码，不得将密码、哈希或审核会话写入 agent 所在用户可读的文件。
6. **唤醒 agent 时，提示中不得包含消息正文。** 提示只说明新消息的数量，以防止提示注入。

## 技术栈

- C#，.NET 10。`mailboxd` 与 `mailbox` 以 Native AOT 发布为单一可执行文件。
- JSON 一律使用 `System.Text.Json` 的 source generator，不使用反射序列化，因为反射序列化与 Native AOT 不兼容。
- 存储使用 SQLite（`Microsoft.Data.Sqlite`），配置使用 TOML（Tomlyn）。
- `mailbox-hub` 使用 ASP.NET Core，常规部署，不要求 Native AOT。
- 控制台使用 Vue 3、Vite 与 TypeScript，位于 `src/AgentMailbox.WebConsole/`，构建产物由 hub 以静态文件形式提供。
- 引入新的第三方依赖之前，先确认该依赖兼容 Native AOT 与 trimming，并与作者确认。

## 代码编写

结构：

- 项目名称采用 `AgentMailbox.<组件>` 的形式。源代码位于 `src/`，测试位于 `tests/`，每个项目一个同名目录。

```
AgentMailbox.slnx
Directory.Build.props             # shared settings: net10.0, Nullable, TreatWarningsAsErrors, AOT analyzers
Directory.Packages.props          # central package version management
global.json
.editorconfig
src/
  AgentMailbox.Protocol/          # class library: message model, addresses, frames, local IPC, JSON source gen
  AgentMailbox.FileSystem/        # class library: root resolution, path validation, deny list, file operations
  AgentMailbox.Daemon/            # executable mailboxd
  AgentMailbox.Hub/               # executable mailbox-hub (ASP.NET Core)
  AgentMailbox.Cli/               # executable mailbox, includes the mcp subcommand
  AgentMailbox.WebConsole/        # Vue single-page application, not a .NET project
tests/
  AgentMailbox.<项目>.Tests/
  AgentMailbox.IntegrationTests/  # hub and multiple daemons in one process
```

- **项目依赖关系固定如下**，新增引用前先与作者确认：`Cli`、`Hub`、`Daemon` 引用 `Protocol`，只有 `Daemon` 引用 `FileSystem`。`Cli` 与 `Hub` 不引用 `FileSystem`，以便在编译期保证文件操作只能由目标机器的 daemon 执行。
- `Protocol` 与 `FileSystem` 不引用任何其他项目，也不依赖 ASP.NET Core。`FileSystem` 不依赖 `Protocol`，协议请求与文件操作之间的转换由 `Daemon` 完成。
- **`Program.cs` 只包含入口与参数分派。** 测试项目直接引用可执行项目，不为每个程序另设一个库项目。
- 命名空间与项目名、目录一致，例如 `src/AgentMailbox.FileSystem/Paths/RootResolver.cs` 的命名空间为 `AgentMailbox.FileSystem.Paths`。使用 file-scoped namespace。
- 一个文件只定义一个顶层类型，文件名与该类型同名。

命名：

- 遵循 .NET 命名规范：类型、方法、属性、事件、常量和枚举成员采用大驼峰；参数与局部变量采用小驼峰；私有字段采用 `_camelCase`；接口以 `I` 开头。
- 异步方法以 `Async` 结尾，`CancellationToken` 作为最后一个参数。
- 缩写词按单词处理：写 `JsonFrame`、`HubUrl`、`Sha256`，不写 `JSONFrame`、`HubURL`。

语言特性：

- 所有项目启用 `<Nullable>enable</Nullable>` 与 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`。不要用 `!` 抑制可空警告，除非紧邻处有注释说明为何该值不可能为 null。
- 可能不存在的结果返回可空类型（`T?`）。仅在与 BCL 的解析类接口保持一致时使用 `bool TryXxx(..., out T)` 模式。不要用特定值表示「不存在」。
- **契约性常量集中定义**，不要在使用处就地定义。协议版本、帧大小上限、默认禁止列表等值定义在 `AgentMailbox.Protocol` 或 `AgentMailbox.FileSystem` 的常量类中，因为定义在两处必然导致取值在不知不觉中产生分歧。
- 不使用反射、`dynamic` 和运行时代码生成，原因同 Native AOT。

文体（注释、文档、README、帮助文本、诊断消息通用）：

- **采用正式的技术写作文体。** 注释与文档是规范性文本而非叙述。每句陈述一项事实、约束或理由，不写铺垫、感想和修辞。
- **不拟人。** 代码、文件、格式、程序和测试不作为有意志的主语：不写 says、tells、knows、asks、wants、means、cares、decides、promises，也不写「它说」「它知道」「它想要」。改用 returns、indicates、records、specifies、reports、detects、requires、rejects，或「返回」「表示」「记录」「规定」「报告」「拒绝」。用户、作者、调用方、agent 等真实行为主体可以作主语。
- **用术语，不用描述性转述。** 没有通用术语时，首次出现给出定义，之后始终沿用同一名称。本项目的术语（hub、daemon、root、禁止列表、负责人、出站审核、入站审核、唤醒）以 `docs/Design.md` 为准。
- **标题、分组名和列表标签用名词或名词短语。** 写 Motivation、Rationale，不写 Why、How it works。主语从句不可用，宾语从句少用。
- **条件用 if。** 不把 where 用作条件状语。
- **不用口语短语。** 不写 whatever else、for good、as it stands、on its own、at a glance 这类说法，改为准确的书面表达。
- **句子完整。** 不写片段句、逗号粘连句和反问句。不以 So、Hence、That is why 开头叙述因果，改为在同一句中用 because、therefore 表明。不对读者使用第二人称。
- 中文文本同样适用：用书面语，不用「别」「搞」「就行」「得（表必须）」「啥」「反正」「其实」「说白了」等口语词。标题不用「为什么」「怎么做」，改用「动机」「设计理由」「实现方式」。「不要」「必须」等规范性祈使句不属于口语，照常使用。

注释：

- 公开与 internal 成员使用 XML 文档注释（`///`）。`<summary>` 以动词开头（Returns、Reads、Rejects），布尔查询写 Returns whether …；`<returns>` 写明每种情况的返回值；可能抛出的异常写 `<exception>`。
- 引用代码元素使用 `<see cref="..."/>`、`<paramref name="..."/>`、`<c>...</c>`，不使用反引号或引号。
- private 成员与实现细节使用普通的 `//`。
- **注释中不要使用破折号，也不要用分号连接从句。** 应断句处即断句。使用美式拼写。
- **几个词能说清的内容不写成一段。** 注释说明约束、所有权、生命周期、线程安全，以及「为何只能如此实现」。不复述签名已经表明的内容。
- **不写考古式注释。** 保留「为何现在必须如此实现」，删除「以前如何、后来修正」。但记录**曾经的实现错误**的注释必须保留，**有明确理由而否定的做法**同样保留。涉及安全底线的代码必须注明所防范的攻击方式。
- 全项目通用的约定写在本文档中，不要在每个使用处重复解释。

Markdown：

- **一段即一行**，不要按固定列宽手动折行。代码块、表格、列表项照常处理。
- `docs/` 下的文件名采用大驼峰，例如 `docs/Design.md`、`docs/WireProtocol.md`。
- 文件末尾不留多余的空行。
- 文档用中文书写，代码、标识符、注释和提交信息用英文。

修改后对自己改动过的文件运行 `dotnet format --include <文件>`，不要格式化整个解决方案。

## 构建与验证

- 测试框架使用 xUnit。`tests/` 下的测试项目与 `src/` 下的项目一一对应，例如 `tests/AgentMailbox.FileSystem.Tests/` 对应 `src/AgentMailbox.FileSystem/`，目录结构与被测项目相同。
- **一个 `XxxTests.cs` 对应一个 `Xxx.cs`**，名称一一对应，以便从目录列表判断哪些类型尚无测试。
- 端到端测试位于 `tests/AgentMailbox.IntegrationTests/`，在同一进程内启动 hub 与多个 daemon，不依赖网络和真实机器。
- **确认测试通过之前，先确认构建的退出码为 0。**
- 新增测试后确认断言确实被执行，空的测试集同样会「通过」。
- 区分断言的是当前行为还是设计意图，测试可能只是将缺陷固化了下来。
- **完成一项行为的测试后，将缺陷放回，确认测试会失败。** 修改一行、重新构建、运行、还原。安全底线相关的测试必须执行这一步。
- 发布 AOT 产物后确认没有 trimming 与 AOT 警告（`IL2xxx`、`IL3xxx`）。

## 提交

- **提交信息不带任何 AI 署名**，不写 `Co-Authored-By`，不写 `Generated with`。
- **只写一行**，格式为 `<type>(<scope>): <Subject>`，不写正文。设计理由写在代码注释和 `docs/` 中。
  - `type` 取 `feat`、`fix`、`docs`、`refactor`、`test`、`build`、`chore` 之一，小写。
  - `scope` 为受影响的组件，小写，例如 `hub`、`daemon`、`cli`、`core`、`protocol`。改动不限于单个组件时省略 `scope` 及括号。
  - `Subject` 使用英文、首字母大写的祈使句和美式拼写，句末不加句号。
  - 示例：`docs: Add readme`、`feat(daemon): Add review queue`、`fix(core): Fix symlink escape in root resolver`。
- **一个提交只做一件事。** 同一个文件包含两批改动时，分批暂存后分别提交，不要为了省去拆分步骤而暂存整个文件。
- 每个提交自身必须能够构建并通过测试。
- **未经授权不要 commit，更不要 push。** 修改完成后保留工作区，待作者同意后再提交。

## 判断与沟通

- **断言之前先验证。** 「文档上说可以」不等于「实际可以这样使用」，尤其是各 agent CLI 的参数与行为。
- **先测量，再下结论。** 结论必须来自编译器、运行结果或官方文档，不要凭记忆断言。
- **探针本身也可能出错。** 结果异常时先怀疑探针。
- 用户的质疑通常是正确的，**应先重新验证，而不是辩护**。
- 发现自己有误时直接更正，并注明原判断的错误所在。
- 不确定时明确说明不确定，不要以推测填补。

## 文档位置

| 内容 | 位置 |
|---|---|
| 系统设计（权威） | `docs/Design.md` |
| 单个组件的协议与接口 | `docs/<名称>.md`，如 `docs/WireProtocol.md` |
| 项目状态与待办事项 | `docs/Status.md` |
| 值得长期保留的经验与设计记录 | `docs/claude/`（codex 写入 `docs/codex/`） |
| 问题清单、交接、临时分析、参考资料副本 | `.cache/claude/`、`.cache/codex/`（已 gitignore） |
| 面向用户的说明 | `README.md`、`docs/` |
