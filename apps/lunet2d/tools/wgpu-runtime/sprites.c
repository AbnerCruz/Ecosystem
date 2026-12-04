#include "sprites.h"
#include "frame.h"
#include <stdbool.h>
#include <string.h>
#include <stdint.h>
#include <stdlib.h>

typedef struct {
    WGPUShaderModule fragment;
    WGPURenderPipeline pipelines[LUNET_RENDER_FORMAT_SLOTS][5];
} SpriteProgram;

typedef struct {
    LunetSurface *surface;
    WGPUShaderModule shader;
    SpriteProgram builtin;
    WGPUBindGroupLayout layout;
    WGPUSampler samplers[2][2];
    WGPUBuffer indices, uniforms;
    uint32_t max_quads;
} SpriteRenderer;

typedef struct TextureGroup {
    struct TextureGroup *next;
    WGPUBuffer uniforms;
    WGPUBindGroupLayout layout;
    WGPUSampler sampler;
    uint32_t slot;
    WGPUBindGroup group;
} TextureGroup;

struct SpriteTexture {
    WGPUTexture texture;
    WGPUTextureView view;
    TextureGroup *groups;
    int format_slot;
};

WGPUTextureView lunet_texture_view(const SpriteTexture *texture) { return texture->view; }

int lunet_target_slot(const SpriteTexture *texture) { return texture ? texture->format_slot : 3; }

WGPUTextureFormat lunet_target_format(LunetSurface *surface, int slot) {
    switch (slot) {
        case 1: return WGPUTextureFormat_RGBA8UnormSrgb;
        case 2: return WGPUTextureFormat_RGBA16Float;
        case 3: return lunet_surface_format(surface);
        default: return WGPUTextureFormat_RGBA8Unorm;
    }
}

typedef struct {
    float x, y, u, v;
    uint32_t rgba;
} Vertex;
_Static_assert(sizeof(Vertex) == 20, "SpriteVertex ABI");

static const char shader_source[] =
    "@group(0) @binding(0) var image: texture_2d<f32>;"
    "@group(0) @binding(1) var image_sampler: sampler;"
    "struct Out { @builtin(position) position: vec4f, @location(0) uv: vec2f, @location(1) color: vec4f };"
    "@vertex fn vs(@location(0) p: vec2f, @location(1) uv: vec2f, @location(2) tint: vec4f) -> Out {"
    "   return Out(vec4f(p, 0, 1), uv, tint); }"
    "@fragment fn fs(p: Out) -> @location(0) vec4f {"
    "   return textureSample(image, image_sampler, p.uv) * p.color; }";

static WGPUBuffer buffer(WGPUDevice device, uint64_t size, WGPUBufferUsage usage) {
    WGPUBufferDescriptor descriptor = WGPU_BUFFER_DESCRIPTOR_INIT;
    descriptor.size = size;
    descriptor.usage = usage;
    return wgpuDeviceCreateBuffer(device, &descriptor);
}

enum { LUNET_UNIFORM_BYTES = 16384 };

static void release_program(SpriteProgram *program) {
    for (int target = 0; target < LUNET_RENDER_FORMAT_SLOTS; target++)
        for (int mode = 0; mode < 5; mode++)
            if (program->pipelines[target][mode]) wgpuRenderPipelineRelease(program->pipelines[target][mode]);
    if (program->fragment) wgpuShaderModuleRelease(program->fragment);
}

void lunet_sprites_close(SpriteRenderer *renderer) {
    if (!renderer) return;
    release_program(&renderer->builtin);
    for (int i = 0; i < 2; i++)
        for (int j = 0; j < 2; j++)
            if (renderer->samplers[i][j]) wgpuSamplerRelease(renderer->samplers[i][j]);
    if (renderer->shader) wgpuShaderModuleRelease(renderer->shader);
    if (renderer->layout) wgpuBindGroupLayoutRelease(renderer->layout);
    if (renderer->indices) wgpuBufferRelease(renderer->indices);
    if (renderer->uniforms) wgpuBufferRelease(renderer->uniforms);
    free(renderer);
}

SpriteRenderer *lunet_sprites_open(LunetSurface *surface, uint32_t max_quads) {
    if (!surface || !max_quads || max_quads > 16384) return NULL;
    SpriteRenderer *renderer = calloc(1, sizeof(*renderer));
    if (!renderer) return NULL;
    renderer->surface = surface;
    renderer->max_quads = max_quads;
    WGPUDevice device = lunet_surface_device(surface);

    WGPUShaderSourceWGSL wgsl = WGPU_SHADER_SOURCE_WGSL_INIT;
    wgsl.code = (WGPUStringView){shader_source, sizeof(shader_source) - 1};
    WGPUShaderModuleDescriptor shader = WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    shader.nextInChain = &wgsl.chain;
    renderer->shader = wgpuDeviceCreateShaderModule(device, &shader);

    WGPUBindGroupLayoutEntry layout[] = {
        WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT, WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT, WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT,
    };
    layout[0].visibility = layout[1].visibility = layout[2].visibility = WGPUShaderStage_Fragment;
    layout[0].texture.sampleType = WGPUTextureSampleType_Float;
    layout[0].texture.viewDimension = WGPUTextureViewDimension_2D;
    layout[1].binding = 1;
    layout[1].sampler.type = WGPUSamplerBindingType_Filtering;
    layout[2].binding = 2;
    layout[2].buffer.type = WGPUBufferBindingType_Uniform;
    layout[2].buffer.hasDynamicOffset = true;
    WGPUBindGroupLayoutDescriptor bind = WGPU_BIND_GROUP_LAYOUT_DESCRIPTOR_INIT;
    bind.entryCount = 3;
    bind.entries = layout;
    renderer->layout = wgpuDeviceCreateBindGroupLayout(device, &bind);

    renderer->indices = buffer(device, max_quads * 6 * sizeof(uint16_t), WGPUBufferUsage_Index | WGPUBufferUsage_CopyDst);
    renderer->uniforms = buffer(device, LUNET_UNIFORM_BYTES, WGPUBufferUsage_Uniform | WGPUBufferUsage_CopyDst);
    uint16_t *indices = malloc(max_quads * 6 * sizeof(*indices));
    if (!indices || !renderer->shader || !renderer->layout || !renderer->indices || !renderer->uniforms) {
        free(indices);
        lunet_sprites_close(renderer);
        return NULL;
    }
    for (uint32_t q = 0; q < max_quads; q++) {
        uint16_t v = (uint16_t)(q * 4);
        uint16_t quad[] = {v, v + 1, v + 2, v, v + 2, v + 3};
        for (int i = 0; i < 6; i++) indices[q * 6 + i] = quad[i];
    }
    wgpuQueueWriteBuffer(lunet_surface_queue(surface), renderer->indices, 0, indices, max_quads * 6 * sizeof(*indices));
    free(indices);

    for (int filter = 0; filter < 2; filter++)
        for (int wrap = 0; wrap < 2; wrap++) {
            WGPUSamplerDescriptor sampler = WGPU_SAMPLER_DESCRIPTOR_INIT;
            sampler.magFilter = sampler.minFilter = filter ? WGPUFilterMode_Linear : WGPUFilterMode_Nearest;
            sampler.addressModeU = sampler.addressModeV = wrap ? WGPUAddressMode_Repeat : WGPUAddressMode_ClampToEdge;
            renderer->samplers[filter][wrap] = wgpuDeviceCreateSampler(device, &sampler);
        }
    return renderer;
}

void lunet_texture_close(SpriteTexture *texture) {
    if (!texture) return;
    while (texture->groups) {
        TextureGroup *group = texture->groups;
        texture->groups = group->next;
        wgpuBindGroupRelease(group->group);
        free(group);
    }
    if (texture->view) wgpuTextureViewRelease(texture->view);
    if (texture->texture) wgpuTextureRelease(texture->texture);
    free(texture);
}

static SpriteTexture *open_texture(SpriteRenderer *renderer, uint32_t width, uint32_t height, const uint8_t *pixels, int format) {
    uint32_t limit = lunet_surface_max_texture_2d(renderer->surface);
    if (!width || !height || width > limit || height > limit || lunet_surface_faulted(renderer->surface)) return NULL;
    SpriteTexture *texture = calloc(1, sizeof(*texture));
    if (!texture) return NULL;
    WGPUDevice device = lunet_surface_device(renderer->surface);
    WGPUTextureDescriptor desc = WGPU_TEXTURE_DESCRIPTOR_INIT;
    desc.dimension = WGPUTextureDimension_2D;
    texture->format_slot = format;
    desc.format = lunet_target_format(renderer->surface, format);
    desc.size = (WGPUExtent3D){width, height, 1};
    desc.usage = WGPUTextureUsage_TextureBinding |
        (pixels ? WGPUTextureUsage_CopyDst : WGPUTextureUsage_RenderAttachment | WGPUTextureUsage_CopySrc);
    texture->texture = wgpuDeviceCreateTexture(device, &desc);
    if (!texture->texture) goto fail;
    texture->view = wgpuTextureCreateView(texture->texture, NULL);
    if (!texture->view || lunet_surface_faulted(renderer->surface)) goto fail;
    if (pixels)
        wgpuQueueWriteTexture(lunet_surface_queue(renderer->surface),
            &(const WGPUTexelCopyTextureInfo){.texture = texture->texture, .aspect = WGPUTextureAspect_All},
            pixels, (size_t)width * height * 4,
            &(const WGPUTexelCopyBufferLayout){.bytesPerRow = width * 4, .rowsPerImage = height}, &desc.size);
    return texture;
fail:
    lunet_texture_close(texture);
    return NULL;
}



SpriteTexture *lunet_texture_open(SpriteRenderer *renderer, uint32_t width, uint32_t height, const uint8_t *pixels) {
    return open_texture(renderer, width, height, pixels, 0);
}

SpriteTexture *lunet_texture_open_format(SpriteRenderer *renderer, uint32_t width, uint32_t height, int slot) {
    return (unsigned)slot < 3 ? open_texture(renderer, width, height, NULL, slot) : NULL;
}

static WGPUBlendComponent blend(WGPUBlendFactor source, WGPUBlendFactor destination) {
    return (WGPUBlendComponent){.operation = WGPUBlendOperation_Add, .srcFactor = source, .dstFactor = destination};
}

static WGPURenderPipeline sprite_pipeline(SpriteRenderer *renderer, SpriteProgram *program, int format, int mode) {
    WGPURenderPipeline result = program->pipelines[format][mode];
    if (result) return result;
    WGPUBlendComponent alpha = blend(WGPUBlendFactor_SrcAlpha, WGPUBlendFactor_OneMinusSrcAlpha);
    WGPUBlendComponent add = blend(WGPUBlendFactor_SrcAlpha, WGPUBlendFactor_One);
    WGPUBlendComponent multiply = blend(WGPUBlendFactor_Dst, WGPUBlendFactor_OneMinusSrcAlpha);
    WGPUBlendComponent premultiplied = blend(WGPUBlendFactor_One, WGPUBlendFactor_OneMinusSrcAlpha);
    WGPUBlendState blends[] = {
        {.color = alpha, .alpha = alpha},
        {.color = add, .alpha = add},
        {.color = {0}, .alpha = {0}},
        {.color = multiply, .alpha = multiply},
        {.color = premultiplied, .alpha = premultiplied},
    };
    WGPUColorTargetState target = WGPU_COLOR_TARGET_STATE_INIT;
    target.format = lunet_target_format(renderer->surface, format);
    target.blend = mode == 2 ? NULL : &blends[mode];
    WGPUFragmentState fragment = WGPU_FRAGMENT_STATE_INIT;
    fragment.module = program->fragment ? program->fragment : renderer->shader;
    fragment.entryPoint = program->fragment ? (WGPUStringView){"main", 4} : (WGPUStringView){"fs", 2};
    fragment.targetCount = 1;
    fragment.targets = &target;
    const WGPUVertexAttribute attributes[] = {
        {.format = WGPUVertexFormat_Float32x2, .offset = 0, .shaderLocation = 0},
        {.format = WGPUVertexFormat_Float32x2, .offset = 8, .shaderLocation = 1},
        {.format = WGPUVertexFormat_Unorm8x4, .offset = 16, .shaderLocation = 2},
    };
    WGPUVertexBufferLayout vertices = WGPU_VERTEX_BUFFER_LAYOUT_INIT;
    vertices.arrayStride = sizeof(Vertex);
    vertices.stepMode = WGPUVertexStepMode_Vertex;
    vertices.attributeCount = 3;
    vertices.attributes = attributes;
    WGPUDevice device = lunet_surface_device(renderer->surface);
    WGPUPipelineLayoutDescriptor layout = WGPU_PIPELINE_LAYOUT_DESCRIPTOR_INIT;
    layout.bindGroupLayoutCount = 1;
    layout.bindGroupLayouts = &renderer->layout;

    WGPURenderPipelineDescriptor pipeline = WGPU_RENDER_PIPELINE_DESCRIPTOR_INIT;
    pipeline.layout = wgpuDeviceCreatePipelineLayout(device, &layout);
    pipeline.primitive.topology = WGPUPrimitiveTopology_TriangleList;
    pipeline.vertex.module = renderer->shader;
    pipeline.vertex.entryPoint = (WGPUStringView){"vs", 2};
    pipeline.vertex.bufferCount = 1;
    pipeline.vertex.buffers = &vertices;
    pipeline.fragment = &fragment;
    result = wgpuDeviceCreateRenderPipeline(device, &pipeline);
    wgpuPipelineLayoutRelease(pipeline.layout);
    return program->pipelines[format][mode] = result;
}

void lunet_sprite_shader_close(SpriteProgram *program) {
    if (!program) return;
    release_program(program);
    free(program);
}

SpriteProgram *lunet_sprite_shader_open(SpriteRenderer *renderer, const uint32_t *words, uint32_t length,
                                        char *error, size_t error_capacity) {
    SpriteProgram *program = calloc(1, sizeof(*program));
    if (!program) return NULL;
    WGPUDevice device = lunet_surface_device(renderer->surface);
    WGPUShaderSourceSPIRV spirv = WGPU_SHADER_SOURCE_SPIRV_INIT;
    spirv.codeSize = length;
    spirv.code = words;
    WGPUShaderModuleDescriptor descriptor = WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    descriptor.nextInChain = &spirv.chain;
    wgpuDevicePushErrorScope(device, WGPUErrorFilter_Validation);
    program->fragment = wgpuDeviceCreateShaderModule(device, &descriptor);
    WGPURenderPipeline pipeline = program->fragment ? sprite_pipeline(renderer, program, 0, 0) : NULL;
    int valid = lunet_pop_validation(device, error, error_capacity);
    if (pipeline && valid) return program;
    lunet_sprite_shader_close(program);
    return NULL;
}

WGPUBindGroup lunet_texture_group(SpriteTexture *texture, WGPUDevice device, WGPUBindGroupLayout layout, WGPUBuffer uniforms,
                                    WGPUSampler sampler, uint32_t slot, const WGPUBindGroupEntry *entries) {
    for (TextureGroup *group = texture->groups; group; group = group->next)
        if (group->layout == layout && group->uniforms == uniforms && group->sampler == sampler && group->slot == slot)
            return group->group;
    TextureGroup *group = calloc(1, sizeof(*group));
    if (!group) return NULL;
    WGPUBindGroupDescriptor desc = WGPU_BIND_GROUP_DESCRIPTOR_INIT;
    desc.layout = layout;
    desc.entryCount = 3;
    desc.entries = entries;
    group->group = wgpuDeviceCreateBindGroup(device, &desc);
    if (!group->group) { free(group); return NULL; }
    group->layout = layout;
    group->uniforms = uniforms;
    group->sampler = sampler;
    group->slot = slot;
    group->next = texture->groups;
    texture->groups = group;
    return group->group;
}

int lunet_sprites_draw(SpriteRenderer *renderer, SpriteTexture *target, SpriteTexture *source,
                       const Vertex *vertices, uint32_t quad_count, int mode, int filter, int wrap,
                       SpriteProgram *program, const float *uniforms, uint32_t uniform_bytes,
                       uint32_t x, uint32_t y, uint32_t width, uint32_t height) {
    if (!quad_count || quad_count > renderer->max_quads || !width || !height ||
        !source || source == target || mode < 0 || mode > 4 || (unsigned)filter > 1 || (unsigned)wrap > 1 ||
        uniform_bytes > LUNET_UNIFORM_BYTES || uniform_bytes % 4 ||
        lunet_surface_faulted(renderer->surface)) return 0;
    WGPUTextureView view = target ? target->view : lunet_surface_view(renderer->surface);
    if (!view) return 0;
    WGPUDevice device = lunet_surface_device(renderer->surface);
    FrameCommands *frame = lunet_surface_commands(renderer->surface);
    uint32_t size = quad_count * 4 * sizeof(*vertices);
    Upload vertex_data = lunet_frame_upload(frame, vertices, size, size, 4);
    Upload uniform_data = {renderer->uniforms, 0};
    if (uniform_bytes) {
        uniform_data = lunet_frame_upload(frame, uniforms, uniform_bytes, LUNET_UNIFORM_BYTES,
            lunet_surface_uniform_alignment(renderer->surface));
    }
    if (!vertex_data.buffer || !uniform_data.buffer) return 0;
    WGPUSampler sampler = renderer->samplers[filter][wrap];
    const WGPUBindGroupEntry entries[] = {
        {.binding = 0, .textureView = source->view},
        {.binding = 1, .sampler = sampler},
        {.binding = 2, .buffer = uniform_data.buffer, .size = LUNET_UNIFORM_BYTES},
    };
    WGPURenderPipeline pipeline = sprite_pipeline(renderer, program ? program : &renderer->builtin, lunet_target_slot(target), mode);
    WGPUBindGroup group = lunet_texture_group(source, device, renderer->layout, uniform_data.buffer, sampler, 2, entries);
    if (!pipeline || !group || lunet_surface_faulted(renderer->surface)) return 0;
    WGPURenderPassEncoder pass = lunet_frame_pass(frame, view, NULL, NULL, NULL);
    if (!pass) return 0;
    wgpuRenderPassEncoderSetPipeline(pass, pipeline);
    wgpuRenderPassEncoderSetScissorRect(pass, x, y, width, height);
    wgpuRenderPassEncoderSetVertexBuffer(pass, 0, vertex_data.buffer, vertex_data.offset, size);
    wgpuRenderPassEncoderSetIndexBuffer(pass, renderer->indices, WGPUIndexFormat_Uint16, 0, quad_count * 6 * sizeof(uint16_t));
    wgpuRenderPassEncoderSetBindGroup(pass, 0, group, 1, &uniform_data.offset);
    wgpuRenderPassEncoderDrawIndexed(pass, quad_count * 6, 1, 0, 0, 0);
    return !lunet_surface_faulted(renderer->surface);
}


static void readback_ready(WGPUMapAsyncStatus status, WGPUStringView message, void *output, void *unused) {
    (void)message;
    (void)unused;
    *(WGPUMapAsyncStatus *)output = status;
}

int lunet_texture_read(SpriteRenderer *renderer, SpriteTexture *texture, uint8_t *destination, size_t destination_size) {
    if (!lunet_frame_flush(lunet_surface_commands(renderer->surface))) return 0;
    uint32_t width = wgpuTextureGetWidth(texture->texture), height = wgpuTextureGetHeight(texture->texture);
    uint32_t row_bytes = width * (texture->format_slot == 2 ? 8 : 4), pitch = (row_bytes + 255u) & ~255u;
    if (destination_size < (size_t)row_bytes * height) return 0;

    WGPUDevice device = lunet_surface_device(renderer->surface);
    uint64_t size = (uint64_t)pitch * height;
    WGPUBuffer staging = buffer(device, size, WGPUBufferUsage_MapRead | WGPUBufferUsage_CopyDst);
    if (!staging) return 0;
    WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(device, NULL);
    if (!encoder) { wgpuBufferRelease(staging); return 0; }
    wgpuCommandEncoderCopyTextureToBuffer(encoder,
        &(const WGPUTexelCopyTextureInfo){.texture = texture->texture, .aspect = WGPUTextureAspect_All},
        &(const WGPUTexelCopyBufferInfo){.buffer = staging, .layout = {.bytesPerRow = pitch, .rowsPerImage = height}},
        &(const WGPUExtent3D){width, height, 1});
    WGPUCommandBuffer commands = wgpuCommandEncoderFinish(encoder, NULL);
    wgpuCommandEncoderRelease(encoder);
    if (!commands) { wgpuBufferRelease(staging); return 0; }
    wgpuQueueSubmit(lunet_surface_queue(renderer->surface), 1, &commands);
    wgpuCommandBufferRelease(commands);

    WGPUMapAsyncStatus status = 0;
    wgpuBufferMapAsync(staging, WGPUMapMode_Read, 0, size, (WGPUBufferMapCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = readback_ready, .userdata1 = &status,
    });
    wgpuDevicePoll(device, true, NULL);
    bool ok = status == WGPUMapAsyncStatus_Success;
    if (ok) {
        const uint8_t *mapped = wgpuBufferGetConstMappedRange(staging, 0, size);
        ok = mapped != NULL;
        if (ok)
            for (uint32_t row = 0; row < height; row++)
                memcpy(destination + (size_t)row * row_bytes, mapped + (size_t)row * pitch, row_bytes);
        wgpuBufferUnmap(staging);
    }
    wgpuBufferRelease(staging);
    return ok;
}

int lunet_sprite_clear(LunetSurface *surface, SpriteTexture *target, uint32_t rgba) {
    WGPUTextureView view = target ? target->view : lunet_surface_view(surface);
    WGPUColor color = {(rgba & 255) / 255.0, (rgba >> 8 & 255) / 255.0, (rgba >> 16 & 255) / 255.0, (rgba >> 24) / 255.0};
    return view && lunet_frame_pass(lunet_surface_commands(surface), view, NULL, &color, NULL) != NULL;
}
