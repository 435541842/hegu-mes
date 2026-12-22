# 禾谷 MES 3.7.0 ERP 集成与开放接口

## 先在测试账套接一张单

1. 在目标工厂的厂内入口用管理员登录，打开「ERP 集成与开放接口 → 新增接入」。系统编码用 2 至 24 位大写字母、数字、短横线，首位为字母。首次建议用 ERP-01、标准 JSON、网关拉取，先选物料建档，验证后再规划正式授权。
2. 保存一次性显示的 64 字符密钥到网关的密钥库。服务端仅保留摘要。每厂、每个调用系统独立授权。新建时确定适配器、范围与推拉方向，换钥不改变范围。若需改范围，用新编码切换，先核清旧队列并安排停写窗口，避免重叠订阅。
3. 用厂内 HTTPS 地址替换下方 MES_SITE。脚本从环境读取密钥，勿将密钥放在 URL、表格、日志或截图中。演示环境限回环地址和模拟数据。开放接口不需要用户 Cookie。

```bash
curl --fail-with-body -sS "$MES_SITE/api/v1/open/ERP-01/submit" \
  -H "Authorization: Bearer $ERP_KEY" -H 'X-Mes: 1' \
  -H 'Content-Type: application/json' \
  --data '{"topic":"material","reference":"M-001","data":{"code":"RM37","name":"新米","unit":"袋","kind":"主料","days":180,"kg":10}}'
```

4. 接收单据页按 M-001 查询，验证原料编码、业务操作号。重复同一请求应返回相同结果。相同来源号改为 200 天应返回 409。再验证无权限的主题返回 403。样例只用于隔离环境。
5. 金蝶、用友配置面向上游网关提供扁平字段映射。厂商登录、账套、组织、基础资料内码、分录拆合、单位换算和审批状态由网关按实际产品版本转换。需在真实测试账套逐项联调后再启用生产同步。

## 下发单据

请求均为 POST /api/v1/open/{系统编码}/submit，头部同示例。每次一份单据，data 为扁平对象，键名区分大小写。日期 YYYY-MM-DD，数量、价格、版本号和产线编号用 JSON 数字，enabled 用布尔值。空值请按业务要求省略，未知字段、嵌套结构、冒充操作人会被拒绝。网关处理多行单据时应保留行号，用独立且稳定的来源号逐行提交，逐行核对。多次请求各自提交。

| topic | 标准 data 字段 | 业务条件 |
| --- | --- | --- |
| material | code name unit kind days kg | 新建物料，kg 为换算重量，适用时提供。类别为主料、辅料、包材、调味料或原料 |
| vendor | supplier contact phone certificate valid enabled revision | 按供应商名称维护，valid 为资质有效期，新建 revision 为 0，更新使用当前版本 |
| customer | customer contact phone address credit days enabled revision | 按客户名称维护，credit 为额度，days 为账期，版本要求同供应商 |
| purchase | material supplier zone qty due price | 物料编码、供应商名称、仓区、数量、到期日、单价。返回 po，状态待审批 |
| sale | product customer qty due version | 产品编码、客户名称、数量、交期和已维护的有效售价版本。返回 sale |
| work | product line day qty sale | 产品编码、产线号、计划日期和数量。可关联 MES 销售单号 sale。返回 wo，只排产 |

供应商、客户变更须分配新 reference。物料、档案、订单沿用 MES 的业务校验。网关没有直接审批采购、开工、投料、变更库存或放行的权限。现场仍需执行仓储与质检流程。

| 标准字段 | 金蝶网关 | 用友网关 |
| --- | --- | --- |
| code / name | FNumber / FName | cInvCode / cInvName |
| product 或 material | FMaterialId | cInvCode |
| supplier / customer | FSupplierId / FCustId | cVenName / cCusName |
| qty / day / due | FQty / FDate / FDeliveryDate | iQuantity / dDate / dDueDate |

其他字段沿用标准名称，字段值仍使用 MES 业务标识。例如金蝶采购请求如下，日期应替换为符合业务的交期。

```json
{"topic":"purchase","reference":"PO-583-01","data":{"FMaterialId":"RM37","FSupplierId":"东南农场","zone":"原料库","FQty":10,"FDeliveryDate":"2027-01-15","price":2.4}}
```

本厂内按系统编码、topic、reference 联合去重。reference 最长 96 字。原单、回执和业务提交同事务保存。网络中断后重试应保持来源号及内容不变，字段顺序可以不同，数字写法请保持一致。成功为 HTTP 200，默认直接返回 JSON，可选 X-Mes-Envelope: 1 读取 data。错误保留 traceId 供排查。400 核实请求格式，403 核实入口、密钥和主题，409 核实原单、版本或租约，422 检查业务字段。按来源 IP 每个 API 实例突发 120 次、每秒补充 60 次，429 延后请求。超时或服务异常先按原号查重。

## 回传与对账

从登记订阅后发生的业务起，在原业务事务中记录消息，提交后才能领取。每个系统收到本厂已订阅主题的全部新增事件，包括 MES 人工操作和其他系统产生的相关事件。上线时双方先冻结写入并核清历史截止点，本版本不自动补录历史。

| topic | 触发动作 | 核对内容 |
| --- | --- | --- |
| purchaseStatus | poApprove、poCancel、poReject、poClose | 采购状态及整单数量 |
| inventory | issue、return、poReceive | 领料、退料、采购收货数量及单位，按 action 判方向 |
| completion | stock | 完工入库批次与箱数 |
| delivery | ship | 发运信息及箱数 |
| finance | costClose、costReopen | 结转和冲销凭证，含币种、金额和分录，冲销需关联原凭证 |

**网关拉取** 使用相同鉴权头，POST /api/v1/open/ERP-01/claim，正文 {}。没有可领取任务时返回 {}，建议空闲时降低频率。成功返回 id、lease、topic、client、adapter、operation、payload、due、attempts_total。payload 含 factory、action、at 和业务字段，数量 qty 或金额 amount 用十进制字符串传输。网关必须按消息 id 持久去重并与入账结果一起提交。相同 id 再次送达时复用已生成的 ERP 单号，用新 lease 回执。

60 秒内 POST /api/v1/open/ERP-01/ack，以下为三种独立请求，替换 id 和 lease 为本次领取到的 UUID。回执数量和金额为 JSON 数字。

```json
{"id":"<id>","lease":"<lease>","accepted":true,"document":"RK-0001","qty":10}
```
```json
{"id":"<id>","lease":"<lease>","accepted":true,"document":"PZ-0002","amount":125.02,"currency":"CNY"}
```
```json
{"id":"<id>","lease":"<lease>","accepted":false,"error":"账套暂不可用"}
```

**Worker 推送** 在新增接入时选择推送，另为本厂 Worker 设置环境变量 MES_ERP_TARGETS。可在 mes-worker.service 的 systemd 覆盖配置中为 [Service] 添加 EnvironmentFile=/etc/mes/erp-worker.env。文件仅允运维读取，配置后重新加载服务定义并重启 Worker。示例值必须替换。

```sh
MES_ERP_TARGETS='[{"client":"ERP-01","url":"https://erp.example.invalid/mes/receive","token":"REPLACE_WITH_GATEWAY_SECRET"}]'
```

最多 30 个独立目标。生产环境只接受 HTTPS，禁止 URI 凭据、查询参数、片段与重定向。建议配置出口白名单。网关令牌至少 24 字符，与 MES 签发的密钥独立。Worker 用 Bearer 令牌、X-Mes: 1 和 Idempotency-Key 消息 UUID 发起 POST，结构同 claim 返回值。网关在 12 秒内以 HTTP 2xx 直接返回上述 ack 对象，响应上限 16 KiB。推送模式不接受外部 claim 或 ack。登记推送后若未配置 Worker，消息会积压。

## 处理异常

- HTTP 200 后仍需检查 status。只有「已对账」代表成功。相同接入和主题内，ERP 回执单号只能匹配一条成功消息。数量、金额、币种或单号冲突进入「有差异」。按单据号、消息编号、操作号查询。财务消息、同采购单或同批次的后续消息会等待前序对账。
- 失败后按 5、10、20、40 秒退避，第五次失败转「待处理」。无回执时租约到期后由下一次领取触发恢复。相同有效回执可重放，已换租约或内容冲突返回 409。遇到丢失回执先核对 ERP 已入账事实。
- 管理员在「回传对账」复核并填写原因，原号重发，累计次数保留。重发不会撤销 ERP 账务。若已入账，先修复网关回执或由财务依制度纠正。网关不得用 lease 作为入账去重键。原 GET /api/v1/erp/cost-vouchers 保留，同一账套避免两条渠道重复入账。
- 停用会阻止新调用和领取，仍保留已有及后续订阅消息，已发出的 HTTP 请求可能完成。若泄密，停用、轮换密钥，核查双方流水后启用。推送令牌另行换发。近 90 秒的领取心跳只反映轮询活动，应结合积压和最后成功回执判断。请勿在单号、原因或错误信息中填写密钥及敏感信息。

## 管理 API 和升级

管理页面沿用 MES 登录和数据范围。GET /api/v1/integration?client=ERP-01&page=0 支持 q、status，页码从 0 开始，每页展示 30 条。只读角色及拥有 erp 菜单的全厂自定义角色查看摘要。管理员可看回执和调用日志。厂内管理员 POST /api/v1/integration/clients 创建示例如下。

```json
{"action":"create","code":"ERP-01","name":"测试账套","adapter":"标准 JSON","scopes":["material","inventory"],"push":false,"revision":0,"note":"测试接入"}
```

rotate、disable、enable 提交 action、code、当前 revision、note。创建和轮换返回一次性 secret 和新版本。管理员可远程 POST /api/v1/integration/retry，提交消息 id、revision、note。变更原因限 2 至 160 字。登记和密钥管理限厂内，远程入口不能调用开放接口。

按[部署与恢复](部署与恢复.md)先备份数据库、文件、服务配置和网关状态，暂停写入和网关，先总部再分厂执行迁移 0025。确认 erp_clients、erp_heartbeat、erp_receipts、erp_messages、erp_log 及事件触发器就绪。新库默认无接入。恢复后保持网关暂停，核对恢复点后已入账的消息、已停用接入和旧密钥，复核订阅范围与新旧凭证渠道再开放。数据库回退可能恢复原凭据和已发送消息。

源码中 tests/erp.mjs 为可运行的网关与故障模拟，执行 BROWSER_TEST=1 ERP_TEST=1 FINANCE_TEST=1 bash scripts/test.sh。完整回归执行 BROWSER_TEST=1 LEDGER_LOAD=1 bash scripts/test.sh。正式投用前还需测试断网跨班、长时间积压、实际网关吞吐、凭证舍入、变更和回滚。
