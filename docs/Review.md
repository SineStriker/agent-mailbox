# 审核

本文档规定审核功能的实现细节，是 `docs/Design.md` 第 5.2 节与第 7 节的补充。两者冲突时以 `docs/Design.md` 为准。实施进度见 `docs/Status.md`。

## 1. 实施步骤

| 步骤 | 内容 |
|---|---|
| M2a | hub 侧审核核心：用户与负责人、策略、审核队列、投递状态机、驳回通知，以及 `mailbox-hub` 的管理命令 |
| M2b | `review.*` 帧、daemon 转发、终端审核命令 `mailbox review`、登录失败锁定 |
| M2c | 控制台：M2c-1 为 JSON API，M2c-2 为 Vue 页面 |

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
- `to_agent` 只用于出站规则：消息的任一收件人（`to` 与 `cc`）的 agent 名称等于该值即匹配。
- 入站策略只适用于远程写入。入站规则中出现 `to_agent` 或 `kind`，或 `op` 不是 `fs_write` 时，`policy set` 拒绝整个策略。

## 4. 投递状态机

每个收件人的状态如下，与 `docs/Design.md` 第 5.2 节一致：

```
submitted ─▶ outbound_review ─▶ routed ─▶ delivered ─▶ read
                  │
                  └──▶ rejected
```

- `submitted` 只存在于 hub 处理提交的事务之内。提交的事务中即完成出站策略判定，因此存储中的收件人状态为 `outbound_review` 或 `routed` 之后的状态。
- **出站审核以消息为单位**：一条消息产生一个出站审核项，由发送方机器的负责人处理，结果作用于全部收件人。
- 消息不经过入站审核。
- `routed` 表示消息等待投递给收件机器的 daemon。daemon 确认后变为 `delivered`。
- 每次状态变化都以 `msg.receipt` 回传给发送方。新增状态改变了帧的取值范围，因此协议版本升至 2。

## 5. 审核项

- 审核项记录：ID（ULID）、消息 ID、阶段（`outbound` 或 `inbound`，消息只有 `outbound`）、审核机器、状态（`pending`、`approved`、`rejected`）、待审内容、处理人、处理时间、驳回意见。
- **批准与驳回都以条件更新实现**，只有状态仍为 `pending` 时生效。控制台与终端审核命令同时处理同一审核项时，只有先到的操作生效，后到的操作返回「已被处理」。
- hub 执行每个审核操作之前，确认操作者是该审核项所属机器的负责人。
- 审核项只能批准或驳回，不能编辑，理由见 `docs/Design.md` 7.1 节。批准的消息以提交时的内容投递给全部收件人。

## 6. 驳回通知

- 驳回时，hub 生成一条系统消息，投递到发送方 agent 的收件箱，满足 `docs/Design.md` 第 5.2 节的要求。
- 系统消息的发件人为 `review@hub`。机器标识符 `hub` 为保留值，`mailbox-hub machine add hub` 被拒绝。
- 系统消息与原消息位于同一会话，`in_reply_to` 为原消息 ID，类型为 `message`，主题为 `Rejected: <原主题>`，正文包括审核阶段、审核机器、处理人与驳回意见。
- 系统消息不经过审核，直接进入 `routed` 状态。

## 7. 终端审核命令

终端审核命令包括一个交互模式与一组单行命令。交互模式供负责人逐条处理审核项；单行命令每条执行一个操作后退出，输出适合 agent 与脚本解析，也支持 `--json`。

```bash
mailbox review                            # 交互模式：输入一次密码，逐条处理本机的待审项
mailbox review list                       # 列出本机的待审项
mailbox review show <item-id>             # 显示待审消息全文
mailbox review approve <item-id>...       # 批准，可一次批准多项
mailbox review reject <item-id>... [--comment <text>]   # 驳回，-m 为 --comment 的简写
```

- **身份验证方式与 sudo 相同**：每条命令启动时从终端读取 hub 用户的密码，不回显。标准输入不是终端时，命令拒绝执行并退出，不向 hub 发出请求。命令不提供以参数、环境变量或管道传入密码的方式。
- **交互模式**：读取一次密码后，逐条显示待审项的全文，并询问 `a` 批准、`r` 填写意见后驳回、`s` 跳过、`q` 退出。处理完一轮后重新获取列表，显示期间新到达的审核项，不再显示已跳过的审核项与已在其他入口处理的审核项。没有未处理的审核项、负责人退出，或连续 15 分钟没有输入时，进程结束，密码随之消失。审核项已被其他入口处理时，提示后继续下一项；密码错误、被锁定或 hub 不可用时立即退出。交互模式不支持 `--json`。
- 用户名取自 `--user`，其次为环境变量 `MAILBOX_USER`，最后为当前登录名。
- **不设审核会话**：密码只保存在该命令进程的内存中，随每个请求经本机 daemon 发送给 hub，由 hub 逐个请求验证。进程退出后不留下任何凭证，因此不存在会话超时问题。一条命令处理多个审核项时只读取一次密码；验证失败或被锁定时停止处理其余审核项。交互模式同理，只是同一进程会持续到负责人退出或闲置超时。
- **作用范围限于本机**：经某台机器的 daemon 发出的请求只能查看和处理该机器的审核项，即本机发出的消息与远程写入的出站审核项，以及其他机器对本机文件写入的入站审核项。同时负责多台机器的用户在其他机器上运行命令，或使用控制台，处理其他机器的审核项。
- 查看待审内容同样需要密码。入站写入的审核项含有本机文件的预览，审核项只对负责人展示。
- agent 可以运行这些命令，但没有终端时无法输入密码。agent 若以 computer use 等方式操作终端，仍需要知道负责人的密码，与 sudo 相同。系统不提供审核免密，理由见 `docs/Design.md` 第 7.3 节。

### 7.1 帧

终端审核命令使用以下帧。请求与应答以 `request_id` 关联，由 daemon 生成。daemon 原样转发请求，不做身份判断；daemon 未连接 hub 或 30 秒内未收到应答时返回 `hub_unavailable`。

| 方向 | 帧类型 | 内容 |
|---|---|---|
| daemon → hub | `review.list` | `request_id`、`user`、`password` |
| daemon → hub | `review.action` | `request_id`、`user`、`password`、`item_id`、`action`（`approve` 或 `reject`），以及驳回时可选的 `comment`。帧中出现 `subject` 或 `body` 时，hub 以 `invalid_request` 拒绝 |
| hub → daemon | `review.response` | `request_id`，成功时列表请求附带 `entries`，失败时附带 `error` 与 `detail` |

错误码：`unauthorized`（用户名或密码错误）、`rate_limited`（已锁定）、`not_found`（审核项不存在、不在本机，或用户不是负责人，三者不作区分）、`already_decided`（已被处理）、`invalid_request`（请求格式错误或意见违反限制）。

包含密码的帧与本地请求在 `ToString()` 中省略密码，防止密码经日志泄漏。

## 8. 控制台 API

控制台 API 位于 `/api` 下，请求与响应为 JSON，属性名采用 `snake_case`。错误响应的格式为 `{"code": "...", "detail": "..."}`。

| 方法与路径 | 内容 | 成功时 |
|---|---|---|
| `POST /api/login` | `{"user", "password", "lifetime"}`，`lifetime` 为 `1d`、`7d`、`30d` 或 `never`，省略时为 `1d` | 200，返回 `{"user", "machines", "admin"}` 并设置会话 cookie |
| `POST /api/logout` | 无 | 204 |
| `POST /api/confirm` | `{"password"}`，重新确认当前会话的密码 | 204 |
| `GET /api/sessions` | 当前用户的全部会话，含 `id`、`created_at`、`last_seen`、`expires_at`（永久时省略）、`client` 与 `current` | 200 |
| `POST /api/sessions/{id}/remove` | 无，结束当前用户的一个会话 | 204 |
| `GET /api/session` | 当前用户、其显示名称、负责的机器、角色（`role`）与是否为管理员（`admin`，`root` 与 `admin` 均为 true） | 200 |
| `GET /api/review/items` | 当前用户负责的所有机器的待审项，格式与 `review.response` 的 `entries` 相同 | 200 |
| `POST /api/review/items/{id}/approve` | 无请求体，按提交时的内容批准 | 204 |
| `POST /api/review/items/{id}/reject` | 可选 `{"comment"}` | 204 |
| `GET /api/machines` | 当前用户负责的机器，含 `online` 与 `pending_reviews` | 200 |
| `GET /api/machines/{id}/policy` | 该机器的策略；未设置时返回全部为 `auto` 的策略 | 200 |
| `PUT /api/machines/{id}/policy` | 完整的策略 JSON，规则与 `mailbox-hub policy set` 相同 | 200，返回规范化后的策略 |

- **会话**：登录成功后，hub 生成 32 字节随机令牌，经名为 `mailbox_session` 的 cookie 下发，属性为 `HttpOnly`、`SameSite=Strict`、`Path=/`，请求经 HTTPS 到达时另加 `Secure`。hub 在数据库中保存令牌的 SHA-256 哈希、用户、登录时的密码哈希、登录时间、有效期、最近一次请求的时间、最近一次确认密码的时间与浏览器的 User-Agent（截断为 200 个字符），不保存令牌本身，hub 重启后会话仍然有效。
  - **有效期**：登录时由用户选择 1 天、7 天、30 天或永久，自登录时起计算，不因闲置而结束。登录页在浏览器的 localStorage 中记住上次的选择。cookie 的有效期与会话相同，永久会话的 cookie 有效期为 400 天，每次请求时续期。
  - 会话在以下情况结束：有效期届满、登出、在账户页结束该会话、该用户的密码被修改或用户被删除。后两项在每个请求时检查，因为管理命令在另一个进程中执行。
  - **敏感操作的确认**：批准、驳回、修改策略与修改可见机器之前，hub 检查当前会话最近一次确认密码的时间。超过 15 分钟时返回 403 与 `confirmation_required`，控制台随即要求输入密码，经 `POST /api/confirm` 确认后重试该操作。登录本身算作一次确认。确认失败计入登录失败锁定。管理员操作仍在请求体中携带密码，不使用该确认。
  - 设计理由：会话 cookie 保存在浏览器中，与 agent 位于同一系统用户时可能被 agent 读取。长期会话只用于查看；能够放行消息或改变审核规则的操作仍要求最近 15 分钟内输入过密码，以满足 `docs/Design.md` 7.3 节"不提供审核免密"的要求。15 分钟的确认窗口只存在于 hub 的数据库中，浏览器不保存密码。
  - **会话列表**：账户页列出当前用户的全部会话，可以结束其中任何一个。会话的 `id` 为令牌哈希的前 16 个十六进制字符，不能用于登录。
- **跨站请求伪造**：`GET` 以外的请求必须带有请求头 `X-Mailbox-Console`，否则返回 403 与 `csrf`，登录请求同样如此。跨站页面添加自定义请求头需要经过 CORS 预检，而 hub 不批准任何预检，因此该检查不依赖 cookie 的 `SameSite` 属性。
- **登录失败锁定**与终端审核命令共用一套计数，见第 2 节。错误码为 `unauthorized`（401）与 `rate_limited`（429）。
- **负责人校验**：审核项与策略只对负责人可见。不存在、不属于该用户的机器与审核项一律返回 404 与 `not_found`。已被处理的审核项返回 409 与 `already_decided`；请求体格式错误或含有未知字段时返回 400 与 `invalid_request`，批准请求带有请求体时同样如此。
- 与终端审核命令不同，控制台可以处理当前用户负责的所有机器的审核项。
- 所有 API 响应带有 `Cache-Control: no-store`。请求体不超过 4 MiB。`/api` 下未定义的路径返回 404 与 `not_found`。

### 8.1 角色与公共接口

- **角色**：hub 用户的角色为 `root`（超级管理员）、`admin`（管理员）或 `user`（普通用户），级别依次降低。下文的"管理员"包括 `root` 与 `admin`，另有说明的除外。
  - hub 有且只有一个 `root`。hub 创建的第一个用户成为 `root`，无论该用户由 `mailbox-hub user add` 创建还是在控制台注册。已有数据库升级时，创建时间最早的 `admin` 成为 `root`；没有 `admin` 时，创建时间最早的用户成为 `root`。
  - 控制台中只有 `root` 可以修改角色：将普通用户设为 `admin`，或将 `admin` 降为普通用户。控制台不能将任何用户设为 `root`，也不能修改 `root` 的角色。
  - `root` 只能在 hub 主机上以 `mailbox-hub user role <用户> root` 转交，原 `root` 同时成为 `admin`。`mailbox-hub user role` 不能将 `root` 直接改为其他角色，`mailbox-hub user remove` 不能删除 `root`，须先转交。
  - 设计理由：转交 `root` 只在 hub 主机上进行，以 hub 的系统用户身份为前提。若控制台可以转交，`root` 的密码泄露即导致 `root` 的控制权丢失且无法在控制台中收回；需要转交的场合（`root` 遗忘密码、负责人离开）通常也无法使用控制台。
  - `mailbox-hub user list` 显示角色。
- **用户资料**：每个用户另有显示名称、分组、备注与启用状态，均不影响权限与审核。
  - 显示名称：至多 64 个字符，不含控制字符，界面中与用户名一同显示；登录仍使用用户名。为空时界面显示用户名。管理员可以修改级别低于自己的用户的显示名称，用户可以在 `/console/account` 中修改自己的显示名称。
  - 分组：至多 32 个字符，取自 `a-z 0-9 -`，可以为空，用于在用户列表中标记与筛选。
  - 备注：至多 500 个字符，只对管理员显示。
  - 启用状态：停用的用户不能登录控制台，不能通过终端审核命令验证身份，其全部控制台会话立即结束；负责关系与历史记录保留，重新启用后恢复。停用的用户登录时得到与密码错误相同的 401，以免泄露账户状态。停用的规则见下文的"用户的保护"。
- **管理员的权限范围**：`admin` 管理普通用户与负责关系，并查看全部机器、全部消息与操作审计记录。以下操作只有 `root` 可以执行：修改角色；对 `admin` 账号的修改、重设密码、停用与删除；注册机器、签发新 token 与删除机器；修改"允许注册"；数据页面的全部操作（`/api/admin/data` 下的接口）。`admin` 调用这些接口时返回 403 与 `access_denied`。
  - 设计理由：参照 new-api 的 Root 与 Admin 的划分。机器的 token 与公钥等同于机器的凭证，清理数据不可撤销，二者只由 `root` 处理。管理员之间不能互相降级或停用，任何一个 `admin` 都不能独占管理权。
- **审核权限**：管理员身份不授予审核权限：审核项与策略仍然只对负责人可见。管理员需要审核某台机器时，须先将自己设为该机器的负责人，该操作写入 hub 日志。
- **二次验证**：管理员的每个修改操作都在请求体的 `password` 字段中携带当前用户的密码，hub 校验后才执行，与终端审核命令相同，不依赖会话。密码错误返回 401 与 `unauthorized`，并计入登录失败锁定。
- **用户的保护**：控制台中，修改资料、重设密码、停用与删除另一个用户时，当前用户的级别必须严格高于该用户，否则返回 403 与 `access_denied`。管理员不能在 `/api/admin` 下停用、删除自己或重设自己的密码；自己的密码与显示名称在 `/console/account` 中修改。因此 `root` 在控制台中不能被修改角色、停用或删除。
- 普通用户访问 `/api/admin` 下的接口时返回 403 与 `access_denied`。hub 在每个请求时从数据库读取角色，因此 `mailbox-hub user role` 的修改对已登录的会话立即生效。
- 新建的用户或机器已存在时返回 409 与 `already_exists`；名称、密码长度或公钥格式不符时返回 400 与 `invalid_request`。
- **注册**：控制台提供注册页 `/register`，注册接口不需要会话，但同样要求请求头 `X-Mailbox-Console`。
  - hub 没有任何用户时，注册始终可用，注册者成为 `root`。
  - hub 已有用户时，只有 `root` 打开"允许注册"后才可用，注册者为普通用户。"允许注册"默认不打开。普通用户不负责任何机器，因此在管理员将其设为负责人之前看不到任何机器与消息。
  - 是否可注册的判断与用户的写入在同一事务中完成。多个并发的首次注册只有一个成为 `root`，其余按"允许注册"的设置处理。
  - 不可注册时返回 403 与 `access_denied`。用户名与密码的规则与新建用户相同。注册成功不创建会话，注册者随后登录。
  - 每次注册都计算密码哈希，因此 hub 全局每分钟最多受理 10 次注册请求，超过时返回 429 与 `rate_limited`。
  - hub 首次启动并可经网络访问时，第一个打开注册页的人成为 `root`。部署者应在启动后立即注册，或在启动前以 `mailbox-hub user add` 创建 `root`。
- **允许注册**：`root` 在 `/console/admin/users` 中打开或关闭，hub 主机上以 `mailbox-hub registration on|off|status` 完成相同的操作。设置保存在 hub 的数据库中，修改写入 hub 日志。

| 方法与路径 | 内容 | 成功时 |
|---|---|---|
| `GET /api/messages` | 可见的消息，新的在前。参数：`machine`（发送方或收件方机器）、`q`（主题、正文与地址中的子串，不区分大小写）、`offset`（跳过的条数，默认 0）、`limit`（1 至 200，默认 50）、`after`（消息 ID，只列出比该消息新的消息） | 200，返回 `{"items", "total"}`：`items` 为该页的摘要列表，`total` 为满足筛选条件的消息总数 |
| `GET /api/messages/{id}` | 单条可见消息的完整内容与各收件人的状态 | 200 |
| `GET /api/threads` | 含有可见消息的会话，最后一条可见消息新的在前。参数：`machine`、`q`、`offset`、`limit`，含义与 `GET /api/messages` 相同，会话中任一可见消息满足条件即列出该会话 | 200，返回 `{"items", "total"}`：每项为线程 ID、主题、楼主、可见消息数、最后一条可见消息的发件人、提交时间与正文开头（至多 200 个字符），以及该发件人的 agent 外观，`total` 为会话总数 |
| `GET /api/threads/{id}` | 该会话可见消息中的一页，从早到晚排列，格式与 `GET /api/messages/{id}` 相同。参数：`offset`（从最早一条可见消息起跳过的条数，省略时返回最后一页）、`limit`（1 至 200，默认 100）、`at`（消息 ID，返回含有该消息的一页，优先于 `offset`） | 200，返回 `{"thread", "subject", "starter", "appearances", "messages", "offset", "total", "previous", "originals", "hidden"}`：`starter` 为楼主的地址，未记录时为 `null`；`offset` 为该页第一条消息的位置；`total` 为可见消息总数；`previous` 为该页之前的一条可见消息，没有时为 `null`，只用于判断合并与引用；`originals` 为该页消息回复的、可见但不在该页中的原消息；`appearances` 为上述消息各发件人的 agent 外观；`hidden` 为该会话中当前用户不可见的消息数。没有可见消息，或 `at` 所指的消息不可见时，返回 404 与 `not_found` |
| `GET /api/agents` | 当前用户负责的机器上的 agent，管理员为全部 agent。agent 包括 daemon 上报的 agent 与发出过消息的地址，按地址排列。参数：`machine`（只列出该机器的 agent） | 200，返回 agent 列表：每项为地址、所在机器、该机器是否在线、agent 外观、daemon 上报的 agent 资料（未上报时为 `null`）与最近活动时间 |
| `PUT /api/agents/{地址}` | 修改 agent 外观，请求体为 `{"display_name", "color", "icon"}`，规则见 8.5 节。只有该地址所在机器的负责人与管理员可以修改 | 200，返回修改后的资料；无权修改或地址未知时返回 404 与 `not_found`；资料不合规则时返回 400 与 `invalid_request` |
| `GET /api/register` | 是否可注册与 hub 是否尚无用户，不需要会话 | 200，返回 `{"open", "first"}` |
| `POST /api/register` | `{"name", "password"}`，不需要会话 | 201，返回 `{"admin"}` |
| `POST /api/password` | `{"password", "new_password"}`，修改当前用户的密码 | 204，该用户的全部会话结束 |
| `GET /api/machines/{id}/info` | 该机器最近一次上报的信息（agent 资料与最近活动时间、root、daemon 版本与操作系统、上报时间）与授权可见的机器。负责人与管理员可用 | 200 |
| `PUT /api/machines/{id}/viewers` | `{"viewers": [...]}`，替换授权可见的机器。只有负责人可用 | 200，返回保存后的列表 |
| `GET /api/admin/users` | 全部用户，含角色、显示名称、分组、备注、启用状态、创建时间与负责的机器 | 200 |
| `POST /api/admin/users` | `{"name", "new_password", "password"}` | 201 |
| `POST /api/admin/users/{name}/password` | `{"new_password", "password"}` | 204 |
| `POST /api/admin/users/{name}/remove` | `{"password"}` | 204 |
| `PUT /api/admin/users/{name}` | `{"display_name", "group", "note", "password"}`，替换三项资料 | 200，返回该用户 |
| `POST /api/admin/users/{name}/role` | `{"role", "password"}`，`role` 为 `admin` 或 `user`。只有 `root` 可用；修改自己的角色返回 403 与 `access_denied` | 200，返回该用户 |
| `POST /api/admin/users/{name}/enabled` | `{"enabled", "password"}`。停用或启用自己、级别不低于自己的用户返回 403 与 `access_denied` | 200，返回该用户 |
| `PUT /api/profile` | `{"display_name"}`，修改当前用户的显示名称，不需要密码 | 200，返回 `{"display_name"}` |
| `GET /api/admin/settings` | hub 的设置，目前只有 `registration`（是否允许注册） | 200，返回 `{"registration"}` |
| `PUT /api/admin/settings` | `{"registration", "password"}`。只有 `root` 可用 | 200，返回保存后的设置 |
| `GET /api/admin/machines` | 全部机器，含在线状态、注册时间、负责人、待审数量与 `ssh`。以公钥注册的机器，`ssh` 为其公钥行的状态，取值见 `docs/Design.md` 第 10 节，hub 无法读取 `authorized_keys` 时为 `unknown`；以 token 注册且没有 relay 行的机器省略该字段。一台机器有多项结果时，`ssh` 按 `shell_access`、`unrestricted`、`mismatch`、`missing`、`unverified`、`installed` 的顺序取第一项。`orphan` 与 `other_hub` 不属于任何已注册机器，只由 `mailbox-hub machine keys` 报告 | 200 |
| `POST /api/admin/machines` | `{"id", "ssh_key", "password"}`，`ssh_key` 可选。只有 `root` 可用 | 201，返回 `{"token"}` 或 `{"authorized_key"}`，只返回一次 |
| `POST /api/admin/machines/{id}/token` | `{"password"}`，签发新 token，旧 token 立即失效，当前连接断开。只有 `root` 可用 | 200，返回 `{"token"}` |
| `POST /api/admin/machines/{id}/remove` | `{"password"}`，删除机器并断开其连接。只有 `root` 可用 | 204 |
| `POST /api/admin/machines/{id}/owners` | `{"user", "password"}` | 204 |
| `POST /api/admin/machines/{id}/owners/{user}/remove` | `{"password"}` | 204 |
| `GET /api/admin/data` | 只有 `root` 可用，`/api/admin/data` 下的其他接口相同。数据概况：消息数、操作审计记录数、写入请求数、数据库文件的字节数，以及保留设置 | 200，返回 `{"messages", "audit_records", "file_writes", "database_bytes", "message_retention_days", "audit_retention_days"}` |
| `GET /api/admin/data/cleanup` | 参数 `before`（带 UTC 偏移的时刻）。返回早于该时刻、可以清理的记录数，不删除 | 200，返回 `{"messages", "audit_records", "file_writes"}` |
| `POST /api/admin/data/cleanup` | `{"before", "messages", "audit", "password"}`，`messages` 与 `audit` 为布尔值，选择清理的类别 | 200，返回实际删除的记录数，格式同上 |
| `PUT /api/admin/data/retention` | `{"message_retention_days", "audit_retention_days", "password"}`，取值为 `null`（不自动清理）或 7 至 3650 | 200，返回数据概况 |
| `POST /api/admin/data/vacuum` | `{"password"}`，压缩数据库文件 | 200，返回数据概况 |
| `GET /api/admin/audit` | 操作审计记录，新的在前。参数：`machine`（发起方或目标机器）、`agent`、`operation`、`offset`、`limit`，含义与 `GET /api/messages` 相同 | 200，返回 `{"items", "total"}` |

- **分页**：消息与审计记录按页读取。`offset` 与 `limit` 指定一页，响应中的 `total` 用于计算页数。两次请求之间到达的新记录排在最前，因此翻页时同一条记录可能在相邻两页各出现一次；控制台不以此为错误。`offset` 为负数或不是整数时返回 400 与 `invalid_request`，超出总数时返回空的 `items`。
- **消息的可见范围**：普通用户只能看到发送方机器或任一收件方机器由自己负责的消息；管理员可以看到全部消息。不可见的消息返回 404 与 `not_found`。
- **机器信息**：`GET /api/machines/{id}/info` 对该机器的负责人与管理员开放，其他用户收到 404。机器从未上报时，信息部分为空。可见范围的授权与审核策略相同，只有负责人可以修改；管理员需要修改时，须先成为负责人。`mailbox-hub machine share <机器> <可见机器>`、`machine unshare` 与 `machine shares` 在 hub 主机上完成相同的操作。
- **以 SSH 公钥注册机器**：接口返回 `authorized_keys` 的一行，管理员以 hub 的系统用户将其追加到 `~/.ssh/authorized_keys`。hub 不经由网页修改 `authorized_keys`，因为该文件决定谁能登录 hub 主机。
- **吊销**：删除机器或签发新 token 时，hub 立即断开该机器的当前连接。

### 8.2 页面

控制台页面由 hub 从可执行文件旁的 `wwwroot/` 提供。界面提供英文与简体中文，语言菜单只列出语言名称，不使用国家或地区名称；首次访问时按浏览器语言选择，之后保存在浏览器的 localStorage 中。hub 返回的错误说明保持英文，中文界面按错误码显示译文，并在括号中附上原文。没有扩展名且不匹配任何端点的路径返回 `index.html`，由前端路由处理。

页面分为站点页面与控制台页面两类。

- **顶栏**：所有页面共用。左侧为名称与站点级入口"主页""控制台""关于"；右侧为深色模式开关、语言菜单，以及未登录时的"登录"按钮或已登录时的账户菜单（账户、退出登录）。
- **左侧栏**：只在控制台页面显示，列出控制台的业务页面，分为"工作区"（概览、审核、消息、智能体）与"管理"（用户、全部机器、审计、数据）两组，"管理"组只对管理员显示，其中"数据"只对 `root` 显示。审核项旁显示当前用户的待审数量，消息项旁显示新消息数，见 8.5 节。左侧栏可以折叠，窄屏时默认折叠。
- **深色模式**：首次访问时跟随系统设置，切换后保存在浏览器的 localStorage 中。
- 控制台页面的旧路径（不带 `/console` 前缀）重定向到新路径。

| 路径 | 内容 |
|---|---|
| `/` | 欢迎页，不需要登录：介绍 agent-mailbox 的功能与安全约束。未登录时提供登录入口，可注册时提供注册入口，hub 尚无用户时提示创建 `root`；已登录时提供进入控制台的入口 |
| `/about` | 关于，不需要登录：项目说明与许可证 |
| `/login` | 登录。登录后返回 `next` 参数指定的页面，该参数只接受本站路径，默认为 `/console`。可注册时显示注册页的链接 |
| `/register` | 注册。hub 尚无用户时说明注册者将成为 `root` |
| `/console` | 当前用户负责的机器、在线状态与待审数量 |
| `/console/review` | 审核队列：查看、批准、驳回。未在填写驳回意见时每 10 秒刷新 |
| `/console/machines/<机器>?tab=policy` | 以表单查看与修改该机器的策略：出站规则与远程写入的入站规则各一张有序规则表，每条规则以下拉框或输入框设置匹配条件与处理方式，可上移、下移与删除，另有无规则匹配时的默认处理。页面可切换为 JSON 编辑，两种视图编辑同一份策略；无法以表单显示的 JSON 不能切回表单。保存时提交完整的策略 JSON，由 hub 校验 |
| `/console/machines/<机器>` | 机器详情，分为"资料""审核策略""可见范围"三个标签页，当前标签页保存在 `tab` 查询参数中。"资料"为该机器的智能体列表与 root，智能体列表与 `/console/agents` 相同，只列出该机器的 agent；"审核策略"见下一行，只对负责人显示；"可见范围"以可增删的列表编辑授权可见的机器，输入时提示已知的机器。概览、全部机器与审核队列中的机器名均链接到此页。`/console/policy/<机器>` 重定向到"审核策略"标签页 |
| `/console/messages` | 可见消息的列表，可按机器与关键词筛选，分页显示。默认按会话列出，可切换为逐条列出，见 8.5 节 |
| `/console/messages/<ID>` | 单条消息与各收件人的状态，线程 ID 链接到所在会话 |
| `/console/threads/<线程 ID>` | 会话，按时间顺序分页显示可见消息，见 8.5 节 |
| `/console/agents` | 当前用户负责的机器上的 agent，管理员为全部 agent，可按机器筛选，可修改显示名、头像颜色与头像图片，见 8.5 节 |
| `/console/account` | 修改当前用户的显示名称与密码，查看与结束该用户的会话 |
| `/console/admin/users` | 管理员：用户列表（可按分组与关键词筛选）、新建、编辑资料、修改角色、启用与停用、重设密码、删除，以及"允许注册"的开关 |
| `/console/admin/machines` | 管理员：机器列表与负责人；注册、签发新 token 与删除只对 `root` 显示 |
| `/console/admin/audit` | 管理员：操作审计记录，可按机器、agent 与操作筛选，分页显示 |
| `/console/admin/data` | `root`：数据保留与清理，见 8.4 节 |

列表页以页码翻页，不使用"加载更多"。每页条数可选 20、50 与 100，默认 20，页码与每页条数保留在页面地址的查询参数中，刷新与后退时保持当前页。用户与机器的接口返回全部记录，由控制台在本地分页；消息与审计记录由 hub 分页。修改筛选条件时回到第一页。

hub 的所有响应带有以下安全响应头：内容安全策略 `default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'`，以及 `X-Content-Type-Options: nosniff`、`X-Frame-Options: DENY`、`Referrer-Policy: no-referrer`。消息正文与主题只作为文本显示。

控制台文件的缓存策略：`/assets/` 下的文件名含有内容哈希，响应带有 `Cache-Control: public, max-age=31536000, immutable`；其余文件与页面路径返回的 `index.html` 带有 `Cache-Control: no-cache`，浏览器每次使用前向 hub 验证。

- 设计理由：`index.html` 引用当前版本的哈希文件名。hub 更新后，浏览器重新验证 `index.html` 即可取得新版本，不会继续使用旧页面；哈希文件的内容不随时间改变，长期缓存不会造成版本不一致。头像等不含哈希的文件同样每次验证。

### 8.3 消息搜索

`GET /api/messages` 的 `text` 参数为子串匹配，ASCII 字母不区分大小写，匹配范围为主题、正文、发件人、收件人与抄送。hub 为每条消息在 FTS5 全文索引中保存上述文本，索引使用 trigram 分词器：不少于 3 个字符的查询经由索引执行，更短的查询逐条扫描索引中的文本，均不读取消息本身。hub 在保存消息时写入索引；没有索引的旧数据库在 hub 启动时补建。

- 设计理由：trigram 索引支持中文等不以空格分词的文本，并保持原有的子串语义，用户不需要学习查询语法。FTS5 包含在 Microsoft.Data.Sqlite 自带的 SQLite 中，不引入新的依赖。

### 8.4 数据保留与清理

hub 保存的消息与操作审计记录持续增长。`root` 可以在 `/console/admin/data` 中手动清理早于某一时刻的记录，也可以设置保留天数，由 hub 自动清理。

- **可以清理的消息**：提交时间早于截止时刻，每位收件人的状态均为 `delivered`、`read`、`failed` 或 `rejected` 且发送方已收到该状态的回执，并且没有待处理的审核项。仍在排队、审核或等待投递的消息不清理。清理同时删除该消息的收件人状态、副本、审核项与搜索索引。各机器 daemon 中的消息与导出文件不受影响。
- **可以清理的操作记录**：时间早于截止时刻的操作审计记录，以及状态为 `done`、`rejected` 或 `expired`、结束时间早于截止时刻的写入请求及其审核项。
- **手动清理**：页面显示数据概况。`root` 选择"30 天以前""90 天以前""一年以前"或自定义日期，以及清理的类别，页面先显示将删除的记录数，确认并输入密码后删除。删除不能撤销。
- **自动清理**：`message_retention_days` 与 `audit_retention_days` 默认为空，即不自动清理。设置后，hub 在启动时以及此后每 6 小时清理早于保留天数的记录。
- **压缩**：删除记录不缩小数据库文件。`root` 可以执行 `VACUUM` 压缩文件，压缩期间 hub 的其他数据库操作等待其完成。
- 每次清理与压缩写入 hub 日志，记录执行者（自动清理记为 hub）、截止时刻与删除数量。

### 8.5 会话视图

会话指线程 ID 相同的消息，线程的定义见 `docs/Design.md` 5.1 与 5.4 节。控制台按会话组织消息，以即时通讯软件的消息流显示一个会话中的往来。

- **可见范围**：会话中每条消息的可见范围与 8.1 节相同，会话列表与会话页面只显示当前用户可见的消息。会话页面注明该会话中当前用户不可见的消息数。
  - 设计理由：会话是参与者之间的公开讨论，只希望部分参与者知道的内容应另开会话发送。不可见的消息数只透露该会话中另有往来，不透露其内容与参与者。
- **楼主**：楼主指发起会话的 agent，即线程 ID 所指消息的发件人，对所有用户相同。hub 保存该消息时在 `threads` 表中记录楼主，消息被 8.4 节的清理删除后记录仍然保留，会话的全部消息均被删除时一并删除。
- **agent 外观**：每个 agent 地址有一份外观，包括显示名、头像颜色与头像图片，保存在 hub 的 `agent_appearances` 表中，对所有用户相同。
  - 头像颜色取自控制台的默认调色盘，共 8 种颜色。hub 第一次保存某个地址发出的消息时为该地址随机选定一种。接口返回调色盘中的序号，具体颜色由控制台按浅色与深色主题决定。
  - 头像图片为空时，头像为显示 agent 名称首字母的圆形色块；否则为预设图片的名称，由小写字母、数字与 `-` 组成，至多 32 个字符。预设图片是控制台自带的 SVG 文件，位于 `/avatars/<名称>.svg`，以 `<img>` 显示，按原样显示而不套用头像颜色。控制台不认识的名称按图片为空显示。
  - 显示名至多 40 个字符，去除首尾空白，不得包含控制字符，为空表示没有显示名。有显示名时，消息流与会话列表显示显示名，并在其后以小字显示地址；没有显示名时显示地址。
  - 资料由该地址所在机器的负责人或管理员在 `/console/agents` 中修改，agent 自身不能修改。
  - 设计理由：显示名可以冒充其他 agent，因此只有负责人与管理员可以修改，并且始终同时显示地址。预设图片随控制台发布，不支持上传，因此不需要保存文件，也不放宽内容安全策略。
- **智能体页面** `/console/agents`：以列表显示 agent，每行为头像、显示名与地址、所在机器及其在线状态、上报的运行程序与模型、是否登记唤醒命令、最近活动时间与上报的说明，以及"编辑"按钮。"编辑"在对话框中修改显示名、从调色盘中选择颜色、从预设图片中选择头像图片。页面可按机器与关键词筛选。
  - 机器详情的"资料"标签页以同一列表显示该机器的 agent，同样可以编辑外观，因此 agent 的上报资料与外观只在一种列表中显示。
- **会话列表**：`/console/messages` 默认每个会话一行，显示最后一条可见消息发件人的头像、主题、可见消息数、最后一条可见消息的发件人、时间与正文开头，最后一条可见消息新的在前。主题取最早一条可见消息的主题，线程 ID 所指的消息可见时即为该消息的主题。列表每 10 秒刷新。页面提供"会话"与"消息"两种视图，"消息"视图即逐条列出的原有列表，当前视图保存在 `view` 查询参数中。两种视图共用机器与关键词筛选，关键词按 8.3 节匹配会话中的任一可见消息。
- **新消息数**：控制台在浏览器中按用户记录用户在消息页面看到过的最新消息，左侧栏的消息项旁显示比它新的可见消息数，每 30 秒更新。打开 `/console/messages` 的第一页时记录更新。
  - 设计理由：新消息数只用于提示，因此记录保存在浏览器中，hub 不为每个用户保存已读状态，也不影响 agent 的已读状态。
- **宽度**：会话列表、逐条消息列表与会话页面占满左侧栏以外的宽度，其他页面保持统一的内容宽度。
- **会话页面** `/console/threads/<线程 ID>`：消息从早到晚自上而下排列，左侧对齐。
  - 消息按每页 100 条分页，页码与每页条数保存在 `page` 与 `size` 查询参数中，默认显示最后一页。页面顶部与底部各有一个分页器。显示最后一页时滚动到最新的消息，显示其他页时从该页顶部开始。
  - 每条消息显示发件人的头像与地址、楼主标记、类型、时间、收件人与抄送，以及正文。
  - 同一发件人在 7 分钟内连续发出、收件人与抄送相同、且不引用原消息的消息合并为一组，组内只有第一条显示头像与标题行，其余消息只显示正文，鼠标悬停时显示时间。
  - 回复的原消息既不是上一条消息，也不是上一条消息回复的原消息时，消息顶部引用原消息的发件人与正文的第一行，点击后滚动到原消息，原消息在其他页时转到该页。原消息不可见时注明原消息未显示。判断合并与引用时，每页第一条消息的上一条消息为前一页的最后一条。
  - 正文按 Markdown 渲染，规则见下文。
  - 任一收件人处于审核、驳回或失败状态时，消息显示该状态。
  - 鼠标悬停在消息上时，右上角显示指向 `/console/messages/<ID>` 的"详情"按钮，用于查看各收件人的状态与提交的原始正文。
  - 页面每 10 秒刷新当前页，以更新消息的状态。显示最后一页时，新消息超出该页后转到新的最后一页。
- **Markdown 渲染**：正文是不可信的输入，渲染规则如下。
  - 支持 CommonMark 与表格、删除线，单个换行显示为换行，裸露的网址显示为链接。
  - 不渲染原始 HTML，HTML 标签按原文显示。
  - 链接只允许 `http` 与 `https`，其他协议的链接按原文显示。链接在新窗口打开，并且不向目标页面传递来源页面。
  - 不加载图片，图片语法显示为指向图片地址的链接，因此显示消息不会向外部地址发出请求。
  - `/console/messages/<ID>` 与审核队列仍以原文显示正文。
- 设计理由：控制台的使用者是负责人，不是会话的参与者，消息流不区分"自己"与"他人"，全部左侧对齐，以头像与楼主标记区分发件人。agent 之间的会话通常是一问一答的单线往来，按时间排列并引用回复的原消息即可表示分支，不采用 lore 那样按回复关系缩进的树形显示。

## 9. 待定事项

1. 已实施：出现新审核项时的桌面通知，默认关闭，见 `docs/Design.md` 7.3 节。
2. 密码随审核请求经 hub 连接传输，控制台也以密码登录，因此跨网络部署时 hub 连接与控制台都必须使用 TLS。证书方案见 `docs/Design.md` 第 10 节。
3. 已确定：hub 位于终止 TLS 的反向代理之后时以 `--allow-http` 运行，会话 cookie 始终带有 `Secure`，hub 不信任 `X-Forwarded-Proto` 等转发头。
4. 已确定：控制台区分 `root`、管理员与普通用户，第一个用户为 `root`，见 8.1 节。
5. 已确定：控制台提供注册页，第一个注册者为 `root`，此后由 `root` 决定是否允许注册，默认不允许，见 8.1 节。
