# Tilecast

A native Windows client for the high-performance screen sharing built into macOS.

- WinUI 3 app with a compiled engine. No Python, no browser.
- HEVC 4:4:4 video, up to 60 fps, plus 10-bit HDR when the PC's display supports it.
- Hardware 4:4:4 decoding on NVIDIA GPUs through NVDEC.
- A virtual display that follows the window size, audio, microphone, clipboard and file transfer.
- Saved Macs, with passwords encrypted for your Windows account by Windows data protection (DPAPI).

Tilecast is based on [Open Screen Sharing](https://github.com/nekohasekai/open-screen-sharing) by
nekohasekai and keeps its history. It is a separate project, not endorsed by or associated with the
original. The iOS, macOS and Android sources are kept only so upstream changes merge cleanly.

## What differs from the original

| Situation | Open Screen Sharing | Tilecast |
| --- | --- | --- |
| 4:4:4 on NVIDIA | Decoded on the CPU | Decoded by NVDEC |
| Refresh rate asked for above 1080p with 4:4:4 | 30 Hz without hardware 4:4:4 | 60 Hz with NVDEC |
| 10-bit HDR | Not offered without hardware 4:4:4 | Offered with NVDEC |

The statistics overlay has a "Decode" row that names the decoder in use, such as `4:4:4 10-bit NVDEC`.

## Decoders

| Stream | Decoder |
| --- | --- |
| 4:2:0 | D3D11VA on any GPU, otherwise the CPU |
| 4:4:4 on NVIDIA (Turing: GTX 16, RTX 20 or newer) | NVDEC |
| 4:4:4 on anything else | CPU, at up to 1080p60 or a lower frame rate above that |

NVDEC frames are copied through system memory to the renderer. Sharing them with Direct3D directly
would lower the load at 5K and above, but is not implemented.

## Status

The NVDEC path has been tested against a stand-in driver, not yet on a real NVIDIA GPU with a Mac.

## Building

GitHub Actions (`.github/workflows/windows.yml`) builds the installers. A `v*` tag publishes a release.
By hand, on Linux or macOS with Go, Zig 0.15.2 and NASM:

    make lib_windows av_windows

then on Windows with the .NET 10 SDK, make and NSIS, with `build/` copied over:

    make archive_windows_x64

## License

GPL-3.0-or-later, with an additional term on the use of the original's name. See [LICENSE](LICENSE).
