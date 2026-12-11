# CLAUDE.md

本文件是给在本仓库中工作的 coding agent（Claude Code、Codex 等）看的指引，只列出最重要的约束。代码编写、注释与测试的详细规范见 [`docs/Development.md`](docs/Development.md)，开始写代码之前必须阅读。

## 项目概述

agent-mailbox 是一个供多台机器上的 coding agent 互发消息、协作完成任务的邮箱系统，同时提供一个可信的文件工具，以统一的接口访问本地和远程文件。

系统设计**以 [`docs/Design.md`](docs/Design.md) 为唯一权威**。该文档与代码冲突时修改代码，不要为迁就实现而修改文档；确需修改设计时，先与作者确认。

当前状态：M1（基本收发）、M2（审核）、M3（只读文件操作）、M4（写入文件操作）与 M5（唤醒）已实现，进度与已知差异见 `docs/Status.md`。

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
5. **每个审核操作都必须验证负责人身份，不提供审核免密。** 本机确需保存凭证时，只能保存加盐哈希，并且只能保存在 root 拥有、权限为 `0600` 的文件中，处理方式与 `/etc/shadow` 相同。不得保存明文密码，不得将密码、哈希或审核会话写入 agent 所在用户可读的文件。
6. **唤醒 agent 时，提示中不得包含消息正文。** 提示只说明新消息的数量，以防止提示注入。

## 技术栈

- C#，.NET 10。三个程序均以依赖框架（framework-dependent）的方式发布，不使用 Native AOT。
- `mailbox-hub` 使用 ASP.NET Core。控制台使用 Vue 3、Vite 与 TypeScript。
- 引入新的第三方依赖之前，先与作者确认。

## 仓库布局

- **所有代码与构建文件位于 `src/`**，仓库根目录只保留 `README.md`、`CLAUDE.md`、`AGENTS.md`、`LICENSE`、`.gitignore` 与 `docs/`。不要在根目录添加工具链文件。
- `dotnet` 命令在 `src/` 下执行，或以 `dotnet build src/AgentMailbox.slnx` 的形式指定解决方案。
- **项目依赖关系固定**：`Cli`、`Hub`、`Daemon` 引用 `Protocol`，只有 `Daemon` 引用 `FileSystem`，只有 `FileSystem` 引用 `Foundation.IO`。`Foundation.*` 不引用任何项目。新增项目引用之前先与作者确认，完整规则见 `docs/Development.md`。

## 文体

以下规则适用于注释、文档、README、帮助文本与诊断消息。

- **采用正式的技术写作文体。** 注释与文档是规范性文本而非叙述。每句陈述一项事实、约束或理由，不写铺垫、感想和修辞。
- **不拟人。** 代码、文件、格式、程序和测试不作为有意志的主语：不写 says、tells、knows、asks、wants、means、cares、decides、promises，也不写「它说」「它知道」「它想要」。改用 returns、indicates、records、specifies、reports、detects、requires、rejects，或「返回」「表示」「记录」「规定」「报告」「拒绝」。用户、作者、调用方、agent 等真实行为主体可以作主语。
- **用术语，不用描述性转述。** 没有通用术语时，首次出现给出定义，之后始终沿用同一名称。本项目的术语（hub、daemon、root、禁止列表、负责人、出站审核、入站审核、唤醒）以 `docs/Design.md` 为准。
- **标题、分组名和列表标签用名词或名词短语。** 写 Motivation、Rationale，不写 Why、How it works。主语从句不可用，宾语从句少用。
- **条件用 if。** 不把 where 用作条件状语。
- **不用口语短语。** 不写 whatever else、for good、as it stands、on its own、at a glance 这类说法，改为准确的书面表达。
- **句子完整。** 不写片段句、逗号粘连句和反问句。不以 So、Hence、That is why 开头叙述因果，改为在同一句中用 because、therefore 表明。不对读者使用第二人称。
- 中文文本同样适用：用书面语，不用「别」「搞」「就行」「得（表必须）」「啥」「反正」「其实」「说白了」等口语词。标题不用「为什么」「怎么做」，改用「动机」「设计理由」「实现方式」。「不要」「必须」等规范性祈使句不属于口语，照常使用。

## Markdown

- **一段即一行**，不要按固定列宽手动折行。代码块、表格、列表项照常处理。
- `docs/` 下的文件名采用大驼峰，例如 `docs/Design.md`、`docs/WireProtocol.md`。
- 文件末尾不留多余的空行。
- 文档用中文书写，代码、标识符、注释和提交信息用英文。
- **纳入版本控制的文件不得包含部署环境的信息**，包括 IP 地址、主机名、端口、系统用户名、本机路径、密钥与主机密钥指纹。文档中以 `<主机>`、`<端口>` 等占位符代替，实际值由负责人另行告知。示例中使用 `hub.example.org`、`ws1` 这类虚构的名称。

## 提交

- **提交信息不带任何 AI 署名**，不写 `Co-Authored-By`，不写 `Generated with`。
- **只写一行**，格式为 `<type>(<scope>): <Subject>`，不写正文。
  - `type` 取 `feat`、`fix`、`docs`、`refactor`、`test`、`build`、`chore` 之一。
  - `scope` 为受影响的组件，例如 `hub`、`daemon`、`cli`、`protocol`、`filesystem`。改动不限于单个组件时省略 `scope` 及括号。
  - `Subject` 使用英文、首字母大写的祈使句，句末不加句号。
  - 示例：`docs: Add readme`、`feat(daemon): Add hub connection`、`fix(filesystem): Fix symlink escape in root resolver`。
- **一个提交只做一件事**，每个提交自身必须能够构建并通过测试。
- **未经授权不要 commit，更不要 push。**

## 判断与沟通

- **断言之前先验证，先测量再下结论。** 结论必须来自编译器、运行结果或官方文档，尤其是各 agent CLI 的参数与行为。
- 用户的质疑通常是正确的，**应先重新验证，而不是辩护**。发现自己有误时直接更正。
- 不确定时明确说明不确定，不要以推测填补。

## 文档位置

| 内容 | 位置 |
|---|---|
| 系统设计（权威） | `docs/Design.md` |
| 开发规范 | `docs/Development.md` |
| 单个组件的协议与接口 | `docs/<名称>.md`，如 `docs/WireProtocol.md` |
| 项目状态与待办事项 | `docs/Status.md` |
| 值得长期保留的经验与设计记录 | `docs/claude/`（codex 写入 `docs/codex/`） |
| 问题清单、交接、临时分析、参考资料副本 | `.cache/claude/`、`.cache/codex/`（已 gitignore） |
| 面向用户的说明 | `README.md`、`docs/` |
