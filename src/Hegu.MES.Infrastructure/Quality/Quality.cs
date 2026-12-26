namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

// Called inside the same transaction, after the batch row has been locked.
sealed class Quality(Db db, string batch) : IQuality
{
    public async Task CheckStep(string action)
    {
        // One snapshot after the batch lock. Modern evidence needs no photo payload.
        var state = await db.Get("""
            select exists(select 1 from open_issues where batch=@batch) pending,
                   exists(select from industry_batches where batch=@batch) industry,
                   (select jsonb_object_agg(k.kind,jsonb_build_object('legacy',v.legacy))
                    from unnest(@required) as k(kind)
                    cross join lateral (
                        select case when details ? 'photoEvidence' then null else encode(photo,'base64') end legacy
                        from inspections i where i.batch=@batch and i.passed and i.photo is not null and i.kind=k.kind
                        order by i.at desc,i.id desc limit 1
                    ) v) evidence
            """, new { batch, required = BatchInspection.RequiredEvidence(action, false).ToArray() });
        if(state.Flag("industry") && !state.Flag("pending"))return;
        foreach (var kind in BatchInspection.RequiredEvidence(action, state.Flag("pending")))
            await RequirePhoto(kind, state["evidence"]?[kind]?.AsObject());
    }

    private static async Task RequirePhoto(string kind, JsonObject? result)
    {
        if (result == null) throw new Rule($"请先在食安质检完成{kind}拍照并确认合格");
        if (result["legacy"] != null)
        {
            try { await InspectionPhoto.Verify(Convert.FromBase64String(result.Str("legacy"))); }
            catch (Rule e) when (e.Status == 422)
            {
                throw new Rule($"历史{kind}照片无法通过校验，请联系质检员核查并重新拍照登记");
            }
        }
    }


    public async Task<OpenIssue?> FindIssue(string kind, string id)
    {
        var row = await db.One("""
            select i.id,i.kind,i.batch,exists(select 1 from remedies r where r.issue=i.id) remedied
            from open_issues i where i.batch=@batch and
                ((@id<>'' and i.id=@id) or (@id='' and i.kind=@kind))
            limit 1
            """, new { batch, kind, id });
        return row == null ? null : new OpenIssue(row.Str("id"), row.Str("batch"), row.Str("kind"), row.Flag("remedied"));
    }

    public async Task AddRemedy(string id, string issue, string measure) =>
        await db.Exec("insert into remedies(id,issue,measure) values(@id,@issue,@measure)", new { id, issue, measure });

    public async Task AddInspection(string id, InspectionDecision decision, string photo)
    {
        var details = new JsonObject();
        if (decision.Reading is { } r)
        {
            details["metal"] = r.Metal;
            details["seal"] = r.Seal;
            details["weightOk"] = r.WeightOk;
            details["grams"] = r.Grams;
        }
        byte[]? file = null;
        if (photo != "")
        {
            file = InspectionPhoto.Parse(photo);
            details["photoEvidence"] = await InspectionPhoto.Verify(file);
        }
        await db.Exec("""
            insert into inspections(id,batch,kind,passed,note,photo,previous_id,details)
            values(@id,@batch,@kind,@passed,@note,@file,nullif(@previous,''),@details::jsonb)
            """, new { id, batch, decision.Kind, decision.Passed, note = decision.Description,
                file, decision.Previous, details = details.ToJsonString() });
    }

    public async Task BlockReservations() =>
        await db.Exec("""
            update grants set blocked=true where active
            and allocation in (select id from allocations where batch=@batch)
            """, new { batch });
}
