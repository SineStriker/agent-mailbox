# 审核

本文档规定审核功能的实现细节，是 `docs/Design.md` 第 5.2 节与第 7 节的补充。两者冲突时以 `docs/Design.md` 为准。实施进度见 `docs/Status.md`。

## 1. 实施步骤

| 步骤 | 内容 |
|---|---|
| M2a | hub 侧审核核心：用户与负责人、策略、审核队列、投递状态机、驳回通知，以及 `mailbox-hub` 的管理命令 |
| M2b | `review.*` 帧、daemon 转发、终端审核界面 `mailbox review` |
| M2c | 控制台的 JSON API 与 Vue 页面 |
| M2d | 本地审核免密 |

## 2. 用户与负责人

- 用户名遵循与机器标识符相同的规则：1 至 32 个字符，取自 `a-z`、`0-9` 与 `-`。
- 密码以 PBKDF2-HMAC-SHA256 保存，迭代 600,000 次，盐长 16 字节，派生密钥长 32 字节。存储格式为 `pbkdf2-sha256$<迭代次数>$<盐>$<密钥>`，盐与密钥使用 Base64。该算法由 .NET 内置提供，不引入第三方依赖。
- 密码长度至少为 8 个字符。
- 负责关系为多对多：一台机器可以有多个负责人，一个用户可以负责多台机器。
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
- **批准、编辑后批准与驳回都以条件更新实现**，只有状态仍为 `pending` 时生效。控制台与终端审核界面同时处理同一审核项时，只有先到的操作生效，后到的操作返回「已被处理」。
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

## 7. 待定事项

1. 审核会话的闲置超时与最长有效期，暂定为 15 分钟与 12 小时，随 M2b 确定。
2. 登录失败的限速策略，暂定为同一用户连续失败 5 次后锁定 1 分钟，随 M2b 确定。
