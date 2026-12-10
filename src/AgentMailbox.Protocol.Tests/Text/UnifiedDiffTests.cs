using AgentMailbox.Protocol.Text;

namespace AgentMailbox.Protocol.Tests.Text;

/// <summary>
/// Tests of the unified diff. The expected outputs were produced by GNU diff 3 with <c>diff -u --label a --label b</c>.
/// </summary>
public sealed class UnifiedDiffTests
{
    private static string Lines(int from, int to, Func<int, string>? map = null) =>
        string.Concat(Enumerable.Range(from, to - from + 1).Select(i => (map?.Invoke(i) ?? i.ToString(System.Globalization.CultureInfo.InvariantCulture)) + "\n"));

    [Fact]
    public void Format_EqualTexts_ReturnsEmpty()
    {
        Assert.Equal("", UnifiedDiff.Format("a\nb\n", "a\nb\n", "a", "b"));
        Assert.Equal("", UnifiedDiff.Format("", "", "a", "b"));
    }

    [Fact]
    public void Format_ChangedLine_MatchesGnuDiff()
    {
        string expected = "--- a\n+++ b\n@@ -2,7 +2,7 @@\n 2\n 3\n 4\n-5\n+five\n 6\n 7\n 8\n";
        Assert.Equal(expected, UnifiedDiff.Format(Lines(1, 10), Lines(1, 10, i => i == 5 ? "five" : $"{i}"), "a", "b"));
    }

    [Fact]
    public void Format_EmptyOld_MatchesGnuDiff()
    {
        Assert.Equal("--- a\n+++ b\n@@ -0,0 +1,2 @@\n+x\n+y\n", UnifiedDiff.Format("", "x\ny\n", "a", "b"));
    }

    [Fact]
    public void Format_MissingFinalNewline_MatchesGnuDiff()
    {
        string expected = "--- a\n+++ b\n@@ -1,2 +1,2 @@\n x\n-y\n+y\n\\ No newline at end of file\n";
        Assert.Equal(expected, UnifiedDiff.Format("x\ny\n", "x\ny", "a", "b"));
    }

    [Fact]
    public void Format_DistantChanges_MatchesGnuDiff()
    {
        string expected = "--- a\n+++ b\n@@ -1,5 +1,5 @@\n 1\n-2\n+two\n 3\n 4\n 5\n@@ -15,6 +15,6 @@\n 15\n 16\n 17\n-18\n+eighteen\n 19\n 20\n";
        string changed = Lines(1, 20, i => i switch { 2 => "two", 18 => "eighteen", _ => $"{i}" });
        Assert.Equal(expected, UnifiedDiff.Format(Lines(1, 20), changed, "a", "b"));
    }

    [Fact]
    public void Compute_EditScript_TransformsOldIntoNew()
    {
        string[] a = UnifiedDiff.SplitLines("a\nb\nc\nd\ne\n");
        string[] b = UnifiedDiff.SplitLines("x\nb\nd\ne\nf\n");
        List<UnifiedDiff.Edit> edits = UnifiedDiff.Compute(a, b);
        Assert.Equal(b, edits.Where(e => e.Kind != UnifiedDiff.EditKind.Delete).Select(e => e.Kind == UnifiedDiff.EditKind.Equal ? a[e.OldIndex] : b[e.NewIndex]));
        Assert.Equal(a, edits.Where(e => e.Kind != UnifiedDiff.EditKind.Insert).Select(e => a[e.OldIndex]));
        Assert.Equal(3, edits.Count(e => e.Kind == UnifiedDiff.EditKind.Equal));
    }

    [Fact]
    public void Compute_DistanceOverLimit_ReportsReplacement()
    {
        string[] a = Enumerable.Range(0, UnifiedDiff.MaxDistance + 10).Select(i => $"a{i}\n").ToArray();
        string[] b = Enumerable.Range(0, UnifiedDiff.MaxDistance + 10).Select(i => $"b{i}\n").ToArray();
        List<UnifiedDiff.Edit> edits = UnifiedDiff.Compute(a, b);
        Assert.Equal(a.Length, edits.Count(e => e.Kind == UnifiedDiff.EditKind.Delete));
        Assert.Equal(b.Length, edits.Count(e => e.Kind == UnifiedDiff.EditKind.Insert));
    }
}
