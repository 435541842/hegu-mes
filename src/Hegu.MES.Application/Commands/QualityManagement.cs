namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task ManageQuality(IOperationRequest? input)
    {
        Require(wo=="" && lot=="" && batch=="" && qty==0,"请通过检验任务操作");
        string Field(string key,int max=100)
        {
            var v=p.Need(key);
            Require(v.Length<=max && !v.Any(char.IsControl) && v==p[key]!.ToString(),"请检查 "+key+" 的长度、空格和换行");
            return v;
        }
        var stage=Field("stage");
        Require(stage is "IQC" or "IPQC" or "FQC","检验阶段无效");
        var target=Field(input is QualitySpecRequest?"item":"target");
        note=$"{stage} · {target} · "+Field("note",240);
        if(input is not QualitySpecRequest)
        {
            if(stage=="IQC")lot=target;
            else batch=target;
        }
        if(input is ResolutionRequest detail)
        {
            note=Field("issue")+" · "+note;
            if(action=="qApprove")note+=" · "+detail.Decision;
            if(action=="qPlan")note+=$" · {detail.Plan} · {detail.Cause} · {detail.Prevention} · {detail.Owner} · {detail.Due}";
            if(action=="qExecute")note+=" · ¥"+detail.Cost;
        }
        var repo=store.Qms;
        await Event();logged=true;
        switch(input)
        {
            case QualitySpecRequest s:
                Require(s.Enabled.HasValue && s.Version>=0 && (s.Version>0 || s.Enabled==true) &&
                    (stage=="FQC"? s.Retention is >=1 and <=3650:s.Retention==0),"请指定版本、启用状态和成品留样天数");
                var tests=s.Tests?.Select(t=>t==null?throw new Rule("项目不能为空"):new QualityLimit(t.Name,t.Unit,t.Low,t.High)).ToArray();
                var plan=new SamplingPlan(s.Samples,s.Accept??-1,tests??[]);
                plan.Validate();
                await repo.Publish(s,plan);
                response["version"]=s.Version+1;
                break;
            case SamplingRequest s:
                var (result,issue)=await repo.Inspect(s,Code("NC"));
                response["passed"]=result.Passed;response["defects"]=result.Defects;
                if(!result.Passed)response["issue"]=issue;
                break;
            case ResolutionRequest r:
                Field("issue");
                DateOnly? due=null;
                if(action=="qPlan")
                {
                    Field("cause",240);Field("prevention",240);Field("owner",60);
                    Require((stage,r.Plan) is ("IQC","退货") or ("IPQC","返工") or ("FQC","返工" or "报废"),"处置方式与检验阶段不符");
                    due=PlanDay(r.Due);
                }
                if(action=="qApprove")Require(r.Decision is "通过" or "驳回","请选择审批意见");
                if(action=="qExecute")Require(r.Cost is >=0 and <=999999999 && decimal.Round(r.Cost.Value,2)==r.Cost,"请输入质量损失金额，最多两位小数");
                await repo.Resolve(r,action,actor,due);
                break;
            case SampleDisposalRequest r:
                Require(stage=="FQC","请选择成品留样");
                await repo.DisposeSample(r);
                break;
            default:throw new Rule("操作无效");
        }
    }
}
