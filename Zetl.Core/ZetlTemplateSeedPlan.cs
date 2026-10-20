using ZETL.Contracts;

namespace ZETL;

// Missing targets stay in the plan so each caller can skip or report them.
internal readonly record struct ZetlTemplateSeedCommand(
    string BucketName, string Title, AddSlipCommand? Command);

// Pure payload planning shared by the local host and Kastn. Callers retain
// command IDs, transport, interruption checks and response/failure handling.
internal static class ZetlTemplateSeedPlan
{
    public static IEnumerable<ZetlTemplateSeedCommand> Create(
        ZetlTemplateDocument template, ZetlProjectSnapshot project, StringComparer bucketNames)
    {
        if (!template.Buckets.Any(bucket => bucket.Seeds.Count > 0 || bucket.Cards.Count > 0))
            yield break;
        var targets = new Dictionary<string, ZetlBucketSnapshot>(bucketNames);
        foreach (var target in project.Buckets)
        {
            // First match wins, as in the original per-bucket lookup. A nameless
            // snapshot bucket cannot match a validated template bucket.
            if (target.Name is not null) targets.TryAdd(target.Name, target);
        }

        foreach (var bucket in template.Buckets)
        {
            if (bucket.Seeds.Count == 0 && bucket.Cards.Count == 0) continue;
            targets.TryGetValue(bucket.Name, out var target);
            foreach (var text in bucket.Seeds)
                yield return Seed(bucket.Name, target, "", text);
            foreach (var card in bucket.Cards)
                yield return Seed(bucket.Name, target, card.Title, card.Text);
        }
    }

    private static ZetlTemplateSeedCommand Seed(
        string bucketName, ZetlBucketSnapshot? target, string title, string text) =>
        new(bucketName, title, target is null ? null : new AddSlipCommand
        {
            BucketId = target.Id,
            Title = title,
            Text = text,
            Source = "template"
        });
}
