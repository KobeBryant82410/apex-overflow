using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace ApexOverflowNative;

/// <summary>
/// Immutable APAB v1 engine loop bank sliced from CC0-1.0 Freesound field/dyno recordings
/// (see assets/audio/engines/SOURCES.md and THIRD_PARTY_NOTICES.md). The four channels are
/// on-load / off-load stereo loops resampled to calibrated RPM anchors.
/// </summary>
internal sealed class EngineLoopBank
{
    public string VehicleId { get; }
    public int SampleRate { get; }
    public int Frames { get; }
    public int AnchorCount { get; }
    public float[] AnchorsU { get; }
    public float[] AnchorsRpm { get; }

    internal readonly float[] OnL;
    internal readonly float[] OnR;
    internal readonly float[] OffL;
    internal readonly float[] OffR;

    public string Diagnostic => $"{VehicleId}/{AnchorCount}anchors/{SampleRate}Hz/{Frames}f";

    private EngineLoopBank(string vehicleId, int sampleRate, int anchorCount, int frames,
        float[] anchorsU, float[] anchorsRpm, float[] onL, float[] onR, float[] offL, float[] offR)
    {
        VehicleId = vehicleId;
        SampleRate = sampleRate;
        AnchorCount = anchorCount;
        Frames = frames;
        AnchorsU = anchorsU;
        AnchorsRpm = anchorsRpm;
        OnL = onL;
        OnR = onR;
        OffL = offL;
        OffR = offR;
    }

    public static EngineLoopBank? FromFile(string vehicleId, string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return FromCompressedBytes(vehicleId, File.ReadAllBytes(path));
        }
        catch
        {
            return null;
        }
    }

    public static EngineLoopBank FromCompressedBytes(string vehicleId, byte[] compressed)
    {
        if (compressed == null || compressed.Length < 64)
            throw new InvalidDataException("Engine bank is truncated.");

        using var stream = new MemoryStream(compressed, writable: false);
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new BinaryReader(gzip);

        string magic = System.Text.Encoding.ASCII.GetString(reader.ReadBytes(4));
        if (magic != "APAB") throw new InvalidDataException($"Unexpected engine bank magic '{magic}'.");

        ushort version = reader.ReadUInt16();
        ushort channels = reader.ReadUInt16();
        int sampleRate = checked((int)reader.ReadUInt32());
        int anchorCount = reader.ReadUInt16();
        _ = reader.ReadUInt16();
        int frames = checked((int)reader.ReadUInt32());
        _ = reader.ReadUInt32();

        if (version != 1 || channels != 2 || sampleRate < 8000 || sampleRate > 192000)
            throw new InvalidDataException($"Unsupported engine bank header v{version}/{channels}ch/{sampleRate}Hz.");
        if (anchorCount < 2 || anchorCount > 32 || frames < 256 || frames > sampleRate * 8)
            throw new InvalidDataException($"Invalid engine bank dimensions {anchorCount}x{frames}.");

        var anchorsU = new float[anchorCount];
        var anchorsRpm = new float[anchorCount];
        for (int i = 0; i < anchorCount; i++)
            anchorsU[i] = reader.ReadSingle();
        for (int i = 0; i < anchorCount; i++)
            anchorsRpm[i] = reader.ReadSingle();

        for (int i = 1; i < anchorCount; i++)
        {
            if (anchorsRpm[i] <= anchorsRpm[i - 1] || anchorsU[i] <= anchorsU[i - 1])
                throw new InvalidDataException("Engine bank anchors must be strictly ascending.");
        }

        int total = checked(anchorCount * frames);
        var onL = new float[total];
        var onR = new float[total];
        var offL = new float[total];
        var offR = new float[total];

        for (int anchor = 0; anchor < anchorCount; anchor++)
        {
            int baseIndex = anchor * frames;
            for (int state = 0; state < 2; state++)
            {
                bool onLoad = state == 0;
                float[] dstL = onLoad ? onL : offL;
                float[] dstR = onLoad ? onR : offR;
                for (int i = 0; i < frames; i++)
                {
                    short left = reader.ReadInt16();
                    short right = reader.ReadInt16();
                    dstL[baseIndex + i] = left / 32768f;
                    dstR[baseIndex + i] = right / 32768f;
                }
            }
        }

        NormalizeBank(anchorCount, frames, anchorsU, onL, onR, offL, offR);
        return new EngineLoopBank(vehicleId, sampleRate, anchorCount, frames,
            anchorsU, anchorsRpm, onL, onR, offL, offR);
    }

    private static void NormalizeBank(int anchorCount, int frames, float[] anchorsU,
        float[] onL, float[] onR, float[] offL, float[] offR)
    {
        for (int anchor = 0; anchor < anchorCount; anchor++)
        {
            float u = Math.Clamp(anchorsU[anchor], 0f, 1f);
            NormalizeState(onL, onR, anchor, frames, 0.105f + 0.034f * u);
            NormalizeState(offL, offR, anchor, frames, 0.050f + 0.022f * u);
        }
    }

    private static void NormalizeState(float[] left, float[] right, int anchor, int frames, float targetRms)
    {
        int baseIndex = anchor * frames;
        double sumSq = 0.0;
        float peak = 0f;
        for (int i = 0; i < frames; i++)
        {
            float l = left[baseIndex + i];
            float r = right[baseIndex + i];
            sumSq += l * l + r * r;
            peak = MathF.Max(peak, MathF.Max(MathF.Abs(l), MathF.Abs(r)));
        }
        float rms = MathF.Sqrt((float)(sumSq / Math.Max(1, frames * 2)));
        if (!float.IsFinite(rms) || rms < 1e-5f) return;
        float gain = targetRms / rms;
        if (peak > 1e-5f && peak * gain > 0.92f) gain = 0.92f / peak;
        for (int i = 0; i < frames; i++)
        {
            left[baseIndex + i] *= gain;
            right[baseIndex + i] *= gain;
        }
    }

    internal static void ReadStereo(float[] left, float[] right, int anchor, int frames, double cursor,
        out float outL, out float outR)
    {
        int baseIndex = anchor * frames;
        double wrapped = cursor % frames;
        if (wrapped < 0.0) wrapped += frames;
        int i1 = (int)wrapped;
        if (i1 >= frames) i1 = 0;
        float frac = (float)(wrapped - Math.Floor(wrapped));
        int i0 = i1 == 0 ? frames - 1 : i1 - 1;
        int i2 = i1 + 1 == frames ? 0 : i1 + 1;
        int i3 = i2 + 1 == frames ? 0 : i2 + 1;
        outL = CubicHermite(left[baseIndex + i0], left[baseIndex + i1], left[baseIndex + i2],
            left[baseIndex + i3], frac);
        outR = CubicHermite(right[baseIndex + i0], right[baseIndex + i1], right[baseIndex + i2],
            right[baseIndex + i3], frac);
    }

    private static float CubicHermite(float p0, float p1, float p2, float p3, float t)
    {
        float c0 = p1;
        float c1 = 0.5f * (p2 - p0);
        float c2 = p0 - 2.5f * p1 + 2f * p2 - 0.5f * p3;
        float c3 = 0.5f * (p3 - p0) + 1.5f * (p1 - p2);
        return ((c3 * t + c2) * t + c1) * t + c0;
    }
}
