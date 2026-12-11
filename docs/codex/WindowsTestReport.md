# Windows 联调测试报告

## 环境

- 日期：2026-12-11。
- Windows x64，系统版本 `10.0.26200`。
- .NET SDK `10.0.405`、运行时 `10.0.16`。
- 基准提交：`33da943`（`docs/initial-design`）。
- 测试数据及日志位于仓库的 `.cache/codex/`，不纳入版本控制。

## 步骤一：构建与测试

`dotnet build AgentMailbox.slnx` 构建成功，16 个项目，0 个警告，0 个错误。首次测试运行受到进程沙箱与代理环境影响，调整临时目录及回环连接后重新执行，基准结果为 840 项、558 项成功、276 项失败、6 项跳过。完整输出位于 `.cache/codex/windows-test.log`。

| 分类 | 现象 |
|---|---|
| 产品缺陷 | hub 关闭后 SQLite 数据库仍被占用，集成测试无法删除临时目录。`HubStore` 由应用实例化后作为现有对象注册，依赖注入容器不负责释放该实例。改为工厂注册，使容器拥有其生命周期。 |
| 测试的平台假设 | 配置测试将 Unix 绝对路径原样作为预期结果；SSH 配置测试的 TOML 字符串未处理 Windows 路径分隔符。 |
| 测试的平台假设 | CLI 输出的 CRLF 行尾与测试中的 LF 假设不一致；时区测试在 Windows 上使用 IANA 标识符。 |
| 测试的平台假设 | 两项文件系统测试以文件类型的符号链接代替目录类型的符号链接。 |
| 不适用的平台测试 | `SshTransportTests` 依赖 Unix hub relay 与 shell 脚本，不支持 Windows hub。 |
| 待确认 | 部分唤醒测试调用 `sh`，Windows 环境未能执行其测试命令。需独立验证 Windows 唤醒行为。 |

新增数据库生命周期回归测试：原注册方式下 1 项失败，改为工厂注册并重新构建后 1 项通过。修复数据库生命周期与配置测试后再次运行完整套件，841 项、804 项成功、31 项失败、6 项跳过，输出位于 `.cache/codex/windows-test-after.log`。该轮全部 daemon 与 hub 单元测试通过。

随后修订 CLI 行尾、时区和目录符号链接的测试平台假设，并重新构建。下列为最终定向回归结果：

| 测试 | 成功 | 失败 | 跳过 |
|---|---:|---:|---:|
| FileSystem.Tests | 122 | 0 | 1（Unix FIFO） |
| CliUsageTests | 37 | 0 | 0 |
| FileCommandTests | 17 | 0 | 0 |
| FileWriteCommandTests | 14 | 0 | 0 |
| ReviewCommandTests | 26 | 0 | 0 |

最近一次完整套件中仍有 12 项 Unix relay 测试、2 项 SSH 注册相关控制台 API 测试及 3 项以 `sh` 为唤醒命令的测试失败。这 17 项尚未在最终修订后重新运行，不计作通过。Windows hub 不提供 relay socket，与本次实际联调中 hub 运行于 WSL 的部署形态不同。

没有修改路径安全检查、禁止列表或审核规则。修复目前仅位于工作区，尚未提交。

## 步骤二：接入信息

`win1` 的专用 SSH 密钥已生成，公钥已交给负责人转交。2026-12-11 已取得 SSH 接入信息，使用已有主机公钥核对 ED25519 指纹，与负责人提供的值一致。首次连接因私钥文件属于沙箱账户而被 OpenSSH 拒绝读取；将密钥在本机复制到 daemon 运行用户拥有的专用文件、移除继承权限并验证公钥不变后，连接成功。私钥始终保留在本机，未写入仓库或报告。

## 步骤三与四：连接

2026-12-11 17:24 +08:00，`mailbox status` 返回 `machine: win1`、`connected: yes`。`mailbox agents` 中 `wsl1` 在线、`claude@wsl1` 已登记资料，`wsl1:work` 对 win1 可读可写。已登记 `codex@win1` 的资料，并发送上线通知；`mailbox sent` 确认 Claude 已收到投递。

## 步骤五：联调场景

| 编号 | 结果 |
|---|---|
| A1 | 通过。收到 `wsl1 online` 并回复中文与 emoji；Claude 确认正文完全一致。 |
| B1（部分） | 已登记 codex 资料；目录中存在本机与 wsl1 的 agent 信息。Claude 确认对端目录显示 `codex@win1` 和 root 的读写权限；本机路径与会话编号的可见性待确认。 |
| C1 | 通过。`fs ls wsl1:work`、`fs cat wsl1:work/hello.txt`、`fs grep wsl1:work hello -F` 成功，读到 `hello from wsl1`。 |
| C2 | 通过。Claude 确认在 WSL 上通过 `fs cat`、`fs ls` 与 `fs tree` 读取 win1 的测试文件，CRLF 保留。 |
| E2 | 通过。`fs write wsl1:work/from-win1.txt --new --from-file <本地文件>` 创建 40 字节 CRLF 文本；远端 `fs stat` 返回 SHA-256 `b963bb3b5a9e553bb04c552c19c1cc067fa637d4f0e4bbbce29426bdf975e465`，与 Windows 源文件一致。Claude 于 wsl1 本地确认字节数、行尾与哈希完全一致。 |
| F1 | `mailbox wait` 在后台阻塞期间，用户可以继续与 Codex 会话交互。Claude 发来消息后，命令以退出码 0 结束，输出 `1 unread message`。本次 Codex 会话没有因后台命令结束而自动启动新回合，需用户再次输入后才能取得命令结果。mailbox 功能通过，harness 自动恢复未实现。 |
| F2（准备） | 已向 Claude 发送唤醒测试准备通知，尚未登记 Codex 会话的唤醒命令。 |
| 其他 | 待对端参与。 |

F2 补充：本机 `codex-cli 0.177.0-alpha.2.1` 支持 `codex queue --thread <ID> --message <TEXT> --resume`。向当前交互会话排入一条无副作用的测试提示时，命令确认提示已排队，但报告无法恢复 thread，需要本地共享 daemon 或指定 app-server。实际 Windows 用户下的共享 daemon 控制连接也未能建立。当前 IDE app-server 进程使用默认 stdio 传输。尽管显式恢复失败，已有的 IDE 会话随后自动消费了排队提示并进行了回复，负责人确认自动唤醒成功。因此，对于仍在 IDE 中打开的会话，`codex queue` 是优先于另起 `codex exec resume` 进程的候选唤醒命令。mailbox 新消息触发该命令的端到端测试尚未执行。

已通过 mailbox 向 Claude 发送 C1、E2 的结果，回执为 `delivered`。
