using HyperFidel.Library;
using Xunit;

namespace HyperFidel.Core.Tests;

/// <summary>
/// Verifies that ID3v2.3 USLT lyrics with a BOM-prefixed UTF-16 description are
/// decoded correctly instead of being shifted by one byte and turned into mojibake.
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
        var root = Path.Combine(
            Path.GetTempPath(), $"hyperfidel-dff-lyrics-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "track.dff");
        const string lyrics =
            "[00:24.00]曾经说出 今生不爱你\r\n[00:30.00]我共你是 但有份没有缘";
        try
        {
            BuildDffWithUslt(file, lyrics);
            var record = new TrackRecord
            {
                Path = file, SourcePath = file, FileName = "track.dff"
            };

            DffTagReader.Apply(record, file);

            Assert.Equal(lyrics, record.Lyrics);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Builds a minimal DFF whose DIIN chunk contains an ID3v2.3 tag with one
    /// USLT frame: UTF-16 text, "chi" language, BOM-only empty description.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="lyrics">Lyrics text to embed.</param>
    private static void BuildDffWithUslt(string path, string lyrics)
    {
        using var description = new MemoryStream();
        description.Write(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }); // UTF-16LE BOM + terminator
        using var payload = new MemoryStream();
        payload.WriteByte(0x01); // UTF-16LE
        payload.Write(new byte[] { (byte)'c', (byte)'h', (byte)'i' });
        payload.Write(description.ToArray());
        payload.Write(new byte[] { 0xFF, 0xFE }); // lyrics BOM
        var lyricBytes = System.Text.Encoding.Unicode.GetBytes(lyrics);
        payload.Write(lyricBytes);

        var frame = payload.ToArray();
        using var tagBody = new MemoryStream();
        tagBody.Write(new byte[] { (byte)'U', (byte)'S', (byte)'L', (byte)'T' });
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
        // Minimal DSDIFF header: FRM8 + size + DSD ; then DIIN chunk with the ID3 tag.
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
