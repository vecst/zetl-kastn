using System.Collections;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;
using ZETL.Contracts;

namespace ZETL.Tests;

public sealed class ZetlTemplateSeedPlanTests(ITestOutputHelper output)
{
    [Fact]
    public void SeedsAndCardsKeepBucketOrderContentAndMissingTargetContext()
    {
        var template = new ZetlTemplateDocument
        {
            Buckets =
            [
                new() { Name = "Empty" },
                new() { Name = "Fields", Seeds = ["  legacy  ", "again", "again"],
                    Cards = [new() { Title = "  Question  ", Text = "  answer  " }, new() { Title = "Title only" }] },
                new() { Name = "Missing", Seeds = ["unplaced"], Cards = [new() { Title = "Unplaced card" }] },
                new() { Name = "Notes", Cards = [new() { Text = "last" }] }
            ]
        };
        var project = Snapshot([Bucket("notes-id", "Notes"), Bucket("fields-id", "Fields")]);
        var beforeTemplate = JsonSerializer.Serialize(template, JsonFile.Options);
        var beforeProject = JsonSerializer.Serialize(project, ZetlProtocolJson.Options);

        var plan = ZetlTemplateSeedPlan.Create(template, project, StringComparer.Ordinal).ToArray();

        Assert.Equal(new[] { "Fields", "Fields", "Fields", "Fields", "Fields", "Missing", "Missing", "Notes" }, plan.Select(item => item.BucketName));
        Assert.Equal(new[] { "", "", "", "  Question  ", "Title only", "", "Unplaced card", "" }, plan.Select(item => item.Title));
        Assert.Equal(new[] { "  legacy  ", "again", "again", "  answer  ", "", "last" }, plan.Where(item => item.Command is not null).Select(item => item.Command!.Text));
        Assert.All(plan.Take(5), item => Assert.Equal("fields-id", item.Command!.BucketId));
        Assert.Null(plan[5].Command);
        Assert.Null(plan[6].Command);
        Assert.Equal("notes-id", plan[7].Command!.BucketId);
        Assert.All(plan.Where(item => item.Command is not null), item => Assert.Equal("template", item.Command!.Source));
        Assert.Equal(beforeTemplate, JsonSerializer.Serialize(template, JsonFile.Options));
        Assert.Equal(beforeProject, JsonSerializer.Serialize(project, ZetlProtocolJson.Options));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BucketMatchingKeepsTheCallersCasePolicyAndFirstMatch(bool ignoreCase)
    {
        var template = new ZetlTemplateDocument { Buckets = [new() { Name = "Fields", Seeds = ["value"] }] };
        var project = Snapshot([Bucket("first", "FIELDS"), Bucket("exact", "Fields"), Bucket("duplicate", "Fields")]);
        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seed = Assert.Single(ZetlTemplateSeedPlan.Create(template, project, comparer));
        Assert.Equal(ignoreCase ? "first" : "exact", seed.Command!.BucketId);
        project = project with { Buckets = [Bucket("uppercase", "FIELDS")] };
        seed = Assert.Single(ZetlTemplateSeedPlan.Create(template, project, comparer));
        Assert.Equal(ignoreCase, seed.Command is not null);
    }

    [Fact]
    public void PlannedPayloadsCreateOrderedSlipsThroughTheSoleWriter()
    {
        using var temp = new TempStateFile();
        var store = new ZetlStateStore(temp.Path);
        var service = new ZetlProjectService(store);
        var template = KastnProjectCreationTests.Template();
        var response = service.Execute(ZetlCommandEnvelope.Create("create", ZetlCommandKind.CreateProject,
            template.ToCreateProjectCommand("Planned")));
        Assert.Equal(ZetlResponseStatus.Success, response.Status);
        var project = response.Payload!.Value.Deserialize<ZetlProjectSnapshot>(ZetlProtocolJson.Options)!;
        var index = 0;
        foreach (var seed in ZetlTemplateSeedPlan.Create(template, project, StringComparer.Ordinal))
        {
            Assert.NotNull(seed.Command);
            var added = service.Execute(ZetlCommandEnvelope.Create($"seed-{index++}", ZetlCommandKind.AddSlip, seed.Command, project.Id));
            Assert.Equal(ZetlResponseStatus.Success, added.Status);
        }
        var created = ZetlProjectSnapshotMapper.ToSnapshot(Assert.Single(store.State.Projects));
        Assert.Equal(new[] { "first", "second", "third", "" }, created.Slips.Select(item => item.Text));
        Assert.Equal(new[] { "", "", "Card title", "Title only" }, created.Slips.Select(item => item.Title));
        Assert.All(created.Slips, item => Assert.Equal("template", item.Source));
    }

    [Fact]
    public void EmptyCaptureTemplatesDoNotReadCreatedBuckets()
    {
        var buckets = new CountingBuckets([Bucket("inbox", "Inbox")]);
        var template = new ZetlTemplateDocument { Buckets = [new() { Name = "Inbox" }] };
        Assert.Empty(ZetlTemplateSeedPlan.Create(template, Snapshot(buckets), StringComparer.Ordinal));
        Assert.Equal(0, buckets.Visits);
    }

    [Fact]
    public void LargeTemplateIndexesCreatedBucketsOnce()
    {
        var template = new ZetlTemplateDocument();
        var buckets = new List<ZetlBucketSnapshot>();
        for (var i = 0; i < 100; i++)
        {
            template.Buckets.Add(new() { Name = $"Bucket {i}", Seeds = [$"seed {i}"] });
            buckets.Add(Bucket($"id-{i}", $"Bucket {i}"));
        }
        var measured = new CountingBuckets(buckets);
        var plan = ZetlTemplateSeedPlan.Create(template, Snapshot(measured), StringComparer.Ordinal).ToArray();
        output.WriteLine($"100 buckets / 100 seeds: created-bucket visits={measured.Visits}, commands={plan.Length}");
        Assert.Equal(100, measured.Visits);
        Assert.Equal(100, plan.Length);
        Assert.Equal(buckets.Select(item => item.Id), plan.Select(item => item.Command!.BucketId));
    }

    private static ZetlBucketSnapshot Bucket(string id, string name) => new()
    {
        Id = id, Name = name, Revision = 1, Settings = new()
    };

    private static ZetlProjectSnapshot Snapshot(IReadOnlyList<ZetlBucketSnapshot> buckets) => new()
    {
        Id = "project", Name = "Project", MetadataRevision = 1, ChangeSequence = 1, Buckets = buckets
    };

    private sealed class CountingBuckets(IReadOnlyList<ZetlBucketSnapshot> buckets) : IReadOnlyList<ZetlBucketSnapshot>
    {
        public int Visits { get; private set; }
        public int Count => buckets.Count;
        public ZetlBucketSnapshot this[int index] { get { Visits++; return buckets[index]; } }
        public IEnumerator<ZetlBucketSnapshot> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
