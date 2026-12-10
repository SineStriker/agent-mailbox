# 审核

本文档规定审核功能的实现细节，是 `docs/Design.md` 第 5.2 节与第 7 节的补充。两者冲突时以 `docs/Design.md` 为准。实施进度见 `docs/Status.md`。

## 1. 实施步骤

| 步骤 | 内容 |
|---|---|
| M2a | hub 侧审核核心：用户与负责人、策略、审核队列、投递状态机、驳回通知，以及 `mailbox-hub` 的管理命令 |
| M2b | `review.*` 帧、daemon 转发、终端审核命令 `mailbox review`、登录失败锁定 |
| M2c | 控制台：M2c-1 为 JSON API，M2c-2 为 Vue 页面 |
| M2d | 本地审核免密 |

## 2. 用户与负责人

- 用户名遵循与机器标识符相同的规则：1 至 32 个字符，取自 `a-z`、`0-9` 与 `-`。
- 密码以 PBKDF2-HMAC-SHA256 保存，迭代 600,000 次，盐长 16 字节，派生密钥长 32 字节。存储格式为 `pbkdf2-sha256$<迭代次数>$<盐>$<密钥>`，盐与密钥使用 Base64。该算法由 .NET 内置提供，不引入第三方依赖。
- 密码长度至少为 8 个字符。
- 密码长度不超过 1024 个字符。
- 负责关系为多对多：一台机器可以有多个负责人，一个用户可以负责多台机器。
- **登录失败锁定**：同一用户名连续 5 次密码错误后锁定 1 分钟，锁定期间即使密码正确也拒绝，并返回 `rate_limited`。密码正确时计数清零。不存在的用户名同样计数和锁定，并以占位哈希执行一次相同代价的校验，使返回结果与响应时间都不暴露用户名是否存在。计数保存在 hub 内存中，hub 重启后清零。
- 控制台完成之前，用户、负责关系与策略由 hub 管理员以 `mailbox-hub` 命令维护。hub 的数据目录只允许 hub 的系统用户访问，因此 agent 无法通过这些命令修改数据，见 `docs/Design.md` 第 11.1 节。

```bash
mailbox-hub user add alice            # 从终端读取密码，不回显
mailbox-hub user passwd alice
mailbox-hub user list
mailbox-hub user remove alice
mailbox-hub owner add ws1 alice
mailbox-hub owner remove ws1 alice
mailbox-hub owner list [ws1]
mailbox-hub policy show ws1
mailbox-hub policy set ws1 policy.json  # 文件为 - 时从标准输入读取
```

## 3. 策略

- 策略的格式见 `docs/Design.md` 第 7.2 节。未设置策略的机器，出站与入站的默认值均为 `auto`。
- 规则的 `match` 中列出的所有字段都必须匹配，即各字段之间为「与」关系。字段值按字符串精确比较。`match` 为空的规则匹配所有请求。
- `match` 中出现未知字段，或 `policy` 不是 `auto` 与 `review` 之一时，`policy set` 拒绝整个策略。
- `to_agent` 的匹配方式：
  - 出站审核：消息的任一收件人（`to` 与 `cc`）的 agent 名称等于该值即匹配。
  - 入站审核：该机器上的任一收件人的 agent 名称等于该值即匹配。
- `op` 在 M2 中只取 `message`，`fs_write` 随 M4 实现。

## 4. 投递状态机

每个收件人的状态如下，与 `docs/Design.md` 第 5.2 节一致：

```
submitted ─▶ outbound_review ─▶ routed ─▶ inbound_review ─▶ delivered ─▶ read
                  │                             │
                  └────────── rejected ◄────────┘
```

- `submitted` 只存在于 hub 处理提交的事务之内。提交的事务中即完成出站策略判定，因此存储中的收件人状态为 `outbound_review` 或 `routed` 之后的状态。
- **出站审核以消息为单位**：一条消息产生一个出站审核项，由发送方机器的负责人处理，结果作用于全部收件人。
- **入站审核以「消息 × 收件机器」为单位**：消息通过出站审核后，hub 对每台收件机器分别判定入站策略。需要审核时，为该机器产生一个入站审核项，结果只作用于该机器上的收件人。
- `routed` 表示消息等待投递给收件机器的 daemon。daemon 确认后变为 `delivered`。
- 每次状态变化都以 `msg.receipt` 回传给发送方。新增状态改变了帧的取值范围，因此协议版本升至 2。

## 5. 审核项

- 审核项记录：ID（ULID）、消息 ID、阶段（`outbound` 或 `inbound`）、审核机器、状态（`pending`、`approved`、`rejected`）、待审内容、处理人、处理时间、驳回意见。
- **批准、编辑后批准与驳回都以条件更新实现**，只有状态仍为 `pending` 时生效。控制台与终端审核命令同时处理同一审核项时，只有先到的操作生效，后到的操作返回「已被处理」。
- hub 执行每个审核操作之前，确认操作者是该审核项所属机器的负责人。
- **编辑**只允许修改 `subject` 与 `body`，不允许修改收件人、类型与引用。编辑后的消息重新经过 `MessageValidator` 校验，消息 ID 不变。
  - 出站审核的编辑作用于全部收件机器。
  - 入站审核的编辑只作用于该机器收到的副本。
  - hub 保存提交时的原始消息，用于判断重复提交；每台收件机器实际收到的内容另行保存为该机器的副本。
  - 发送方 agent 不会收到编辑通知。审核项保留编辑前后的内容，供负责人查阅。

## 6. 驳回通知

- 驳回时，hub 生成一条系统消息，投递到发送方 agent 的收件箱，满足 `docs/Design.md` 第 5.2 节的要求。
- 系统消息的发件人为 `review@hub`。机器标识符 `hub` 为保留值，`mailbox-hub machine add hub` 被拒绝。
- 系统消息与原消息位于同一会话，`in_reply_to` 为原消息 ID，类型为 `message`，主题为 `Rejected: <原主题>`，正文包括审核阶段、审核机器、处理人与驳回意见。
- 系统消息不经过审核，直接进入 `routed` 状态。
- 入站驳回只影响被驳回机器上的收件人，其他机器上的收件人照常投递。

## 7. 终端审核命令

终端审核命令包括一个交互模式与一组单行命令。交互模式供负责人逐条处理审核项；单行命令每条执行一个操作后退出，输出适合 agent 与脚本解析，也支持 `--json`。

```bash
mailbox review                            # 交互模式：输入一次密码，逐条处理本机的待审项
mailbox review list                       # 列出本机的待审项
mailbox review show <item-id>             # 显示待审消息全文
mailbox review approve <item-id>...       # 批准，可一次批准多项
mailbox review approve <item-id> --subject <text> --body-file <file|->  # 编辑后批准
mailbox review edit <item-id>             # 以 $VISUAL 或 $EDITOR 编辑后批准
mailbox review reject <item-id>... [--comment <text>]   # 驳回，-m 为 --comment 的简写
```

- **身份验证方式与 sudo 相同**：每条命令启动时从终端读取 hub 用户的密码，不回显。标准输入不是终端时，命令拒绝执行并退出，不向 hub 发出请求。命令不提供以参数、环境变量或管道传入密码的方式。
- **交互模式**：读取一次密码后，逐条显示待审项的全文，并询问 `a` 批准、`e` 以编辑器编辑后批准、`r` 填写意见后驳回、`s` 跳过、`q` 退出。处理完一轮后重新获取列表，显示期间新到达的审核项，不再显示已跳过的审核项与已在其他入口处理的审核项。没有未处理的审核项、负责人退出，或连续 15 分钟没有输入时，进程结束，密码随之消失。审核项已被其他入口处理时，提示后继续下一项；密码错误、被锁定或 hub 不可用时立即退出。交互模式不支持 `--json`。
- 用户名取自 `--user`，其次为环境变量 `MAILBOX_USER`，最后为当前登录名。
- **不设审核会话**：密码只保存在该命令进程的内存中，随每个请求经本机 daemon 发送给 hub，由 hub 逐个请求验证。进程退出后不留下任何凭证，因此不存在会话超时问题。一条命令处理多个审核项时只读取一次密码；验证失败或被锁定时停止处理其余审核项。交互模式同理，只是同一进程会持续到负责人退出或闲置超时。
- **作用范围限于本机**：经某台机器的 daemon 发出的请求只能查看和处理该机器的审核项，即本机发出消息的出站审核项与发往本机消息的入站审核项。同时负责多台机器的用户在其他机器上运行命令，或使用控制台，处理其他机器的审核项。
- 查看待审内容同样需要密码。入站审核的目的之一是阻止可疑内容到达 agent，因此待审消息的正文不向未验证的调用方展示。
- `edit` 将主题与正文写入权限为 `0600` 的临时文件，格式为首行 `Subject: <主题>`、一个空行、其后为正文。编辑器正常退出后解析该文件；格式不符、内容未改或编辑器失败时不批准，临时文件随即删除。
- agent 可以运行这些命令，但没有终端时无法输入密码。agent 若以 computer use 等方式操作终端，仍需要知道负责人的密码，与 sudo 相同。负责人希望 agent 自行审核时，使用 M2d 的本地审核免密。

### 7.1 帧

终端审核命令使用以下帧。请求与应答以 `request_id` 关联，由 daemon 生成。daemon 原样转发请求，不做身份判断；daemon 未连接 hub 或 30 秒内未收到应答时返回 `hub_unavailable`。

| 方向 | 帧类型 | 内容 |
|---|---|---|
| daemon → hub | `review.list` | `request_id`、`user`、`password` |
| daemon → hub | `review.action` | `request_id`、`user`、`password`、`item_id`、`action`（`approve` 或 `reject`），以及批准时可选的 `subject`、`body`，驳回时可选的 `comment` |
| hub → daemon | `review.response` | `request_id`，成功时列表请求附带 `entries`，失败时附带 `error` 与 `detail` |

错误码：`unauthorized`（用户名或密码错误）、`rate_limited`（已锁定）、`not_found`（审核项不存在、不在本机，或用户不是负责人，三者不作区分）、`already_decided`（已被处理）、`invalid_request`（编辑或意见违反限制）。

包含密码的帧与本地请求在 `ToString()` 中省略密码，防止密码经日志泄漏。

## 8. 控制台 API

控制台 API 位于 `/api` 下，请求与响应为 JSON，属性名采用 `snake_case`。错误响应的格式为 `{"code": "...", "detail": "..."}`。

| 方法与路径 | 内容 | 成功时 |
|---|---|---|
| `POST /api/login` | `{"user", "password"}` | 200，返回 `{"user", "machines"}` 并设置会话 cookie |
| `POST /api/logout` | 无 | 204 |
| `GET /api/session` | 当前用户与其负责的机器 | 200 |
| `GET /api/review/items` | 当前用户负责的所有机器的待审项，格式与 `review.response` 的 `entries` 相同 | 200 |
| `POST /api/review/items/{id}/approve` | 可选 `{"subject", "body"}`，二者均省略时按原内容批准 | 204 |
| `POST /api/review/items/{id}/reject` | 可选 `{"comment"}` | 204 |
| `GET /api/machines` | 当前用户负责的机器，含 `online` 与 `pending_reviews` | 200 |
| `GET /api/machines/{id}/policy` | 该机器的策略；未设置时返回全部为 `auto` 的策略 | 200 |
| `PUT /api/machines/{id}/policy` | 完整的策略 JSON，规则与 `mailbox-hub policy set` 相同 | 200，返回规范化后的策略 |

- **会话**：登录成功后，hub 生成 32 字节随机令牌，经名为 `mailbox_session` 的 cookie 下发，属性为 `HttpOnly`、`SameSite=Strict`、`Path=/`，请求经 HTTPS 到达时另加 `Secure`。hub 只在内存中保存令牌的 SHA-256 哈希。会话在以下情况结束：闲置 15 分钟、登录满 12 小时、登出、hub 重启、该用户的密码被修改或用户被删除。后两项在每个请求时检查，因为管理命令在另一个进程中执行。
- **跨站请求伪造**：`GET` 以外的请求必须带有请求头 `X-Mailbox-Console`，否则返回 403 与 `csrf`，登录请求同样如此。跨站页面添加自定义请求头需要经过 CORS 预检，而 hub 不批准任何预检，因此该检查不依赖 cookie 的 `SameSite` 属性。
- **登录失败锁定**与终端审核命令共用一套计数，见第 2 节。错误码为 `unauthorized`（401）与 `rate_limited`（429）。
- **负责人校验**：审核项与策略只对负责人可见。不存在、不属于该用户的机器与审核项一律返回 404 与 `not_found`。已被处理的审核项返回 409 与 `already_decided`；编辑违反限制、请求体格式错误或含有未知字段时返回 400 与 `invalid_request`。编辑请求只接受 `subject` 与 `body`，含有其他字段的请求被拒绝。
- 与终端审核命令不同，控制台可以处理当前用户负责的所有机器的审核项。
- 所有 API 响应带有 `Cache-Control: no-store`。请求体不超过 4 MiB。`/api` 下未定义的路径返回 404 与 `not_found`。

### 8.1 页面

控制台页面由 hub 从可执行文件旁的 `wwwroot/` 提供。没有扩展名且不匹配任何端点的路径返回 `index.html`，由前端路由处理。

| 路径 | 内容 |
|---|---|
| `/login` | 登录。登录后返回 `next` 参数指定的页面，该参数只接受本站路径 |
| `/` | 当前用户负责的机器、在线状态与待审数量 |
| `/review` | 审核队列：查看、批准、编辑后批准、驳回。未在编辑或驳回时每 10 秒刷新 |
| `/policy/<机器>` | 以 JSON 查看与修改该机器的策略 |

hub 的所有响应带有以下安全响应头：内容安全策略 `default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'`，以及 `X-Content-Type-Options: nosniff`、`X-Frame-Options: DENY`、`Referrer-Policy: no-referrer`。消息正文与主题只作为文本显示。

## 9. 待定事项

1. 出现新审核项时的桌面通知（`notify-send` 与 WSL toast）推迟到 M2b 之后实施。
2. 密码随审核请求经 hub 连接传输，控制台也以密码登录，因此跨网络部署时 hub 连接与控制台都必须使用 TLS。TLS 证书方案仍属 `docs/Design.md` 第 14 节的待定事项。
3. hub 位于终止 TLS 的反向代理之后时，hub 收到的是 HTTP 请求，会话 cookie 不带 `Secure`。是否信任代理的 `X-Forwarded-Proto` 随证书方案一并确定。
4. 控制台的用户管理、机器注册与审计日志页面需要区分管理员与普通负责人，管理员角色尚未定义。
