#include "sprites.h"
#include <stdbool.h>
#include <string.h>
#include <stdint.h>
#include <stdlib.h>

typedef struct {
    WGPUShaderModule fragment;
    WGPURenderPipeline pipelines[2][5];
} SpriteProgram;

typedef struct {
    LunetSurface *surface;
    WGPUShaderModule shader;
    SpriteProgram builtin;
    WGPUBindGroupLayout layout;
    WGPUSampler samplers[2][2];
    WGPUBuffer vertices, indices, uniforms;
    uint32_t max_quads;
} SpriteRenderer;

struct SpriteTexture {
    WGPUTexture texture;
    WGPUTextureView view;
    WGPUBindGroup groups[2][2];
};

WGPUTextureView lunet_texture_view(const SpriteTexture *texture) { return texture->view; }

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
    for (int target = 0; target < 2; target++)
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
    if (renderer->vertices) wgpuBufferRelease(renderer->vertices);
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
    WGPUBindGroupLayoutDescriptor bind = WGPU_BIND_GROUP_LAYOUT_DESCRIPTOR_INIT;
    bind.entryCount = 3;
    bind.entries = layout;
    renderer->layout = wgpuDeviceCreateBindGroupLayout(device, &bind);

    renderer->vertices = buffer(device, max_quads * 4 * sizeof(Vertex), WGPUBufferUsage_Vertex | WGPUBufferUsage_CopyDst);
    renderer->indices = buffer(device, max_quads * 6 * sizeof(uint16_t), WGPUBufferUsage_Index | WGPUBufferUsage_CopyDst);
    renderer->uniforms = buffer(device, LUNET_UNIFORM_BYTES, WGPUBufferUsage_Uniform | WGPUBufferUsage_CopyDst);
    uint16_t *indices = malloc(max_quads * 6 * sizeof(*indices));
    if (!indices || !renderer->shader || !renderer->layout || !renderer->indices || !renderer->vertices || !renderer->uniforms) {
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
    for (int i = 0; i < 2; i++)
        for (int j = 0; j < 2; j++)
            if (texture->groups[i][j]) wgpuBindGroupRelease(texture->groups[i][j]);
    if (texture->view) wgpuTextureViewRelease(texture->view);
    if (texture->texture) wgpuTextureRelease(texture->texture);
    free(texture);
}

SpriteTexture *lunet_texture_open(SpriteRenderer *renderer, uint32_t width, uint32_t height, const uint8_t *pixels) {
    uint32_t limit = lunet_surface_max_texture_2d(renderer->surface);
    if (!width || !height || width > limit || height > limit || lunet_surface_faulted(renderer->surface)) return NULL;
    SpriteTexture *texture = calloc(1, sizeof(*texture));
    if (!texture) return NULL;
    WGPUDevice device = lunet_surface_device(renderer->surface);
    WGPUTextureDescriptor desc = WGPU_TEXTURE_DESCRIPTOR_INIT;
    desc.dimension = WGPUTextureDimension_2D;
    desc.format = WGPUTextureFormat_RGBA8Unorm;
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



static WGPUBlendComponent blend(WGPUBlendFactor source, WGPUBlendFactor destination) {
    return (WGPUBlendComponent){.operation = WGPUBlendOperation_Add, .srcFactor = source, .dstFactor = destination};
}

static WGPURenderPipeline sprite_pipeline(SpriteRenderer *renderer, SpriteProgram *program, int screen, int mode) {
    WGPURenderPipeline result = program->pipelines[screen][mode];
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
    target.format = screen ? lunet_surface_format(renderer->surface) : WGPUTextureFormat_RGBA8Unorm;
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
    return program->pipelines[screen][mode] = result;
}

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
    ShaderValidation result = {.message = error, .capacity = error_capacity};
    // The selected wgpu-native release invokes this callback inline.
    wgpuDevicePopErrorScope(device, (WGPUPopErrorScopeCallbackInfo){
        .mode = WGPUCallbackMode_AllowSpontaneous, .callback = shader_checked, .userdata1 = &result,
    });
    if (pipeline && result.success) return program;
    lunet_sprite_shader_close(program);
    return NULL;
}

static WGPUBindGroup for_sampler(SpriteRenderer *renderer, SpriteTexture *texture, int filter, int wrap) {
    WGPUBindGroup *group = &texture->groups[filter][wrap];
    if (!*group) {
        const WGPUBindGroupEntry entries[] = {
            {.binding = 0, .textureView = texture->view},
            {.binding = 1, .sampler = renderer->samplers[filter][wrap]},
            {.binding = 2, .buffer = renderer->uniforms, .size = LUNET_UNIFORM_BYTES},
        };
        WGPUBindGroupDescriptor descriptor = WGPU_BIND_GROUP_DESCRIPTOR_INIT;
        descriptor.layout = renderer->layout;
        descriptor.entryCount = 3;
        descriptor.entries = entries;
        *group = wgpuDeviceCreateBindGroup(lunet_surface_device(renderer->surface), &descriptor);
    }
    return *group;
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
    WGPUQueue queue = lunet_surface_queue(renderer->surface);
    WGPURenderPipeline pipeline = sprite_pipeline(renderer, program ? program : &renderer->builtin, target == NULL, mode);
    WGPUBindGroup group = for_sampler(renderer, source, filter, wrap);
    if (!pipeline || !group || lunet_surface_faulted(renderer->surface)) return 0;
    uint64_t size = quad_count * 4 * sizeof(*vertices);
    wgpuQueueWriteBuffer(queue, renderer->vertices, 0, vertices, size);
    if (uniform_bytes) wgpuQueueWriteBuffer(queue, renderer->uniforms, 0, uniforms, uniform_bytes);
    WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(device, NULL);
    WGPURenderPassColorAttachment color = WGPU_RENDER_PASS_COLOR_ATTACHMENT_INIT;
    color.view = view;
    color.loadOp = WGPULoadOp_Load;
    color.storeOp = WGPUStoreOp_Store;
    WGPURenderPassDescriptor pass_desc = WGPU_RENDER_PASS_DESCRIPTOR_INIT;
    pass_desc.colorAttachmentCount = 1;
    pass_desc.colorAttachments = &color;
    WGPURenderPassEncoder pass = wgpuCommandEncoderBeginRenderPass(encoder, &pass_desc);
    wgpuRenderPassEncoderSetPipeline(pass, pipeline);
    wgpuRenderPassEncoderSetScissorRect(pass, x, y, width, height);
    wgpuRenderPassEncoderSetVertexBuffer(pass, 0, renderer->vertices, 0, size);
    wgpuRenderPassEncoderSetIndexBuffer(pass, renderer->indices, WGPUIndexFormat_Uint16, 0, quad_count * 6 * sizeof(uint16_t));
    wgpuRenderPassEncoderSetBindGroup(pass, 0, group, 0, NULL);
    wgpuRenderPassEncoderDrawIndexed(pass, quad_count * 6, 1, 0, 0, 0);
    wgpuRenderPassEncoderEnd(pass);
    wgpuRenderPassEncoderRelease(pass);
    WGPUCommandBuffer commands = wgpuCommandEncoderFinish(encoder, NULL);
    wgpuCommandEncoderRelease(encoder);
    // Separate submissions order these shared buffer writes before their respective draws.
    bool ok = commands && !lunet_surface_faulted(renderer->surface);
    if (ok) wgpuQueueSubmit(queue, 1, &commands);
    if (commands) wgpuCommandBufferRelease(commands);
    return ok;
}


static void readback_ready(WGPUMapAsyncStatus status, WGPUStringView message, void *output, void *unused) {
    (void)message;
    (void)unused;
    *(WGPUMapAsyncStatus *)output = status;
}

int lunet_texture_read(SpriteRenderer *renderer, SpriteTexture *texture, uint8_t *destination, size_t destination_size) {
    uint32_t width = wgpuTextureGetWidth(texture->texture), height = wgpuTextureGetHeight(texture->texture);
    uint32_t row_bytes = width * 4, pitch = (row_bytes + 255u) & ~255u;
    if (destination_size < (size_t)row_bytes * height) return 0;

    WGPUDevice device = lunet_surface_device(renderer->surface);
    uint64_t size = (uint64_t)pitch * height;
    WGPUBuffer staging = buffer(device, size, WGPUBufferUsage_MapRead | WGPUBufferUsage_CopyDst);
    WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(device, NULL);
    wgpuCommandEncoderCopyTextureToBuffer(encoder,
        &(const WGPUTexelCopyTextureInfo){.texture = texture->texture, .aspect = WGPUTextureAspect_All},
        &(const WGPUTexelCopyBufferInfo){.buffer = staging, .layout = {.bytesPerRow = pitch, .rowsPerImage = height}},
        &(const WGPUExtent3D){width, height, 1});
    WGPUCommandBuffer commands = wgpuCommandEncoderFinish(encoder, NULL);
    wgpuCommandEncoderRelease(encoder);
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
