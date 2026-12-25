using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Io.Nekohasekai.ScreenSharing.Session;

[Flags]
public enum DecoderPixelFormats
{
    Yuv420FullRange = 1 << 0,
    Yuv420VideoRange = 1 << 1,
    Yuv420TenBit = 1 << 2,
    Yuv444FullRange = 1 << 3,
    Yuv444VideoRange = 1 << 4,
    Yuv444TenBitFullRange = 1 << 5,
}

public sealed class DecoderCapabilities
{
    private const int MainProbeSize = 256;
    private const int FullChromaProbeSize = 160;

    private const string MainParameterSets =
        "0000001840010c01ffff01600000030090000003000003003f9598090000002942010101600000030090000003000003003fa00808040596566924c2f016" +
        "8080000003008000001e04000000064401c171a112";
    private const string MainFrame = "000000202801ad60c53f64a929a4e7291b48000003000003000003000003000003002920";

    // NVIDIA's decoder refuses HEVC pictures below 144x144, so every probe is larger than that.
    private const string FullChromaParameterSets =
        "0000001740010c01ffff0408000003009e2800000300001eba0240000000284201010408000003009e2800000300001e9002" +
        "84050b2dd25261780b604000000300400000030042000000084401c07030601120";
    private const string FullChromaFrame = "000000152801ade0d117ce7322eebaeda718a0000003000c28";

    private const string HdrParameterSets =
        "0000001740010c01ffff0408000003009c2800000300001eba02400000002c4201010408000003009c2800000300001e9002" +
        "840509b2dd25261780b7091009040000030004000003000420000000084401c07030601120";
    private const string HdrFrame = "000000162801ade0c7a78635fbc3c8fae11db500000300001190";

    private static readonly Guid HevcMainProfile = new("5b11d51b-2f4c-4452-bcc3-09f2a1160cc0");
    private static readonly (int Width, int Height)[] HardwareSizes = [(7680, 4320), (3840, 2160), (1920, 1080)];
    private const long SoftwarePixelRate = 1920L * 1080 * PixelRateFactor;
    private const long PixelRateFactor = 180;

    private static readonly Lazy<Task<DecoderCapabilities>> Computation = new(() => Task.Run(() => new DecoderCapabilities()));

    public static DecoderCapabilities Current => Computation.Value.GetAwaiter().GetResult();

    public static void Prepare() => _ = Computation.Value;

    public bool SupportsHevc { get; }
    public bool SupportsH264 { get; }
    public bool SupportsFullChroma { get; }
    public bool SupportsHdrDecode { get; }
    public long MaximumPixelRate { get; } = SoftwarePixelRate;
    public long FullChromaPixelRate { get; } = SoftwarePixelRate;

    // AVConference mode 7 picks 444f from {420f, 444f}, and 420f from {420f}, in HDR modes 0 and 3
    // (AVConference 2235.63.5.2, macOS 27.0.1 26A434, UUID 93D8C8C0-8B9C-3A5E-A47D-01B5FAF73E1B,
    // -[AVCMediaStreamNegotiator pickBestPixelFormatFromSet:forPayload:] 0x1c12e22a0..0x1c12e24bc,
    // _AVCPixelFormatPreferenceListIPadCompanion 0x1e577943c, _AVCPixelFormatPreferenceListIPadCompanionHDR 0x1e5779444;
    // AVConference 2260.14.1, macOS 27.2 26B5101f, UUID EDFB99EF-2F5E-35DD-8E63-089CBD102EFE,
    // -[AVCMediaStreamNegotiator pickBestPixelFormatFromSet:forPayload:] 0x1c0956090..0x1c09562ac,
    // _AVCPixelFormatPreferenceListIPadCompanion 0x1ec938d74, _AVCPixelFormatPreferenceListIPadCompanionHDR 0x1ec938d7c).
    public DecoderPixelFormats GetPixelFormats(ChromaSampling chroma, bool displaySupportsHdr)
    {
        DecoderPixelFormats formats = DecoderPixelFormats.Yuv420FullRange | DecoderPixelFormats.Yuv420VideoRange;
        if (chroma == ChromaSampling.Yuv420)
        {
            return formats;
        }
        if (SupportsFullChroma)
        {
            formats |= DecoderPixelFormats.Yuv444FullRange | DecoderPixelFormats.Yuv444VideoRange;
        }
        if (SupportsHdrDecode && displaySupportsHdr)
        {
            formats |= DecoderPixelFormats.Yuv444TenBitFullRange;
        }
        return formats;
    }

    private DecoderCapabilities()
    {
        try
        {
            SupportsH264 = CanOpenCodec(NativeAv.CodecH264);
            SupportsHevc = CanOpenCodec(NativeAv.CodecHevc);
        }
        catch (DllNotFoundException)
        {
            return;
        }
        if (!SupportsHevc || ScreenRenderer.CreateVideoDevice() is not { } device)
        {
            return;
        }
        using (device)
        {
            if (HardwareHevcMaximumSize(device) is not { } hardwareSize)
            {
                LibsharingLog.Warning("the GPU offers no HEVC decoder");
                return;
            }
            bool main = DecodesInHardware(device, MainParameterSets, MainFrame, MainProbeSize);
            bool fullChroma = DecodesInHardware(device, FullChromaParameterSets, FullChromaFrame, FullChromaProbeSize);
            SupportsHdrDecode = DecodesInHardware(device, HdrParameterSets, HdrFrame, FullChromaProbeSize);
            LibsharingLog.Info($"hardware HEVC up to {hardwareSize.Width}x{hardwareSize.Height}: 4:2:0 {main}, 4:4:4 {fullChroma}, 4:4:4 10-bit {SupportsHdrDecode}");
            if (!main && !fullChroma)
            {
                return;
            }
            MaximumPixelRate = (long)hardwareSize.Width * hardwareSize.Height * PixelRateFactor;
            SupportsFullChroma = true;
            FullChromaPixelRate = fullChroma
                ? MaximumPixelRate
                : Math.Min(MaximumPixelRate, SoftwarePixelRate);
        }
    }

    private static (int Width, int Height)? HardwareHevcMaximumSize(ID3D11Device device)
    {
        using ID3D11VideoDevice? videoDevice = device.QueryInterfaceOrNull<ID3D11VideoDevice>();
        if (videoDevice == null
            || videoDevice.CheckVideoDecoderFormat(HevcMainProfile, Format.NV12, out RawBool supported).Failure
            || !supported)
        {
            return null;
        }
        foreach ((int width, int height) in HardwareSizes)
        {
            var description = new VideoDecoderDescription
            {
                Guid = HevcMainProfile,
                SampleWidth = (uint)width,
                SampleHeight = (uint)height,
                OutputFormat = Format.NV12,
            };
            if (videoDevice.GetVideoDecoderConfigCount(description, out uint count).Success && count > 0)
            {
                return (width, height);
            }
        }
        return null;
    }

    private static bool CanOpenCodec(int codec)
    {
        int status = NativeVideoDecoder.Create(codec, 0, [], requireHardware: false, out NativeVideoDecoder decoder);
        decoder.Dispose();
        return status == NativeAv.Ok;
    }

    private static bool DecodesInHardware(ID3D11Device device, string parameterSetsHex, string frameHex, int size)
    {
        int status = NativeVideoDecoder.Create(NativeAv.CodecHevc, device.NativePointer, Convert.FromHexString(parameterSetsHex), requireHardware: true, out NativeVideoDecoder decoder);
        using (decoder)
        {
            return status == NativeAv.Ok
                && decoder.Decode(Convert.FromHexString(frameHex), out SsavVideoFrame frame) == NativeAv.Ok
                && frame.Decoder != NativeAv.DecoderSoftware
                && frame.Width == size
                && frame.Height == size;
        }
    }
}
