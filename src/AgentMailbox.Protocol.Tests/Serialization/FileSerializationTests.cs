using System.Text.Json;

using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Tests.Serialization;

public sealed class FileSerializationTests
{
    [Fact]
    public void FileRequestFrame_UsesTypeDiscriminatorAndSnakeCase()
    {
        Frame frame = new FileRequestFrame("r1", "claude", "gpu2",
            new FileQuery("repo", "src/a.py", FileOperation.ReadLines, FirstLine: 1, LastLine: 80));

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);

        Assert.Equal("""{"type":"fs.request","request_id":"r1","agent":"claude","target":"gpu2","query":{"root":"repo","path":"src/a.py","operation":"read_lines","details":false,"first_line":1,"last_line":80,"literal":false,"ignore_case":false}}""", json);
    }

    [Fact]
    public void FileResponseFrame_RoundTrip_PreservesDataAndEntries()
    {
        var result = new FileResult(
            Entries: [new FileEntryInfo("src", FileEntryKind.Directory), new FileEntryInfo("link", FileEntryKind.SymbolicLink)],
            Data: [0, 1, 2, 255],
            Sha256: "abc",
            Truncated: true);
        Frame frame = new FileResponseFrame("r1", Result: result);

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);
        FileResponseFrame back = Assert.IsType<FileResponseFrame>(JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame));

        Assert.Contains("\"data\":\"AAEC/w==\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"symlink\"", json, StringComparison.Ordinal);
        Assert.Equal([0, 1, 2, 255], back.Result!.Data);
        Assert.Equal(["src", "link"], back.Result.Entries!.Select(e => e.Path));
        Assert.True(back.Result.Truncated);
        Assert.Null(back.Error);
    }

    [Fact]
    public void FileRequest_Local_RoundTrip()
    {
        LocalRequest request = new FileRequest("claude", "gpu2", new FileQuery("repo", ".", FileOperation.Search, Pattern: "x", Include: "*.py"));

        string json = JsonSerializer.Serialize(request, ProtocolJsonContext.Default.LocalRequest);
        FileRequest back = Assert.IsType<FileRequest>(JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.LocalRequest));

        Assert.StartsWith("{\"type\":\"file\"", json, StringComparison.Ordinal);
        Assert.Equal(request, back with { Query = back.Query });
        Assert.Equal(("x", "*.py", FileOperation.Search), (back.Query.Pattern, back.Query.Include, back.Query.Operation));
    }

    [Fact]
    public void FileQuery_UnknownOperation_IsRejected()
    {
        string json = """{"type":"fs.request","request_id":"r1","agent":"a","target":"b","query":{"root":"r","path":".","operation":"exec"}}""";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame));
    }
}
