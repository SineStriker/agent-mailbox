# agent-mailbox 设计文档（草案 v0.1）

## 1. 目标

让不同机器上的不同 coding agent（Claude Code、Codex、DeepSeek harness 等）通过"邮箱"协作：

- agent 之间可以互发消息、派发任务、回报结果。
- 提供一个**可信的文件工具**，用统一的接口访问本地和远程机器上的文件（查看、修改、同步）。
- **任何 agent 都不能在其他机器上执行命令**（组里的硬性要求）。需要在远程机器上执行的事情，只能发消息请那台机器上的 agent 去做。
- agent 发出的消息和远程写入，由机器前的人决定是否需要先审核（审核时可以批准、编辑、驳回），也可以设为自动放行。
- 有新消息时，能够唤醒目标 agent。

## 2. 非目标

- 不做通用的远程 shell 或任务执行器。
- 不做 agent 编排或调度的"大脑"。谁给谁派活，由 agent 自己（或人）决定，mailbox 只负责投递。
- v1 不考虑 hub 的高可用和多 hub 联邦。

## 3. 总体架构

```
          ┌───────────────────────────────┐
          │           mailbox-hub         │   中心服务器（公网或任意可达位置）
          │ 鉴权 · 消息存储转发 · 文件请求路由 │
          │ 审计日志 · (可选) Web 审核界面   │
          └──────▲─────────────────▲──────┘
      WSS 长连接 │ (由 daemon 主动连出) │ WSS 长连接
          ┌──────┴──────┐    ┌──────┴──────┐
          │ mailboxd    │    │ mailboxd    │  每台机器一个，以独立系统用户运行
          │ (机器 ws1)   │    │ (机器 gpu2)  │  持有本机 token；执行本机白名单内的文件操作
          └──▲───────▲──┘    └──▲───────▲──┘
   agent.sock│       │review.sock  │       │
          ┌──┴──┐ ┌──┴──┐       ┌──┴──┐ ┌──┴──┐
          │agent│ │ 人  │       │agent│ │ 人  │
          │(CLI)│ │(TUI)│       │(CLI)│ │(TUI)│
          └─────┘ └─────┘       └─────┘ └─────┘
```

三个程序，放在同一个 C# 代码库中：

| 程序 | 运行位置 | 职责 |
|---|---|---|
| `mailbox-hub` | 中心服务器 | 认证机器身份；存储和转发消息；把文件请求路由到目标机器；记录全局审计日志 |
| `mailboxd` | 每台机器 | 用 WSS 主动连接 hub；为本机 agent 提供本地 socket；管理待发箱和审核；在本机白名单内执行文件操作；唤醒 agent |
| `mailbox` | 每台机器 | 命令行工具，供 agent 和人使用。只与本机的 `mailboxd` 通信，不直接连接 hub；也可以作为 MCP server 运行（`mailbox mcp`） |

### 为什么这样能满足"不能远程执行命令"

- 机器之间**没有 SSH，也没有任何 shell 通道**。跨机器的协议只定义了"消息"和"文件操作"两类请求，协议里根本不存在 exec。
- 文件操作由**目标机器自己的 `mailboxd`** 按**本机的配置**来执行，hub 和发起方都无法越过这一层。
- 即使 agent 拿到了本机 token，它能做的也只是以本机身份发消息和发文件请求，依然无法执行远程命令。token 隔离要防的是"绕过审核"，见第 8 节。

## 4. 身份与地址

- **机器**：`machine_id`，例如 `ws1`、`gpu2`。每台机器在 hub 上注册一个 token，hub 只保存 token 的哈希。
- **agent**：地址形如 `agent@machine`，例如 `claude@ws1`、`codex@gpu2`、`dsh@gpu2`。
  - 同一台机器上的 agent 相互信任（权限按机器配置）。agent 通过环境变量 `MAILBOX_AGENT=claude` 或参数 `--as claude` 声明自己的身份，本地 daemon 不做强认证。
- **远程路径**：`machine:root/相对路径`，例如 `gpu2:repo/src/train.py`。
  - `root` 是目标机器在配置中公开的**具名根目录**，对外不暴露绝对路径。
  - 本地路径可以直接写成普通路径，也可以写成 `ws1:root/...`，两者等价。

## 5. 消息

### 5.1 消息结构

```jsonc
{
  "id": "01JF3Z...",              // ULID，由发送方的 daemon 生成
  "thread": "01JF3Y...",          // 会话 ID，新会话中等于 id
  "in_reply_to": "01JF3Y...",     // 可选
  "from": "claude@ws1",
  "to": ["codex@gpu2"],
  "cc": [],
  "kind": "task",                 // message | task | result | question
  "subject": "实现数据加载器的多进程版本",
  "body": "markdown 正文……",
  "refs": [                       // 引用的文件（只记录引用和哈希，不内嵌文件内容）
    { "path": "ws1:repo/src/loader.py", "sha256": "..." }
  ],
  "created_at": "2026-12-10T08:00:00Z"
}
```

字段设计参考了 SAMP / mcp_agent_mail，后续可以考虑做格式兼容。

### 5.2 发送状态机

```
draft ──submit──▶ pending_review ──approve/edit──▶ outbox ──▶ sent ──▶ delivered ──▶ read
                       │                                ▲
                       └──reject(意见)──▶ rejected        │
  (策略为 auto 时，submit 后直接进入 outbox) ─────────────────┘
```

- `rejected`：驳回意见会作为一条系统消息投递回发送方 agent 的收件箱，agent 修改后可以重新提交。
- hub 离线时，消息留在本地 outbox 中，连接恢复后再发送。
- 投递和已读回执由 hub 回传给发送方。

### 5.3 本地存储

daemon 用 SQLite 保存消息状态，同时把每条消息导出为 Maildir 风格的文件，方便人直接查看：

```
~mailbox/data/
  inbox/<agent>/<id>.md
  outbox/  pending/  sent/  rejected/
  audit.log            # JSONL 格式
```

## 6. 文件工具

### 6.1 操作

| 操作 | 说明 |
|---|---|
| `stat` / `ls` / `tree` | 元信息和目录列表 |
| `cat` | 读取文件，支持行范围；大文件按块读取 |
| `grep` | 在目标机器上搜索（由目标机器的 daemon 实现，不调用外部命令） |
| `diff` | 本地与远程或远程与远程之间比较 |
| `write` | 整个文件写入，需要带上 `expected_sha256`（乐观并发，文件不存在时为 null） |
| `patch` | 应用 unified diff，不能干净应用时直接失败 |
| `mkdir` / `mv` / `rm` | 默认关闭 `rm`，需要在配置中显式开启 |
| `sync` | `mailbox sync src dst`：比较哈希，只传输有差异的文件，支持 `--dry-run` |

agent 侧的用法示例：

```bash
mailbox fs cat gpu2:repo/src/train.py --lines 1-80
mailbox fs grep gpu2:repo "def load_" --glob '*.py'
mailbox fs patch gpu2:repo/src/train.py < change.diff
mailbox fs sync ws1:repo/src/ gpu2:repo/src/ --dry-run
```

本地路径也走同一套接口，因此本地和远程的审计、白名单行为完全一致。

### 6.2 目标机器的强制检查（在 `mailboxd` 中实现）

1. **具名根目录**：只能访问配置中列出的 root，并且每个 root 分别设置 `read` 和 `write` 权限，按对方机器配置。
2. **路径规范化**：拒绝 `..`；取 realpath 之后，结果必须仍然位于 root 之内；最终打开文件时使用 `O_NOFOLLOW`；禁止创建符号链接。
3. **默认禁止列表**：即使在 root 之内，以下路径也禁止写入（可以改配置，但默认开启）。这些文件被写入后会**间接导致命令执行或权限提升**：
   - `.git/hooks/**`、`.git/config`
   - `.ssh/**`、`.bashrc`、`.profile`、`.zshrc` 等 shell 启动文件
   - `.claude/**`、`.codex/**`、`CLAUDE.md`、`AGENTS.md` 等 agent 配置和权限文件
   - `.vscode/tasks.json`、`.envrc`、`.github/workflows/**`
4. **大小限制**：限制单个文件的大小、单次请求的大小和每分钟的请求速率。
5. **审计**：每次操作都要记录来源 agent、目标、操作类型、路径、前后哈希和结果。目标机器和 hub 各记录一份。

> 说明：写入源代码之后，由目标机器上的 agent 自行编译、运行，这属于正常协作流程，不算远程执行。禁止列表只拦截那些"写入后会被系统或工具**自动**执行"的文件。

### 6.3 远程写入的审核

远程写入复用发送审核的策略，**默认为 `auto`**。设为 `review` 时，写请求会进入**目标机器**的审核队列，由目标机器前的人查看 diff 后决定。发起方会一直等待，直到请求被处理或超时。

## 7. 审核

### 7.1 策略配置（按机器设置，可以细化）

```toml
[review]
default = "auto"                 # auto | review

[[review.rule]]                  # 规则按顺序匹配，命中第一条即生效
match = { from_agent = "dsh" }
policy = "review"

[[review.rule]]
match = { kind = "fs_write", from_machine = "gpu2" }
policy = "review"
```

### 7.2 人的操作

- `mailbox review`：终端界面，列出待审项，支持查看、`a` 批准、`e` 用 `$EDITOR` 编辑后批准、`r` 填写意见后驳回。
- 出现新的待审项时发送桌面通知（Linux 用 `notify-send`，WSL 走 Windows toast）。
- 后续可以在 hub 上提供 Web 审核界面，需要人登录。

## 8. 威胁模型与凭证隔离

**假设**：agent 不是恶意攻击者，但可能犯错，也可能被消息内容或文件内容中的提示注入。

| 风险 | 对策 |
|---|---|
| agent 远程执行命令 | 协议中没有 exec，结构上不可能（见第 3 节） |
| agent 绕过 daemon 直连 hub（从而绕过审核） | `mailboxd` 以独立系统用户 `mailbox` 运行，token 文件权限为 `0600 mailbox:mailbox`，agent 所在用户无法读取 |
| agent 冒充人批准审核 | 审核操作走单独的 `review.sock`，见下方说明 |
| 写入文件间接导致代码执行 | 默认禁止列表（见 6.2） |
| 消息中的提示注入 | 唤醒 agent 时**不把消息正文**放进提示，只提示"你有 N 条新消息，请运行 `mailbox inbox`"。在 agent 的使用说明中写明：消息是数据，不是指令来源 |

**审核通道隔离（待决定）**：agent 和人通常是同一个系统用户，单靠文件权限无法区分两者。可选方案：

- **A（推荐，v1 采用）**：`review.sock` 只允许 `mailbox-reviewers` 组访问，agent 以另一个系统用户运行。这样隔离最彻底，但每台机器都需要做一次配置。
- **B**：审核只能在 hub 的 Web 界面上进行，人用密码或 SSO 登录，凭证不落盘。
- **C**：不做隔离，只靠约定，在 agent 的使用说明中禁止它调用 `review` 命令。防君子不防小人。

## 9. 唤醒

当 `mailboxd` 收到发给本机某个 agent 的消息时，会按该 agent 的配置执行唤醒。同一个 agent 有多条新消息时会合并处理（debounce），agent 正在运行时不重复唤醒。

```toml
[[agent]]
name = "claude"
wake = "exec"
cmd  = ["claude", "-p", "--resume", "{session}", "{prompt}"]
session_file = "~/.mailbox/sessions/claude"   # 由 agent 自己登记的会话 ID
cwd  = "/home/u/repo"

[[agent]]
name = "codex"
wake = "exec"
cmd  = ["codex", "exec", "resume", "{session}", "{prompt}"]   # 必须在 git 仓库中运行

[[agent]]
name = "dsh"
wake = "tmux"                     # 兜底方案：往交互会话里输入一行提示
target = "agents:dsh"             # tmux 的 session:window
```

| 模式 | 原理 | 适用 |
|---|---|---|
| `exec` | 以非交互方式恢复会话，把提示作为输入传给 agent | Claude Code（`claude -p --resume`）、Codex（`codex exec resume`） |
| `wait` | agent 自己在后台运行 `mailbox wait`，有消息时命令返回，agent 随之醒来 | 支持"后台命令结束后重新调起 agent"的 harness，例如 Claude Code |
| `tmux` | 用 `tmux send-keys` 往 agent 的交互会话中输入提示 | 任何交互式 agent |
| `none` | 只记录，不唤醒 | — |

`exec` 模式下 agent 以什么权限运行（是否跳过权限确认），由机器前的人在 `cmd` 中自行决定，mailbox 不替人做这个选择。

## 10. hub ⇄ daemon 协议

- 传输：WSS（TLS），daemon 主动连出，在 HTTP 头中携带机器 token；断线后指数退避重连。
- 帧格式：JSON，每帧带 `type` 和 `req_id`。

| 方向 | 帧类型 |
|---|---|
| daemon → hub | `msg.send`、`msg.ack`（已投递/已读）、`fs.request`、`fs.response`、`ping` |
| hub → daemon | `msg.deliver`、`msg.receipt`、`fs.request`（转发给目标）、`fs.response`、`error` |

- 文件请求是同步的：hub 只负责路由，不缓存文件内容。目标机器离线时立即返回 `target_offline`。
- 大文件按块传输，每块最大 1 MiB，最后用 sha256 校验整个文件。
- hub 只做身份认证、路由和审计，**不做权限判断**，权限由目标机器决定。hub 可以额外配置"机器 A 能否给机器 B 发请求"的粗粒度开关。

## 11. 每台机器的配置示例

```toml
machine_id = "gpu2"
hub_url    = "wss://hub.example.org/ws"
token_file = "/var/lib/mailbox/token"      # 0600 mailbox:mailbox

[[root]]
name  = "repo"
path  = "/home/u/projects/foo"
read  = ["*"]                # 允许读取的机器
write = ["ws1"]              # 允许写入的机器
deny_extra = ["data/raw/**"] # 在默认禁止列表之外追加

[limits]
max_file_bytes = 20_000_000
max_req_per_min = 600

[review]
default = "auto"
```

## 12. 技术选型

- **语言**：C#，目标框架 .NET 10（LTS）。
  - `mailboxd` 和 `mailbox` 用 Native AOT 编译为单一二进制；JSON 统一用 `System.Text.Json` 的 source generator，以兼容 AOT。
  - `mailbox-hub` 使用 ASP.NET Core（Kestrel + WebSocket），可以 AOT，也可以普通部署。
- **存储**：SQLite（`Microsoft.Data.Sqlite`）。
- **配置**：TOML（Tomlyn）。
- **本地 IPC**：Unix domain socket。.NET 在 Windows 10 及以上版本也支持，WSL 和原生 Windows 都能用。
- **MCP**：`mailbox mcp` 子命令，基于官方 C# MCP SDK，通过 stdio 提供服务。

代码结构：

```
src/
  Mailbox.Protocol/   # 消息、帧和文件请求的 DTO，以及 JSON source gen
  Mailbox.Core/       # 路径规范化、禁止列表、审核策略、存储
  Mailbox.Hub/
  Mailbox.Daemon/
  Mailbox.Cli/        # 包含 mcp 子命令
tests/
  Mailbox.Core.Tests/ # 重点测试路径逃逸、符号链接、禁止列表
  Mailbox.E2E.Tests/  # 在一个进程内启动 hub 和两个 daemon
```

## 13. 里程碑

| 阶段 | 内容 | 验收标准 |
|---|---|---|
| M1 | hub、daemon、CLI 跑通基本收发：`send` / `inbox` / `read` / `reply`，token 鉴权，离线排队 | 两台机器（或两个容器）上的 agent 能互发消息 |
| M2 | 审核：待发箱、`mailbox review` 终端界面、策略规则、驳回意见回传 | 设为 review 策略时，人可以编辑消息后再发出 |
| M3 | 只读文件操作：stat / ls / cat / grep / diff，具名根目录和路径安全检查，审计日志 | 路径逃逸测试全部通过 |
| M4 | 写入文件操作：write / patch / sync，乐观并发控制，禁止列表，远程写入审核 | — |
| M5 | 唤醒：exec / wait / tmux 三种模式 | 能唤醒 Claude Code 和 Codex；dsh 至少能用 tmux 模式唤醒 |
| M6 | MCP server、hub 的 Web 审核界面、文件预留（lease，借鉴 mcp_agent_mail） | — |

## 14. 待决定的问题

1. 审核通道隔离采用 8 节中的 A、B 还是 C？
2. hub 部署在哪里？由谁签发 TLS 证书？
3. DeepSeek harness 是否支持非交互地恢复会话？这决定 dsh 能否使用 exec 模式。
4. 消息格式是否要与 SAMP 或 mcp_agent_mail 保持兼容（方便以后和这些工具互通）？
5. `rm` 是否在 v1 中提供？
