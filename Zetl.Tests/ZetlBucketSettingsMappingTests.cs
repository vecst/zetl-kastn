using System.Text.Json;
using Xunit;
using ZETL.Contracts;

namespace ZETL.Tests;

public sealed class ZetlBucketSettingsMappingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BucketSettingsProjectExactlyThePublicWireFields(bool template, bool custom)
    {
        var settings = JsonSerializer.Deserialize<ZetlBucketSettings>(custom
            ? """
              {"kind":"replay","defaultKind":"Standard","defaultCompileMode":"tsv",
               "defaultStartingText":"  A\r\nB  ","defaultTsvRowLength":17,
               "fifoReviewBucketId":" review-id ","popReviewBucketId":"private-review"}
              """
            : """{"popReviewBucketId":"private-review"}""", JsonFile.Options)!;
        var before = JsonSerializer.Serialize(settings, JsonFile.Options);

        var projected = Project(settings, template);

        var expected = custom
            ? """{"kind":"replay","defaultKind":"Standard","defaultCompileMode":"tsv","defaultStartingText":"  A\r\nB  ","defaultTsvRowLength":17,"replayReviewBucketId":" review-id "}"""
            : """{"kind":"Standard","defaultKind":"Standard","defaultCompileMode":"Formatted","defaultStartingText":"","defaultTsvRowLength":5,"replayReviewBucketId":null}""";
        Assert.Equal(expected, JsonSerializer.Serialize(projected, ZetlProtocolJson.Options));
        Assert.Equal(before, JsonSerializer.Serialize(settings, JsonFile.Options));
        Assert.Equal("private-review", settings.PassThroughReviewBucketId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachProjectionOwnsAPointInTimeSettingsCopy(bool template)
    {
        var settings = new ZetlBucketSettings { Kind = "Replay", ReplayReviewBucketId = "review" };
        var first = Project(settings, template);
        var firstJson = JsonSerializer.Serialize(first, ZetlProtocolJson.Options);
        var second = Project(settings, template);
        Assert.NotSame(first, second);

        settings.Kind = "Standard";
        settings.ReplayReviewBucketId = null;
        var later = Project(settings, template);

        Assert.Equal(firstJson, JsonSerializer.Serialize(first, ZetlProtocolJson.Options));
        Assert.Equal("Standard", later.Kind);
        Assert.Null(later.ReplayReviewBucketId);
    }

    [Fact]
    public void TemplateProjectionLeavesUnknownDocumentFieldsAndStoredLinksIntact()
    {
        var source = JsonSerializer.Deserialize<ZetlTemplateDocument>("""
            {"version":999,"id":"future","name":"Future","futureDocument":{"kept":true},
             "buckets":[{"name":"Inbox","futureBucket":[1,2],
                         "settings":{"fifoReviewBucketId":"review","popReviewBucketId":"private-review"}}]}
            """, JsonFile.Options)!;
        var before = JsonSerializer.Serialize(source, JsonFile.Options);

        var command = source.ToCreateProjectCommand("From future");

        Assert.Equal(before, JsonSerializer.Serialize(source, JsonFile.Options));
        Assert.True(source.ExtensionData!["futureDocument"].GetProperty("kept").GetBoolean());
        Assert.Equal(2, source.Buckets[0].ExtensionData!["futureBucket"][1].GetInt32());
        var settings = Assert.Single(command.Buckets!).Settings!;
        Assert.Equal("review", settings.ReplayReviewBucketId);
        var contractJson = JsonSerializer.Serialize(command, ZetlProtocolJson.Options);
        Assert.DoesNotContain("futureDocument", contractJson);
        Assert.DoesNotContain("futureBucket", contractJson);
        Assert.DoesNotContain("private-review", contractJson);
    }

    private static ZETL.Contracts.ZetlBucketSettings Project(ZetlBucketSettings settings, bool template) => template
        ? new ZetlTemplateDocument
        {
            Buckets = [new ZetlTemplateBucketDocument { Name = "Inbox", Settings = settings }]
        }.ToCreateProjectCommand("From template").Buckets![0].Settings!
        : ZetlProjectSnapshotMapper.ToSnapshot(new ZetlBucket { Id = "inbox", Name = "Inbox", Settings = settings }).Settings;
}
