using HyperFidel.Library;
using Xunit;

namespace HyperFidel.Core.Tests;

/// <summary>
/// Verifies that ID3v2.3 unsynchronised lyrics and picture frames whose
/// description is a BOM-prefixed UTF-16 string are decoded at the correct byte
/// offset instead of being shifted and turned into mojibake / corrupt images.
/// </summary>
public sealed class DffLyricsDecodingTests
{
    /// <summary>
    /// A UTF-16 USLT frame whose description is a BOM followed by an empty string
    /// yields the correct Chinese lyric text.
    /// </summary>
    [Fact]
    public void Apply_Utf16UsltWithBomDescription_DecodesChineseLyrics()
    {
        var root = TestRoot();
        var file = Path.Combine(root, "track.dff");
        const string lyrics =
            "[00:24.00]曾经说出 今生不爱你\r\n[00:30.00]我共你是 但有份没有缘";
        try
        {
            var payload = new MemoryStream();
            payload.WriteByte(0x01); // UTF-16LE
            payload.Write(new byte[] { (byte)'c', (byte)'h', (byte)'i' });
            payload.Write(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }); // BOM-only empty description
            payload.Write(new byte[] { 0xFF, 0xFE }); // lyrics BOM
            payload.Write(System.Text.Encoding.Unicode.GetBytes(lyrics));
            BuildDff(file, "USLT", payload.ToArray());

            var record = NewRecord(file);
            DffTagReader.Apply(record, file);

            Assert.Equal(lyrics, record.Lyrics);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A UTF-16 APIC frame with a BOM-prefixed empty description preserves the
    /// embedded image bytes exactly.
    /// </summary>
    [Fact]
    public void Apply_Utf16ApicWithBomDescription_PreservesCoverBytes()
    {
        var root = TestRoot();
        var file = Path.Combine(root, "cover.dff");
        var image = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, 0x02, 0x03, 0xFF };
        try
        {
            var payload = new MemoryStream();
            payload.WriteByte(0x01); // UTF-16LE
            payload.Write(System.Text.Encoding.ASCII.GetBytes("image/png"));
            payload.WriteByte(0x00); // mime terminator
            payload.WriteByte(0x03); // picture type: front cover
            payload.Write(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }); // BOM-only empty description
            payload.Write(image);
            BuildDff(file, "APIC", payload.ToArray());

            var record = NewRecord(file);
            DffTagReader.Apply(record, file);

            Assert.Equal(image, record.CoverData);
            Assert.Equal("image/png", record.CoverMimeType);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string TestRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(), $"hyperfidel-dff-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static TrackRecord NewRecord(string path) => new()
    {
        Path = path, SourcePath = path, FileName = Path.GetFileName(path)
    };

    /// <summary>Builds a minimal DFF whose DIIN chunk holds one ID3v2.3 frame.</summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="frameId">Four-character ID3 frame identifier.</param>
    /// <param name="frame">Raw frame payload.</param>
    private static void BuildDff(string path, string frameId, byte[] frame)
    {
        using var tagBody = new MemoryStream();
        tagBody.Write(System.Text.Encoding.ASCII.GetBytes(frameId));
        var size = frame.Length;
        tagBody.Write(new byte[]
        {
            (byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size
        });
        tagBody.Write(new byte[] { 0x00, 0x00 }); // flags
        tagBody.Write(frame);

        var body = tagBody.ToArray();
        using var id3 = new MemoryStream();
        id3.Write(new byte[] { (byte)'I', (byte)'D', (byte)'3', 0x03, 0x00, 0x00 });
        id3.Write(new byte[]
        {
            (byte)((body.Length >> 21) & 0x7F),
            (byte)((body.Length >> 14) & 0x7F),
            (byte)((body.Length >> 7) & 0x7F),
            (byte)(body.Length & 0x7F)
        });
        id3.Write(body);
        var id3Bytes = id3.ToArray();

        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        file.Write(new byte[] { (byte)'F', (byte)'R', (byte)'M', (byte)'8' });
        var frmSize = 4 + 4 + 4 + 4 + id3Bytes.Length;
        file.Write(new byte[]
        {
            (byte)(frmSize >> 56), (byte)(frmSize >> 48), (byte)(frmSize >> 40), (byte)(frmSize >> 32),
            (byte)(frmSize >> 24), (byte)(frmSize >> 16), (byte)(frmSize >> 8), (byte)frmSize
        });
        file.Write(new byte[] { (byte)'D', (byte)'S', (byte)'D' });
        file.Write(new byte[] { (byte)'D', (byte)'I', (byte)'I', (byte)'N' });
        var diinSize = id3Bytes.Length;
        file.Write(new byte[]
        {
            (byte)(diinSize >> 56), (byte)(diinSize >> 48), (byte)(diinSize >> 40), (byte)(diinSize >> 32),
            (byte)(diinSize >> 24), (byte)(diinSize >> 16), (byte)(diinSize >> 8), (byte)diinSize
        });
        file.Write(id3Bytes);
    }
}
