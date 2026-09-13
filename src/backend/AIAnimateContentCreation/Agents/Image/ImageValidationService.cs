namespace AIAnimateContentCreation.Agents.Image;

/// <summary>
/// Validates raw image bytes before they are saved to disk.
/// Checks: magic bytes (format), minimum file size, minimum resolution, and target orientation.
/// </summary>
public class ImageValidationService
{
    private const int MinBytes      = 2048;   // anything smaller is clearly broken/empty
    private const int MinDimension  = 300;    // reject tiny placeholder-like images

    public bool IsValid(byte[] bytes, string aspectRatio = "9:16")
    {
        if (bytes.Length < MinBytes)          return false;
        if (!HasValidMagicBytes(bytes))       return false;

        var (w, h) = ReadDimensions(bytes);
        if (w > 0 && h > 0)
        {
            if (w < MinDimension || h < MinDimension) return false;
            if (aspectRatio == "9:16" && w > h)       return false;
            if (aspectRatio == "16:9" && h > w)       return false;
            if (aspectRatio == "1:1" && Math.Abs(w - h) > Math.Max(w, h) * 0.20) return false;
            if (aspectRatio == "3:4" && w > h)        return false;
        }

        return true;
    }

    // ── Magic-byte format detection ───────────────────────────────────────────

    private static bool HasValidMagicBytes(byte[] b) =>
        IsPng(b) || IsJpeg(b) || IsGif(b) || IsWebP(b);

    private static bool IsPng(byte[] b)  => b.Length >= 4  && b[0]==0x89 && b[1]==0x50 && b[2]==0x4E && b[3]==0x47;
    private static bool IsJpeg(byte[] b) => b.Length >= 3  && b[0]==0xFF && b[1]==0xD8 && b[2]==0xFF;
    private static bool IsGif(byte[] b)  => b.Length >= 3  && b[0]==0x47 && b[1]==0x49 && b[2]==0x46;
    private static bool IsWebP(byte[] b) => b.Length >= 12 && b[0]==0x52 && b[1]==0x49 && b[2]==0x46 && b[3]==0x46
                                                            && b[8]==0x57 && b[9]==0x45 && b[10]==0x42 && b[11]==0x50;

    // ── Dimension parsing (no external lib needed) ────────────────────────────

    // Returns (width, height) parsed from image header, or (0,0) if unknown format.
    private static (int Width, int Height) ReadDimensions(byte[] b)
    {
        if (IsPng(b)  && b.Length >= 24) return (ReadInt32Be(b, 16), ReadInt32Be(b, 20));
        if (IsJpeg(b))                   return ReadJpegDimensions(b);
        if (IsWebP(b) && b.Length >= 30) return ReadWebPDimensions(b);
        return (0, 0);
    }

    private static int ReadInt32Be(byte[] b, int offset) =>
        (b[offset] << 24) | (b[offset+1] << 16) | (b[offset+2] << 8) | b[offset+3];

    private static (int, int) ReadJpegDimensions(byte[] b)
    {
        int i = 2;
        while (i + 9 < b.Length)
        {
            if (b[i] != 0xFF) break;
            var marker = b[i + 1];
            if (marker is 0xC0 or 0xC1 or 0xC2) // SOF0/SOF1/SOF2
                return ((b[i+7] << 8) | b[i+8], (b[i+5] << 8) | b[i+6]);
            var segLen = (b[i+2] << 8) | b[i+3];
            i += 2 + segLen;
        }
        return (0, 0);
    }

    private static (int, int) ReadWebPDimensions(byte[] b)
    {
        // VP8 chunk starts at offset 12
        if (b.Length < 30) return (0, 0);
        // Simple lossy: 'VP8 ' chunk, width/height at specific offsets
        if (b[12] == 0x56 && b[13] == 0x50 && b[14] == 0x38 && b[15] == 0x20)
        {
            var w = ((b[26] | (b[27] << 8)) & 0x3FFF) + 1;
            var h = ((b[28] | (b[29] << 8)) & 0x3FFF) + 1;
            return (w, h);
        }
        return (0, 0);
    }
}

