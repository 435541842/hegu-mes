namespace Hegu.MES.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Npgsql;
static class SchemaMigration
{
    internal static int Latest => Scripts.Length;

    public static async Task<string> CreateTestSchema(string cs)
    {
        var schema = "test_" + Guid.NewGuid().ToString("N");
        await using var test = new NpgsqlConnection(cs);
        await test.OpenAsync();
        await using var create = new NpgsqlCommand($"create schema {schema}", test);
        await create.ExecuteNonQueryAsync();
        Console.WriteLine($"MES_TEST_SCHEMA={schema}");
        return new NpgsqlConnectionStringBuilder(cs) { SearchPath = schema }.ConnectionString;
    }
    public static async Task Apply(NpgsqlDataSource source, bool demo, Func<string, string> Env)
    {
        var hasher = new PasswordHasher<string>();
        var roles = People.Roles;
        await using (var conn = await source.OpenConnectionAsync())
        {
            await using var tx = await conn.BeginTransactionAsync();
            var db = new Db(conn);
            await Upgrade(db);
            foreach (var name in roles.Keys)
            {
                var password = Env("MES_PASS_" + name.ToUpperInvariant());
                if (password.Length >= 12 && !await db.Exists("select 1 from users where login=@name", new { name }))
                    await db.Exec("insert into users(login,role,hash,role_key,full_name) values(@name,@role,@hash,@name,@role)", new { name, role = roles[name], hash = hasher.HashPassword(name, password) });
            }
            if (demo && await db.Exists("select 1 from group_identity where site='MAIN'")) await Seed.Load(db);
            await tx.CommitAsync();
        }
    }
    // Keep the old advisory lock so rolling restarts serialize with the v1.3 bootstrap.
    // Both DDL and the ledger belong to the caller's transaction.
    static readonly (string Resource, string Title)[] Scripts =
    [
        ("Hegu.MES.Infrastructure.schema.sql", "1.3 业务表基线"),
        ("Hegu.MES.Migrations.0002_transfer_files.sql", "1.4 任务文件索引"),
        ("Hegu.MES.Migrations.0003_lot_ledger.sql", "1.5 物料批号对账"),
        ("Hegu.MES.Migrations.0004_supplier_returns.sql", "1.6 供应商退换货"),
        ("Hegu.MES.Migrations.0005_wip.sql", "1.7 半成品暂存与工序追溯"),
        ("Hegu.MES.Migrations.0006_planning.sql", "1.8 销售排产与物料需求"),
        ("Hegu.MES.Migrations.0007_access.sql", "1.9 组织角色与权限控制"),
        ("Hegu.MES.Migrations.0008_purchasing.sql", "2.0 采购审批与分批收货"),
        ("Hegu.MES.Migrations.0009_sourcing.sql", "2.1 供应商、询价、来料检验与对账"),
        ("Hegu.MES.Migrations.0010_finance.sql", "2.2 采购财务与生产成本"),
        ("Hegu.MES.Migrations.0011_sales.sql", "2.3 销售履约、应收和经营分析"),
        ("Hegu.MES.Migrations.0012_wms.sql", "2.4 高级仓储与托盘流水"),
        ("Hegu.MES.Migrations.0013_equipment.sql", "2.5 设备管理与综合效率"),
        ("Hegu.MES.Migrations.0014_quality.sql", "2.6 高级质量管理"),
        ("Hegu.MES.Migrations.0015_plm.sql", "2.7 配方研发与产品生命周期管理"),
        ("Hegu.MES.Migrations.0016_aps.sql", "2.8 精细化生产调度"),
        ("Hegu.MES.Migrations.0017_workforce.sql", "2.9 人力资源与生产绩效管理"),
        ("Hegu.MES.Migrations.0018_overview.sql", "3.0 全厂运营中心与指标预警"),
        ("Hegu.MES.Migrations.0019_telemetry.sql", "3.1 设备联网与工业数据采集"),
        ("Hegu.MES.Migrations.0020_smart_storage.sql", "3.2 智能仓储与仓储自动化"),
        ("Hegu.MES.Migrations.0021_period_cost.sql", "3.3 生产成本分摊与月结凭证"),
        ("Hegu.MES.Migrations.0022_energy.sql", "3.4 能源管理与节能分析"),
        ("Hegu.MES.Migrations.0023_group.sql", "3.5 多工厂、多组织与集团化管理"),
        ("Hegu.MES.Migrations.0024_pda.sql", "3.6 移动端与 PDA 终端管理"),
        ("Hegu.MES.Migrations.0025_erp.sql", "3.7 ERP 集成与开放接口平台"),
        ("Hegu.MES.Migrations.0026_decisions.sql", "3.8 智能分析与 AI 辅助决策"),
        ("Hegu.MES.Migrations.0027_workflow.sql", "3.9 企业级工作流与流程审批平台"),
        ("Hegu.MES.Migrations.0028_launch.sql", "4.0 系统整合与上线验收"),
        ("Hegu.MES.Migrations.0029_workspace.sql", "4.1 个人工作台与界面偏好"),
        ("Hegu.MES.Migrations.0030_inbox.sql", "4.2 消息与待办中心"),
        ("Hegu.MES.Migrations.0031_desk.sql", "4.3 高级查询与个性化工作台"),
        ("Hegu.MES.Migrations.0032_reports.sql", "4.4 自定义报表与可视化设计"),
        ("Hegu.MES.Migrations.0033_audit.sql", "4.5 企业审计与数据安全管理"),
        ("Hegu.MES.Migrations.0034_extensions.sql", "4.6 系统配置与低代码扩展平台"),
        ("Hegu.MES.Migrations.0035_automation.sql", "4.7 业务自动化与低代码流程编排"),
        ("Hegu.MES.Migrations.0036_business_pages.sql", "4.8 低代码应用与业务扩展"),
        ("Hegu.MES.Migrations.0037_mdm.sql", "4.9 数据治理与主数据管理"),
        ("Hegu.MES.Migrations.0038_operations.sql", "5.0 运维与性能优化"),
        ("Hegu.MES.Migrations.0039_ops_alerts.sql", "5.1 运维告警闭环"),
        ("Hegu.MES.Migrations.0040_notify.sql", "5.2 多渠道通知与告警升级"),
        ("Hegu.MES.Migrations.0041_consistency.sql", "5.2.1 净耗与离线投料一致性"),
        ("Hegu.MES.Migrations.0042_inspection_photo.sql", "5.2.2 质检照片完整性与证据保护"),
        ("Hegu.MES.Migrations.0043_workspace.sql", "5.2.3 批次分页与增量刷新"),
        ("Hegu.MES.Migrations.0044_freezes.sql", "5.3 现场物料冻结签收及告警升级"),
        ("Hegu.MES.Migrations.0045_line_cases.sql", "5.4 现场异常闭环与复产审批"),
        ("Hegu.MES.Migrations.0046_andon.sql", "5.6 安灯呼叫与现场协同"),
        ("Hegu.MES.Migrations.0047_eam.sql", "5.7 设备维修与预防性维护"),
        ("Hegu.MES.Migrations.0048_sop.sql", "5.8 电子作业指导与无纸化生产"),
        ("Hegu.MES.Migrations.0049_ebr.sql", "5.9 电子批生产记录与全过程追溯"),
        ("Hegu.MES.Migrations.0050_launch_review.sql", "6.0 联合验收与整改复验"),
        ("Hegu.MES.Migrations.0051_stability.sql", "6.1 稳定性与任务调度索引"),
        ("Hegu.MES.Migrations.0052_concurrency.sql", "6.4 并发投料、增量刷新与流水分页"),
        ("Hegu.MES.Migrations.0053_observability.sql", "6.6 运维监控与任务链路追踪"),
        ("Hegu.MES.Migrations.0054_identity.sql", "6.8 身份认证与会话安全"),
        ("Hegu.MES.Migrations.0055_rollout_risk.sql", "7.4 灰度投产风险监控与升级处置"),
        ("Hegu.MES.Migrations.0056_industry_profiles.sql", "7.6 工厂行业配置与版本复核"),
        ("Hegu.MES.Migrations.0057_weighing.sql", "7.7 物料计量与称量凭据"),
        ("Hegu.MES.Migrations.0058_process_routes.sql", "7.8 动态工艺路线与生产参数"),
        ("Hegu.MES.Migrations.0059_industry_quality.sql", "7.9 行业质量标准与专项质检"),
        ("Hegu.MES.Migrations.0060_industry_production.sql", "8.0 行业生产与双阶段放行"),
        ("Hegu.MES.Migrations.0061_bulk_stock.sql", "8.1 料体库存与半成品精细化管理")
    ];

    internal static async Task Upgrade(Db db)
    {
        await db.Exec("select pg_advisory_xact_lock(44477900701)");
        await db.Exec("""
            create table if not exists schema_migrations(
                version integer primary key check(version>0),
                title text not null, checksum text not null,
                applied_at timestamptz not null default clock_timestamp(),
                duration_ms bigint not null)
            """);
        var applied = int.Parse(await db.Scalar("select count(*) from schema_migrations"));
        if (applied > Scripts.Length) throw new InvalidOperationException("数据库版本高于当前程序，请核对发布包");
        for (int i = 0; i < Scripts.Length; i++)
        {
            int version = i + 1;
            var (resource, title) = Scripts[i];
            using var stream = typeof(Db).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"缺少数据库迁移脚本 {resource}");
            using var reader = new StreamReader(stream);
            var sql = (await reader.ReadToEndAsync()).Replace("\r\n", "\n");
            var checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sql)));
            if (i < applied)
            {
                if (!await db.Exists("select 1 from schema_migrations where version=@version and checksum=@checksum", new { version, checksum }))
                    throw new InvalidOperationException($"数据库迁移 {version:D4} 缺失或校验失败，请核对版本和备份");
                continue;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            // The audit index may cover years of scans. This timeout is migration-only.
            await db.Exec(sql, timeoutSeconds: version == 52
                ? TransferStorage.Setting("MES_INDEX_BUILD_SECONDS", 900, 30, 7200) : null);
            await db.Exec("""
                insert into schema_migrations(version,title,checksum,duration_ms)
                values(@version,@title,@checksum,@elapsed)
                """, new { version, title, checksum, elapsed = watch.ElapsedMilliseconds });
        }
    }
}
