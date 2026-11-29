#include "frame.h"
#include <stdatomic.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

typedef struct {
    WGPUComputePipeline pipeline;
    WGPUBindGroupLayout layout;
    uint32_t count;
} Compute;

typedef struct {
    LunetSurface *surface;
    WGPUBuffer buffer;
    uint64_t bytes;
    atomic_int status;
} Readback;

static WGPUBuffer allocate(LunetSurface *surface, uint64_t bytes, WGPUBufferUsage usage) {
    WGPUBufferDescriptor desc = WGPU_BUFFER_DESCRIPTOR_INIT;
    desc.size = bytes;
    desc.usage = usage;
    return wgpuDeviceCreateBuffer(lunet_surface_device(surface), &desc);
}

int lunet_compute_limits(LunetSurface *surface, uint64_t *bytes, uint32_t *bindings, uint32_t *groups) {
    WGPULimits limits = WGPU_LIMITS_INIT;
    if (wgpuDeviceGetLimits(lunet_surface_device(surface), &limits) != WGPUStatus_Success) return 0;
    *bytes = limits.maxBufferSize < limits.maxStorageBufferBindingSize ? limits.maxBufferSize : limits.maxStorageBufferBindingSize;
    *bindings = limits.maxStorageBuffersPerShaderStage;
    *groups = limits.maxComputeWorkgroupsPerDimension;
    return 1;
}

WGPUBuffer lunet_storage_open(LunetSurface *surface, uint32_t bytes) {
    if (lunet_surface_faulted(surface)) return NULL;
    WGPUBuffer buffer = allocate(surface, bytes, WGPUBufferUsage_Storage | WGPUBufferUsage_CopySrc | WGPUBufferUsage_CopyDst);
    if (!lunet_surface_faulted(surface)) return buffer;
    if (buffer) wgpuBufferRelease(buffer);
    return NULL;
}

void lunet_storage_close(WGPUBuffer buffer) { wgpuBufferRelease(buffer); }

int lunet_storage_write(LunetSurface *surface, WGPUBuffer buffer, uint32_t offset, const uint8_t *data, uint32_t bytes) {
    if (lunet_surface_faulted(surface)) return 0;
    wgpuQueueWriteBuffer(lunet_surface_queue(surface), buffer, offset, data, bytes);
    return !lunet_surface_faulted(surface);
}

void lunet_compute_close(Compute *compute) {
    if (!compute) return;
    if (compute->pipeline) wgpuComputePipelineRelease(compute->pipeline);
    if (compute->layout) wgpuBindGroupLayoutRelease(compute->layout);
    free(compute);
}

Compute *lunet_compute_open(LunetSurface *surface, const char *shader, const char *entry, const int *access, uint32_t count,
                             char *error, size_t capacity) {
    if (lunet_surface_faulted(surface)) return NULL;
    WGPUBindGroupLayoutEntry *bindings = calloc(count, sizeof(*bindings));
    Compute *compute = calloc(1, sizeof(*compute));
    if ((!bindings && count) || !compute) { free(bindings); free(compute); return NULL; }
    for (uint32_t i = 0; i < count; i++) {
        bindings[i] = (WGPUBindGroupLayoutEntry)WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT;
        bindings[i].visibility = WGPUShaderStage_Compute;
        bindings[i].binding = i;
        bindings[i].buffer.type = access[i] == 0 ? WGPUBufferBindingType_ReadOnlyStorage : WGPUBufferBindingType_Storage;
    }
    compute->count = count;
    WGPUDevice device = lunet_surface_device(surface);
    wgpuDevicePushErrorScope(device, WGPUErrorFilter_Validation);
    WGPUBindGroupLayoutDescriptor bind = WGPU_BIND_GROUP_LAYOUT_DESCRIPTOR_INIT;
    bind.entryCount = count;
    bind.entries = bindings;
    compute->layout = wgpuDeviceCreateBindGroupLayout(device, &bind);
    free(bindings);

    WGPUPipelineLayoutDescriptor layout = WGPU_PIPELINE_LAYOUT_DESCRIPTOR_INIT;
    layout.bindGroupLayoutCount = 1;
    layout.bindGroupLayouts = &compute->layout;
    WGPUPipelineLayout pipeline_layout = wgpuDeviceCreatePipelineLayout(device, &layout);
    WGPUShaderSourceWGSL wgsl = WGPU_SHADER_SOURCE_WGSL_INIT;
    wgsl.code = (WGPUStringView){shader, strlen(shader)};
    WGPUShaderModuleDescriptor descriptor = WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    descriptor.nextInChain = &wgsl.chain;
    WGPUShaderModule module = wgpuDeviceCreateShaderModule(device, &descriptor);
    WGPUComputePipelineDescriptor pipeline = WGPU_COMPUTE_PIPELINE_DESCRIPTOR_INIT;
    pipeline.layout = pipeline_layout;
    pipeline.compute.module = module;
    pipeline.compute.entryPoint = (WGPUStringView){entry, strlen(entry)};
    if (module && pipeline_layout) compute->pipeline = wgpuDeviceCreateComputePipeline(device, &pipeline);
    if (module) wgpuShaderModuleRelease(module);
    if (pipeline_layout) wgpuPipelineLayoutRelease(pipeline_layout);
    int valid = lunet_pop_validation(device, error, capacity);
    if (valid && compute->pipeline && !lunet_surface_faulted(surface)) return compute;
    lunet_compute_close(compute);
    return NULL;
}

int lunet_compute_dispatch(LunetSurface *surface, Compute *compute, const WGPUBuffer *buffers,
                            uint32_t x, uint32_t y, uint32_t z, char *error, size_t capacity) {
    if (!lunet_frame_flush(lunet_surface_commands(surface))) return 0;
    WGPUBindGroupEntry *entries = calloc(compute->count, sizeof(*entries));
    if (!entries && compute->count) return 0;
    for (uint32_t i = 0; i < compute->count; i++) {
        entries[i] = (WGPUBindGroupEntry)WGPU_BIND_GROUP_ENTRY_INIT;
        entries[i].binding = i;
        entries[i].buffer = buffers[i];
        entries[i].size = wgpuBufferGetSize(buffers[i]);
    }

    WGPUDevice device = lunet_surface_device(surface);
    wgpuDevicePushErrorScope(device, WGPUErrorFilter_Validation);
    WGPUBindGroupDescriptor descriptor = WGPU_BIND_GROUP_DESCRIPTOR_INIT;
    descriptor.layout = compute->layout;
    descriptor.entryCount = compute->count;
    descriptor.entries = entries;
    WGPUBindGroup group = wgpuDeviceCreateBindGroup(device, &descriptor);
    free(entries);
    WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(device, NULL);
    WGPUComputePassEncoder pass = wgpuCommandEncoderBeginComputePass(encoder, NULL);
    wgpuComputePassEncoderSetPipeline(pass, compute->pipeline);
    wgpuComputePassEncoderSetBindGroup(pass, 0, group, 0, NULL);
    wgpuComputePassEncoderDispatchWorkgroups(pass, x, y, z);
    wgpuComputePassEncoderEnd(pass);
    wgpuComputePassEncoderRelease(pass);
    if (group) wgpuBindGroupRelease(group);
    WGPUCommandBuffer commands = wgpuCommandEncoderFinish(encoder, NULL);
    wgpuCommandEncoderRelease(encoder);
    int ok = lunet_pop_validation(device, error, capacity) && commands && !lunet_surface_faulted(surface);
    if (ok) wgpuQueueSubmit(lunet_surface_queue(surface), 1, &commands);
    if (commands) wgpuCommandBufferRelease(commands);
    return ok;
}

static void release_readback(Readback *read) {
    wgpuBufferRelease(read->buffer);
    lunet_surface_close(read->surface);
    free(read);
}

static void read_ready(WGPUMapAsyncStatus status, WGPUStringView message, void *output, void *unused) {
    (void)message;
    (void)unused;
    Readback *read = output;
    atomic_store(&read->status, status == WGPUMapAsyncStatus_Success ? 1 : -1);
}

Readback *lunet_storage_read(LunetSurface *surface, WGPUBuffer buffer, uint32_t offset, uint32_t bytes) {
    if (!lunet_frame_flush(lunet_surface_commands(surface))) return NULL;
    Readback *read = calloc(1, sizeof(*read));
    if (!read) return NULL;
    read->buffer = allocate(surface, bytes, WGPUBufferUsage_MapRead | WGPUBufferUsage_CopyDst);
    read->surface = surface;
    read->bytes = bytes;
    atomic_init(&read->status, 0);
    lunet_surface_retain(surface);

    WGPUDevice device = lunet_surface_device(surface);
    WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(device, NULL);
    wgpuCommandEncoderCopyBufferToBuffer(encoder, buffer, offset, read->buffer, 0, bytes);
    WGPUCommandBuffer commands = wgpuCommandEncoderFinish(encoder, NULL);
    wgpuCommandEncoderRelease(encoder);
    if (!commands || lunet_surface_faulted(surface)) {
        if (commands) wgpuCommandBufferRelease(commands);
        release_readback(read);
        return NULL;
    }
    wgpuQueueSubmit(lunet_surface_queue(surface), 1, &commands);
    wgpuCommandBufferRelease(commands);
    wgpuBufferMapAsync(read->buffer, WGPUMapMode_Read, 0, bytes, (WGPUBufferMapCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = read_ready, .userdata1 = read,
    });
    return read;
}

int lunet_readback_copy(Readback *read, uint8_t *destination) {
    wgpuDevicePoll(lunet_surface_device(read->surface), false, NULL);
    int status = atomic_load(&read->status);
    if (status != 1) return status;
    const void *bytes = wgpuBufferGetConstMappedRange(read->buffer, 0, read->bytes);
    if (!bytes) return -1;
    memcpy(destination, bytes, read->bytes);
    return 1;
}

void lunet_readback_close(Readback *read) {
    if (atomic_load(&read->status) >= 0) wgpuBufferUnmap(read->buffer);
    // If another thread was already inside a poll callback, wait for that callback
    // before releasing userdata. Only the readback worker enters this function.
    while (atomic_load(&read->status) == 0)
        wgpuDevicePoll(lunet_surface_device(read->surface), false, NULL);
    release_readback(read);
}
