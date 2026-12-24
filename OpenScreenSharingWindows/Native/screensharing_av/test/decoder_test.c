// Runs the decoder DLL against fake_nvidia.c: decoder_test.exe MODE. Exits with 1 on any difference.
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include "probes.h"
#include "screensharing_av.h"

#define IMPORT(name) __typeof__(name) *p_##name = (void *)GetProcAddress(library, #name)

static HRESULT WINAPI query_interface(void *self, REFIID iid, void **out) { *out = NULL; return E_NOINTERFACE; }
static ULONG WINAPI reference(void *self) { return 1; }
static HRESULT WINAPI not_implemented(void) { return E_NOTIMPL; }

static HMODULE library;
static int failures;

static int sample(const SSAVVideoFrame *frame, int plane, int x, int y) {
    const uint8_t *row = frame->planes[plane] + (size_t)y * frame->strides[plane];
    return frame->bit_depth > 8 ? ((const uint16_t *)row)[x] >> frame->sample_shift : row[x];
}

static void check(const char *name, const uint8_t *sets, int sets_size, const uint8_t *data, int size,
                  int require_hardware, int expected_status, int expected_decoder, int expected_depth) {
    IMPORT(ssav_video_decoder_create);
    IMPORT(ssav_video_decoder_decode);
    IMPORT(ssav_video_decoder_destroy);
    // A D3D11 device without video support is enough: NVDEC does not use it.
    void *methods[128];
    for (int i = 0; i < 128; i++) methods[i] = not_implemented;
    methods[0] = query_interface;
    methods[1] = methods[2] = reference;
    void *device[1] = {methods};

    SSAVVideoDecoder *decoder;
    SSAVVideoFrame frame = {0};
    int status = p_ssav_video_decoder_create(SSAV_CODEC_HEVC, device, require_hardware, sets, sets_size, &decoder);
    if (status == SSAV_OK) status = p_ssav_video_decoder_decode(decoder, data, size, &frame);
    int ok = status == expected_status;
    int wrong = 0;
    if (ok && status == SSAV_OK) {
        ok = frame.decoder == expected_decoder && frame.bit_depth == expected_depth;
        for (int plane = 0; ok && expected_decoder == SSAV_DECODER_NVDEC && plane < 3; plane++)
            for (int y = 0; y < frame.height; y++)
                for (int x = 0; x < frame.width; x++)
                    wrong += sample(&frame, plane, x, y) != ((plane * 50 + x + y * 3) & ((1 << frame.bit_depth) - 1));
        ok = ok && wrong == 0;
    }
    printf("%s %-28s status=%d decoder=%d depth=%d shift=%d wrong=%d\n", ok ? "ok  " : "FAIL", name, status,
           frame.decoder, frame.bit_depth, frame.sample_shift, wrong);
    failures += !ok;
    if (decoder != NULL) p_ssav_video_decoder_destroy(decoder);
}

#define CHECK(name, probe, ...) check(name, probe##ParameterSets, sizeof(probe##ParameterSets), probe##Frame, sizeof(probe##Frame), __VA_ARGS__)

int main(int argc, char **argv) {
    const char *mode = argc > 1 ? argv[1] : "ok";
    SetEnvironmentVariableA("FAKE_NV", mode);
    library = LoadLibraryA("screensharing_av.dll");
    if (library == NULL) { printf("cannot load screensharing_av.dll: %lu\n", GetLastError()); return 1; }
    printf("-- %s\n", mode);
    CHECK("4:2:0 stays off NVDEC", Main, 0, SSAV_OK, SSAV_DECODER_SOFTWARE, 8);
    if (!strcmp(mode, "ok")) {
        // Twice, because the second decoder reuses the CUDA device.
        for (int i = 0; i < 2; i++) {
            CHECK("4:4:4 8-bit", FullChroma, 1, SSAV_OK, SSAV_DECODER_NVDEC, 8);
            CHECK("4:4:4 10-bit", Hdr, 1, SSAV_OK, SSAV_DECODER_NVDEC, 10);
        }
    } else if (!strcmp(mode, "copyfail")) {
        CHECK("4:4:4 lost copy is reported", FullChroma, 1, SSAV_ERR_DECODE_FAILED, 0, 0);
    } else {
        int hardware_error = !strcmp(mode, "decodefail") ? SSAV_ERR_DECODE_FAILED : SSAV_ERR_HARDWARE_UNAVAILABLE;
        CHECK("4:4:4 hardware refused", FullChroma, 1, hardware_error, 0, 0);
        CHECK("4:4:4 8-bit on the CPU", FullChroma, 0, SSAV_OK, SSAV_DECODER_SOFTWARE, 8);
        CHECK("4:4:4 10-bit on the CPU", Hdr, 0, SSAV_OK, SSAV_DECODER_SOFTWARE, 10);
    }
    return failures != 0;
}
