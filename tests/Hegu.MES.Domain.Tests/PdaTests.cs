using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;
public sealed class PdaTests
{
    [Theory]
    [InlineData(30599,30600,false)]
    [InlineData(30600,30600,true)]
    [InlineData(30601,30600,true)]
    [InlineData(0,0,false)]
    public void Minimum(int actual,int minimum,bool pass)=>
        Assert.Equal(pass,PdaPolicy.AcceptVersion(actual,minimum));
    [Theory]
    [InlineData("issue","P01",0,0)]
    [InlineData("issue","P01",1,1)]
    [InlineData("disable","P01",0,0)]
    [InlineData("renew","../",1,1)]
    [InlineData("minimum","P01",-1,1)]
    [InlineData("unknown","P01",1,1)]
    public void BadRequests(string operation,string id,int min,int revision)=>
        Assert.Throws<Rule>(()=>PdaPolicy.Manage(operation,id,"仓库",min,revision,"试点"));
}
