using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Session;

public readonly record struct FrameTiming(double Arrival, double Capture, double? Composed);

public sealed record DecodedVideoFrame(VideoImage[] Strips, int CanvasHeight, FrameTiming Timing)
{
    public string Description
    {
        get
        {
            VideoImage strip = Strips[0];
            string decoder = strip.Decoder switch
            {
                NativeAv.DecoderNvdec => "NVDEC",
                NativeAv.DecoderD3D11Va => "D3D11",
                _ => "CPU",
            };
            return $"{(strip.IsFullChroma ? "4:4:4" : "4:2:0")} {strip.BitDepth}-bit {decoder}";
        }
    }

    public void Release()
    {
        foreach (VideoImage strip in Strips)
        {
            strip.Release();
        }
    }
}
