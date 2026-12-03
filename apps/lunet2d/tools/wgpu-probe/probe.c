#include <webgpu/wgpu.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(__ANDROID__)
#include <android/log.h>
#define LOG(...) __android_log_print(ANDROID_LOG_INFO, "LunetWgpu", __VA_ARGS__)
#else
#define LOG(...) do { fprintf(stderr, __VA_ARGS__); fputc('\n', stderr); } while (0)
#endif

static const char scene[] =
    "@group(0) @binding(0) var tex: texture_2d<f32>;\n"
    "struct Out { @builtin(position) position: vec4f, @location(0) @interpolate(flat) layer: u32 };\n"
    "@vertex fn vs(@builtin(vertex_index) index: u32) -> Out {\n"
    "  let xy = array(vec2f(-0.6,-0.6), vec2f(0.6,-0.6), vec2f(-0.6,0.6),\n"
    "                 vec2f(-0.6,0.6), vec2f(0.6,-0.6), vec2f(0.6,0.6));\n"
    "  let layer = index / 6u;\n"
    "  return Out(vec4f(xy[index % 6u], select(0.25, 0.75, layer == 1u), 1), layer);\n"
    "}\n"
    "@fragment fn fs(in: Out) -> @location(0) vec4f {\n"
    "  return textureLoad(tex, vec2i(i32(in.layer), 0), 0);\n"
    "}\n";

typedef struct {
    WGPUInstance instance;
    WGPUSurface surface;
    WGPUAdapter adapter;
    WGPUDevice device;
    WGPUQueue queue;
    WGPUTexture texture;
    WGPUTextureView texture_view;
    WGPUShaderModule shader;
    WGPUTextureFormat surface_format;
    WGPUCompositeAlphaMode alpha;
    bool surface_configured;
} Probe;

typedef struct {
    WGPUPopErrorScopeStatus status;
    WGPUErrorType type;
    bool has_location;
} Validation;

static void adapter_ready(WGPURequestAdapterStatus status, WGPUAdapter adapter,
                          WGPUStringView message, void *output, void *unused) {
    (void)unused;
    if (status == WGPURequestAdapterStatus_Success)
        *(WGPUAdapter *)output = adapter;
    else
        LOG("adapter: %.*s", (int)message.length, message.data);
}

static void device_ready(WGPURequestDeviceStatus status, WGPUDevice device,
                         WGPUStringView message, void *output, void *unused) {
    (void)unused;
    if (status == WGPURequestDeviceStatus_Success)
        *(WGPUDevice *)output = device;
    else
        LOG("device: %.*s", (int)message.length, message.data);
}

static void error_ready(WGPUPopErrorScopeStatus status, WGPUErrorType type,
                        WGPUStringView message, void *output, void *unused) {
    (void)unused;
    Validation *result = output;
    result->status = status;
    result->type = type;
    if (type != WGPUErrorType_NoError && message.data) {
        LOG("validation: %.*s", (int)message.length, message.data);
        for (size_t i = 0; i + 5 <= message.length; i++)
            if (memcmp(message.data + i, "wgsl:", 5) == 0) result->has_location = true;
    }
}

static Validation pop_error_scope(WGPUDevice device) {
    // This pinned wgpu-native version resolves PopErrorScope inline.
    Validation result = {0};
    wgpuDevicePopErrorScope(device, (WGPUPopErrorScopeCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = error_ready, .userdata1 = &result,
    });
    return result;
}

static WGPUShaderModule shader(WGPUDevice device, const char *source, bool invalid) {
    WGPUShaderSourceWGSL wgsl = WGPU_SHADER_SOURCE_WGSL_INIT;
    wgsl.code = (WGPUStringView){source, strlen(source)};
    WGPUShaderModuleDescriptor desc = WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    desc.nextInChain = &wgsl.chain;
    wgpuDevicePushErrorScope(device, WGPUErrorFilter_Validation);
    WGPUShaderModule module = wgpuDeviceCreateShaderModule(device, &desc);
    Validation result = pop_error_scope(device);
    if (result.status != WGPUPopErrorScopeStatus_Success ||
        result.type != (invalid ? WGPUErrorType_Validation : WGPUErrorType_NoError) ||
        (invalid && !result.has_location)) {
        if (module) wgpuShaderModuleRelease(module);
        return NULL;
    }
    return module;
}

static WGPUTexture texture(WGPUDevice device, uint32_t width, uint32_t height,
                           WGPUTextureFormat format, WGPUTextureUsage usage) {
    WGPUTextureDescriptor desc = WGPU_TEXTURE_DESCRIPTOR_INIT;
    desc.dimension = WGPUTextureDimension_2D;
    desc.format = format;
    desc.size = (WGPUExtent3D){width, height, 1};
    desc.usage = usage;
    return wgpuDeviceCreateTexture(device, &desc);
}

static bool open_probe(Probe *p, void *native_window) {
    p->instance = wgpuCreateInstance(NULL);
    if (!p->instance) return false;

#if defined(__ANDROID__)
    if (native_window) {
        WGPUSurfaceSourceAndroidNativeWindow source = WGPU_SURFACE_SOURCE_ANDROID_NATIVE_WINDOW_INIT;
        source.window = native_window;
        WGPUSurfaceDescriptor desc = WGPU_SURFACE_DESCRIPTOR_INIT;
        desc.nextInChain = &source.chain;
        p->surface = wgpuInstanceCreateSurface(p->instance, &desc);
        if (!p->surface) return false;
    }
#else
    (void)native_window;
#endif

    WGPURequestAdapterOptions options = WGPU_REQUEST_ADAPTER_OPTIONS_INIT;
    options.backendType = WGPUBackendType_Vulkan;
    options.compatibleSurface = p->surface;
    // RequestAdapter and RequestDevice call the callbacks inline in v29.0.1.1.
    wgpuInstanceRequestAdapter(p->instance, &options, (WGPURequestAdapterCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = adapter_ready, .userdata1 = &p->adapter,
    });
    if (!p->adapter) return false;
    WGPUAdapterInfo info = WGPU_ADAPTER_INFO_INIT;
    if (wgpuAdapterGetInfo(p->adapter, &info) != WGPUStatus_Success) return false;
    LOG("adapter=%.*s backend=%u type=%u native=%#x", (int)info.device.length, info.device.data,
        info.backendType, info.adapterType, wgpuGetVersion());
    wgpuAdapterInfoFreeMembers(info);

    wgpuAdapterRequestDevice(p->adapter, NULL, (WGPURequestDeviceCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = device_ready, .userdata1 = &p->device,
    });
    if (!p->device) return false;
    p->queue = wgpuDeviceGetQueue(p->device);
    WGPUShaderModule invalid = shader(p->device, "@fragment fn broken() { let x = ; }", true);
    if (!invalid) return false;
    wgpuShaderModuleRelease(invalid);
    p->shader = shader(p->device, scene, false);
    if (!p->shader) return false;

    p->texture = texture(p->device, 2, 1, WGPUTextureFormat_RGBA8Unorm,
                         WGPUTextureUsage_TextureBinding | WGPUTextureUsage_CopyDst);
    p->texture_view = wgpuTextureCreateView(p->texture, NULL);
    static const uint8_t pixels[] = {255, 0, 0, 255, 0, 255, 0, 255};
    wgpuQueueWriteTexture(p->queue,
        &(const WGPUTexelCopyTextureInfo){.texture = p->texture, .aspect = WGPUTextureAspect_All},
        pixels, sizeof(pixels),
        &(const WGPUTexelCopyBufferLayout){.bytesPerRow = 8, .rowsPerImage = 1},
        &(const WGPUExtent3D){2, 1, 1});

    if (p->surface) {
        WGPUSurfaceCapabilities caps = WGPU_SURFACE_CAPABILITIES_INIT;
        WGPUStatus status = wgpuSurfaceGetCapabilities(p->surface, p->adapter, &caps);
        if (status == WGPUStatus_Success && caps.formatCount && caps.alphaModeCount) {
            p->surface_format = caps.formats[0];
            p->alpha = caps.alphaModes[0];
        }
        wgpuSurfaceCapabilitiesFreeMembers(caps);
        if (p->surface_format == WGPUTextureFormat_Undefined) return false;
    }
    return true;
}

static void close_probe(Probe *p) {
    if (p->surface_configured) wgpuSurfaceUnconfigure(p->surface);
    if (p->shader) wgpuShaderModuleRelease(p->shader);
    if (p->texture_view) wgpuTextureViewRelease(p->texture_view);
    if (p->texture) wgpuTextureRelease(p->texture);
    if (p->queue) wgpuQueueRelease(p->queue);
    if (p->device) wgpuDeviceRelease(p->device);
    if (p->adapter) wgpuAdapterRelease(p->adapter);
    if (p->surface) wgpuSurfaceRelease(p->surface);
    if (p->instance) wgpuInstanceRelease(p->instance);
}

static bool encode_scene(Probe *p, WGPUCommandEncoder encoder, WGPUTextureView color_view,
                         WGPUTextureFormat format, uint32_t width, uint32_t height) {
    wgpuDevicePushErrorScope(p->device, WGPUErrorFilter_Validation);
    WGPUColorTargetState target = WGPU_COLOR_TARGET_STATE_INIT;
    target.format = format;
    WGPUFragmentState fragment = WGPU_FRAGMENT_STATE_INIT;
    fragment.module = p->shader;
    fragment.entryPoint = (WGPUStringView){"fs", 2};
    fragment.targetCount = 1;
    fragment.targets = &target;
    WGPUDepthStencilState depth = WGPU_DEPTH_STENCIL_STATE_INIT;
    depth.format = WGPUTextureFormat_Depth24Plus;
    depth.depthWriteEnabled = WGPUOptionalBool_True;
    depth.depthCompare = WGPUCompareFunction_Less;
    WGPURenderPipelineDescriptor pipeline_desc = WGPU_RENDER_PIPELINE_DESCRIPTOR_INIT;
    pipeline_desc.vertex.module = p->shader;
    pipeline_desc.vertex.entryPoint = (WGPUStringView){"vs", 2};
    pipeline_desc.fragment = &fragment;
    pipeline_desc.depthStencil = &depth;
    WGPURenderPipeline pipeline = wgpuDeviceCreateRenderPipeline(p->device, &pipeline_desc);
    Validation result = pop_error_scope(p->device);
    if (!pipeline || result.type != WGPUErrorType_NoError) {
        if (pipeline) wgpuRenderPipelineRelease(pipeline);
        return false;
    }

    wgpuDevicePushErrorScope(p->device, WGPUErrorFilter_Validation);
    WGPUBindGroupLayout group_layout = wgpuRenderPipelineGetBindGroupLayout(pipeline, 0);
    WGPUBindGroupEntry entry = WGPU_BIND_GROUP_ENTRY_INIT;
    entry.binding = 0;
    entry.textureView = p->texture_view;
    WGPUBindGroup group = wgpuDeviceCreateBindGroup(p->device, &(const WGPUBindGroupDescriptor){
        .layout = group_layout, .entryCount = 1, .entries = &entry,
    });
    WGPUTexture depth_texture = texture(p->device, width, height, depth.format, WGPUTextureUsage_RenderAttachment);
    WGPUTextureView depth_view = wgpuTextureCreateView(depth_texture, NULL);
    WGPURenderPassColorAttachment color = WGPU_RENDER_PASS_COLOR_ATTACHMENT_INIT;
    color.view = color_view;
    color.loadOp = WGPULoadOp_Clear;
    color.storeOp = WGPUStoreOp_Store;
    color.clearValue = (WGPUColor){0, 0, 1, 1};
    WGPURenderPassDepthStencilAttachment depth_attachment = WGPU_RENDER_PASS_DEPTH_STENCIL_ATTACHMENT_INIT;
    depth_attachment.view = depth_view;
    depth_attachment.depthLoadOp = WGPULoadOp_Clear;
    depth_attachment.depthStoreOp = WGPUStoreOp_Discard;
    depth_attachment.depthClearValue = 1;
    WGPURenderPassDescriptor pass_desc = WGPU_RENDER_PASS_DESCRIPTOR_INIT;
    pass_desc.colorAttachmentCount = 1;
    pass_desc.colorAttachments = &color;
    pass_desc.depthStencilAttachment = &depth_attachment;
    WGPURenderPassEncoder pass = wgpuCommandEncoderBeginRenderPass(encoder, &pass_desc);
    wgpuRenderPassEncoderSetPipeline(pass, pipeline);
    wgpuRenderPassEncoderSetBindGroup(pass, 0, group, 0, NULL);
    wgpuRenderPassEncoderDraw(pass, 6, 1, 0, 0);
    wgpuRenderPassEncoderDraw(pass, 6, 1, 6, 0);
    wgpuRenderPassEncoderEnd(pass);
    wgpuRenderPassEncoderRelease(pass);
    wgpuTextureViewRelease(depth_view);
    wgpuTextureRelease(depth_texture);
    wgpuBindGroupRelease(group);
    wgpuBindGroupLayoutRelease(group_layout);
    wgpuRenderPipelineRelease(pipeline);
    return pop_error_scope(p->device).type == WGPUErrorType_NoError;
}

static bool submit(Probe *p, WGPUCommandEncoder encoder) {
    wgpuDevicePushErrorScope(p->device, WGPUErrorFilter_Validation);
    WGPUCommandBuffer commands = wgpuCommandEncoderFinish(encoder, NULL);
    if (commands) {
        wgpuQueueSubmit(p->queue, 1, &commands);
        wgpuCommandBufferRelease(commands);
    }
    return pop_error_scope(p->device).type == WGPUErrorType_NoError && commands != NULL;
}

static void buffer_ready(WGPUMapAsyncStatus status, WGPUStringView message,
                         void *output, void *unused) {
    (void)message;
    (void)unused;
    *(WGPUMapAsyncStatus *)output = status;
}

static bool verify_pixels(Probe *p) {
    enum { width = 64, height = 64, pitch = width * 4 };
    WGPUTextureFormat format = WGPUTextureFormat_RGBA8Unorm;
    WGPUTexture color = texture(p->device, width, height, format,
                                WGPUTextureUsage_RenderAttachment | WGPUTextureUsage_CopySrc);
    WGPUTextureView view = wgpuTextureCreateView(color, NULL);
    WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(p->device, NULL);
    WGPUBuffer readback = wgpuDeviceCreateBuffer(p->device, &(const WGPUBufferDescriptor){
        .usage = WGPUBufferUsage_MapRead | WGPUBufferUsage_CopyDst, .size = height * pitch,
    });
    bool ok = false;
    if (encode_scene(p, encoder, view, format, width, height)) {
        wgpuCommandEncoderCopyTextureToBuffer(encoder,
            &(const WGPUTexelCopyTextureInfo){.texture = color, .aspect = WGPUTextureAspect_All},
            &(const WGPUTexelCopyBufferInfo){.buffer = readback, .layout = {.bytesPerRow = pitch, .rowsPerImage = height}},
            &(const WGPUExtent3D){width, height, 1});
        if (submit(p, encoder)) {
            WGPUMapAsyncStatus status = 0;
            wgpuBufferMapAsync(readback, WGPUMapMode_Read, 0, height * pitch, (WGPUBufferMapCallbackInfo){
                .mode = WGPUCallbackMode_AllowSpontaneous, .callback = buffer_ready, .userdata1 = &status,
            });
            wgpuDevicePoll(p->device, true, NULL); // A one-shot readback in a bounded test process.
            if (status == WGPUMapAsyncStatus_Success) {
                const uint8_t *bytes = wgpuBufferGetConstMappedRange(readback, 0, height * pitch);
                const uint8_t red[] = {255, 0, 0, 255}, blue[] = {0, 0, 255, 255};
                ok = bytes && memcmp(bytes, blue, 4) == 0 &&
                    memcmp(bytes + 32 * pitch + 32 * 4, red, 4) == 0;
                wgpuBufferUnmap(readback);
            }
        }
    }

    wgpuBufferRelease(readback);
    wgpuCommandEncoderRelease(encoder);
    wgpuTextureViewRelease(view);
    wgpuTextureRelease(color);
    LOG("offscreen_texture_depth=%s", ok ? "ok" : "failed");
    return ok;
}

static bool present_scene(Probe *p, uint32_t width, uint32_t height) {
    WGPUSurfaceConfiguration config = WGPU_SURFACE_CONFIGURATION_INIT;
    config.device = p->device;
    config.format = p->surface_format;
    config.usage = WGPUTextureUsage_RenderAttachment;
    config.width = width;
    config.height = height;
    config.alphaMode = p->alpha;
    config.presentMode = WGPUPresentMode_Fifo;
    wgpuSurfaceConfigure(p->surface, &config);
    p->surface_configured = true;
    WGPUSurfaceTexture image = WGPU_SURFACE_TEXTURE_INIT;
    wgpuSurfaceGetCurrentTexture(p->surface, &image);
    if (!image.texture) {
        LOG("surface_acquire=%u", image.status);
        return false;
    }
    WGPUTextureView view = wgpuTextureCreateView(image.texture, NULL);
    WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(p->device, NULL);
    bool ok = encode_scene(p, encoder, view, config.format, width, height) &&
        submit(p, encoder) && wgpuSurfacePresent(p->surface) == WGPUStatus_Success;
    wgpuCommandEncoderRelease(encoder);
    wgpuTextureViewRelease(view);
    wgpuTextureRelease(image.texture);
    LOG("surface_present=%s size=%ux%u", ok ? "ok" : "failed", width, height);
    return ok;
}

static void destroy_probe(Probe *p) {
    if (p->device) wgpuDevicePoll(p->device, true, NULL);
    close_probe(p);
    free(p);
}

void *lunet_wgpu_probe_open(void *native_window) {
    Probe *p = calloc(1, sizeof(*p));
    if (!p) return NULL;
    if (open_probe(p, native_window) && verify_pixels(p)) return p;
    destroy_probe(p);
    return NULL;
}

int lunet_wgpu_probe_present(void *session, uint32_t width, uint32_t height) {
    Probe *p = session;
    if (!p || !p->surface || !width || !height) return 1;
    if (!present_scene(p, width, height)) return 1;
    wgpuDevicePoll(p->device, true, NULL);
    return 0;
}

void lunet_wgpu_probe_close(void *session) {
    if (session) destroy_probe(session);
}

#if !defined(__ANDROID__)
int main(void) {
    void *probe = lunet_wgpu_probe_open(NULL);
    if (!probe) return 1;
    lunet_wgpu_probe_close(probe);
    return 0;
}
#endif
