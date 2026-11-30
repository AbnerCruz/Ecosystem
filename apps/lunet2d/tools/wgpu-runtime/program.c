#include "frame.h"
#include "sprites.h"
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

typedef struct {
    uint32_t format, offset, location;
} Attribute;

typedef struct {
    uint32_t stride, step, first_attribute, attribute_count;
} Layout;

typedef struct {
    int compare, pass, fail, depth_fail;
} StencilFace;

typedef struct {
    int topology, blend, cull, depth_compare, depth_write, stencil;
    StencilFace front, back;
    uint32_t read_mask, write_mask, color_mask;
    int clockwise_front;
} RasterState;

typedef struct {
    WGPUShaderModule shader;
    WGPUBindGroupLayout bindings;
    WGPUPipelineLayout layout;
    WGPURenderPipeline pipeline[LUNET_RENDER_FORMAT_SLOTS][3];
    WGPUVertexAttribute *attributes;
    WGPUVertexBufferLayout *buffers;
    uint32_t buffer_count, binding_count;
    RasterState state;
    char *vertex, *fragment;
} Program;

WGPUBuffer lunet_graphics_buffer_open(LunetSurface *surface, uint32_t bytes, int type) {
    const WGPUBufferUsage usages[] = {WGPUBufferUsage_Vertex, WGPUBufferUsage_Index, WGPUBufferUsage_Uniform};
    if ((unsigned)type >= sizeof(usages) / sizeof(*usages) || !bytes) return NULL;
    WGPULimits limits = WGPU_LIMITS_INIT;
    WGPUDevice device = lunet_surface_device(surface);
    if (wgpuDeviceGetLimits(device, &limits) != WGPUStatus_Success || bytes > limits.maxBufferSize ||
        (type == 2 && bytes > limits.maxUniformBufferBindingSize)) return NULL;
    WGPUBufferDescriptor desc = WGPU_BUFFER_DESCRIPTOR_INIT;
    desc.size = bytes;
    desc.usage = usages[type] | WGPUBufferUsage_CopyDst;
    WGPUBuffer buffer = wgpuDeviceCreateBuffer(device, &desc);
    if (!lunet_surface_faulted(surface)) return buffer;
    if (buffer) wgpuBufferRelease(buffer);
    return NULL;
}

int lunet_graphics_buffer_write(LunetSurface *surface, WGPUBuffer buffer, uint32_t offset,
                                const void *data, uint32_t bytes) {
    return lunet_frame_write_buffer(lunet_surface_commands(surface), buffer, offset, data, bytes);
}

static char *duplicate(const char *value) {
    size_t size = strlen(value) + 1;
    char *result = malloc(size);
    if (result) memcpy(result, value, size);
    return result;
}

void lunet_program_close(Program *program) {
    if (!program) return;
    for (int i = 0; i < LUNET_RENDER_FORMAT_SLOTS; i++)
        for (int index = 0; index < 3; index++)
            if (program->pipeline[i][index]) wgpuRenderPipelineRelease(program->pipeline[i][index]);
    if (program->layout) wgpuPipelineLayoutRelease(program->layout);
    if (program->bindings) wgpuBindGroupLayoutRelease(program->bindings);
    if (program->shader) wgpuShaderModuleRelease(program->shader);
    free(program->vertex);
    free(program->fragment);
    free(program->attributes);
    free(program->buffers);
    free(program);
}

static WGPUBlendComponent blend(WGPUBlendFactor source, WGPUBlendFactor destination) {
    return (WGPUBlendComponent){.operation = WGPUBlendOperation_Add, .srcFactor = source, .dstFactor = destination};
}

static const WGPUCompareFunction depth_modes[] = {WGPUCompareFunction_Always, WGPUCompareFunction_Never,
    WGPUCompareFunction_Less, WGPUCompareFunction_Equal, WGPUCompareFunction_LessEqual, WGPUCompareFunction_Greater,
    WGPUCompareFunction_NotEqual, WGPUCompareFunction_GreaterEqual, WGPUCompareFunction_Always};

static WGPUStencilFaceState stencil_face(StencilFace face) {
    const WGPUStencilOperation operations[] = { WGPUStencilOperation_Keep, WGPUStencilOperation_Zero,
        WGPUStencilOperation_Replace, WGPUStencilOperation_Invert, WGPUStencilOperation_IncrementClamp,
        WGPUStencilOperation_DecrementClamp, WGPUStencilOperation_IncrementWrap, WGPUStencilOperation_DecrementWrap };
    return (WGPUStencilFaceState){.compare = depth_modes[face.compare], .passOp = operations[face.pass],
        .failOp = operations[face.fail], .depthFailOp = operations[face.depth_fail]};
}

static bool stencil_valid(StencilFace face) {
    return (unsigned)face.compare < 9 && (unsigned)face.pass < 8 && (unsigned)face.fail < 8 && (unsigned)face.depth_fail < 8;
}

static WGPURenderPipeline pipeline_for(LunetSurface *surface, Program *program, int screen, int index) {
    if (program->state.topology < 3) index = 0;
    if (program->pipeline[screen][index]) return program->pipeline[screen][index];
    const WGPUPrimitiveTopology topologies[] = {WGPUPrimitiveTopology_TriangleList, WGPUPrimitiveTopology_LineList,
        WGPUPrimitiveTopology_PointList, WGPUPrimitiveTopology_TriangleStrip, WGPUPrimitiveTopology_LineStrip};
    const WGPUCullMode culls[] = {WGPUCullMode_None, WGPUCullMode_Back, WGPUCullMode_Front};
    const WGPUBlendComponent factors[] = {
        blend(WGPUBlendFactor_SrcAlpha, WGPUBlendFactor_OneMinusSrcAlpha),
        blend(WGPUBlendFactor_SrcAlpha, WGPUBlendFactor_One), blend(WGPUBlendFactor_One, WGPUBlendFactor_Zero),
        blend(WGPUBlendFactor_Dst, WGPUBlendFactor_OneMinusSrcAlpha), blend(WGPUBlendFactor_One, WGPUBlendFactor_OneMinusSrcAlpha)
    };
    const RasterState state = program->state;
    WGPUBlendState mix = {.color = factors[state.blend], .alpha = factors[state.blend]};
    WGPUColorTargetState color = WGPU_COLOR_TARGET_STATE_INIT;
    color.format = lunet_target_format(surface, screen);
    color.writeMask = (WGPUColorWriteMask)state.color_mask;
    color.blend = state.blend == 2 ? NULL : &mix;
    WGPUFragmentState fragment = WGPU_FRAGMENT_STATE_INIT;
    fragment.module = program->shader;
    fragment.entryPoint = (WGPUStringView){program->fragment, strlen(program->fragment)};
    fragment.targetCount = 1;
    fragment.targets = &color;

    WGPUDepthStencilState depth = WGPU_DEPTH_STENCIL_STATE_INIT;
    depth.format = WGPUTextureFormat_Depth24PlusStencil8;
    depth.depthCompare = depth_modes[state.depth_compare];
    depth.depthWriteEnabled = state.depth_write ? WGPUOptionalBool_True : WGPUOptionalBool_False;
    if (state.stencil) {
        depth.stencilFront = stencil_face(state.front);
        depth.stencilBack = stencil_face(state.back);
        depth.stencilReadMask = state.read_mask;
        depth.stencilWriteMask = state.write_mask;
    }

    WGPURenderPipelineDescriptor desc = WGPU_RENDER_PIPELINE_DESCRIPTOR_INIT;
    desc.layout = program->layout;
    desc.primitive.topology = topologies[state.topology];
    if (index) desc.primitive.stripIndexFormat = index == 2 ? WGPUIndexFormat_Uint32 : WGPUIndexFormat_Uint16;
    desc.primitive.cullMode = culls[state.cull];
    desc.primitive.frontFace = state.clockwise_front ? WGPUFrontFace_CW : WGPUFrontFace_CCW;
    desc.depthStencil = (state.depth_compare || state.stencil) ? &depth : NULL;
    desc.vertex.module = program->shader;
    desc.vertex.entryPoint = (WGPUStringView){program->vertex, strlen(program->vertex)};
    desc.vertex.bufferCount = program->buffer_count;
    desc.vertex.buffers = program->buffers;
    desc.fragment = &fragment;
    return program->pipeline[screen][index] = wgpuDeviceCreateRenderPipeline(lunet_surface_device(surface), &desc);
}

Program *lunet_program_open(LunetSurface *surface, const char *wgsl, const char *vertex, const char *fragment,
                            const Layout *layouts, uint32_t layout_count,
                            const Attribute *attributes, uint32_t attribute_count,
                            const int *binding_types, uint32_t binding_count, const RasterState *state,
                            char *error, size_t capacity) {
    if (lunet_surface_faulted(surface) || (unsigned)state->topology >= 5 || (unsigned)state->blend >= 5 ||
        (unsigned)state->cull >= 3 || (unsigned)state->depth_compare >= 9 ||
        (state->stencil && (!stencil_valid(state->front) || !stencil_valid(state->back)))) return NULL;
    const WGPUVertexFormat formats[] = {WGPUVertexFormat_Float32, WGPUVertexFormat_Float32x2,
        WGPUVertexFormat_Float32x3, WGPUVertexFormat_Float32x4, WGPUVertexFormat_Unorm8x4, WGPUVertexFormat_Uint32,
        WGPUVertexFormat_Uint32x2, WGPUVertexFormat_Uint32x4};
    Program *program = calloc(1, sizeof(*program));
    if (!program) return NULL;
    program->attributes = calloc(attribute_count, sizeof(*program->attributes));
    program->buffers = calloc(layout_count, sizeof(*program->buffers));
    program->vertex = duplicate(vertex);
    program->fragment = duplicate(fragment);
    program->state = *state;
    program->buffer_count = layout_count;
    program->binding_count = binding_count;
    if ((!program->attributes && attribute_count) || (!program->buffers && layout_count) ||
        !program->vertex || !program->fragment) goto fail;
    for (uint32_t i = 0; i < attribute_count; i++) {
        if (attributes[i].format >= sizeof(formats) / sizeof(*formats)) goto fail;
        program->attributes[i] = (WGPUVertexAttribute) {
            .format = formats[attributes[i].format], .offset = attributes[i].offset, .shaderLocation = attributes[i].location,
        };
    }
    for (uint32_t i = 0; i < layout_count; i++) {
        if (layouts[i].first_attribute > attribute_count || layouts[i].attribute_count > attribute_count - layouts[i].first_attribute)
            goto fail;
        program->buffers[i] = (WGPUVertexBufferLayout)WGPU_VERTEX_BUFFER_LAYOUT_INIT;
        program->buffers[i].arrayStride = layouts[i].stride;
        program->buffers[i].stepMode = layouts[i].step ? WGPUVertexStepMode_Instance : WGPUVertexStepMode_Vertex;
        program->buffers[i].attributes = program->attributes + layouts[i].first_attribute;
        program->buffers[i].attributeCount = layouts[i].attribute_count;
    }
    WGPUBindGroupLayoutEntry *entries = calloc(binding_count, sizeof(*entries));
    if (!entries && binding_count) goto fail;
    for (uint32_t i = 0; i < binding_count; i++) {
        entries[i] = (WGPUBindGroupLayoutEntry)WGPU_BIND_GROUP_LAYOUT_ENTRY_INIT;
        entries[i].binding = i;
        entries[i].visibility = WGPUShaderStage_Vertex | WGPUShaderStage_Fragment;
        switch (binding_types[i]) {
            case 0: entries[i].buffer.type = WGPUBufferBindingType_Uniform; break;
            case 1:
                entries[i].texture.sampleType = WGPUTextureSampleType_Float;
                entries[i].texture.viewDimension = WGPUTextureViewDimension_2D;
                break;
            case 2: entries[i].sampler.type = WGPUSamplerBindingType_Filtering; break;
            case 3: entries[i].buffer.type = WGPUBufferBindingType_ReadOnlyStorage; break;
            default: free(entries); goto fail;
        }
    }
    WGPUDevice device = lunet_surface_device(surface);
    wgpuDevicePushErrorScope(device, WGPUErrorFilter_Validation);
    WGPUBindGroupLayoutDescriptor group = WGPU_BIND_GROUP_LAYOUT_DESCRIPTOR_INIT;
    group.entries = entries;
    group.entryCount = binding_count;
    program->bindings = wgpuDeviceCreateBindGroupLayout(device, &group);
    free(entries);
    WGPUPipelineLayoutDescriptor layout = WGPU_PIPELINE_LAYOUT_DESCRIPTOR_INIT;
    layout.bindGroupLayouts = &program->bindings;
    layout.bindGroupLayoutCount = 1;
    program->layout = wgpuDeviceCreatePipelineLayout(device, &layout);

    WGPUShaderSourceWGSL source = WGPU_SHADER_SOURCE_WGSL_INIT;
    source.code = (WGPUStringView){wgsl, strlen(wgsl)};
    WGPUShaderModuleDescriptor shader = WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    shader.nextInChain = &source.chain;
    program->shader = wgpuDeviceCreateShaderModule(device, &shader);
    WGPURenderPipeline pipeline = program->shader && program->layout ? pipeline_for(surface, program, 0, 0) : NULL;
    if (lunet_pop_validation(device, error, capacity) && pipeline && !lunet_surface_faulted(surface)) return program;
fail:
    lunet_program_close(program);
    return NULL;
}

typedef struct { void *resource; int kind, filter, repeat; } Resource;

typedef struct {
    WGPUBindGroup group;
    WGPUSampler *samplers;
    uint32_t count;
} Bindings;

void lunet_program_bindings_close(Bindings *bindings) {
    if (!bindings) return;
    if (bindings->group) wgpuBindGroupRelease(bindings->group);
    if (bindings->samplers) for (uint32_t i = 0; i < bindings->count; i++)
        if (bindings->samplers[i]) wgpuSamplerRelease(bindings->samplers[i]);
    free(bindings->samplers);
    free(bindings);
}

Bindings *lunet_program_bindings_open(LunetSurface *surface, Program *program, const Resource *resources,
                                       char *error, size_t capacity) {
    Bindings *bindings = calloc(1, sizeof(*bindings));
    if (!bindings) return NULL;
    bindings->count = program->binding_count;
    bindings->samplers = calloc(bindings->count, sizeof(*bindings->samplers));
    WGPUBindGroupEntry *entries = calloc(bindings->count, sizeof(*entries));
    if ((!bindings->samplers || !entries) && bindings->count) {
        free(entries);
        lunet_program_bindings_close(bindings);
        return NULL;
    }
    WGPUDevice device = lunet_surface_device(surface);
    wgpuDevicePushErrorScope(device, WGPUErrorFilter_Validation);
    for (uint32_t i = 0; i < bindings->count; i++) {
        entries[i] = (WGPUBindGroupEntry)WGPU_BIND_GROUP_ENTRY_INIT;
        entries[i].binding = i;
        const Resource r = resources[i];
        if (r.kind == 0 || r.kind == 3) {
            entries[i].buffer = r.resource;
            entries[i].size = wgpuBufferGetSize(r.resource);
        } else if (r.kind == 1) entries[i].textureView = lunet_texture_view(r.resource);
        else {
            WGPUSamplerDescriptor desc = WGPU_SAMPLER_DESCRIPTOR_INIT;
            desc.magFilter = desc.minFilter = r.filter ? WGPUFilterMode_Linear : WGPUFilterMode_Nearest;
            desc.addressModeU = desc.addressModeV = r.repeat ? WGPUAddressMode_Repeat : WGPUAddressMode_ClampToEdge;
            entries[i].sampler = bindings->samplers[i] = wgpuDeviceCreateSampler(device, &desc);
        }
    }
    WGPUBindGroupDescriptor desc = WGPU_BIND_GROUP_DESCRIPTOR_INIT;
    desc.layout = program->bindings;
    desc.entryCount = bindings->count;
    desc.entries = entries;
    bindings->group = wgpuDeviceCreateBindGroup(device, &desc);
    free(entries);
    if (lunet_pop_validation(device, error, capacity) && bindings->group && !lunet_surface_faulted(surface)) return bindings;
    lunet_program_bindings_close(bindings);
    return NULL;
}

typedef struct { WGPUBuffer buffer; uint32_t offset, bytes; } BufferRange;

int lunet_program_begin_pass(LunetSurface *surface, SpriteTexture *target, void *depth,
                             int clear_color, uint32_t rgba, const float *clear_depth, const uint32_t *clear_stencil) {
    FrameCommands *commands = lunet_surface_commands(surface);
    lunet_frame_end_pass(commands);
    WGPUTextureView color = target ? lunet_texture_view(target) : lunet_surface_view(surface);
    const WGPUColor clear = {(rgba & 255) / 255.0, ((rgba >> 8) & 255) / 255.0,
                            ((rgba >> 16) & 255) / 255.0, (rgba >> 24) / 255.0};
    return color && lunet_frame_pass_stencil(commands, color, lunet_depth_view(depth), clear_color ? &clear : NULL, clear_depth, clear_stencil) &&
           !lunet_surface_faulted(surface);
}

void lunet_program_end_pass(LunetSurface *surface) { lunet_frame_end_pass(lunet_surface_commands(surface)); }

int lunet_program_draw(LunetSurface *surface, Program *program, Bindings *bindings,
                       SpriteTexture *target, void *depth, const BufferRange *vertices,
                       WGPUBuffer indices, int index_format, uint32_t first, uint32_t count, uint32_t instances,
                       int32_t base_vertex, uint32_t first_instance, uint32_t x, uint32_t y, uint32_t width, uint32_t height, uint32_t stencil_reference) {
    if (lunet_surface_faulted(surface)) return 0;
    WGPUTextureView color = target ? lunet_texture_view(target) : lunet_surface_view(surface);
    WGPURenderPipeline pipeline = pipeline_for(surface, program, lunet_target_slot(target), indices ? index_format + 1 : 0);
    if (!color || !pipeline || lunet_surface_faulted(surface)) return 0;
    WGPURenderPassEncoder pass = lunet_frame_pass(lunet_surface_commands(surface), color, lunet_depth_view(depth), NULL, NULL);
    if (!pass) return 0;
    wgpuRenderPassEncoderSetPipeline(pass, pipeline);
    if (program->state.stencil) wgpuRenderPassEncoderSetStencilReference(pass, stencil_reference);
    wgpuRenderPassEncoderSetScissorRect(pass, x, y, width, height);
    for (uint32_t i = 0; i < program->buffer_count; i++)
        wgpuRenderPassEncoderSetVertexBuffer(pass, i, vertices[i].buffer, vertices[i].offset, vertices[i].bytes);
    wgpuRenderPassEncoderSetBindGroup(pass, 0, bindings->group, 0, NULL);
    if (indices) {
        wgpuRenderPassEncoderSetIndexBuffer(pass, indices, index_format ? WGPUIndexFormat_Uint32 : WGPUIndexFormat_Uint16,
            0, wgpuBufferGetSize(indices));
        wgpuRenderPassEncoderDrawIndexed(pass, count, instances, first, base_vertex, first_instance);
    } else wgpuRenderPassEncoderDraw(pass, count, instances, first, first_instance);
    return !lunet_surface_faulted(surface);
}

int lunet_program_limits(LunetSurface *surface, uint64_t *buffer, uint64_t *uniform, uint32_t *slots,
                         uint32_t *attributes, uint32_t *stride, uint32_t *groups, uint32_t *attachments) {
    WGPULimits limits = WGPU_LIMITS_INIT;
    if (wgpuDeviceGetLimits(lunet_surface_device(surface), &limits) != WGPUStatus_Success) return 0;
    *buffer = limits.maxBufferSize;
    *uniform = limits.maxUniformBufferBindingSize;
    *slots = limits.maxVertexBuffers;
    *attributes = limits.maxVertexAttributes;
    *stride = limits.maxVertexBufferArrayStride;
    *groups = limits.maxBindGroups;
    *attachments = limits.maxColorAttachments;
    return 1;
}
