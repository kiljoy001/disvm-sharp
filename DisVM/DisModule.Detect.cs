namespace DisVM;

public sealed partial class DisModule
{
    /// <summary>
    /// Detects the ABI a .dis image was compiled for (docs/HOSTING.md H10).
    /// </summary>
    /// <exception cref="DisFormatException">
    /// Bad magic/truncation, or signals that contradict the word-size evidence.
    /// </exception>
    public static WordSize DetectWordSize(byte[] image)
    {
        DisModule probe;
        try
        {
            // Stryker disable once String : this source is discarded when the 64-bit probe throws
            probe = Load(image, WordSize.Bits64, "<detect>");
        }
        catch (DisFormatException)
        {
            probe = Load(image, WordSize.Bits32, "<detect>");
        }

        bool typeProves32 = false;
        bool tooFarForFourBytes = false;
        foreach (var t in probe.Types)
        {
            int bits = t.PointerMap.Length * 8;
            for (int w = 0; w < bits; w++)
            {
                // Stryker disable once Bitwise : 0x80 is non-negative, so >> and >>> agree for 0..7
                if ((t.PointerMap[w / 8] & (0x80 >> (w % 8))) == 0)
                    continue;
                if ((w + 1) * 8 > t.Size)
                    typeProves32 = true;
                if ((w + 1) * 4 > t.Size)
                    tooFarForFourBytes = true;
            }
        }

        bool dataProves32 = false;
        foreach (var rec in probe.DataRecords)
        {
            if ((rec.Kind == 3 || rec.Kind == 5) && (rec.TargetOffset & 7) == 4)
                dataProves32 = true;
        }

        if (typeProves32 && tooFarForFourBytes)
            throw new DisFormatException(
                "word-size signals contradict: a pointer bit is outside both a 4-byte and an 8-byte slot layout");
        return typeProves32 || dataProves32 ? WordSize.Bits32 : WordSize.Bits64;
    }

    /// <summary>Loads a .dis image, detecting its word size first.</summary>
    /// <exception cref="DisFormatException">Bad magic, truncation or malformed section.</exception>
    public static DisModule Load(byte[] image, string source = "<bytes>")
    {
        WordSize size = DetectWordSize(image);
        return Load(image, size, source);
    }
}
