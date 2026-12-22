namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class BusinessPageTests
{
    static readonly BusinessPage Page=new("表格",["name"],[new("明细",["name","n"])],["leader"],
        new("SOURCE",1,[new("name","name")]));
    static readonly ExtensionForm Form=new("巡检","巡检","现场",1,2,"QC","每日",4,"无",["leader","qc","viewer"],false,
        [new("name","名称","文本",true),new("n","数量","数字")],[],Page);
    static FlowPath Leaf(string s)=>new(null,0,null,null,[new("通知",s)]);
    static readonly FlowMatch Check=new("n","大于","10",[new("name","等于","A")]);
    static FlowPath Fork(FlowMatch m,FlowPath y,FlowPath n)=>new(null,0,null,null,[],new(m,y,n));
    static readonly AutomationPlan Plan=new("分流","表单","F1",1,9,Check,Leaf("正常"),
        Fork(Check with {Join="任一"},Fork(new("n","等于","10"),Leaf("十"),Leaf("复核")),Leaf("结束")));

    [Theory]
    [InlineData("A","11","Y","正常")]
    [InlineData("B","11","NYN","复核")]
    [InlineData("A","10","NYY","十")]
    [InlineData("A","","NYN","复核")]
    [InlineData("B","10","NN","结束")]
    public void Decisions(string name,string n,string route,string result)
    {
        Plan.Validate(Form);
        Assert.Equal(route,Plan.Route(Form,Form.Evaluate(new(){{"name",name},{"n",n}})));
        Assert.Equal(result,Plan.Resolve(route).Steps[0].Text);
        Assert.Equal(4,Plan.Paths().Count());
    }

    [Fact]
    public void DepthAndHiddenSteps()
    {
        void Reject(FlowPath p)=>Assert.Throws<Rule>(()=>(Plan with {No=p}).Validate(Form));
        Reject(Fork(Check,Plan.No!,Leaf("结束")));
        Reject(Plan.No! with {Steps=Leaf("隐藏").Steps});
        Reject(Fork(Check with {Join="其他"},Leaf("一"),Leaf("二")));
        Reject(Fork(Check with {Extra=[new("z","等于","1")]},Leaf("一"),Leaf("二")));
        Reject(Fork(Check,Leaf("一"),Leaf("二") with {Steps=[]}));
    }

    [Fact]
    public void LayoutIntegrity()
    {
        void Reject(BusinessPage p)=>Assert.Throws<Rule>(()=>(Form with {Page=p}).Validate());
        Form.Validate();
        Assert.True(Form.AllowsWrite(["leader"]));
        Assert.False(Form.AllowsWrite(["qc"]));
        Reject(Page with {Writers=["viewer"]});
        Reject(Page with {Writers=["warehouse"]});
        Reject(Page with {Columns=["name","name"]});
        Reject(Page with {Columns=["lost"]});
        Reject(Page with {Groups=[new("基本",["n"]),new("详细",["n"])]});
        Reject(Page with {Groups=[]});
        Reject(Page with {Source=Page.Source! with {Copies=[new("n","n"),new("name","n")]}});
    }

    [Fact]
    public void Mapping()
    {
        var values=new Dictionary<string,string>();
        Page.CheckSource("CHILD",Form,Form);
        Page.Copy(values,new(){{"name","车间"}});
        Assert.Equal("车间",values["name"]);
        Assert.Throws<Rule>(()=>Page.Copy(values,new(){{"name","冒用"}}));
        Assert.Throws<Rule>(()=>Page.CheckSource("SOURCE",Form,Form));
        Assert.Throws<Rule>(()=>Page.CheckSource("CHILD",Form,Form with {Fields=[new("name","名称","数字",true)]}));
    }
}
