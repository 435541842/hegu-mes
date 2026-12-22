namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Catalog()
    {
        switch (action)
        {
            case "businessImport":
                {
                    Require(wo == "" && lot == "" && batch == "", "导入不能关联其他单据");
                    var receipt = await store.Support.Import(staff, p);
                    response["count"] = receipt.Int("count");
                    note = $"导入 {receipt.Int("count")} 行 · {p.Need("note")}";
                    qty = 0; break;
                }
            case "import":
                {
                    if (p["items"] is not JsonArray items || items.Count is < 1 or > 1000) throw new Rule("单次导入 1 至 1000 行");
                    int index = 0;
                    foreach (var row in items)
                    {
                        index++;
                        if (row is not JsonObject item || item.Str("type") is not ("product" or "material")) throw new Rule("表格类型错误");
                        item["device"] = device; item["id"] = id + "-" + index;
                        try { await new CommandExecution(store, staff, inputs).Run(item.Str("type"), item); }
                        catch (DuplicateCode) { throw new Rule($"第 {index + 1} 行编码已存在，整表未导入"); }
                        catch (Rule ex) { throw new Rule($"第 {index + 1} 行 · {ex.Message}"); }
                    }
                    note = index + " 条档案"; break;
                }
            case "weight":
            case "caseWeight":
                {
                    var code = p.Need("code");
                    var kg = Measurements.Weight(p, "weight") ?? throw new Rule("请填写净重");
                    var old = Measurements.Weight(p, "previousKg");
                    if (action == "weight" && await store.Catalog.MaterialKind(code) == "半成品")
                        Require(old == null, "半成品单位净重确定后不可修改，规格变化请新建编码");
                    var changed = action == "weight"
                        ? await store.Catalog.UpdateMaterialWeight(code, kg, old)
                        : await store.Catalog.UpdateCaseWeight(code, kg, old);
                    if (changed != 1) throw new Rule("仅食品原料和成品可维护净重，或资料已变化，请刷新核对", 409);
                    note = $"{code} · {old?.ToString() ?? "未知"} → {kg} kg · {p.Need("note")}";
                    qty = 0; break;
                }
            case "material":
                {
                    var code = p.Need("code"); var name = p.Need("name"); var days = p.Int("days");
                    var kind = p.Need("kind");
                    var kg = Measurements.Weight(p, "kg");
                    Require(kind != "包材" || kg == null, "包材不填写食品净重");
                    await store.Catalog.AddMaterial(code, name, days, kind, kg, p.Need("unit")); note = name; break;
                }
            case "product":
                {
                    var recipe = Recipe.Create(p.Need("bom"), p.Str("rates"));
                    var bom = recipe.Materials;
                    Require(bom.Length > 0 && int.Parse(await store.Catalog.CountMaterials(bom)) == bom.Length, "配方含未建档编码");
                    var rules = new JsonObject { ["mode"] = p.Str("mode"), ["limit"] = p.Num("limit"), ["strict"] = p.Flag("strict") };
                    if (p.Str("mode") == "数量") p.Int("limit");
                    if (p.Str("mode") == "时间") Require(p.Num("limit") is > 0 and <= 720, "时长范围为 0 至 720 小时");
                    rules["rates"] = System.Text.Json.JsonSerializer.SerializeToNode(recipe.Rates);
                    var output = p.Str("wipMaterial");
                    if (output != "")
                    {
                        var (unit, kg, circular) = await store.Intermediate.Output(output, bom);
                        var spec = new IntermediateOutput(output, unit, p.Int("unitsPerCase"));
                        rules["wipMaterial"] = output;
                        rules["outputUnit"] = unit;
                        rules["unitsPerCase"] = spec.UnitsPerCase;
                        rules["caseKg"] = spec.CaseWeight(kg, circular);
                    }
                    else rules["caseKg"] = Measurements.Weight(p, "caseKg");
                    await store.Development.ReserveCode(p.Need("code"));
                    await store.Catalog.AddProduct(p.Need("code"), p.Need("name"), bom, rules.ToJsonString()); note = p.Str("name"); break;
                }
            case "supervisor":
                {
                    Require(p.Str("value").ToLowerInvariant() is "true" or "false", "请选择授权状态");
                    var enabled = p.Flag("value");
                    note = (enabled ? "授予" : "撤销") + "主管核账、交接和纠正权限 · " + p.Need("note");
                    qty = 0;
                    await store.Catalog.AllowSupervisor(enabled);
                    break;
                }
            case "configure":
                {
                    var minutes = p.Int("minutes");
                    Require(minutes <= 240, "离线时限最多 240 分钟");
                    var cfg = new JsonObject();
                    foreach (var k in new[] { "report", "printing", "printer", "backup", "failure", "allocation", "interval", "stations" }) cfg[k] = p.Need(k);
                    await store.Printing.ValidateLine(p.Int("line"), LinePolicy.Devices(p.Str("stations")), p.Need("printer"), p.Need("backup")); p.Int("interval");
                    Require(p.Str("allocation") is "预分配数量" or "指定设备", "请选择领用模式");
                    Require(p.Str("report") is "工位独立" or "线长统一" or "线长确认", "请配置报工模式");
                    Require(p.Str("failure") is "暂停装箱" or "继续装箱后补贴", "请选择故障策略");
                    Require(p.Str("printing") is "提前打印" or "按需打印" or "报工打印" or "整批打印", "请选择打印方式");
                    Require(await store.Catalog.ConfigureLine(p.Int("line"), cfg.ToJsonString()) == 1, "产线不存在");
                    await store.Catalog.UpdateOfflineLimit(minutes); note = p.Str("line") + " 号线"; break;
                }
        }
    }
}
