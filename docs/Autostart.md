# 自动启动

本文说明 `mailboxd` 与 `mailbox-hub` 的安装布局与自动启动方式。模板位于 `src/deploy/`。

**状态：暂未完成。** systemd 单元经 `systemd-analyze verify` 校验，launchd 与任务计划程序的模板只检查了格式，三者均未在目标系统上实测。Windows 上存在下文"已知问题"所列的控制台窗口问题。

## 1. 设计理由

- **daemon 以用户身份在登录时启动。** daemon 服务于该用户的 agent：本机 socket 位于该用户的目录中，唤醒命令必须以该用户的身份并在其桌面会话中运行，桌面通知也需要桌面会话。系统服务无法满足这些条件，Windows 服务运行在会话 0 中，不能与用户交互。Syncthing 等按用户运行的同步程序采用相同的方式：Linux 上为 systemd 用户单元，macOS 上为 LaunchAgent，Windows 上为任务计划程序或启动文件夹。
- **hub 以系统服务运行，并使用独立的系统用户。** 原因见 `docs/Design.md` 11.1 节。MySQL、etcd 等服务程序采用相同的方式，例如 etcd 的 systemd 单元以 `User=etcd` 运行。
- **程序文件安装在 root 拥有的目录中。** agent 与负责人通常是同一个系统用户，程序文件若位于该用户可写的目录，agent 可以替换 `mailbox` 以伪造审核提示，见 `docs/Design.md` 第 8 节。

## 2. 安装布局

| 平台 | 程序目录 | 说明 |
|---|---|---|
| Linux、macOS | `/opt/agent-mailbox/daemon/`、`/opt/agent-mailbox/cli/`、`/opt/agent-mailbox/hub/` | root 拥有，其他用户只读。以 `ln -s /opt/agent-mailbox/cli/mailbox /usr/local/bin/mailbox` 将命令加入 `PATH` |
| Windows | `%ProgramFiles%\AgentMailbox\daemon\`、`%ProgramFiles%\AgentMailbox\cli\` | 普通用户只读。将 `cli` 目录加入 `PATH` |

各目录的内容以 `dotnet publish` 生成：

```bash
cd src
dotnet publish AgentMailbox.Daemon -c Release -o <输出目录>/daemon
dotnet publish AgentMailbox.Cli -c Release -o <输出目录>/cli
dotnet publish AgentMailbox.Hub -c Release -o <输出目录>/hub   # 先构建控制台，见 README.md
```

配置与数据目录不变：daemon 的配置为 `~/.config/agent-mailbox/mailboxd.toml`，数据与日志位于 `~/.local/share/agent-mailbox/daemon/` 与 `~/.local/state/agent-mailbox/`。hub 的数据目录由 `--data` 指定，systemd 模板使用 `/var/lib/agent-mailbox/hub`。

## 3. .NET 运行时的查找

三个程序均以依赖框架的方式发布，可执行文件（apphost）按以下顺序查找 .NET 运行时，使用第一个找到的位置：

1. 环境变量 `DOTNET_ROOT_<架构>`（例如 `DOTNET_ROOT_X64`），然后是 `DOTNET_ROOT`；
2. 已登记的全局安装位置：Linux 与 macOS 为 `/etc/dotnet/install_location` 文件的第一行，Windows 为注册表 `HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\<架构>\InstallLocation`；
3. 默认安装位置：Linux 为 `/usr/share/dotnet`（发行版的软件包可能安装在 `/usr/lib/dotnet` 并自行登记），macOS 为 `/usr/local/share/dotnet`，Windows 为 `%ProgramFiles%\dotnet`。

以软件包或官方安装程序安装的运行时属于第 2、3 项，无需设置环境变量。以 dotnet-install 脚本安装到用户目录的运行时属于私有安装，只能经由 `DOTNET_ROOT` 找到，因此各模板中保留了被注释的 `DOTNET_ROOT` 设置。hub 的系统用户无法读取其他用户目录中的运行时，hub 主机应以全局方式安装运行时。

资料来源：Microsoft Learn 的 "Troubleshoot app launch failures" 与 ".NET environment variables" 两页。

## 4. Linux

### 4.1 daemon

```bash
mkdir -p ~/.config/systemd/user
cp src/deploy/systemd/mailboxd.service ~/.config/systemd/user/
systemctl --user daemon-reload
systemctl --user enable --now mailboxd
systemctl --user status mailboxd
```

用户单元默认在该用户首次登录时启动、最后一个会话结束时停止。需要在开机时启动并在注销后继续运行时，执行 `loginctl enable-linger <用户>`。daemon 异常退出后，systemd 在 10 秒后重新启动它。

WSL 默认不运行 systemd，需在 `/etc/wsl.conf` 中设置 `[boot]` 下的 `systemd=true` 并重新启动发行版。WSL 发行版本身只在被使用时启动，宿主机登录后不会自动启动发行版。

### 4.2 hub

```bash
sudo useradd --system --home-dir /var/lib/agent-mailbox --shell /usr/sbin/nologin mailbox
sudo cp src/deploy/systemd/mailbox-hub.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now mailbox-hub
```

启用之前按实际情况修改单元中的监听地址与证书路径，并以该系统用户执行 `mailbox-hub machine add`、`mailbox-hub cert create` 等命令，例如 `sudo -u mailbox /opt/agent-mailbox/hub/mailbox-hub --data /var/lib/agent-mailbox/hub user add <用户>`。daemon 经由 SSH 连接 hub 时，该系统用户需要可用的登录 shell 以运行 `authorized_keys` 中的强制命令，此时不使用 `/usr/sbin/nologin`。

单元以 `StateDirectory` 创建 `/var/lib/agent-mailbox` 并限定为该用户访问，以 `ProtectSystem=strict` 使其余文件系统只读。

## 5. macOS

```bash
cp src/deploy/launchd/agent-mailbox.mailboxd.plist ~/Library/LaunchAgents/
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/agent-mailbox.mailboxd.plist
launchctl print gui/$(id -u)/agent-mailbox.mailboxd
```

LaunchAgent 在用户登录时启动 daemon，daemon 以非零状态退出时由 launchd 重新启动。停用时执行 `launchctl bootout gui/$(id -u)/agent-mailbox.mailboxd`。

## 6. Windows

```bat
schtasks /Create /TN "Agent Mailbox\mailboxd" /XML src\deploy\windows\mailboxd.xml
schtasks /Run /TN "Agent Mailbox\mailboxd"
```

任务在创建它的用户登录时启动 daemon，失败后每分钟重试一次，不设运行时间上限。停用时执行 `schtasks /Delete /TN "Agent Mailbox\mailboxd"`。

## 7. 已知问题

- **Windows 上的控制台窗口。** `mailboxd.exe` 是控制台程序，以交互方式运行的计划任务会为其打开一个控制台窗口，关闭该窗口会终止 daemon。以"不管用户是否登录都要运行"方式运行的任务没有窗口，但不在用户的桌面会话中，唤醒命令与通知无法显示在桌面上。候选的解决方式为隐藏窗口的启动器，或将 daemon 构建为不带控制台的 Windows 程序，尚未决定。
- **运行时的查找需要环境变量。** 使用私有安装的运行时时，各模板需要设置 `DOTNET_ROOT`。.NET 9 起可以在构建时以 `AppHostDotNetSearch` 与 `AppHostRelativeDotNet` 属性指定 apphost 的查找位置，是否采用尚未决定。
- 模板均未在目标系统上实测。
