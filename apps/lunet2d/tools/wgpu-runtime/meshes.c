#include "sprites.h"
#include "frame.h"
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>

typedef struct {
    LunetSurface *surface;
    WGPUShaderModule shader;
    WGPUBindGroupLayout group_layout;
    WGPUPipelineLayout pipeline_layout;
    WGPUSampler samplers[2][2];
    WGPURenderPipeline pipelines[LUNET_RENDER_FORMAT_SLOTS][5][3][4];
    uint64_t max_buffer;
} MeshRenderer;

typedef struct {
    WGPUBuffer vertices;
    WGPUBuffer indices;
    uint64_t vertex_bytes, index_bytes;
    uint32_t count;
} Mesh;

typedef struct {
    WGPUTexture texture;
    WGPUTextureView view;
} Depth;

typedef struct {
    float x, y, z, u, v;
    uint32_t rgba;
} MeshVertex;
_Static_assert(sizeof(MeshVertex) == 24, "MeshVertex ABI");

static const char source[] =
    "@group(0) @binding(0) var<uniform> material: vec4f;"
    "@group(0) @binding(1) var image: texture_2d<f32>;"
    "@group(0) @binding(2) var image_sampler: sampler;"
    "struct Out { @builtin(position) position: vec4f, @location(0) uv: vec2f, @location(1) color: vec4f };"
    "@vertex fn vs(@location(0) p: vec3f, @location(1) uv: vec2f, @location(2) tint: vec4f,"
    " @location(3) a: vec4f, @location(4) b: vec4f, @location(5) c: vec4f, @location(6) d: vec4f) -> Out {"
    "   return Out(mat4x4f(a, b, c, d) * vec4f(p, 1), uv, tint); }"
    "@fragment fn fs(p: Out) -> @location(0) vec4f {"
    "   let color = textureSample(image, image_sampler, p.uv) * p.color;"
    "   if (color.a < material.x) { discard; }"
    "   return color; }";

static WGPUBuffer mesh_buffer(MeshRenderer *renderer, uint64_t size, WGPUBufferUsage usage) {
    WGPUBufferDescriptor desc = WGPU_BUFFER_DESCRIPTOR_INIT;
    desc.size = size;
    desc.usage = usage | WGPUBufferUsage_CopyDst;
    return wgpuDeviceCreateBuffer(lunet_surface_device(renderer->surface), &desc);
}

void lunet_mesh_renderer_close(MeshRenderer *renderer) {
    if (!renderer) return;
    for (int screen = 0; screen < LUNET_RENDER_FORMAT_SLOTS; screen++)
        for (int alpha = 0; alpha < 5; alpha++)
            for (int cull = 0; cull < 3; cull++)
                for (int depth = 0; depth < 4; depth++)
                    if (renderer->pipelines[screen][alpha][cull][depth])
                        wgpuRenderPipelineRelease(renderer->pipelines[screen][alpha][cull][depth]);
    for (int filter = 0; filter < 2; filter++)
        for (int wrap = 0; wrap < 2; wrap++)
            if (renderer->samplers[filter][wrap]) wgpuSamplerRelease(renderer->samplers[filter][wrap]);
    if (renderer->pipeline_layout) wgpuPipelineLayoutRelease(renderer->pipeline_layout);
    if (renderer->group_layout) wgpuBindGroupLayoutRelease(renderer->group_layout);
    if (renderer->shader) wgpuShaderModuleRelease(renderer->shader);
    free(renderer);
}

MeshRenderer *lunet_mesh_renderer_open(LunetSurface *surface) {
    MeshRenderer *renderer = calloc(1, sizeof(*renderer));
    if (!renderer) return NULL;
    renderer->surface = surface;
    WGPUDevice device = lunet_surface_device(surface);
    WGPULimits limits = WGPU_LIMITS_INIT;
    if (wgpuDeviceGetLimits(device, &limits) != WGPUStatus_Success) goto fail;
    renderer->max_buffer = limits.maxBufferSize;

    WGPUShaderSourceWGSL wgsl = WGPU_SHADER_SOURCE_WGSL_INIT;
    wgsl.code = (WGPUStringView){source, sizeof(source) - 1};
    WGPUShaderModuleDescriptor shader = WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    shader.nextInChain = &wgsl.chain;
    renderer->shader = wgpuDeviceCreateShaderModule(device, &shader);

    WGPUBindGroupLayoutEntry entries[] = {
        WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT, WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT, WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT,
    };
    entries[0].visibility = WGPUShaderStage_Vertex | WGPUShaderStage_Fragment;
    entries[0].buffer.type = WGPUBufferBindingType_Uniform;
    entries[0].buffer.minBindingSize = 16;
    entries[0].buffer.hasDynamicOffset = true;
    entries[1].binding = 1;
    entries[1].visibility = WGPUShaderStage_Fragment;
    entries[1].texture.sampleType = WGPUTextureSampleType_Float;
    entries[1].texture.viewDimension = WGPUTextureViewDimension_2D;
    entries[2].binding = 2;
    entries[2].visibility = WGPUShaderStage_Fragment;
    entries[2].sampler.type = WGPUSamplerBindingType_Filtering;
    WGPUBindGroupLayoutDescriptor group = WGPU_BIND_GROUP_LAYOUT_DESCRIPTOR_INIT;
    group.entryCount = 3;
    group.entries = entries;
    renderer->group_layout = wgpuDeviceCreateBindGroupLayout(device, &group);

    WGPUPipelineLayoutDescriptor layout = WGPU_PIPELINE_LAYOUT_DESCRIPTOR_INIT;
    layout.bindGroupLayoutCount = 1;
    layout.bindGroupLayouts = &renderer->group_layout;
    renderer->pipeline_layout = wgpuDeviceCreatePipelineLayout(device, &layout);

    for (int filter = 0; filter < 2; filter++)
        for (int wrap = 0; wrap < 2; wrap++) {
            WGPUSamplerDescriptor sampler = WGPU_SAMPLER_DESCRIPTOR_INIT;
            sampler.magFilter = sampler.minFilter = filter ? WGPUFilterMode_Linear : WGPUFilterMode_Nearest;
            sampler.addressModeU = sampler.addressModeV = wrap ? WGPUAddressMode_Repeat : WGPUAddressMode_ClampToEdge;
            renderer->samplers[filter][wrap] = wgpuDeviceCreateSampler(device, &sampler);
        }
    if (!lunet_surface_faulted(surface)) return renderer;
fail:
    lunet_mesh_renderer_close(renderer);
    return NULL;
}

void lunet_mesh_close(Mesh *mesh) {
    if (!mesh) return;
    if (mesh->vertices) wgpuBufferRelease(mesh->vertices);
    if (mesh->indices) wgpuBufferRelease(mesh->indices);
    free(mesh);
}

Mesh *lunet_mesh_open(MeshRenderer *renderer, const MeshVertex *vertices, uint32_t vertex_count,
                     const uint32_t *indices, uint32_t index_count) {
    uint64_t vertex_bytes = (uint64_t)vertex_count * sizeof(*vertices);
    uint64_t index_bytes = (uint64_t)index_count * sizeof(*indices);
    if (!vertex_bytes || !index_bytes || vertex_bytes > renderer->max_buffer ||
        index_bytes > renderer->max_buffer || lunet_surface_faulted(renderer->surface)) return NULL;
    Mesh *mesh = calloc(1, sizeof(*mesh));
    if (!mesh) return NULL;
    mesh->vertices = mesh_buffer(renderer, vertex_bytes, WGPUBufferUsage_Vertex);
    mesh->indices = mesh_buffer(renderer, index_bytes, WGPUBufferUsage_Index);
    if (!mesh->vertices || !mesh->indices || lunet_surface_faulted(renderer->surface)) {
        lunet_mesh_close(mesh);
        return NULL;
    }
    mesh->vertex_bytes = vertex_bytes;
    mesh->index_bytes = index_bytes;
    mesh->count = index_count;
    WGPUQueue queue = lunet_surface_queue(renderer->surface);
    wgpuQueueWriteBuffer(queue, mesh->vertices, 0, vertices, vertex_bytes);
    wgpuQueueWriteBuffer(queue, mesh->indices, 0, indices, index_bytes);
    return mesh;
}

WGPUTextureView lunet_depth_view(void *handle) { return handle ? ((Depth *)handle)->view : NULL; }

void lunet_depth_close(Depth *depth) {
    if (!depth) return;
    if (depth->view) wgpuTextureViewRelease(depth->view);
    if (depth->texture) wgpuTextureRelease(depth->texture);
    free(depth);
}

Depth *lunet_depth_open(MeshRenderer *renderer, uint32_t width, uint32_t height) {
    uint32_t limit = lunet_surface_max_texture_2d(renderer->surface);
    if (!width || !height || width > limit || height > limit) return NULL;
    Depth *depth = calloc(1, sizeof(*depth));
    if (!depth) return NULL;
    WGPUTextureDescriptor desc = WGPU_TEXTURE_DESCRIPTOR_INIT;
    desc.dimension = WGPUTextureDimension_2D;
    desc.format = WGPUTextureFormat_Depth24PlusStencil8;
    desc.size = (WGPUExtent3D){width, height, 1};
    desc.usage = WGPUTextureUsage_RenderAttachment;
    depth->texture = wgpuDeviceCreateTexture(lunet_surface_device(renderer->surface), &desc);
    if (depth->texture) depth->view = wgpuTextureCreateView(depth->texture, NULL);
    if (depth->view && !lunet_surface_faulted(renderer->surface)) return depth;
    lunet_depth_close(depth);
    return NULL;
}

int lunet_depth_clear(MeshRenderer *renderer, Depth *depth, SpriteTexture *target, float value) {
    if (lunet_surface_faulted(renderer->surface)) return 0;
    WGPUTextureView color = target ? lunet_texture_view(target) : lunet_surface_view(renderer->surface);
    return color && lunet_frame_pass(lunet_surface_commands(renderer->surface), color, depth->view, NULL, &value) != NULL;
}

static WGPUBlendComponent blend(WGPUBlendFactor src, WGPUBlendFactor dst) {
    return (WGPUBlendComponent){.operation = WGPUBlendOperation_Add, .srcFactor = src, .dstFactor = dst};
}

static WGPURenderPipeline mesh_pipeline(MeshRenderer *renderer, int screen, int mode, int cull, int depth_flags) {
    WGPURenderPipeline *pipeline = &renderer->pipelines[screen][mode][cull][depth_flags];
    if (*pipeline) return *pipeline;
    const WGPUBlendComponent mixes[] = {
        blend(WGPUBlendFactor_SrcAlpha, WGPUBlendFactor_OneMinusSrcAlpha),
        blend(WGPUBlendFactor_SrcAlpha, WGPUBlendFactor_One),
        blend(WGPUBlendFactor_One, WGPUBlendFactor_Zero),
        blend(WGPUBlendFactor_Dst, WGPUBlendFactor_OneMinusSrcAlpha),
        blend(WGPUBlendFactor_One, WGPUBlendFactor_OneMinusSrcAlpha),
    };
    const WGPUCullMode culling[] = {WGPUCullMode_None, WGPUCullMode_Back, WGPUCullMode_Front};
    WGPUBlendState blend_state = {.color = mixes[mode], .alpha = mixes[mode]};
    WGPUColorTargetState target = WGPU_COLOR_TARGET_STATE_INIT;
    target.format = lunet_target_format(renderer->surface, screen);
    target.blend = mode == 2 ? NULL : &blend_state;
    WGPUFragmentState fragment = WGPU_FRAGMENT_STATE_INIT;
    fragment.module = renderer->shader;
    fragment.entryPoint = (WGPUStringView){"fs", 2};
    fragment.targetCount = 1;
    fragment.targets = &target;
    const WGPUVertexAttribute attributes[] = {
        {.format = WGPUVertexFormat_Float32x3, .offset = 0, .shaderLocation = 0},
        {.format = WGPUVertexFormat_Float32x2, .offset = 12, .shaderLocation = 1},
        {.format = WGPUVertexFormat_Unorm8x4, .offset = 20, .shaderLocation = 2},
    };
    WGPUVertexBufferLayout vertex_layout = WGPU_VERTEX_BUFFER_LAYOUT_INIT;
    vertex_layout.arrayStride = sizeof(MeshVertex);
    vertex_layout.stepMode = WGPUVertexStepMode_Vertex;
    vertex_layout.attributeCount = 3;
    vertex_layout.attributes = attributes;
    const WGPUVertexAttribute instance_attributes[] = {
        {.format = WGPUVertexFormat_Float32x4, .offset = 0, .shaderLocation = 3},
        {.format = WGPUVertexFormat_Float32x4, .offset = 16, .shaderLocation = 4},
        {.format = WGPUVertexFormat_Float32x4, .offset = 32, .shaderLocation = 5},
        {.format = WGPUVertexFormat_Float32x4, .offset = 48, .shaderLocation = 6},
    };
    WGPUVertexBufferLayout instance_layout = WGPU_VERTEX_BUFFER_LAYOUT_INIT;
    instance_layout.arrayStride = 64;
    instance_layout.stepMode = WGPUVertexStepMode_Instance;
    instance_layout.attributeCount = 4;
    instance_layout.attributes = instance_attributes;
    const WGPUVertexBufferLayout layouts[] = {vertex_layout, instance_layout};
    WGPUDepthStencilState depth = WGPU_DEPTH_STENCIL_STATE_INIT;
    depth.format = WGPUTextureFormat_Depth24PlusStencil8;
    depth.depthCompare = depth_flags & 1 ? WGPUCompareFunction_LessEqual : WGPUCompareFunction_Always;
    depth.depthWriteEnabled = depth_flags & 2 ? WGPUOptionalBool_True : WGPUOptionalBool_False;
    WGPURenderPipelineDescriptor desc = WGPU_RENDER_PIPELINE_DESCRIPTOR_INIT;
    desc.layout = renderer->pipeline_layout;
    desc.primitive.topology = WGPUPrimitiveTopology_TriangleList;
    desc.primitive.frontFace = WGPUFrontFace_CCW;
    desc.primitive.cullMode = culling[cull];
    desc.depthStencil = &depth;
    desc.vertex.module = renderer->shader;
    desc.vertex.entryPoint = (WGPUStringView){"vs", 2};
    desc.vertex.bufferCount = 2;
    desc.vertex.buffers = layouts;
    desc.fragment = &fragment;
    *pipeline = wgpuDeviceCreateRenderPipeline(lunet_surface_device(renderer->surface), &desc);
    return *pipeline;
}

int lunet_mesh_draw_instanced(MeshRenderer *renderer, Mesh *mesh, Depth *depth, SpriteTexture *target, SpriteTexture *source_texture,
                    const float *matrices, uint32_t instances, float alpha_cutoff, int mode, int filter, int wrap, int cull, int depth_flags,
                    uint32_t x, uint32_t y, uint32_t width, uint32_t height) {
    if (lunet_surface_faulted(renderer->surface) || (unsigned)mode >= 5 || (unsigned)filter >= 2 ||
        (unsigned)wrap >= 2 || (unsigned)cull >= 3 || (unsigned)depth_flags >= 4) return 0;
    WGPUTextureView color_view = target ? lunet_texture_view(target) : lunet_surface_view(renderer->surface);
    if (!color_view || target == source_texture) return 0;
    WGPUDevice device = lunet_surface_device(renderer->surface);
    WGPURenderPipeline pipeline = mesh_pipeline(renderer, lunet_target_slot(target), mode, cull, depth_flags);
    if (!pipeline || lunet_surface_faulted(renderer->surface)) return 0;

    FrameCommands *frame = lunet_surface_commands(renderer->surface);
    if (!instances || instances > 16384) return 0;
    uint32_t instance_bytes = instances * 64;
    const float material[] = {alpha_cutoff, 0, 0, 0};
    Upload instance = lunet_frame_upload(frame, matrices, instance_bytes, instance_bytes, 4);
    Upload uniform = lunet_frame_upload(frame, material, sizeof(material), sizeof(material),
        lunet_surface_uniform_alignment(renderer->surface));
    if (!uniform.buffer || !instance.buffer) return 0;
    WGPUSampler sampler = renderer->samplers[filter][wrap];
    const WGPUBindGroupEntry entries[] = {
        {.binding = 0, .buffer = uniform.buffer, .size = sizeof(material)},
        {.binding = 1, .textureView = lunet_texture_view(source_texture)},
        {.binding = 2, .sampler = sampler},
    };
    WGPUBindGroup group = lunet_texture_group(source_texture, device, renderer->group_layout, uniform.buffer, sampler, 0, entries);
    if (!group || lunet_surface_faulted(renderer->surface)) return 0;
    WGPURenderPassEncoder pass = lunet_frame_pass(frame, color_view, depth->view, NULL, NULL);
    if (!pass) return 0;
    wgpuRenderPassEncoderSetPipeline(pass, pipeline);
    wgpuRenderPassEncoderSetScissorRect(pass, x, y, width, height);
    wgpuRenderPassEncoderSetVertexBuffer(pass, 0, mesh->vertices, 0, mesh->vertex_bytes);
    wgpuRenderPassEncoderSetVertexBuffer(pass, 1, instance.buffer, instance.offset, instance_bytes);
    wgpuRenderPassEncoderSetIndexBuffer(pass, mesh->indices, WGPUIndexFormat_Uint32, 0, mesh->index_bytes);
    wgpuRenderPassEncoderSetBindGroup(pass, 0, group, 1, &uniform.offset);
    wgpuRenderPassEncoderDrawIndexed(pass, mesh->count, instances, 0, 0, 0);
    return !lunet_surface_faulted(renderer->surface);
}

// Kept for the benchmark against the previous native renderer. Its matrix and cutoff had one contiguous block.
int lunet_mesh_draw(MeshRenderer *renderer, Mesh *mesh, Depth *depth, SpriteTexture *target, SpriteTexture *source,
                    const float *parameters, int mode, int filter, int wrap, int cull, int depth_flags,
                    uint32_t x, uint32_t y, uint32_t width, uint32_t height) {
    return lunet_mesh_draw_instanced(renderer, mesh, depth, target, source, parameters, 1, parameters[16],
        mode, filter, wrap, cull, depth_flags, x, y, width, height);
}
