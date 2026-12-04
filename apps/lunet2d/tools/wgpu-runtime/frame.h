#ifndef LUNET_WGPU_FRAME_H
#define LUNET_WGPU_FRAME_H
#include "surface.h"

typedef struct FrameCommands FrameCommands;
typedef struct { WGPUBuffer buffer; uint32_t offset; } Upload;

FrameCommands *lunet_surface_commands(LunetSurface *surface);
uint32_t lunet_surface_uniform_alignment(LunetSurface *surface);
FrameCommands *lunet_frame_new(LunetSurface *surface);
void lunet_frame_free(FrameCommands *frame);
void lunet_frame_open(FrameCommands *frame);
int lunet_frame_flush(FrameCommands *frame);
void lunet_frame_finish(FrameCommands *frame, int submit);
void lunet_frame_end_pass(FrameCommands *frame);
WGPURenderPassEncoder lunet_frame_pass(FrameCommands *frame, WGPUTextureView color, WGPUTextureView depth,
                                     const WGPUColor *clear_color, const float *clear_depth);
WGPURenderPassEncoder lunet_frame_pass_stencil(FrameCommands *frame, WGPUTextureView color, WGPUTextureView depth,
    const WGPUColor *clear_color, const float *clear_depth, const uint32_t *clear_stencil);
Upload lunet_frame_upload(FrameCommands *frame, const void *data, uint32_t size, uint32_t reserve, uint32_t alignment);
int lunet_frame_write_buffer(FrameCommands *frame, WGPUBuffer destination, uint32_t offset, const void *data, uint32_t bytes);
void lunet_frame_stats(FrameCommands *frame, uint32_t *passes, uint32_t *submits, uint64_t *upload_bytes);
#endif
