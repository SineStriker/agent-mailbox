# 同机传输方案

状态：负责人已决定采用第 5 节的建议：同机部署使用 loopback WebSocket，方案 A 与方案 B 均不实施。本文记录 hub 与 daemon 位于同一台机器时的传输方式及其取舍。

## 1. 背景

hub 所在机器上的 agent 同样需要收发消息，因此该机器上 agent 所在的用户账户运行自己的 daemon。hub 与 agent 同机部署时必须以独立的系统用户运行（`CLAUDE.md` 安全底线第 4 条），因此同机的 daemon 与 hub 属于不同的系统用户，二者之间仍然需要一种传输方式。hub 的数据目录与 `hub.sock` 只对 hub 用户开放，daemon 不能直接连接 `hub.sock`。

## 2. 现有方式

- loopback WebSocket：`hub_url = "http://127.0.0.1:8765"`，以 token 认证。现有代码已经支持，loopback 上允许不使用 TLS。本机的其他用户能够连接该端口，但没有 token 无法通过认证。代价是需要 token 文件，并且 hub 需要在 loopback 上额外监听 HTTP，或者 daemon 以 `hub_certificate` 信任 hub 的证书后使用 HTTPS。
- SSH 到本机：`hub_url = "ssh://mailbox@localhost"`。现有代码已经支持，但要求本机运行 sshd，并为本机的 daemon 单独生成密钥。

## 3. 候选方案 A：以对端凭证认证的本机 socket

- 实现方式：hub 额外监听一个对 daemon 用户可达的本机 socket，例如 `/run/agent-mailbox/hub-local.sock`，目录由 hub 用户拥有，权限为 `0755`，socket 的权限为 `0666`。访问控制不依赖文件权限，而依赖内核提供的对端凭证：Linux 的 `SO_PEERCRED`，macOS 的 `LOCAL_PEERCRED`。
- 注册：`mailbox-hub machine add <机器 ID> --local-uid <uid>`，hub 保存 uid 与机器 ID 的对应关系。hub 接受连接时读取对端 uid 并查得机器 ID，之后与 relay 连接相同地进入会话。未登记的 uid 被拒绝。
- daemon 配置：`hub_url = "unix:///run/agent-mailbox/hub-local.sock"`，不需要 token、证书与 sshd。
- 安全性：同一 uid 的任何进程都能以该机器的身份连接，包括 agent。该性质与现状相同，因为 agent 与 daemon 属于同一用户，现有方式下 agent 同样能够读取 token 文件或 SSH 私钥。通道只承载帧，不增加命令执行能力。
- 限制：只适用于 Linux 与 macOS。Windows 的 AF_UNIX 不提供对端凭证。.NET 没有读取对端凭证的可移植 API，需要以 `Socket.GetRawSocketOption` 读取并按平台解析结构，Linux 与 macOS 的结构不同，需要分别实现与测试。`/run` 下的目录需要 root 创建，或由 systemd 单元的 `RuntimeDirectory=` 创建。
- 工作量：hub 一侧的监听可以复用 `RelaySocketListener` 与 `SessionHost`；新增对端凭证读取、机器表的 uid 列及其迁移、`machine add --local-uid`，以及 daemon 一侧基于 `StreamFrameChannel` 的 `unix` 连接器。

## 4. 候选方案 B：文件系统 spool

- 实现方式：每台机器在共享目录下有收件与发件两个目录。daemon 将帧写为文件，以临时文件加 rename 保证原子性；hub 以 inotify 或轮询读取，处理后删除。
- 适用范围：除同机部署外，还适用于网络不可直连、只共享文件系统（例如 NFS）的机器。
- 权限：目录必须对 hub 用户与 daemon 用户都可写。能够写入某台机器目录的用户都能伪造该机器的帧，因此每台机器的目录必须分别授权，并且 hub 必须校验文件的所有者。NFS 的 uid 映射使所有者校验不可靠。
- 顺序与确认：帧需要序号与确认，崩溃后的重放需要额外的持久状态。
- 延迟：NFS 上 inotify 不可用，只能轮询。
- 容量：文件请求的响应可达 4 MiB，需要清理策略。
- 会话模型：hub 以连接的存续表示机器在线，spool 没有连接，在线状态需要以心跳文件另行定义。
- 结论：实现与验证的成本高，安全性依赖文件系统权限，不推荐作为同机传输。

## 5. 建议

1. 现阶段同机部署使用 loopback WebSocket，不实现新的传输方式，只在 README 中补充同机部署的配置示例。
2. 若需要去除同机部署的 token，实施方案 A，限 Linux 与 macOS。
3. 方案 B 只在出现只能经由共享文件系统互通的机器时再评估。

## 6. 待负责人决定的问题

1. 同机部署是否接受 loopback WebSocket 与 token。
2. 若实施方案 A，`/run/agent-mailbox` 由 systemd 单元还是安装脚本创建。
3. 是否存在只能经由共享文件系统互通的机器。
