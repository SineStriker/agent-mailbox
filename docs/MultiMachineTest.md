# 多机测试环境

本文说明以 Docker 在一台机器上模拟多台机器的测试环境。脚本位于 `src/docker/`。

状态：2026-12-11 在 Docker 28.0.4 中从零运行，10 个场景全部通过，协议版本 6。

## 1. 组成

| 容器 | 主机名 | 角色 |
|---|---|---|
| `amb-hub` | `hub` | 以系统用户 `mailbox` 运行 `mailbox-hub`，以 HTTPS 监听 8765 端口，并运行 sshd |
| `amb-ws1` | `ws1` | daemon 以 WSS 连接 hub，以 token 认证，以 `hub_certificate` 信任 hub 的自签证书 |
| `amb-gpu2` | `gpu2` | daemon 以 SSH 连接 hub，私钥在 `authorized_keys` 中限定为 `mailbox-hub relay` |
| `amb-lab3` | `lab3` | 与 `gpu2` 相同 |

- 四个容器使用同一镜像，基于 `mcr.microsoft.com/dotnet/aspnet:10.0`，另装 `openssh-server`、`openssh-client` 与 `procps`。程序以 Release 配置发布后复制进镜像。
- 每台机器的 daemon 与 agent 以系统用户 `dev` 运行。`gpu2` 与 `lab3` 有名为 `work` 的 root（`/home/dev/work`），所有机器可读，只有 `ws1` 可写。
- hub 用户 `alice` 负责全部机器。消息不经审核。`claude` 向 `gpu2` 的写入需经 `gpu2` 的入站审核，`ws1` 上的 agent `late` 发出的写入需经 `ws1` 的出站审核。
- 所有容器与网络带有标签 `agent-mailbox-test=1`，`down` 只删除带有该标签的对象。

## 2. 用法

```bash
src/docker/cluster.sh up      # 发布程序、构建镜像、启动并配置四个容器
src/docker/cluster.sh test [场景...]   # 对运行中的容器执行全部或指定的场景
src/docker/cluster.sh down    # 删除容器与网络
src/docker/cluster.sh all     # 依次执行 up、test 与 down；有场景失败时保留环境以便检查
```

- 运行用户需要属于 `docker` 组，不需要 root。发布目录默认为 `~/.cache/agent-mailbox-docker`，可以由环境变量 `AMB_DOCKER_WORK` 指定。
- hub 的日志位于 hub 容器的 `/var/lib/mailbox/hub.log`，daemon 的日志位于各容器的 `/home/dev/mailboxd.log`。
- 审核命令只从终端读取密码，脚本以 `script` 提供伪终端输入密码。
- 脚本以 `set -o pipefail` 运行，管道中的过滤命令必须读完全部输入。`grep -q` 与 `head` 提前退出时，写入方收到 SIGPIPE 而失败，检查因此随机失败。

## 3. 场景

| 场景 | 内容 |
|---|---|
| `messages` | WSS 与 SSH 之间、SSH 与 SSH 之间的消息收发与回复，正文不变 |
| `directory` | agent 资料经 WSS 与 SSH 上报，hub 的数据目录中没有工作目录、会话编号与 root 路径；lab3 临时改由另一用户负责后，ws1 看不到 lab3，`machine share` 授权后看到其 agent 与 root 权限，lab3 仍看不到 ws1；结束时恢复负责关系 |
| `thread` | 跨 WSS 与 SSH 的线程中，ws1 的 `mailbox thread` 只包含 ws1 收发的 2 条消息，不包含 gpu2 与 lab3 之间的回复，lab3 看到 3 条 |
| `remote_read` | 远程读取；`..`、未配置的 root 与符号链接被拒绝；目标未授权写入的机器被直接拒绝，不进入审核 |
| `reviewed_write` | 写入被扣留；审核前文件不存在；错误密码与经由管道输入的密码被拒绝；批准后写入执行 |
| `write_approved_while_offline` | 出站审核期间目标 daemon 停止；批准后目标重新连接时写入执行 |
| `ssh_key_restrictions` | 以 daemon 的私钥执行远程命令、分配终端、端口转发、远程转发与 sftp 均失败；以 `gpu2` 的私钥冒充 `lab3` 时，hub 认定其为 `gpu2` |
| `plaintext_rejected` | daemon 拒绝指向非 loopback 主机的 `ws` 地址；hub 拒绝在非 loopback 地址上以 HTTP 监听 |
| `network_outage` | 断开 `gpu2` 的网络期间发出的消息不送达，恢复网络后送达 |
| `hub_restart` | hub 停止后各 daemon 断开，hub 重启后重新连接并继续收发 |
