using ArxCleaner.Core;

namespace ArxCleaner.Tests;

public class RuleTests
{
    public static TheoryData<string, string> Examples()
    {
        var data = new TheoryData<string, string>();
        foreach (var rule in Make.Rules.Rules)
            foreach (var example in rule.Examples) data.Add(rule.Id, example.Description);
        return data;
    }

    /// <summary>Every example shipped in a rule file runs through the real scanner.</summary>
    [Theory]
    [MemberData(nameof(Examples))]
    public void Bundled_examples_behave_as_described(string ruleId, string description)
    {
        var example = Make.Rules.Rules.Single(r => r.Id == ruleId).Examples.Single(e => e.Description == description);
        var disk = Make.Disk();
        foreach (var file in example.Files) disk.AddFile("/root/" + file, 200 * ByteSize.MiB, Make.Idle);
        var (_, sink) = Make.Scan(disk, "/root");
        var finding = sink.Findings.SingleOrDefault(f => f.Path == "/root/" + example.Candidate);
        var eligible = finding is not null && Make.Codes(finding, Make.Volume("/")).Count == 0;
        Assert.Equal(example.Eligible, eligible);
        if (example.Eligible) Assert.Equal(ruleId, finding!.Rule!.Id);
    }

    private const string Valid = """
        {"schemaVersion":1,"version":"1.0.0","rules":[{"id":"a.b","version":"1.0.0","title":"t","author":"a","source":"s","kind":"projectDirectory",
        "category":"dotNetBuildOutput","disposition":"eligible","risk":"low","recovery":"rebuildable","network":"none","projectMarkers":["*.csproj"],"relativePath":"bin",
        "requireInside":["Debug"],"reason":"r","consequence":"c","examples":[
        {"description":"y","files":["a/a.csproj","a/bin/Debug/x"],"candidate":"a/bin","eligible":true},{"description":"n","files":["bin/x"],"candidate":"bin","eligible":false}]}]}
        """;

    [Fact]
    public void Valid_rule_loads() => Assert.Single(RuleSet.Parse(Valid).Rules);

    [Theory]
    [InlineData("\"relativePath\":\"bin\"", "\"relativePath\":\"../bin\"")]
    [InlineData("\"relativePath\":\"bin\"", "\"relativePath\":\"/bin\"")]
    [InlineData("\"relativePath\":\"bin\"", "\"relativePath\":\"C:\\\\bin\"")]
    [InlineData("\"relativePath\":\"bin\"", "\"relativePath\":\"**\"")]
    [InlineData("\"relativePath\":\"bin\"", "\"relativePath\":\"a/b/c/d/e\"")]
    [InlineData("\"*.csproj\"", "\"*\"")]
    [InlineData("\"*.csproj\"", "\"*.*\"")]
    [InlineData("\"requireInside\":[\"Debug\"],", "")]
    [InlineData("\"risk\":\"low\"", "\"risk\":\"high\"")]
    [InlineData("\"risk\":\"low\"", "\"risk\":0")]
    [InlineData("\"recovery\":\"rebuildable\"", "\"recovery\":\"irreversible\"")]
    [InlineData("\"kind\":\"projectDirectory\"", "\"kind\":\"knownDirectory\"")]
    [InlineData("\"reason\":\"r\"", "\"reason\":\"r\",\"command\":\"rm -rf /\"")]
    [InlineData("\"reason\":\"r\"", "\"reason\":null")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":2")]
    [InlineData(",\"eligible\":false}", ",\"eligible\":true}")]
    [InlineData("\"id\":\"a.b\"", "\"id\":\"A B\"")]
    public void Malformed_or_overreaching_rules_are_rejected(string from, string to)
    {
        Assert.Contains(from, Valid);
        Assert.Throws<RuleValidationException>(() => RuleSet.Parse(Valid.Replace(from, to)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":1,\"version\":\"1.0.0\",\"rules\":[]}")]
    public void Broken_files_are_rejected(string json) => Assert.Throws<RuleValidationException>(() => RuleSet.Parse(json));

    [Theory]
    [InlineData("20.3.12", true)]
    [InlineData("20.3", false)]
    [InlineData("v20.3.1", false)]
    public void Version_pattern_is_strict(string name, bool expected) => Assert.Equal(expected, RuleSet.Matches("<version>", name, StringComparison.Ordinal));
}
