using System.Xml.Linq;

namespace Hegu.MES.ArchitectureTests;

public partial class Boundaries
{
    static DirectoryInfo Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Hegu.MES.sln"))) return d;
        throw new DirectoryNotFoundException("Hegu.MES.sln");
    }

    [Fact]
    public void ApiDoesNotIssueSqlAndInfrastructureDoesNotUseHttp()
    {
        foreach (var project in new[] { "Api", "Infrastructure" })
        {
            var directory = Path.Combine(Root().FullName, "src", "Hegu.MES." + project);
            foreach (var file in Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (Path.GetRelativePath(directory, file).Split(Path.DirectorySeparatorChar)[0] is "obj" or "bin") continue;
                var code = File.ReadAllText(file);
                if (project == "Api") Assert.DoesNotMatch(@"(?i)\b(select .+ from |insert into |update \w+ set |delete from |create schema |new Db\()", code);
                else Assert.DoesNotMatch(@"\b(HttpContext|IResult|Results\.)", code);
            }
        }
    }

    [Theory]
    [InlineData("SharedKernel", "")]
    [InlineData("Contracts", "SharedKernel")]
    [InlineData("Domain", "SharedKernel")]
    [InlineData("Application", "Contracts,Domain")]
    [InlineData("Infrastructure", "Application")]
    [InlineData("Api", "Application,Infrastructure")]
    [InlineData("Worker", "Application,Infrastructure")]
    public void ReferencesFlowInward(string project, string dependencies)
    {
        var name = "Hegu.MES." + project;
        var path = Path.Combine(Root().FullName, "src", name);
        var xml = XDocument.Load(Path.Combine(path, name + ".csproj"));
        var expected = dependencies.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => "Hegu.MES." + x).Order();
        var actual = xml.Descendants("ProjectReference").Select(x => Path.GetFileNameWithoutExtension(x.Attribute("Include")!.Value)).Order();
        Assert.Equal(expected, actual);
        if (project is "Domain" or "SharedKernel" or "Application" or "Contracts")
        {
            Assert.Empty(xml.Descendants("FrameworkReference"));
            Assert.Empty(xml.Descendants("PackageReference"));
            foreach (var file in Directory.GetFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var code = File.ReadAllText(file);
                Assert.DoesNotContain("Npgsql", code);
                Assert.DoesNotContain("Microsoft.AspNetCore", code);
                Assert.DoesNotMatch(@"(?i)\b(select .+ from |insert into |update \w+ set |delete from )", code);
                if (project == "Domain") Assert.DoesNotContain("JsonObject", code);
            }
        }
    }
}
