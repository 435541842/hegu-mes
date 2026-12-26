# 禾谷 MES

[![MES CI](https://github.com/435541842/hegu-mes/actions/workflows/mes.yml/badge.svg?branch=main)](https://github.com/435541842/hegu-mes/actions/workflows/mes.yml)　**v8.0.0** · ASP.NET Core 10 · PostgreSQL 17 · Vue 3 · Android PDA

禾谷 MES 是面向食品、化妆品与日化工厂的制造执行系统。以一批薯片为例，仓管员按批号发料，操作员扫码投料并报工，质检员按成品批次放行。发现某批原料异常时，可以沿实际投料记录查出受影响的半成品、成品和出货单。

[本机启动](#本机启动) · [扫码演示](docs/本机演示.md) · [文档索引](docs/README.md) · [部署手册](docs/打包与首次发布.md) · [版本沿革](docs/版本沿革.md)

![禾谷 MES 生产总览，展示计划与实际产量、产线进度、工单状态及待处理事项。截图使用本机演示数据。](docs/images/production-overview.png)

## v8.0 多行业生产与化妆品全流程

在「工艺路线 → 路线管理」选择产线和产品，提交行业方案并由另一人审批。新开批次锁定路线和两套检验标准。现场按批量换算投料，登记清场、容器和首件。料体通过终审后才能灌装，成品按批终审并办理库存放行。跟踪项异常会拦截后续出货。

[配置与试运行手册](docs/多行业生产与化妆品全流程.md) · [现场验收待办](docs/现场验收待办.md)

## v7.9 多行业质量标准与化妆品专项质检

在「检验标准 → 行业标准」配置食品、化妆品和日化的分阶段检验项目。在「质量作业 → 专项质检」登记独立样品，核对理化指标、微生物报告和包材相容性，跟踪稳定性时间点。检验、复核、终审由不同人员完成。**模拟放行不改变正式批次或库存**。[操作与权限说明](docs/多行业质量标准与化妆品专项质检.md)

## v7.8 动态工艺路线与生产参数

在「工艺路线 → 路线管理」按产线与产品编排工序，发布后仅新批次绑定。现场从「扫码投料」或「报工与退料」进入「批次工艺与参数」。参数超限会留档并阻止流转，复测合格、异人复核及离线核账完成后方可继续。[工艺操作、权限与升级说明](docs/动态工艺路线与生产参数.md)

## v7.7 多计量单位与精密称量

在「产线配置 → 计量规则」按物料设置公差和包装换算。在「扫码投料 → 精密称量」录入毛重与皮重，或读取本线电子秤。系统按批次配方复算净量，超差或无法精确扣账时拦截本次称量。普通整包扫码和离线授权继续可用。[操作说明与计量限制](docs/多计量单位与精密称量.md)

![本机演练中，毛重 520 g 扣皮 20 g，按每袋 2 kg 换算成 0.25 袋](docs/images/weighing.png)

## v7.6 行业配置中心

管理员在「产线配置 → 行业配置」选择食品、化妆品或日化模板，预览生产模式、计划单位、工序和检查项。方案须由另一名管理员复核，支持历史恢复和 Excel 导出。发布目标方案不会切换生产规则，未独立启用的产线与产品默认按食品规则运行。详见[行业配置手册](docs/行业配置中心.md)。

## 可以用它做什么

| 业务场景 | 操作与规则 | 详细说明 |
| --- | --- | --- |
| 订单排产 | 从销售需求计算缺料，结合班次、产能与换线时间排产 | [排程与物料需求](docs/销售排产与物料需求.md) · [APS](docs/精细化生产调度.md) |
| 生产执行 | 按工单和批次投料、报工、退料。配方或不同编码的包材变更时分批 | [作业指导书](docs/电子作业指导书与无纸化生产.md) · [半成品追溯](docs/半成品暂存与工序追溯.md) |
| 仓储与质量 | 管理库位、托盘、抽检、冻结、复验和独立放行 | [WMS](docs/智能仓储与自动化.md) · [QMS](docs/高级质量管理.md) |
| 异常与追溯 | 安灯呼叫、停复产审批、冻结签收，按批次查看投料与检验凭证 | [现场异常](docs/现场异常闭环与复产审批.md) · [电子批记录](docs/电子批生产记录与全过程追溯.md) |
| 设备与经营 | 采集设备读数，查看设备效率、维修、能耗与生产成本 | [设备采集](docs/设备联网与工业数据采集.md) · [运营中心](docs/运营中心与指标预警.md) |
| 分批投产 | 核对试运行数据，按线放开生产，追踪风险升级及整改复发 | [扩线准入](docs/单线持续评估与扩线准入.md) · [灰度复盘](docs/灰度风险复盘与持续改进.md) |

**断网时能做什么？** 产线须在联网时预留物料，可按设备分配或指定设备使用。授权默认最长 30 分钟，后台可调。断网期间可在额度内投料、暂存报工，重联后补传并核账。仓库操作和质检放行须在厂内联网完成。完全断网的设备收不到即时冻结指令，现场仍须执行停用和隔离。[冻结签收与处置](docs/现场物料冻结签收与告警升级.md)

## 本机启动

使用普通用户在 macOS 或 Linux 上运行。准备 Git、Bash、.NET 10 SDK、Node.js 24 和 npm。Apple Silicon Mac 的初始化脚本会准备项目专用 PostgreSQL。其他环境请安装 PostgreSQL 17 服务端和客户端工具，确保 `pg_config --bindir` 指向含 `initdb` 和 `pg_ctl` 的目录。

```bash
git clone https://github.com/435541842/hegu-mes.git
cd hegu-mes
bash scripts/bootstrap.sh
bash scripts/start.sh
```

打开 [http://127.0.0.1:5280](http://127.0.0.1:5280)。首次初始化需要联网下载依赖。以后直接运行 `bash scripts/start.sh`。修改前端后先运行 `npm --prefix web run build`。

> **本机演示使用虚构工厂和模拟管理员。** 请勿将演示端口开放到公网、录入真实数据或连接生产设备。正式环境使用独立配置和实名账号。

### 第一次试用

1. 在「批次追溯」查询 `B-1`，查看原料来自哪些批号。
2. 在「食安质检」找到 1 号线的 `B-1`，登记清场检查，上传一张测试照片并确认合格。
3. 在「扫码投料」选择 `B-1`，输入 `L-PK02` 验证错包材拦截，再输入 `L-RM01` 验证正常投料。没有扫码枪也可以用键盘回车提交。
4. 返回「批次追溯」查询 `L-RM01`，核对投料去向。继续试用可参考[离线预留、重联和异常核账](docs/本机演示.md)。

在启动窗口按 Ctrl+C 停止应用，再从项目根目录执行 `bash scripts/db.sh stop` 停止演示数据库。数据保存在 `.local/pgdata`，默认端口为 `55437`。

## 技术架构

后端采用分层的模块化单体，业务 API 和后台任务分别运行。Web 应用由 ASP.NET Core 托管。生产现场通过 SignalR 接收变更通知，浏览器用 IndexedDB 保存离线队列。

```mermaid
flowchart LR
    Web["Vue 3 工作台"] <-->|HTTP / SignalR| API["ASP.NET Core API"]
    PDA["Android PDA"] --> API
    ERP["ERP 网关"] --> API
    API --> DB[("PostgreSQL")]
    Worker[".NET Worker"] <--> DB
    Device["仪表与 PLC"] --> Collector["采集进程"]
    Collector --> API
```

| 目录 | 职责 |
| --- | --- |
| [Domain](src/Hegu.MES.Domain) · [Application](src/Hegu.MES.Application) | 领域模型、业务规则、应用用例和仓储接口 |
| [Infrastructure](src/Hegu.MES.Infrastructure) | PostgreSQL 持久化、迁移、查询模型及外部适配 |
| [Api](src/Hegu.MES.Api) · [Worker](src/Hegu.MES.Worker) | HTTP 入口、认证授权、后台任务和批量导入导出 |
| [web](web) · [android](android) | Vue 3、TypeScript、Vite 工作台及 Android 手持终端 |
| [tests](tests) · [scripts](scripts) · [ops](ops) | 自动化测试、构建脚本、部署与恢复工具 |

本机演示以管理员身份访问 [API 文档](http://127.0.0.1:5280/docs/)。接入前请阅读[接口与数据库迁移](docs/接口与数据库迁移.md)和[ERP 集成手册](docs/ERP集成与开放接口.md)。

## 测试与交付

| 目的 | 在仓库根目录执行 |
| --- | --- |
| 静态代码和版本检查 | `python3 -B scripts/audit.py` |
| 初始化后运行 .NET 测试 | `bash scripts/test-dotnet.sh` |
| 业务接口与浏览器回归，需安装 Chrome | `BROWSER_TEST=1 bash scripts/test.sh` |
| 隔离运行核心 CI 检查 | `python3 -B scripts/ci.py check` |
| 构建 Web、API 和 Worker 压缩包 | `bash scripts/release.sh` |
| 完整发布演练和候选包 | `python3 -B scripts/ci.py release` |

[GitHub Actions](.github/workflows/mes.yml) 在推送到 `main` 时运行 `check`。完整 `release` 还需要 Android 构建环境、浏览器和数据库工具。请先核对[运行条件和审批步骤](docs/持续集成与受控交付.md)。单独打包的文件位于 `.local/`，完整发布成功后候选目录为 `dist/ci/release-*/candidate/`。

**生产部署**请依次查看[首次安装](docs/打包与首次发布.md)、[账号与入口安全](docs/身份认证与安全加固.md)、[备份与恢复](docs/部署与恢复.md)和[现场验收待办](docs/现场验收待办.md)。仓库中的演练、截图和性能数据均来自测试环境。实际硬件、网络、打印、容灾与投产签核须在现场验证。

## 反馈与许可

普通问题可提交到 [Issues](https://github.com/435541842/hegu-mes/issues)，请附版本、复现步骤和脱敏后的现象。涉及安全问题请参阅[安全说明](docs/SECURITY.md)。

本仓库公开展示源码，当前未指定项目级开源许可证。第三方组件保留各自的许可声明。
