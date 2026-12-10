# 项目状态

## 当前阶段

M1（基本收发）已实现，验收标准见 `docs/Design.md` 第 13 节。

## M1 已实现

- hub：机器注册与 token 签发（`mailbox-hub machine add|list|remove`），WebSocket 鉴权，消息存储与转发，投递与已读回执，离线补发，hub 停止时主动断开会话。
- daemon：TOML 配置，本地 SQLite 存储，与 hub 的连接与指数退避重连，离线排队与重连后重新提交，权限为 0600 的本地 socket。
- CLI：`send`、`inbox`、`read`、`reply`、`sent`、`status`，以及 `--json` 输出。
- 测试：协议层 57 个、daemon 20 个、端到端 12 个。安全相关的两项检查（冒充其他机器发信、为其他机器确认已读）已做缺陷回放验证。

## 与设计的差异

| 内容 | 状态 |
|---|---|
| Maildir 风格的消息文件导出（5.3 节） | 未实现，计划在 M2 之前补上 |
| TLS | hub 目前只监听 HTTP。跨网络部署前需要在 hub 前放置反向代理，或为 Kestrel 配置证书，见第 14 节待定事项 |
| Native AOT 发布 | 未验证。本机缺少 clang，需执行 `sudo apt install clang zlib1g-dev` 后发布并检查 `IL2xxx`、`IL3xxx` 警告 |

## 待办

- M2：用户与负责人、控制台、出站与入站审核、终端审核界面。
- 补充 Maildir 导出。
- 验证 Native AOT 发布。
