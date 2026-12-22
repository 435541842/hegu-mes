namespace Hegu.MES.Domain;

public sealed record InstructionRun(string State,int Step,int Revision)
{
    public InstructionRun Advance(string action,int expected,int step,int count,bool first,string actor,string subject)
    {
        if(expected!=Revision)throw new Rule("执行记录已变化，请刷新",409);
        if(action is "pass" or "fail")
        {
            if(actor==subject)throw new Rule("首件须由另一人复核",403);
            if(State!="待首件" || !first)throw new Rule("尚未进入首件复核",409);
            return new(action=="pass"?"完成":"退回",Step,Revision+1);
        }
        if(actor!=subject)throw AccessProfile.Denied();
        if(action=="sign" && State is "" or "退回")return new("执行中",0,Revision+1);
        if(action!="check" || State!="执行中" || step!=Step+1 || step>count)
            throw new Rule("请按顺序学习签收和确认作业步骤",409);
        return new(step<count?"执行中":first?"待首件":"完成",step,Revision+1);
    }

    public static string Review(string action,string state,string author,string actor)
    {
        if(action=="submit" && state=="草稿" && author==actor)return "待审";
        if(action is "approve" or "reject" && state=="待审")
        {
            if(author==actor)throw new Rule("编制人不得审批本人版本",403);
            return action=="approve"?"批准":"驳回";
        }
        throw new Rule("此版本已变化或不可执行该操作",409);
    }

    public static void Validate(string process,string title,string[]? steps)
    {
        if(process is not ("投料" or "报工") || string.IsNullOrWhiteSpace(title) || title.Length>80 ||
            steps==null || steps.Length is <1 or >30 || steps.Any(s=>string.IsNullOrWhiteSpace(s) || s.Length>400))
            throw new Rule("请选择工序并填写标题和 1 至 30 个作业步骤，每步最多 400 字");
    }

    public static void Media(string mime,ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <12 or >12582912 || !(mime switch {
            "image/jpeg"=>bytes.StartsWith(new byte[]{255,216,255}) && bytes.EndsWith(new byte[]{255,217}),
            "image/png"=>bytes.StartsWith(new byte[]{137,80,78,71,13,10,26,10}),
            "video/mp4"=>bytes.Slice(4,4).SequenceEqual("ftyp"u8),
            "application/pdf"=>bytes.StartsWith("%PDF-"u8) && bytes.LastIndexOf("%%EOF"u8)>0,
            _=>false
        }))throw new Rule("请上传有效的 JPG、PNG、MP4 或 PDF，最大 12 MiB");
    }
}
