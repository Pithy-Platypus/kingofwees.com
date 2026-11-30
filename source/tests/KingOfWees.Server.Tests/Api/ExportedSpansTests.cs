using System.Diagnostics;

namespace KingOfWees.Server.Tests.Api;

public class ExportedSpansTests
{
    [Fact]
    public void A_span_exported_while_the_test_reads_does_not_break_the_read()
    {
        // What the exporter does to a test mid-assertion; with a List<Activity> the second MoveNext throws.
        using var first = new Activity("first");
        using var second = new Activity("second");
        using var late = new Activity("late");
        ExportedSpans spans = [first, second];

        var seen = new List<string>();
        foreach (var span in spans)
        {
            spans.Add(late);
            seen.Add(span.OperationName);
        }

        Assert.Equal(["first", "second"], seen);
        Assert.Contains(late, spans);
    }
}
