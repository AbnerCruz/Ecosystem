#include "frame.h"
#include <stdbool.h>
#include <stdatomic.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#if defined(__ANDROID__)
#include <android/log.h>
#include <android/native_window.h>
#define REPORT(level, ...) __android_log_print(level, "LunetGraphics", __VA_ARGS__)
#else
#include <stdio.h>
#define REPORT(level, ...) do { fprintf(stderr, __VA_ARGS__); fputc('\n', stderr); } while (0)
#endif

struct LunetSurface {
    WGPUInstance instance;
    atomic_uint references;
    void *window;
    WGPUSurface surface;
    WGPUAdapter adapter;
    WGPUDevice device;
    WGPUQueue queue;
    WGPUTextureFormat format;
    WGPUCompositeAlphaMode alpha;
    WGPUTexture image;
    WGPUTextureView view;
    uint32_t width, height, max_texture_2d, uniform_alignment;
    FrameCommands *frame;
    atomic_bool faulted;
    bool configured;
};

static void adapter_ready(WGPURequestAdapterStatus status, WGPUAdapter adapter,
                          WGPUStringView message, void *output, void *unused) {
    (void)unused;
    if (status == WGPURequestAdapterStatus_Success) *(WGPUAdapter *)output = adapter;
    else if (message.data) REPORT(ANDROID_LOG_ERROR, "adapter: %.*s", (int)message.length, message.data);
}

static void device_ready(WGPURequestDeviceStatus status, WGPUDevice device,
                         WGPUStringView message, void *output, void *unused) {
    (void)unused;
    if (status == WGPURequestDeviceStatus_Success) *(WGPUDevice *)output = device;
    else if (message.data) REPORT(ANDROID_LOG_ERROR, "device: %.*s", (int)message.length, message.data);
}

static void device_lost(WGPUDevice const *device, WGPUDeviceLostReason reason,
                        WGPUStringView message, void *output, void *unused) {
    (void)device;
    (void)unused;
    if (reason == WGPUDeviceLostReason_Destroyed) return;
    LunetSurface *surface = output;
    atomic_store(&surface->faulted, true);
    if (message.data) REPORT(ANDROID_LOG_ERROR, "device lost: %.*s", (int)message.length, message.data);
}

static void device_error(WGPUDevice const *device, WGPUErrorType type,
                         WGPUStringView message, void *output, void *unused) {
    (void)device;
    (void)type;
    (void)unused;
    LunetSurface *surface = output;
    atomic_store(&surface->faulted, true);
    if (message.data) REPORT(ANDROID_LOG_ERROR, "device error: %.*s", (int)message.length, message.data);
}

static void release_image(LunetSurface *surface) {
    if (surface->view) wgpuTextureViewRelease(surface->view);
    if (surface->image) wgpuTextureRelease(surface->image);
    surface->view = NULL;
    surface->image = NULL;
}

void lunet_surface_close(LunetSurface *surface) {
    if (!surface || atomic_fetch_sub(&surface->references, 1) != 1) return;
    lunet_frame_free(surface->frame);
    release_image(surface);
    if (surface->configured) wgpuSurfaceUnconfigure(surface->surface);
    if (surface->queue) wgpuQueueRelease(surface->queue);
    if (surface->device) wgpuDeviceRelease(surface->device);
    if (surface->adapter) wgpuAdapterRelease(surface->adapter);
    if (surface->surface) wgpuSurfaceRelease(surface->surface);
    if (surface->instance) wgpuInstanceRelease(surface->instance);
#if defined(__ANDROID__)
    if (surface->window) ANativeWindow_release(surface->window);
#endif
    free(surface);
}

static bool choose_format(LunetSurface *surface) {
    WGPUSurfaceCapabilities caps = WGPU_SURFACE_CAPABILITIES_INIT;
    if (wgpuSurfaceGetCapabilities(surface->surface, surface->adapter, &caps) != WGPUStatus_Success)
        return false;
    if (caps.alphaModeCount && caps.usages & WGPUTextureUsage_RenderAttachment) {
        surface->alpha = caps.alphaModes[0];
        for (size_t i = 0; i < caps.formatCount; i++) {
            // Sprite colors and uploaded RGBA bytes have historically been used without an sRGB transform.
            if (caps.formats[i] == WGPUTextureFormat_RGBA8Unorm || caps.formats[i] == WGPUTextureFormat_BGRA8Unorm) {
                surface->format = caps.formats[i];
                break;
            }
        }
    }
    wgpuSurfaceCapabilitiesFreeMembers(caps);
    return surface->format != WGPUTextureFormat_Undefined;
}

LunetSurface *lunet_surface_open(void *native_window) {
    LunetSurface *surface = calloc(1, sizeof(*surface));
    if (!surface) return NULL;
    atomic_init(&surface->faulted, false);
    atomic_init(&surface->references, 1);
    surface->instance = wgpuCreateInstance(NULL);
    if (!surface->instance) goto fail;
#if defined(__ANDROID__)
    if (native_window) {
        ANativeWindow_acquire(native_window);
        surface->window = native_window;
        WGPUSurfaceSourceAndroidNativeWindow source = WGPU_SURFACE_SOURCE_ANDROID_NATIVE_WINDOW_INIT;
        WGPUSurfaceDescriptor descriptor = WGPU_SURFACE_DESCRIPTOR_INIT;
        source.window = native_window;
        descriptor.nextInChain = &source.chain;
        surface->surface = wgpuInstanceCreateSurface(surface->instance, &descriptor);
        if (!surface->surface) goto fail;
    }
#else
    if (native_window) goto fail;
#endif
    WGPURequestAdapterOptions options = WGPU_REQUEST_ADAPTER_OPTIONS_INIT;
    options.compatibleSurface = surface->surface;
#if defined(__ANDROID__)
    options.backendType = WGPUBackendType_Vulkan;
#endif
    // The pinned C implementation invokes these two callbacks inline.
    wgpuInstanceRequestAdapter(surface->instance, &options, (WGPURequestAdapterCallbackInfo) {
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = adapter_ready, .userdata1 = &surface->adapter,
    });
    if (!surface->adapter) goto fail;
    if (surface->surface && !choose_format(surface)) goto fail;
    WGPUDeviceDescriptor descriptor = WGPU_DEVICE_DESCRIPTOR_INIT;
    descriptor.deviceLostCallbackInfo = (WGPUDeviceLostCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = device_lost, .userdata1 = surface,
    };
    descriptor.uncapturedErrorCallbackInfo = (WGPUUncapturedErrorCallbackInfo){
        .callback = device_error, .userdata1 = surface,
    };
    wgpuAdapterRequestDevice(surface->adapter, &descriptor, (WGPURequestDeviceCallbackInfo) {
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = device_ready, .userdata1 = &surface->device,
    });
    if (!surface->device) goto fail;
    WGPULimits limits = WGPU_LIMITS_INIT;
    if (wgpuDeviceGetLimits(surface->device, &limits) != WGPUStatus_Success) goto fail;
    surface->max_texture_2d = limits.maxTextureDimension2D;
    surface->uniform_alignment = limits.minUniformBufferOffsetAlignment;
    surface->queue = wgpuDeviceGetQueue(surface->device);
    surface->frame = lunet_frame_new(surface);
    if (!surface->frame) goto fail;
    return surface;
fail:
    lunet_surface_close(surface);
    return NULL;
}

int lunet_surface_faulted(const LunetSurface *surface) { return atomic_load(&surface->faulted); }
uint32_t lunet_surface_max_texture_2d(const LunetSurface *surface) { return surface->max_texture_2d; }

WGPUDevice lunet_surface_device(const LunetSurface *surface) { return surface->device; }
WGPUQueue lunet_surface_queue(const LunetSurface *surface) { return surface->queue; }
WGPUTextureFormat lunet_surface_format(const LunetSurface *surface) { return surface->format; }
WGPUTextureView lunet_surface_view(const LunetSurface *surface) { return surface->view; }

// 1: drawable, 0: skip, -1: recreate surface, -2: fatal.
int lunet_surface_begin(LunetSurface *surface, uint32_t width, uint32_t height) {
    if (!surface->surface || surface->image || lunet_surface_faulted(surface) ||
        width > surface->max_texture_2d || height > surface->max_texture_2d) return -2;
    if (!width || !height) return 0;
    if (!surface->configured || width != surface->width || height != surface->height) {
        WGPUSurfaceConfiguration config = WGPU_SURFACE_CONFIGURATION_INIT;
        config.device = surface->device;
        config.format = surface->format;
        config.usage = WGPUTextureUsage_RenderAttachment;
        config.width = width;
        config.height = height;
        config.alphaMode = surface->alpha;
        config.presentMode = WGPUPresentMode_Fifo;
        wgpuSurfaceConfigure(surface->surface, &config);
        surface->configured = true;
        surface->width = width;
        surface->height = height;
    }
    wgpuInstanceProcessEvents(surface->instance);
    WGPUSurfaceTexture image = WGPU_SURFACE_TEXTURE_INIT;
    wgpuSurfaceGetCurrentTexture(surface->surface, &image);
    surface->image = image.texture;
    // Reconfigure after releasing a suboptimal image, before acquiring another.
    if (image.status == WGPUSurfaceGetCurrentTextureStatus_SuccessSuboptimal) surface->width = 0;
    switch ((uint32_t)image.status) {
        case WGPUSurfaceGetCurrentTextureStatus_SuccessSuboptimal:
        case WGPUSurfaceGetCurrentTextureStatus_SuccessOptimal:
            if (!surface->image) return -2;
            surface->view = wgpuTextureCreateView(surface->image, NULL);
            return surface->view ? 1 : -2;
        case WGPUSurfaceGetCurrentTextureStatus_Outdated:
            surface->width = 0;
            release_image(surface);
            return 0;
        case WGPUSurfaceGetCurrentTextureStatus_Occluded:
        case WGPUSurfaceGetCurrentTextureStatus_Timeout:
            release_image(surface);
            return 0;
        case WGPUSurfaceGetCurrentTextureStatus_Lost:
            release_image(surface);
            return -1;
        default:
            release_image(surface);
            return -2;
    }
}

int lunet_surface_end(LunetSurface *surface, int present) {
    if (!surface->image) return -2;
    WGPUStatus status = present ? wgpuSurfacePresent(surface->surface) : WGPUStatus_Success;
    release_image(surface);
    return status == WGPUStatus_Success ? 0 : -2;
}

void lunet_surface_retain(LunetSurface *surface) { atomic_fetch_add(&surface->references, 1); }

typedef struct {
    char *message;
    size_t capacity;
    bool success;
} ShaderValidation;

static void shader_checked(WGPUPopErrorScopeStatus status, WGPUErrorType type, WGPUStringView message,
                           void *output, void *unused) {
    (void)unused;
    ShaderValidation *result = output;
    result->success = status == WGPUPopErrorScopeStatus_Success && type == WGPUErrorType_NoError;
    if (!result->success && message.data && result->capacity) {
        size_t count = message.length < result->capacity - 1 ? message.length : result->capacity - 1;
        memcpy(result->message, message.data, count);
        result->message[count] = '\0';
    }
}

int lunet_pop_validation(WGPUDevice device, char *error, size_t capacity) {
    ShaderValidation result = {.message = error, .capacity = capacity};
    // wgpu-native v29.0.1.1 resolves this scope inline.
    wgpuDevicePopErrorScope(device, (WGPUPopErrorScopeCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = shader_checked, .userdata1 = &result,
    });
    return result.success;
}

void lunet_surface_adapter(LunetSurface *surface, char *name, size_t capacity, int *acceleration, uint32_t *texture_size) {
    *acceleration = 0;
    *texture_size = surface->max_texture_2d;
    if (capacity) name[0] = 0;
    WGPUAdapterInfo info = WGPU_ADAPTER_INFO_INIT;
    if (wgpuAdapterGetInfo(surface->adapter, &info) != WGPUStatus_Success) return;
    if (info.adapterType == WGPUAdapterType_CPU) *acceleration = 2;
    else if (info.adapterType == WGPUAdapterType_DiscreteGPU || info.adapterType == WGPUAdapterType_IntegratedGPU)
        *acceleration = 1;
    const WGPUStringView label = info.device.length ? info.device : info.description;
    if (capacity && label.data) {
        size_t copy = label.length < capacity - 1 ? label.length : capacity - 1;
        memcpy(name, label.data, copy);
        name[copy] = 0;
    }
    wgpuAdapterInfoFreeMembers(info);
}

int lunet_surface_api_version(void) { return 2; }
FrameCommands *lunet_surface_commands(LunetSurface *surface) { return surface->frame; }
uint32_t lunet_surface_uniform_alignment(LunetSurface *surface) { return surface->uniform_alignment; }
void lunet_commands_begin(LunetSurface *surface) { lunet_frame_open(surface->frame); }
int lunet_commands_end(LunetSurface *surface, int submit) {
    if (submit) return lunet_frame_flush(surface->frame);
    lunet_frame_finish(surface->frame, 0);
    return 1;
}
void lunet_commands_stats(LunetSurface *surface, uint32_t *passes, uint32_t *submits, uint64_t *bytes) {
    lunet_frame_stats(surface->frame, passes, submits, bytes);
}
