# 项目状态

## 当前阶段

M1（基本收发）已实现。M2（审核）进行中，已完成 M2a（hub 侧审核核心）、M2b（终端审核命令）与 M2c-1（控制台 API），步骤划分见 `docs/Review.md` 第 1 节。验收标准见 `docs/Design.md` 第 13 节。

## M1 已实现

- hub：机器注册与 token 签发（`mailbox-hub machine add|list|remove`），WebSocket 鉴权，消息存储与转发，投递与已读回执，离线补发，hub 停止时主动断开会话。
- daemon：TOML 配置，本地 SQLite 存储，与 hub 的连接与指数退避重连，离线排队与重连后重新提交，权限为 0600 的本地 socket，Maildir 风格的消息文件导出。
- CLI：`send`、`inbox`、`read`、`reply`、`sent`、`status`，以及 `--json` 输出。
- 测试：协议层 81 个、daemon 38 个、hub 71 个、端到端 70 个。安全相关的检查（冒充其他机器发信、为其他机器确认已读、导出文件名中的路径逃逸）已做缺陷回放验证。

## M2a 已实现

- 用户与负责人：PBKDF2 密码哈希，多对多的负责关系，`mailbox-hub user|owner|policy` 管理命令。机器标识符 `hub` 为保留值。
- 策略：按机器保存出站与入站策略，拒绝未知字段与非法取值。存储的策略无法读取时，所有请求进入审核。
- 投递状态机：新增 `outbound_review`、`inbound_review`、`routed` 与 `rejected`，每次状态变化以回执通知发送方。协议版本升至 2。
- 审核队列：批准、编辑后批准与驳回，以条件更新保证只有先到的操作生效。驳回时向发送方 agent 投递来自 `review@hub` 的系统消息。
- 缺陷回放验证：去掉负责人校验、去掉 `pending` 条件、放宽已读的状态检查、跳过出站策略，对应测试均失败。

## M2b 已实现

- 终端审核命令 `mailbox review list|show|approve|edit|reject`：单行命令，每条命令以 sudo 的方式从终端读取密码，标准输入不是终端时拒绝执行。不设审核会话，作用范围限于本机的审核项。详见 `docs/Review.md` 第 7 节。
- `review.list`、`review.action`、`review.response` 帧，daemon 以 `request_id` 关联应答，未连接或 30 秒无应答时返回 `hub_unavailable`。
- 登录失败锁定：同一用户名连续 5 次失败后锁定 1 分钟，不存在的用户名同样处理。
- 缺陷回放验证：去掉机器范围限制、跳过密码验证、跳过锁定检查，对应测试均失败。以真实程序经伪终端完成了密码输入、错误密码、`$EDITOR` 编辑后批准的冒烟测试，并确认日志中不含密码。

## M2c-1 已实现

- 控制台 JSON API：登录与登出、待审项列表、批准、编辑后批准、驳回、负责的机器及其在线状态与待审数量、策略查看与修改。详见 `docs/Review.md` 第 8 节。
- 内存中的会话，`HttpOnly`、`SameSite=Strict` cookie，闲置 15 分钟或登录 12 小时后失效，密码修改后立即失效。非 `GET` 请求要求 `X-Mailbox-Console` 请求头以防跨站请求伪造。
- 缺陷回放验证：去掉 CSRF 检查、去掉策略的负责人校验、去掉密码变更检查、去掉闲置超时、cookie 改为 `SameSite=Lax`，对应测试均失败。以真实程序与 curl 完成了冒烟测试。

## 与设计的差异

| 内容 | 状态 |
|---|---|
| `audit.log`（5.3 节） | 未实现。审计日志记录文件操作，随 M3 实现 |
| 审核入口 | 终端审核命令与控制台 API 已提供，控制台页面随 M2c-2 提供 |
| 控制台页面（7.4 节） | M2c 只实现审核队列、机器状态与策略。消息浏览、机器注册、审计日志与用户管理待管理员角色确定后实施 |
| 桌面通知（7.3 节） | 未实现。新审核项的桌面通知与 `review.notify` 帧推迟到 M2b 之后 |
| TLS | hub 目前只监听 HTTP。跨网络部署前需要在 hub 前放置反向代理，或为 Kestrel 配置证书，见第 14 节待定事项 |

## 待办

- M2c-2：控制台的 Vue 页面（Vue 3、Vite、TypeScript、vue-router，不使用 UI 组件库）。
- M2d：本地审核免密。
- 新审核项的桌面通知（`notify-send` 与 WSL toast）。

## 消息文件导出

daemon 在数据目录下导出 `inbox/<agent>/<id>.md`，以及 `queued/`、`sent/`、`rejected/` 下的 `<id>.md`。具体格式如下：

- 文件以 YAML front matter 开头，记录 `id`、`thread`、`in_reply_to`、`from`、`to`、`cc`、`kind`、`subject`、`created_at` 与 `refs`，其后为正文。字段值一律为双引号字符串，换行与控制字符经过转义，因此字段值无法提前结束 front matter。
- 文件先写入 `tmp/` 再重命名，读取方不会读到写了一半的文件。文件权限为 `0600`，目录权限为 `0700`。
- 导出文件是供负责人查看的副本，SQLite 仍是唯一权威。导出失败只记录警告，不影响收发。daemon 启动时补写缺失的文件。投递与已读状态不导出，以 `mailbox sent` 为准。
- 被 hub 拒绝的消息（M1 中为 `failed` 状态）进入 `rejected/`。M2 中被审核驳回的消息同样进入该目录。
- 消息 ID 与 agent 名称作为路径的一部分，导出前分别按 ULID 与标识符规则校验，以防止被攻破的 hub 借消息 ID 写入或删除数据目录之外的文件。
