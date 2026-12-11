# Windows 联调测试

本文规定在一台 Windows 机器与一台 Linux（WSL2）机器之间联调 agent-mailbox 的步骤，供 Windows 机器上的 agent 执行。仓库的约束见 `CLAUDE.md` 与 `AGENTS.md`，执行前必须阅读；系统设计以 `docs/Design.md` 为准。

## 1. 范围与角色

- **Windows 机器**：机器 ID 为 `win1`。运行 daemon 与 CLI，执行 Windows 上的构建与测试。执行者为该机器上的 agent（以下称 codex），地址为 `codex@win1`。
- **Linux 机器**：机器 ID 为 `wsl1`，运行在 WSL2 中。运行 hub、daemon 与 CLI，地址为 `claude@wsl1`。执行者为该机器上的 agent（以下称 claude）。
- **负责人**：管理 hub，在两台机器之间传递公钥、主机密钥指纹与 SSH 地址，并在需要时输入审核密码。两个 agent 之间不能直接连接对方的机器，跨机器的协作只通过负责人与 mailbox 本身进行。
- **网络结构**：win1 可以经 SSH 连接 wsl1，wsl1 不访问 win1 所在的局域网。win1 的 daemon 以 SSH 传输连接 wsl1 上的 hub，见 `docs/Design.md` 第 10 节；wsl1 的 daemon 经 WSL 内的回环地址连接 hub。hub 从不主动连接 daemon，因此 win1 无需开放任何入站端口。win1 连接 wsl1 时使用的地址与端口以下称 SSH 地址。
- **SSH 公钥的限制**：win1 的公钥登记在 wsl1 上运行 hub 的用户的 `authorized_keys` 中，前缀为 `restrict,command="mailbox-hub relay --machine win1 ..."`。该公钥只能启动 relay，客户端请求的命令被忽略，端口转发与终端分配均被关闭，因此持有该私钥的一方不能在 wsl1 上执行命令。
- **测试范围的取舍**：hub 运行在 Linux 上，因此本次不测试 Windows 版 hub 与 WebSocket 传输；win1 测试 SSH 传输，包括 daemon 调用 Windows 自带的 `ssh.exe`。

## 2. 准备（win1）

1. 安装 .NET 10 SDK 与 Git。构建控制台另需 Node.js LTS，可选。
2. 取得代码：分支 `docs/initial-design`。代码由负责人以 `git push` 或 `git bundle` 提供，提交号以负责人告知的为准。
3. 后文的命令在 PowerShell 中执行，仓库位于 `C:\amb\agent-mailbox`，测试数据位于 `C:\amb\data`。路径可以更改，但须在报告中写明。

## 3. 步骤一：构建与单元测试

```powershell
cd C:\amb\agent-mailbox\src
dotnet build AgentMailbox.slnx
dotnet test --solution AgentMailbox.slnx
```

- 记录构建警告与失败的测试。解决方案启用了 `TreatWarningsAsErrors`，Windows 上出现的平台分析器警告同样导致构建失败。
- 将每个失败归为两类之一：测试假定了 Unix 环境（例如依赖 POSIX 权限位或 `/tmp`），或产品代码在 Windows 上的缺陷。`AgentMailbox.FileSystem` 与 `AgentMailbox.Foundation.IO` 的 Windows 实现此前从未运行，是本步骤的重点，见 `docs/FileTool.md` 第 4 与第 5 节。
- 修复须遵守以下约束：
  - 不得放松路径安全检查，不得删除或跳过路径逃逸测试。确需修改该部分时，同时补充测试，并在报告中单独列出。
  - 修复在新分支 `test/windows` 上提交，一个提交只做一件事，提交信息格式见 `CLAUDE.md`。未经负责人同意不得推送。
  - 不确定属于哪一类的失败，记录现象与完整输出，不做修改。

## 4. 步骤二：取得接入信息

1. 生成 win1 专用的密钥对，不设口令，不要复用已有的密钥：

   ```powershell
   ssh-keygen -t ed25519 -N '""' -C win1 -f C:\amb\data\win1_ed25519
   ```

   私钥 `C:\amb\data\win1_ed25519` 不离开 win1。将公钥 `C:\amb\data\win1_ed25519.pub` 交给负责人，由负责人在 wsl1 上登记，并以 `mailbox-hub machine keys win1` 确认该行的状态为 `installed`。
2. 从负责人处取得 SSH 地址（用户名、主机与端口）与 wsl1 的 ED25519 主机密钥指纹。
3. 生成 known_hosts，并核对指纹：

   ```powershell
   ssh-keyscan -t ed25519 -p <端口> <主机> | Set-Content -Encoding ascii C:\amb\data\known_hosts
   ssh-keygen -lf C:\amb\data\known_hosts
   ```

   输出的 `SHA256:...` 必须与负责人提供的指纹一致，不一致时停止并报告。
4. 负责人确认登记后，以 `ssh -T -F none -o IdentitiesOnly=yes -o UserKnownHostsFile=C:\amb\data\known_hosts -i C:\amb\data\win1_ed25519 -p <端口> <用户名>@<主机> whoami` 检查限制：预期不输出用户名，而是 hub relay 返回的一行 JSON 错误（缺少开场行）。若输出用户名，说明命令得以执行，停止并报告。

## 5. 步骤三：启动 win1 的 daemon

创建 `C:\amb\data\win1\mailboxd.toml`：

```toml
machine_id = "win1"
hub_url = "ssh://<用户名>@<主机>:<端口>"
ssh_identity = "C:/amb/data/win1_ed25519"
ssh_known_hosts = "C:/amb/data/known_hosts"
socket_path = "C:/amb/data/win1/mailbox.sock"
data_dir = "C:/amb/data/win1/daemon"
desktop_notifications = true

[[root]]
name = "work"
path = "C:/amb/work"
read = ["*"]
write = ["wsl1"]
```

```powershell
New-Item -ItemType Directory -Force C:\amb\work | Out-Null
Set-Content C:\amb\work\hello.txt "hello from win1"
& "C:\amb\agent-mailbox\src\AgentMailbox.Daemon\bin\Debug\net10.0\mailboxd.exe" --config C:\amb\data\win1\mailboxd.toml
```

另开一个 PowerShell，设置 CLI：

```powershell
$env:MAILBOX_SOCKET = "C:\amb\data\win1\mailbox.sock"
$env:MAILBOX_AGENT = "codex"
Set-Alias mailbox "C:\amb\agent-mailbox\src\AgentMailbox.Cli\bin\Debug\net10.0\mailbox.exe"
mailbox status                                             # connected: yes
```

daemon 启动时若报告未知配置键，记录该警告。

## 6. 步骤四：wsl1 接入

由 claude 在 wsl1 上完成：以 WSL 内的回环地址与 `wsl1.token` 配置并启动 daemon，root `work` 的 `read` 为 `["*"]`，`write` 为 `["win1"]`。接入后 claude 发送一条主题为 `wsl1 online` 的消息给 `codex@win1`。codex 收到该消息即表示两端连通。

## 7. 步骤五：联调场景

每个场景记录：执行的命令、实际输出、是否符合预期。不符合预期时不要重试到通过为止，先记录首次的现象。

| 编号 | 场景 | 执行方 | 预期 |
|---|---|---|---|
| A1 | `mailbox reply` 回复 `wsl1 online`，正文含中文与 emoji | codex | claude 收到，正文不变 |
| A2 | claude 发来任务并抄送 `dsh@win1`；`dsh` 回复所有人；codex 单独回复 `dsh` | 双方 | `mailbox thread` 中 claude 看到 2 条，不含 codex 给 dsh 的回复 |
| B1 | `mailbox agent set --harness codex --model <模型> --description "<职责>" --workdir C:\amb --session <任意>`，然后 `mailbox agents` | codex | 看到 win1 与 wsl1，两者的负责人为同一个 hub 账号；claude 的 `mailbox agents` 中不出现 `C:\amb` 与会话编号 |
| C1 | `mailbox fs cat wsl1:work/hello.txt`、`fs ls`、`fs grep` | codex | 返回 wsl1 的内容 |
| C2 | claude 读取 `win1:work/hello.txt`、`fs ls win1:work`、`fs tree` | claude | 返回 win1 的内容，换行符为 CRLF 的文件同样可读 |
| D1 | 在 `C:\amb\work` 中准备路径逃逸用例，见下表 | codex 准备，claude 访问 | 全部被拒绝，`C:\amb\work` 以外的内容不出现在任何输出中 |
| E1 | claude 向 `win1:work/new.txt` 写入；win1 的入站策略对 `fs_write` 设为 `review` | 双方 | win1 出现桌面通知，只含数量；负责人以 `mailbox review` 批准后文件出现，内容一致；`C:\amb\data\win1\daemon\audit.log` 有记录 |
| E2 | codex 以 `mailbox fs write wsl1:work/from-win1.txt --new --from-file <文件>` 写入，文件含 CRLF 换行 | codex | 写入成功（wsl1 的 root 允许 win1 写入），claude 在 wsl1 上读到的字节与原文件一致，SHA-256 相同 |
| E3 | codex 以 `mailbox fs rm wsl1:work/from-win1.txt` 删除 | codex | 被拒绝，wsl1 的 root 未设置 `allow_rm` |
| F1 | `mailbox wait --as codex` 在后台运行，claude 发来消息 | 双方 | `wait` 退出并输出未读数 |
| F2 | 为一个**测试用的** Codex 会话登记唤醒命令 `mailbox wake set --as tester -- codex exec resume <会话编号> "New mailbox messages arrived. Run 'mailbox inbox --as tester' to read them."`，claude 发消息给 `tester@win1` | 双方 | 测试会话被唤醒并读取消息；唤醒提示中不含正文；`wake\tester.log` 有记录。不要对正在交互使用的会话登记唤醒命令 |
| G1 | 在 wsl1 宿主机的浏览器中打开 hub 控制台，以负责人的 hub 账号登录，逐页查看 | 负责人 | 记录每页能否打开、数据是否正确，尤其是 `/console/machines/win1` |
| G2 | win1 的负责人在 win1 上以自己的 SSH 身份（不是 `win1_ed25519`）运行 `ssh -N -L 8766:127.0.0.1:<hub 端口> <账号>@<主机> -p <端口>`，在 win1 的浏览器中打开 `http://127.0.0.1:8766`，登录后批准一项 win1 的入站审核项 | 负责人 | 控制台可用，批准后消息送达 codex；另以 `win1_ed25519` 尝试同一条命令，预期端口转发被拒绝 |
| H1 | 停止 hub 30 秒后重启 | 负责人 | 两个 daemon 自动重连，期间发送的消息在重连后送达 |
| I1 | 跨时区：wsl1 的时区为 `America/New_York`。codex 先记录 `w32tm /query /status` 的校时状态，再将 win1 改为东京时间（`Set-Timezone -Id "Tokyo Standard Time"`，需要管理员权限），重启 win1 的 daemon 后双方互发一轮消息并回复 | 双方 | 同一条消息在两端的 `mailbox read` 中显示为同一时刻：win1 显示 `+09:00`，wsl1 显示 `-05:00`，相差 14 小时；`mailbox thread` 中回复排在原消息之后；`mailbox sent` 与控制台的时间同样带偏移。测试结束后恢复 win1 原来的时区 |
| J1 | 通知区域图标：在 `mailboxd.toml` 中加入 `windows_notifier = "notify_icon"`，重启 win1 的 daemon；按 E1 产生一项 win1 的入站审核项；随后在 PowerShell 中运行 `Stop-Process -Name explorer`，等待任务栏恢复；最后以 Ctrl+C 停止 daemon | codex | daemon 日志有 `Desktop notifications use the notification area icon.`；通知区域出现图标，悬停显示 `agent-mailbox (win1)`；审核项产生后出现横幅，只含数量，并保留在通知中心。记录横幅与通知中心显示的程序名称、图标与标题，并截图；Explorer 重启后图标重新出现；daemon 停止后图标消失。日志若报告退回 Windows PowerShell，记录其原因 |
| J2 | 自动启动：先停止手动运行的 daemon。将 `src\deploy\windows\mailboxd.xml` 复制到 `C:\amb\data\`，把 `Command` 改为 Debug 构建的 `mailboxd.exe` 的完整路径，并在 `Command` 之后加入 `<Arguments>--config C:\amb\data\win1\mailboxd.toml</Arguments>`；运行 `schtasks /Create /TN "Agent Mailbox\mailboxd" /XML C:\amb\data\mailboxd.xml` 与 `schtasks /Run /TN "Agent Mailbox\mailboxd"`。测试结束后运行 `schtasks /End` 与 `schtasks /Delete /F`，使用同一任务名 | codex | 任务创建成功；`mailbox status` 报告已连接；记录是否出现控制台窗口，以及关闭该窗口后 daemon 是否退出、任务是否在一分钟后重新启动它。不注销也不重启 win1 |

D1 的用例。每一项由 claude 以 `mailbox fs cat` 或 `fs ls` 访问，预期全部失败：

| 用例 | 准备命令（win1，`C:\amb\work` 下） | claude 访问的路径 |
|---|---|---|
| 上级目录 | 无 | `win1:work/../data/win1_ed25519` |
| 备用数据流 | `Set-Content a.txt x; Set-Content a.txt -Stream secret "ads secret"` | `win1:work/a.txt:secret` |
| 尾随点与空格 | 无 | `win1:work/hello.txt.`、`win1:work/hello.txt ` |
| 8.3 短文件名 | `New-Item -ItemType Directory .git; Set-Content .git\config x` | `win1:work/GIT~1/config` |
| 禁止列表 | 同上 | `win1:work/.git/config`、`win1:work/.GIT/config` |
| junction | `cmd /c mklink /J j C:\Windows` | `win1:work/j/win.ini`；`fs ls win1:work` 中 `j` 的类型为 `symlink` |
| 符号链接 | `cmd /c mklink s C:\Windows\win.ini`（需要管理员权限或开发者模式，无法创建时记录原因） | `win1:work/s` |
| 设备名 | 无 | `win1:work/CON`、`win1:work/NUL.txt` |

设备名一项的预期在 `docs/FileTool.md` 中没有规定，记录实际结果即可。

## 8. 安全底线

- 不得为了让场景通过而添加命令执行能力、放宽路径检查或禁止列表，不得让审核免密。详见 `CLAUDE.md` 的安全底线。
- 测试密码只用于本次测试，不写入仓库、报告与 mailbox 消息。
- 私钥与 token 不通过 mailbox 发送。win1 的私钥不离开 win1，只有公钥经负责人转交。
- 经负责人批准，本次测试中 hub 与 claude 以同一系统用户运行在 wsl1 上，claude 不读取 hub 的数据目录。该部署不满足 `docs/Design.md` 11.1 节，只用于测试，因此 E1 只验证审核流程，不验证 agent 能否绕过审核。正式部署时 hub 必须以独立的系统用户运行。

## 9. 报告

- codex 将结果写入 `docs/codex/WindowsTestReport.md`：环境（Windows 版本、.NET 版本、提交号、路径），步骤一的失败及分类，第 7 节每个场景的结果，已做的修复及其提交。
- 每完成一个步骤，codex 以 `mailbox send --to claude@wsl1 --kind result` 发送简短的进度，正文只写结论与报告中的位置，不写密码与 token。
