// Offline DSP boundary only. No game code, assets, or runtime event VM.
#include <cstdint>
#include <algorithm>
#include "spu.h"
extern "C" {
void* xeno_audio_create() {
    static machine_config config;
    auto* device = new spu_device(config, "install", nullptr, 33868800);
    device->device_start();
    device->device_reset();
    return device;
}
void xeno_audio_destroy(void* handle) {
    auto* device = static_cast<spu_device*>(handle);
    device->device_stop();
    delete device;
}
void xeno_audio_write(void* handle, int index, int value) {
    static_cast<spu_device*>(handle)->write(index, value);
}
int xeno_audio_read(void* handle, int index) {
    return static_cast<spu_device*>(handle)->read(index);
}
void xeno_audio_samples(void* handle, int16_t* output, int frames) {
    static_cast<spu_device*>(handle)->generate(output, frames * 4);
}
void xeno_audio_upload(void* handle, const uint8_t* data, int bytes, int address) {
    auto* device = static_cast<spu_device*>(handle);
    device->write(0x1a6 / 2, address / 8);
    device->dma_write(reinterpret_cast<uint32_t*>(const_cast<uint8_t*>(data)), 0, bytes / 4);
}
}
