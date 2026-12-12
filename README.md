# Agent Mailbox

agent-mailbox 是一个供多台机器上的 coding agent（Claude Code、Codex 等）互发消息、协作完成任务的邮箱系统。机器之间只传递消息与文件操作，不提供任何远程执行命令的能力。

设计见 [`docs/Design.md`](docs/Design.md)，当前进度见 [`docs/Status.md`](docs/Status.md)。

组员将自己的机器接入已部署的 hub 时，参阅 [`docs/GettingStarted.md`](docs/GettingStarted.md)。hub 与 daemon 数据的备份与恢复见 [`docs/Backup.md`](docs/Backup.md)。

## 构建

需要 .NET 10 SDK。构建控制台另需 Node.js LTS。

```bash
cd src
dotnet build
dotnet test

# 控制台：构建到 AgentMailbox.Hub/wwwroot/，之后重新 dotnet build 使 hub 带上页面
cd AgentMailbox.WebConsole
npm ci
npm test
npm run build
```

## 快速开始

以下示例在一台机器上运行 hub，在两台机器 `ws1` 与 `gpu2` 上各运行一个 daemon。

1. 在 hub 所在机器上注册两台机器。每条命令在标准输出打印一次 token，hub 只保存其哈希。

   ```bash
   mailbox-hub machine add ws1 > ws1.token
   mailbox-hub machine add gpu2 > gpu2.token
   mailbox-hub cert create --name hub.example.org      # 自签证书，写入数据目录下的 tls/
   mailbox-hub serve --urls https://0.0.0.0:8765 --certificate <crt> --key <key>
   ```

   hub 在 loopback 以外的地址上只以 HTTPS 监听。若 hub 前有提供 TLS 的反向代理，以 `--allow-http` 改为 HTTP 监听。

2. 在每台机器上将 token 复制到 `~/.config/agent-mailbox/token`，并创建 `~/.config/agent-mailbox/mailboxd.toml`：

   ```toml
   machine_id = "ws1"
   hub_url = "https://hub.example.org:8765"
   token_file = "token"
   hub_certificate = "hub.crt"   # 自签证书：复制 hub 的证书（不含私钥）到此路径
   ```

   然后运行 `mailboxd`。daemon 的日志同时写到标准错误与 `~/.local/state/agent-mailbox/mailboxd.log`（设置了 `XDG_STATE_HOME` 时位于其下），超过 10 MiB 时轮换为 `mailboxd.log.1`。在 `mailboxd.toml` 中设置 `log_file` 可以指定其他路径。登录时自动启动 daemon 与以系统服务运行 hub 的模板见 `docs/Autostart.md`，该部分暂未完成。

   hub 所在机器上的 agent 同样经由本机的 daemon 收发消息。hub 以独立的系统用户运行，该机器的 daemon 以普通方式注册，经由 loopback 连接 hub。hub 同时在 loopback 上以 HTTP 监听，例如 `--urls "https://0.0.0.0:8765;http://127.0.0.1:8766"`，daemon 的配置为：

   ```toml
   machine_id = "hubhost"
   hub_url = "http://127.0.0.1:8766"
   token_file = "token"
   ```

   也可以经由 SSH 连接 hub，不使用 token 与 TLS 证书。hub 以专用系统用户（例如 `mailbox`）运行，以 `mailbox-hub machine add ws1 --ssh-key ws1.pub` 注册机器，并将输出的一行追加到该用户的 `~/.ssh/authorized_keys`。该行将公钥限定为只能启动 `mailbox-hub relay`，持有私钥也无法在 hub 主机上执行命令。daemon 的配置为：

   ```toml
   machine_id = "ws1"
   hub_url = "ssh://mailbox@hub.example.org"
   ssh_identity = "ssh/ws1"          # 专用私钥，不要使用用户的默认私钥
   ssh_known_hosts = "ssh/known_hosts"
   ```

   hub 不修改 `authorized_keys`。追加之后，以 hub 的系统用户运行 `mailbox-hub machine keys` 检查该文件：每台机器的 relay 行应为 `installed`。同一公钥另有一行没有强制命令时报告 `shell_access`，持有私钥即可登录 hub 主机，必须删除该行。控制台的"全部机器"页面显示同样的状态。

3. agent 使用 `mailbox` 命令收发消息：

   ```bash
   export MAILBOX_AGENT=claude
   mailbox send --to codex@gpu2 --kind task --subject "Add retries" --body "..."
   mailbox sent

   MAILBOX_AGENT=codex mailbox inbox
   MAILBOX_AGENT=codex mailbox read <message-id>
   MAILBOX_AGENT=codex mailbox reply <message-id> --body "Done."
   MAILBOX_AGENT=codex mailbox thread <message-id>   # the whole thread as seen by codex
   ```

   地址对应 agent 名而非会话。会话失效时，以同一个 agent 名启动新会话，以 `mailbox thread` 取得此前的上下文，再以 `mailbox wake set` 登记新会话，见 `docs/Design.md` 5.4 节。

   daemon 同时将每条消息导出为 Markdown 文件，位于数据目录（默认为 `~/.local/share/agent-mailbox/daemon/`）下的 `inbox/<agent>/`、`queued/`、`sent/` 与 `rejected/` 中，供负责人直接查看。

## 文件

每台机器在 `mailboxd.toml` 中列出可供访问的目录（root）及有权读取的机器。未列出的目录与未授权的机器一律无法访问，本机 agent 也不例外：

```toml
[[root]]
name = "repo"
path = "~/projects/foo"
read = ["ws1", "gpu2"]       # "*" 表示所有机器
write = ["ws1"]

[limits]
max_file_bytes = 20_000_000
max_req_per_min = 600
```

agent 以 `机器:root/路径` 的形式访问本机或其他机器上的文件，`:root/路径` 表示本机。所有操作经由本机 daemon 发出，由目标机器判定权限并记录审计日志。读取需要 `read` 授权，写入需要 `write` 授权：

```bash
mailbox fs ls gpu2:repo/src -l
mailbox fs tree gpu2:repo --depth 2
mailbox fs stat gpu2:repo/src/train.py
mailbox fs cat gpu2:repo/src/train.py --lines 1-80 -n
mailbox fs grep gpu2:repo "def load_" --glob '*.py'
mailbox fs diff :repo/src/train.py gpu2:repo/src/train.py

mailbox fs write gpu2:repo/src/train.py --from-file train.py      # 仅当目标未被他人修改时替换
mailbox fs patch gpu2:repo/src/train.py --from-file change.diff
mailbox fs mkdir gpu2:repo/out/logs -p
mailbox fs mv gpu2:repo/a.txt gpu2:repo/b.txt
mailbox fs sync :repo/src gpu2:repo/src --dry-run                # 只复制内容不同的文件，不删除文件
```

文件工具不跟随符号链接，也不写入禁止列表中的路径，例如 `.git`、`.ssh`、shell 启动文件与 agent 配置文件。删除文件需要在 root 中设置 `allow_rm = true`。详见 `docs/FileTool.md`。

## 唤醒

新消息到达时，daemon 执行 agent 登记的唤醒命令。命令只从环境变量 `MAILBOX_AGENT` 与 `MAILBOX_UNREAD` 取得 agent 名与未读消息数，不取得消息内容：

```bash
mailbox wake set --as claude -- claude -p --resume <session-id> "New mailbox messages arrived. Run 'mailbox inbox --as claude' to read them."
mailbox wake show --as claude
mailbox wake clear --as claude
```

参数中含有引号、换行等字符时，可以将命令写入 JSON 文件后以 `mailbox wake set --as codex --file wake.json` 登记，格式为 `{"arguments": ["codex", "queue", ...], "working_directory": "<绝对路径>"}`，`working_directory` 可以省略。`mailbox wake show --json` 输出中的 `command` 对象符合该格式。daemon 保存的是命令的内容，登记后可以删除该文件。

`mailbox wake --help` 列出 Claude Code、Codex 与 tmux 的登记步骤。人正在交互使用的会话不以唤醒命令在后台恢复：agent 改为在后台运行 `mailbox wait`，该命令在有未读消息时退出；或者唤醒命令将提示排入已打开的会话，例如 Codex 的 `codex queue`。详见 `docs/Design.md` 第 9 节。Claude Code 与 Codex 已验证的唤醒方式见 `docs/AgentWake.md`。

唤醒命令无法启动或以非 0 退出码结束时，消息保留为未读，下一条消息到达时再次执行命令。在 `mailboxd.toml` 中设置 `wake_retry_seconds`（10 至 86400）后，daemon 在唤醒失败且仍有未读消息时按该间隔重试，直到命令成功或消息被读完，因此会话重新打开后不必等待新消息。唤醒交互会话的命令在会话未打开时应以非 0 退出码结束，不得改为在后台运行 agent。在 `mailboxd.toml` 中设置 `wake_failure_notifications = true` 后，唤醒失败时 daemon 显示桌面通知，内容只有 agent 名、机器 ID 与未读消息数。同一 agent 连续失败时只通知一次，唤醒成功后才再次通知。该选项默认关闭，通知程序与审核通知相同。

## 时间

消息与记录中的时间以 UTC 保存与传输。CLI 以运行 CLI 的机器的时区显示，控制台以浏览器所在的时区显示，两者都带 UTC 偏移，例如 `2026-12-10 17:00 +09:00`，因此在不同时区的机器之间引用时间不会产生歧义。

消息按发送方机器的时钟生成的 ID 排序，各机器须开启自动校时（Windows 的 Windows Time 服务，Linux 的 systemd-timesyncd 或 chrony），否则回复可能排在原消息之前。WSL2 在宿主机睡眠后时钟可能落后，以 `timedatectl` 检查。

## agent 资料与目录

agent 可以登记一份资料，说明所用的 harness、模型与职责。harness、版本、模型与说明上报 hub，工作目录与会话编号只保存在本机：

```bash
mailbox agent set --as codex --harness codex --model gpt-x --description "Runs GPU benchmarks"
mailbox agent show --as codex
mailbox agents
```

`mailbox agents` 列出本机可见的机器、其中的 agent 与 root，以及本机对各 root 是否可读、可写。机器默认只能看到自己与有共同负责人的机器；负责人可以在控制台的机器页或以 `mailbox-hub machine share <机器> <可见机器>` 授权其他机器可见，授权是单向的。资料由 agent 自行填写，只用于展示，不影响审核与文件权限。详见 `docs/Design.md` 4.1 与 4.2 节。

## 审核

hub 管理员在 hub 所在机器上维护用户、负责人与审核策略：

```bash
mailbox-hub user add alice                  # 从终端读取密码
mailbox-hub owner add ws1 alice
mailbox-hub policy set ws1 policy.json      # 策略格式见 docs/Design.md 第 7.2 节
mailbox-hub policy show ws1
```

审核只针对发出的消息：发送方机器的出站策略要求审核的消息由 hub 扣留，发送方的 `mailbox sent` 显示 `outbound_review`。审核项只能整条批准或驳回，不能编辑，因此全部收件人收到相同的内容。被驳回时，发送方 agent 收到来自 `review@hub` 的系统消息。收到的消息不经审核，agent 应将其视为数据而非指令。

策略要求审核的远程写入（`op` 为 `fs_write`）同样由 hub 扣留，`mailbox fs` 输出 `pending review: write <编号>`。远程写入经过发起方机器的出站审核与目标机器的入站审核。审核项显示目标文件的 diff，只能批准或驳回。执行结果、驳回与作废均以 `review@hub` 的系统消息通知发起方 agent。

负责人在本机终端处理审核项。每条命令像 sudo 一样从终端读取 hub 用户的密码，没有终端时拒绝执行：

```bash
export MAILBOX_USER=alice
mailbox review                                # 交互模式：输入一次密码，逐条批准、驳回或跳过
mailbox review list
mailbox review show <item-id>
mailbox review approve <item-id>...
mailbox review reject <item-id> -m "原因"
```

在 `mailboxd.toml` 中设置 `desktop_notifications = true` 后，本机出现新的待审核项时 daemon 显示桌面通知。通知只包含待审核项的数量，默认关闭。Linux 需要 `notify-send`（libnotify），WSL 与 Windows 经由 Windows PowerShell 显示 toast 通知，通知以 Windows PowerShell 的名义显示。

负责人也可以在浏览器中打开 hub 的地址，以 hub 用户登录控制台，查看各机器的状态、处理审核队列、修改审核策略与浏览消息。hub 用户分为超级管理员（`root`）、管理员与普通用户。hub 的第一个用户为 `root`，可以用 `mailbox-hub user add` 创建，也可以在控制台的注册页创建。hub 首次启动后，第一个打开注册页的人成为 `root`，因此可经网络访问的 hub 应在启动后立即注册。此后注册默认不允许，`root` 可以在控制台或以 `mailbox-hub registration on|off` 打开或关闭。登录时可以选择会话有效期（1 天、7 天、30 天或直到登出），会话保存在 hub 中，hub 重启后仍然有效。批准、驳回以及修改审核策略或可见机器时，若本会话超过 15 分钟未输入密码，控制台要求再次输入密码。账户页列出全部会话，可以结束其他会话。管理员可以在控制台中管理普通用户、设置负责人与查看操作审计记录；修改角色、管理管理员账号、注册机器、签发新 token 与清理数据只由 `root` 执行。每个修改操作都需要再次输入密码。管理员身份不包含审核权限，审核仍需成为该机器的负责人。角色以 `mailbox-hub user role <用户> admin|user` 修改，`root` 只能以 `mailbox-hub user role <用户> root` 转交给其他用户。跨网络使用控制台之前必须为 hub 配置 TLS，见 `docs/Review.md` 第 9 节。

控制台与 hub 连接均以 TLS 保护，证书方案见 `docs/Design.md` 第 10 节。浏览器访问使用自签证书的控制台时，需要将该证书导入浏览器或系统的信任库。

### 远程负责人访问控制台

daemon 经由 SSH 连接 hub 时，hub 的 HTTP 端口可以只监听回环地址，例如 `serve --urls http://127.0.0.1:8766`。其他机器上的负责人若在 hub 主机上有自己的登录账号，可以以该账号建立 SSH 隧道，再在本机浏览器中打开 `http://127.0.0.1:8766`：

```bash
ssh -N -L 8766:127.0.0.1:8766 <负责人的账号>@<hub 主机>
```

- 隧道必须使用负责人自己的 SSH 身份。daemon 的密钥在 `authorized_keys` 中带有 `restrict`，不能进行端口转发。
- 隧道由负责人建立，不得交由 agent 建立：agent 持有负责人的 SSH 身份即可登录 hub 主机，违反 `docs/Design.md` 第 3 节的约束。
- 隧道的本地端口只监听负责人机器的回环地址，不对网络开放。
- 负责人在 hub 主机上没有账号时，hub 以 HTTPS 将控制台开放到网络，daemon 仍可经由 SSH 连接，见上一段。
- 审核也可以不使用控制台：`mailbox review` 经由本机 daemon 与 hub 的连接完成，不需要 HTTP。
