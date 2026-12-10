using AgentMailbox.FileSystem.Operations;

namespace AgentMailbox.FileSystem.Tests.Operations;

public sealed class UnifiedPatchTests
{
    private static FileSystemErrorCode CodeOf(Action action) => Assert.Throws<FileSystemException>(action).Code;

    [Fact]
    public void Apply_GnuDiffOutput_ReproducesTarget()
    {
        // Produced by: diff -u --label a --label b
        const string original = "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n";
        const string patch = "--- a\n+++ b\n@@ -1,4 +1,4 @@\n-a\n+A\n b\n c\n d\n@@ -7,4 +7,5 @@\n g\n h\n i\n+i2\n j\n";
        Assert.Equal("A\nb\nc\nd\ne\nf\ng\nh\ni\ni2\nj\n", UnifiedPatch.Apply(original, patch));
    }

    [Fact]
    public void Apply_NoNewlineMarkers_AreHonored()
    {
        // diff -u of "x\ny" and "x\ny\n", and the reverse.
        Assert.Equal("x\ny\n", UnifiedPatch.Apply("x\ny", "--- a\n+++ b\n@@ -1,2 +1,2 @@\n x\n-y\n\\ No newline at end of file\n+y\n"));
        Assert.Equal("x\ny", UnifiedPatch.Apply("x\ny\n", "--- a\n+++ b\n@@ -1,2 +1,2 @@\n x\n-y\n+y\n\\ No newline at end of file\n"));
    }

    [Fact]
    public void Apply_EmptyFileAndDeletionOfAllLines_Work()
    {
        Assert.Equal("one\ntwo\n", UnifiedPatch.Apply("", "@@ -0,0 +1,2 @@\n+one\n+two\n"));
        Assert.Equal("", UnifiedPatch.Apply("one\ntwo\n", "@@ -1,2 +0,0 @@\n-one\n-two\n"));
    }

    [Fact]
    public void Apply_CarriageReturns_MustAppearInPatch()
    {
        Assert.Equal("a\r\nB\r\n", UnifiedPatch.Apply("a\r\nb\r\n", "@@ -2 +2 @@\n-b\r\n+B\r\n"));
        Assert.Equal(FileSystemErrorCode.PatchFailed, CodeOf(() => UnifiedPatch.Apply("a\r\nb\r\n", "@@ -2 +2 @@\n-b\n+B\n")));
    }

    [Fact]
    public void Apply_EmptyLineInsideHunk_IsEmptyContext()
    {
        Assert.Equal("a\n\nC\n", UnifiedPatch.Apply("a\n\nc\n", "@@ -1,3 +1,3 @@\n a\n\n-c\n+C\n"));
    }

    [Theory]
    [InlineData("", "no hunk")]
    [InlineData("just text\n", "neither")]
    [InlineData("@@ -2 +2 @@\n-b\n+B\n@@ -1 +1 @@\n-a\n+A\n", "out of order")]
    [InlineData("@@ -1,2 +1,2 @@\n-a\n+A\n", "ends inside")]
    [InlineData("@@ -1 +1 @@\n-a\n+A\n b\n", "neither")]
    [InlineData("@@ -1 +1 @@\n-x\n+A\n", "does not match")]
    [InlineData("@@ -9 +9 @@\n-a\n+A\n", "beyond the end")]
    [InlineData("--- a\n+++ b\n@@ -1 +1 @@\n-a\n+A\n--- c\n+++ d\n@@ -1 +1 @@\n-a\n+A\n", "more than one file")]
    [InlineData("--- a\n--- c\n@@ -1 +1 @@\n-a\n+A\n", "more than one file")]
    [InlineData("@@ -1 +1 @@\n*a\n", "does not start")]
    [InlineData("@@ -1 +1,2 @@\n-a\n+A\n\\ No newline at end of file\n+B\n", "not the last line")]
    [InlineData("@@ -99999999999 +1 @@\n-a\n+A\n", "out of range")]
    public void Apply_MalformedOrMismatched_IsRejected(string patch, string reason)
    {
        FileSystemException ex = Assert.Throws<FileSystemException>(() => UnifiedPatch.Apply("a\nb\n", patch));
        Assert.Equal(FileSystemErrorCode.PatchFailed, ex.Code);
        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
    }
}
