# 开发规范

本文档记录代码编写、注释与测试的详细规范。文体与 Markdown 规则见 `CLAUDE.md`。`CLAUDE.md` 只列出最重要的约束，二者冲突时以 `CLAUDE.md` 为准。

## 结构

- 项目名称采用 `AgentMailbox.<组件>` 的形式，每个项目一个同名目录。与本项目业务无关的通用组件位于 `AgentMailbox.Foundation.<领域>` 类库中。
- **所有代码与构建文件位于 `src/`，仓库根目录只保留 `README.md`、`CLAUDE.md`、`AGENTS.md`、`LICENSE`、`.gitignore` 与 `docs/`。** 不要在根目录添加 `global.json`、`Directory.Build.props`、解决方案文件或其他工具链文件。该布局与 `microsoft/semantic-kernel`、`microsoft/autogen` 的 `dotnet/` 目录相同。
- `dotnet` 命令在 `src/` 下执行，或以 `dotnet build src/AgentMailbox.slnx` 的形式指定解决方案，因为 `global.json` 与 `Directory.Build.props` 位于 `src/`。

```
src/
  AgentMailbox.slnx
  Directory.Build.props             # shared settings: net10.0, Nullable, TreatWarningsAsErrors
  Directory.Packages.props          # central package version management
  global.json
  .editorconfig
  AgentMailbox.Foundation.Text/     # class library: unified diff and strict patch, glob, ULID
  AgentMailbox.Foundation.IO/       # class library: directory-relative file access without following links
  AgentMailbox.Foundation.Security/ # class library: password hashing
  AgentMailbox.Protocol/            # class library: message model, addresses, frames, local IPC, JSON source gen
  AgentMailbox.FileSystem/          # class library: root resolution, path validation, deny list, file operations
  AgentMailbox.Daemon/              # executable mailboxd
  AgentMailbox.Hub/                 # executable mailbox-hub (ASP.NET Core)
  AgentMailbox.Cli/                 # executable mailbox, includes the mcp subcommand
  AgentMailbox.WebConsole/          # Vue single-page application, not a .NET project
  AgentMailbox.<项目>.Tests/         # unit tests, next to the tested project
  AgentMailbox.IntegrationTests/    # hub and multiple daemons in one process
```

- **项目依赖关系固定如下**，新增引用前先与作者确认：

  | 项目 | 引用 |
  |---|---|
  | `Foundation.Text`、`Foundation.IO`、`Foundation.Security` | 无 |
  | `Protocol` | `Foundation.Text` |
  | `FileSystem` | `Foundation.IO`、`Foundation.Text` |
  | `Daemon` | `Protocol`、`FileSystem`、`Foundation.Text` |
  | `Hub` | `Protocol`、`Foundation.Security` |
  | `Cli` | `Protocol`、`Foundation.Text` |

- `Cli` 与 `Hub` 不得直接或间接引用 `FileSystem` 与 `Foundation.IO`，以便在编译期保证文件操作只能由目标机器的 daemon 执行。`IntegrationTests` 中的 `ProjectReferenceTests` 检查该规则。
- `Foundation.*` 不包含本项目的业务规则，例如 root、禁止列表、审核与协议帧，也不依赖 ASP.NET Core。它们以自身的异常类型报告错误，例如 `FileAccessException` 与 `PatchException`，由使用方转换为本项目的错误码。`FileSystem` 中的 `NativeFileAccess` 是对 `Foundation.IO` 的唯一调用入口，负责该转换。
- `Protocol` 与 `FileSystem` 不依赖 ASP.NET Core。`FileSystem` 不依赖 `Protocol`，协议请求与文件操作之间的转换由 `Daemon` 完成。
- **`Program.cs` 只包含入口与参数分派。** 测试项目直接引用可执行项目，不为每个程序另设一个库项目。
- 命名空间与项目名、目录一致，例如 `src/AgentMailbox.FileSystem/Paths/RootResolver.cs` 的命名空间为 `AgentMailbox.FileSystem.Paths`。使用 file-scoped namespace。
- 一个文件只定义一个顶层类型，文件名与该类型同名。

## 命名

- 遵循 .NET 命名规范：类型、方法、属性、事件、常量和枚举成员采用大驼峰；参数与局部变量采用小驼峰；私有字段采用 `_camelCase`；接口以 `I` 开头。
- 异步方法以 `Async` 结尾，`CancellationToken` 作为最后一个参数。
- 缩写词按单词处理：写 `JsonFrame`、`HubUrl`、`Sha256`，不写 `JSONFrame`、`HubURL`。

## 语言特性

- 所有项目启用 `<Nullable>enable</Nullable>` 与 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`。不要用 `!` 抑制可空警告，除非紧邻处有注释说明为何该值不可能为 null。
- 可能不存在的结果返回可空类型（`T?`）。仅在与 BCL 的解析类接口保持一致时使用 `bool TryXxx(..., out T)` 模式。不要用特定值表示「不存在」。
- **契约性常量集中定义**，不要在使用处就地定义。协议版本、帧大小上限、默认禁止列表等值定义在 `AgentMailbox.Protocol` 或 `AgentMailbox.FileSystem` 的常量类中，因为定义在两处必然导致取值在不知不觉中产生分歧。
- JSON 与 TOML 的序列化统一通过 source-generated context 进行，不直接调用基于反射的重载，以保证序列化选项只在一处定义。

## 注释

- 公开与 internal 成员使用 XML 文档注释（`///`）。`<summary>` 以动词开头（Returns、Reads、Rejects），布尔查询写 Returns whether …；`<returns>` 写明每种情况的返回值；可能抛出的异常写 `<exception>`。
- 引用代码元素使用 `<see cref="..."/>`、`<paramref name="..."/>`、`<c>...</c>`，不使用反引号或引号。
- private 成员与实现细节使用普通的 `//`。
- **注释中不要使用破折号，也不要用分号连接从句。** 应断句处即断句。使用美式拼写。
- **几个词能说清的内容不写成一段。** 注释说明约束、所有权、生命周期、线程安全，以及「为何只能如此实现」。不复述签名已经表明的内容。
- **不写考古式注释。** 保留「为何现在必须如此实现」，删除「以前如何、后来修正」。但记录**曾经的实现错误**的注释必须保留，**有明确理由而否定的做法**同样保留。涉及安全底线的代码必须注明所防范的攻击方式。
- 全项目通用的约定写在本文档或 `CLAUDE.md` 中，不要在每个使用处重复解释。

## 格式化

- 修改后对自己改动过的文件运行 `dotnet format --include <文件>`，不要格式化整个解决方案。

## 测试与验证

- 测试框架使用 xUnit v3。测试项目与被测项目并列位于 `src/`，名称为被测项目名加 `.Tests` 后缀，例如 `src/AgentMailbox.FileSystem.Tests/` 对应 `src/AgentMailbox.FileSystem/`，目录结构与被测项目相同。`Directory.Build.props` 依据 `Tests` 后缀为测试项目添加 xUnit 引用。该布局与 `microsoft/semantic-kernel` 的 `dotnet/src/` 相同。
- **一个 `XxxTests.cs` 对应一个 `Xxx.cs`**，名称一一对应，以便从目录列表判断哪些类型尚无测试。
- 端到端测试位于 `src/AgentMailbox.IntegrationTests/`，在同一进程内启动 hub 与多个 daemon，不依赖网络和真实机器。
- **确认测试通过之前，先确认构建的退出码为 0。**
- 新增测试后确认断言确实被执行，空的测试集同样会「通过」。
- 区分断言的是当前行为还是设计意图，测试可能只是将缺陷固化了下来。
- **完成一项行为的测试后，将缺陷放回，确认测试会失败。** 修改一行、重新构建、运行、还原。安全底线相关的测试必须执行这一步。缺陷还原后重新构建，再运行真实程序，否则运行的仍是带缺陷的二进制。

## 控制台前端

- `src/AgentMailbox.WebConsole/` 是 Vue 3 与 TypeScript 项目，依赖由 `package.json` 与 `package-lock.json` 固定。需要 Node.js LTS。
- 在该目录下执行 `npm ci` 安装依赖，`npm run build` 进行类型检查并构建到 `src/AgentMailbox.Hub/wwwroot/`，`npm test` 运行 Vitest 测试，`npm run dev` 启动开发服务器并将 `/api` 转发到环境变量 `MAILBOX_HUB_URL` 指定的 hub（默认 `http://127.0.0.1:8080`）。
- `wwwroot/` 是构建产物，不纳入版本控制。hub 构建时将其复制到输出目录，hub 从可执行文件旁的 `wwwroot/` 提供页面。`dotnet build` 不依赖 Node.js，未构建前端时 hub 只提供 API。
- TypeScript 启用 `strict`、`noUncheckedIndexedAccess` 与 `exactOptionalPropertyTypes`。
- **消息内容是不可信文本，只通过文本插值渲染，不使用 `v-html`。** hub 的内容安全策略禁止内联脚本与外部资源，构建产物不得依赖内联脚本或样式。
- 所有 API 调用经过 `src/api.ts`，由其统一添加防跨站请求伪造的请求头并处理会话失效。
