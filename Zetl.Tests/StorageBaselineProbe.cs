using Xunit;
using Xunit.Abstractions;

namespace ZETL.Tests;

// Opt-in: refreshes docs/kastn-storage-baseline.md. Run alone, with nothing
// else building or testing, to keep timing noise down:
//   ZETL_STORAGE_BASELINE=1 dotnet test --filter StorageBaselineProbe --logger "console;verbosity=detailed"
public class StorageBaselineProbe(ITestOutputHelper output)
{
    [StorageBaselineFact]
    public void MeasureJsonStorage()
    {
        var writer = new StringWriter();
        var original = Console.Out;
        Console.SetOut(writer);
        int result;
        try
        {
            result = StorageBaselineScenario.Run();
        }
        finally
        {
            Console.SetOut(original);
        }

        output.WriteLine(writer.ToString());
        Assert.Equal(0, result);
    }
}

public sealed class StorageBaselineFactAttribute : FactAttribute
{
    public StorageBaselineFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ZETL_STORAGE_BASELINE") != "1")
            Skip = "Storage measurement — set ZETL_STORAGE_BASELINE=1 to run manually.";
    }
}
