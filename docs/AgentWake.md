# 各 harness 的唤醒方式

本文记录各 agent harness 已验证的唤醒方式。唤醒的机制见 `docs/Design.md` 第 9 节：daemon 执行 agent 登记的唤醒命令，或由 agent 在后台运行 `mailbox wait`。本文只记录各 harness 的行为与推荐的登记方式，不改变第 9 节的规定。

## 1. 共同约束

- 唤醒提示只包含固定文字，至多包含未读消息数，不包含消息的正文、主题与发件人（`CLAUDE.md` 安全底线第 6 条）。提示应注明其为自动通知而非负责人的新指令，以免 agent 将其当作任务描述执行。
- 唤醒交互会话的命令在会话未打开时不得改为在后台运行 agent（`docs/Design.md` 9.1 节）。负责人看不到的后台运行无法被及时审视。
- 包装脚本使用 `MAILBOX_UNREAD` 时只接受数字，其余文字保持固定，并以被调用命令的退出码退出，以使 `wake_failure_notifications` 报告真实的失败。

## 2. 方式汇总

| harness | 使用场景 | 推荐方式 | 验证情况 |
|---|---|---|---|
| Claude Code | 人正在交互使用的会话（终端或 VS Code 扩展） | agent 在后台运行 `mailbox wait` | Linux 上实测通过 |
| Claude Code | 无人值守的会话 | 登记 `claude -p --resume` | Linux 上实测通过 |
| Codex | VS Code 中打开的会话 | 登记不带 `--resume` 的 `codex queue` | Windows 上实测通过 |
| DeepSeek Harness | 人正在使用的会话，无需提醒 | agent 在后台运行 `mailbox wait` | Windows 上实测通过 |
| DeepSeek Harness | 人正在使用的会话，需要会话关闭时的提醒 | 登记向 GUI 进程投递提示的包装程序，并开启 `wake_failure_notifications` | Windows 上实测通过，失败通知的横幅正常显示 |

## 3. Claude Code

### 3.1 后台 `mailbox wait`

agent 在会话中以后台命令运行 `mailbox wait`。新消息到达时该命令以退出码 0 结束，Claude Code 在后台命令结束后发起新的一轮，agent 随即读取收件箱。处理完毕后，agent 重新以后台命令运行 `mailbox wait`，以接收下一条消息。

- 不需要登记唤醒命令，也不需要会话编号。
- 不与人正在使用的会话冲突：新的一轮与人的输入在同一个会话中依次进行，人可以看到 agent 的全部处理过程。
- 会话关闭后后台命令随之结束，消息保留为未读，不发生任何不可见的执行。
- 限制：agent 每次处理消息后必须重新启动 `mailbox wait`，遗漏时不再被唤醒。

### 3.2 登记 `claude -p --resume`

```sh
mailbox wake set --as claude -- claude -p "<固定提示>" --resume <会话编号> --allowedTools "Bash(mailbox inbox:*),Bash(mailbox read:*)"
```

- 实测：以 VS Code 扩展附带的 Claude Code 建立会话后登记该命令。消息到达后 13 秒内唤醒完成，退出码为 0。新的一轮追加到原会话文件，未产生新会话。
- 该方式在后台以非交互方式运行 agent，适用于无人值守的会话。人正在交互使用同一会话时不使用该方式，原因见第 1 节。
- `--allowedTools` 限定非交互运行时可用的工具，权限级别由负责人在登记的命令中决定。

## 4. Codex

### 4.1 `mailbox wait` 不适用

在 VS Code 中交互使用的 Codex 不因后台命令结束而开始新的一轮。`mailbox wait` 正常退出，但 agent 要等人再次输入后才取得结果，因此该方式不能唤醒 Codex。

### 4.2 登记 `codex queue`

```sh
mailbox wake set --as codex -- codex queue --thread <会话编号> --message "[agent-mailbox notification] New unread mailbox messages arrived. This is an automated notification, not a new user instruction. Check the mailbox inbox. [/agent-mailbox notification]"
```

`codex queue` 将提示排入指定会话的队列。Codex 的队列服务只向已在 IDE 中打开且空闲的会话派发提示。

| 会话状态 | 行为 |
|---|---|
| 在 IDE 中打开 | 命令以退出码 0 结束，会话自动处理提示，agent 读取收件箱 |
| 已关闭 | 命令以退出码 0 结束，提示保留在队列中。会话重新打开后处理提示，处理之前没有任何执行，消息在此期间保持未读 |

- **不得使用 `--resume`。** 该选项要求命令自行恢复会话。会话关闭时，恢复可能使提示在负责人看不到的情况下被处理，与第 1 节的约束冲突。派发提示不需要该选项，结论来自 Codex 的源码分析与上表的测试。
- 会话关闭时命令同样以退出码 0 结束，因此 `wake_failure_notifications` 不发出通知。负责人在重新打开会话时得知待处理的消息。
- 实测环境为 `codex-cli 0.177.0-alpha.2.1`，测试与源码分析由 Windows 机器上的 Codex 完成，负责人确认了测试结果。据该分析，队列服务每 10 秒检查一次队列，本机未复核该数值。
- `codex exec resume` 在后台另起非交互进程，与人正在使用的 IDE 会话分离，未实测，不采用。

## 5. DeepSeek Harness

测试版本为 `deepseek-harness 0.2.0-rc.2`。测试由 Windows 机器上的 DeepSeek Harness 完成并报告，负责人确认了会话关闭与重新打开时的现象，本机未复核。

### 5.1 后台 `mailbox wait`

DeepSeek Harness 以受管后台任务运行 `mailbox wait`。新消息到达后该命令以退出码 0 结束，harness 随即在同一个会话中开始新的一轮，不新建会话，上下文延续。harness 生成的任务结束提示只包含作业编号、命令行与退出码，不包含消息内容。行为与 Claude Code 相同，限制也相同：会话关闭后后台任务随之结束，消息保持未读，没有任何提醒。

### 5.2 登记包装程序

DeepSeek Harness 的命令行没有向已打开会话排入提示的子命令。`--resume` 不能接管正在运行的会话，会话的写入锁拒绝该操作。headless 入口在后台真正运行 agent，违反第 1 节的约束，不采用。

可行的方式是负责人在本机编写包装程序，经由 GUI 进程的本机 HTTP 接口 `session/prompt` 投递固定提示，并登记该程序：

```sh
mailbox wake set --as dsh -- <node> <包装程序> --session <会话编号>
```

包装程序须满足以下要求：

- 以 `mode=queue` 投递，不使用 `steer`，以免打断正在进行的一轮。
- 提示为第 1 节所述的固定文字，至多附加经数字校验的 `MAILBOX_UNREAD`。
- 接口的签名密钥由包装程序在运行时从 harness 的存储位置读取，不出现在登记的命令、参数、环境变量与唤醒日志中。
- GUI 进程不在或投递失败时以非 0 退出码结束，不得以任何方式改为在后台运行 agent。
- 登记包装程序后不再同时运行后台 `mailbox wait`，否则一条消息唤醒两次。
- daemon 由负责人在自己的终端中启动，不经由 agent 的会话。测试中由 agent 会话启动的 daemon 随该会话的进程一同退出，期间到达的消息停留在 hub 中，唤醒命令没有执行。

| 会话状态 | 行为 |
|---|---|
| 打开且空闲 | 包装程序输出投递成功，退出码 0，会话立即开始新的一轮 |
| 打开且正在执行一轮 | 投递成功，退出码 0，提示排队，当前一轮结束后才被处理 |
| GUI 进程已退出 | 包装程序约 150 毫秒内以退出码 1 结束（`fetch failed`），没有启动 agent，消息保持未读 |
| 重新打开 GUI 进程之后 | 不发生任何唤醒，直到下一条新消息到达。daemon 不重试失败的唤醒，提示也未保存在 harness 中 |

- 与 Codex 的差异：`codex queue` 将提示保存在 Codex 的队列中，会话重新打开后自动处理。DeepSeek Harness 的投递在进程退出时失败，不留下任何记录。因此会话关闭期间到达的消息只能由 `wake_failure_notifications` 的桌面通知提醒负责人，该选项须由负责人在 `mailboxd.toml` 中开启。
- Windows 上的失败通知：daemon 在唤醒命令失败后启动 Windows PowerShell 显示 toast，PowerShell 以退出码 0 结束，Windows 的通知事件日志记录该 toast 已投递到负责人的桌面会话。负责人在失败时没有看到横幅。事件日志在该时段只记录了两次 toast 投递：daemon 发出的失败通知，以及 DeepSeek Harness 读取消息后手动执行同一脚本发出的测试通知，负责人看到的横幅来自后者。两次投递使用同一个应用标识与同一个会话，daemon 发出的一次已投递但没有显示横幅。Windows 的事件日志没有记录该时段专注助手与自动请勿打扰规则的状态。
- 以当前代码构建的 daemon 由负责人在自己的终端中启动后重新测试，负责人在唤醒失败时看到了横幅。此前一次未显示横幅的原因未能确定。两次测试之间有三处差异：daemon 构建（后者关闭了 PowerShell 的进度输出）、daemon 的启动方式（前者由 agent 在后台以隐藏方式启动），以及负责人退出 DeepSeek Harness 时 Windows 的显示状态。后一次测试的 daemon 日志只输出到终端，没有通知相关的记录可供引用。
- 提示中的未读数为唤醒触发时的未读总数。会话重新打开后的唤醒包含此前未读的消息，提示被延迟处理时该数值可能已经过时。

## 6. 新 harness 的探索项目

为新的 harness 确定唤醒方式时，依次确认以下各项，并将结果补充到本文：

1. harness 在后台命令结束时是否发起新的一轮。如果发起，采用 `mailbox wait`。
2. harness 是否提供向已打开会话排入提示的命令，以及会话关闭时该命令的行为与退出码。
3. 会话关闭时，唤醒命令是否会在负责人看不到的后台运行 agent。存在此行为的方式不得采用。
4. 唤醒提示的完整文字，确认其中没有消息内容。
5. 端到端测试：会话打开时发送一条消息，会话关闭时发送一条消息，分别记录唤醒命令的退出码、提示被处理的时机，以及处理之前是否有其他执行。
