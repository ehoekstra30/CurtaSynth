/* Thin shim over miniaudio: open a float32 playback device and forward its
 * callback into managed code (all DSP happens in C#), and decode audio files
 * (WAV / FLAC / MP3) for the sample library. */
#define MA_NO_ENCODING
#define MA_NO_GENERATION
#define MA_NO_RESOURCE_MANAGER
#define MA_NO_NODE_GRAPH
#define MA_NO_ENGINE
#include "../miniaudio/miniaudio.c"

#include <stdlib.h>

#if defined(_WIN32)
#define CA_EXPORT __declspec(dllexport)
#else
#define CA_EXPORT __attribute__((visibility("default")))
#endif

typedef void (*ca_render_fn)(float* out, unsigned int frames, unsigned int channels, void* user);

typedef struct {
    ma_device device;
    ca_render_fn render;
    void* user;
} ca_device;

static void ca_data_callback(ma_device* d, void* out, const void* in, ma_uint32 frames)
{
    (void)in;
    ca_device* ca = (ca_device*)d->pUserData;
    ca->render((float*)out, frames, d->playback.channels, ca->user);
}

/* Returns NULL on failure. *actual_rate / *actual_period receive what the device gave us. */
CA_EXPORT ca_device* ca_open(unsigned int sample_rate, unsigned int channels, unsigned int period_frames,
                             ca_render_fn render, void* user,
                             unsigned int* actual_rate, unsigned int* actual_period)
{
    ca_device* ca = (ca_device*)calloc(1, sizeof(ca_device));
    if (ca == NULL) return NULL;
    ca->render = render;
    ca->user = user;

    ma_device_config cfg = ma_device_config_init(ma_device_type_playback);
    cfg.playback.format = ma_format_f32;
    cfg.playback.channels = channels;
    cfg.sampleRate = sample_rate;
    cfg.periodSizeInFrames = period_frames;
    cfg.performanceProfile = ma_performance_profile_low_latency;
    cfg.noPreSilencedOutputBuffer = MA_TRUE; /* managed side always fills the buffer */
    cfg.dataCallback = ca_data_callback;
    cfg.pUserData = ca;

    if (ma_device_init(NULL, &cfg, &ca->device) != MA_SUCCESS) {
        free(ca);
        return NULL;
    }
    if (actual_rate) *actual_rate = ca->device.sampleRate;
    if (actual_period) *actual_period = ca->device.playback.internalPeriodSizeInFrames;
    return ca;
}

CA_EXPORT int ca_start(ca_device* ca) { return ma_device_start(&ca->device) == MA_SUCCESS ? 0 : -1; }
CA_EXPORT int ca_stop(ca_device* ca)  { return ma_device_stop(&ca->device) == MA_SUCCESS ? 0 : -1; }

CA_EXPORT void ca_close(ca_device* ca)
{
    if (ca == NULL) return;
    ma_device_uninit(&ca->device);
    free(ca);
}

/* Decodes a whole file to interleaved float32 at its native channel count and rate.
 * Returns NULL on failure; free the result with ca_free. */
CA_EXPORT float* ca_decode_file(const char* path, unsigned int* channels, unsigned int* rate, unsigned long long* frames)
{
    ma_decoder_config cfg = ma_decoder_config_init(ma_format_f32, 0, 0);
    ma_uint64 count = 0;
    void* pcm = NULL;
    if (ma_decode_file(path, &cfg, &count, &pcm) != MA_SUCCESS) return NULL;
    *channels = cfg.channels;
    *rate = cfg.sampleRate;
    *frames = count;
    return (float*)pcm;
}

CA_EXPORT void ca_free(void* p) { ma_free(p, NULL); }
