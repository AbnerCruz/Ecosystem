#include "frame.h"
#include <stdlib.h>
#include <string.h>

typedef struct UploadPage {
    struct UploadPage *next;
    WGPUBuffer buffer;
    uint32_t used, uploaded, dirty_end;
    uint8_t *data;
} UploadPage;

enum { PAGE_BYTES = 1024 * 1024 };

struct FrameCommands {
    LunetSurface *surface;
    WGPUCommandEncoder encoder;
    WGPURenderPassEncoder pass;
    WGPUTextureView color, depth;
    UploadPage *pages;
    uint32_t passes, submits;
    uint64_t upload_bytes;
};

FrameCommands *lunet_frame_new(LunetSurface *surface) {
    FrameCommands *frame = calloc(1, sizeof(*frame));
    if (frame) frame->surface = surface;
    return frame;
}

void lunet_frame_end_pass(FrameCommands *frame) {
    if (!frame->pass) return;
    wgpuRenderPassEncoderEnd(frame->pass);
    wgpuRenderPassEncoderRelease(frame->pass);
    frame->pass = NULL;
    frame->color = frame->depth = NULL;
}

int lunet_frame_flush(FrameCommands *frame) {
    lunet_frame_end_pass(frame);
    if (!frame->encoder) return !lunet_surface_faulted(frame->surface);
    WGPUCommandBuffer commands = wgpuCommandEncoderFinish(frame->encoder, NULL);
    wgpuCommandEncoderRelease(frame->encoder);
    frame->encoder = NULL;
    int success = commands && !lunet_surface_faulted(frame->surface);
    if (success) {
        WGPUQueue queue = lunet_surface_queue(frame->surface);
        for (UploadPage *page = frame->pages; page; page = page->next) {
            if (page->dirty_end <= page->uploaded) continue;
            uint32_t size = page->dirty_end - page->uploaded;
            wgpuQueueWriteBuffer(queue, page->buffer, page->uploaded, page->data + page->uploaded, size);
            page->uploaded = page->dirty_end;
            frame->upload_bytes += size;
        }
        wgpuQueueSubmit(queue, 1, &commands);
        frame->submits++;
    }
    if (commands) wgpuCommandBufferRelease(commands);
    return success;
}

void lunet_frame_finish(FrameCommands *frame, int submit) {
    if (!frame) return;
    if (submit) { lunet_frame_flush(frame); return; }
    lunet_frame_end_pass(frame);
    if (frame->encoder) wgpuCommandEncoderRelease(frame->encoder);
    frame->encoder = NULL;
}

void lunet_frame_free(FrameCommands *frame) {
    if (!frame) return;
    lunet_frame_finish(frame, 0);
    while (frame->pages) {
        UploadPage *page = frame->pages;
        frame->pages = page->next;
        wgpuBufferRelease(page->buffer);
        free(page->data);
        free(page);
    }
    free(frame);
}

void lunet_frame_open(FrameCommands *frame) {
    // Writes from the next frame are enqueued after the previous frame's submit.
    for (UploadPage *page = frame->pages; page; page = page->next) page->used = page->uploaded = page->dirty_end = 0;
    frame->passes = frame->submits = 0;
    frame->upload_bytes = 0;
}

WGPURenderPassEncoder lunet_frame_pass(FrameCommands *frame, WGPUTextureView color, WGPUTextureView depth,
                                     const WGPUColor *clear_color, const float *clear_depth) {
    return lunet_frame_pass_stencil(frame, color, depth, clear_color, clear_depth, NULL);
}

WGPURenderPassEncoder lunet_frame_pass_stencil(FrameCommands *frame, WGPUTextureView color, WGPUTextureView depth,
                                     const WGPUColor *clear_color, const float *clear_depth, const uint32_t *clear_stencil) {
    if (frame->pass && frame->color == color && frame->depth == depth && !clear_color && !clear_depth && !clear_stencil)
        return frame->pass;
    lunet_frame_end_pass(frame);
    if (!frame->encoder) frame->encoder = wgpuDeviceCreateCommandEncoder(lunet_surface_device(frame->surface), NULL);
    if (!frame->encoder) return NULL;
    WGPURenderPassColorAttachment ca = WGPU_RENDER_PASS_COLOR_ATTACHMENT_INIT;
    ca.view = color;
    ca.loadOp = clear_color ? WGPULoadOp_Clear : WGPULoadOp_Load;
    ca.storeOp = WGPUStoreOp_Store;
    if (clear_color) ca.clearValue = *clear_color;
    WGPURenderPassDepthStencilAttachment da = WGPU_RENDER_PASS_DEPTH_STENCIL_ATTACHMENT_INIT;
    da.view = depth;
    da.depthLoadOp = clear_depth ? WGPULoadOp_Clear : WGPULoadOp_Load;
    da.depthStoreOp = WGPUStoreOp_Store;
    da.stencilLoadOp = clear_stencil ? WGPULoadOp_Clear : WGPULoadOp_Load;
    da.stencilStoreOp = WGPUStoreOp_Store;
    if (clear_stencil) da.stencilClearValue = *clear_stencil;
    if (clear_depth) da.depthClearValue = *clear_depth;
    WGPURenderPassDescriptor desc = WGPU_RENDER_PASS_DESCRIPTOR_INIT;
    desc.colorAttachmentCount = color ? 1 : 0;
    desc.colorAttachments = color ? &ca : NULL;
    desc.depthStencilAttachment = depth ? &da : NULL;
    frame->pass = wgpuCommandEncoderBeginRenderPass(frame->encoder, &desc);
    frame->color = color;
    frame->depth = depth;
    frame->passes++;
    return frame->pass;
}

Upload lunet_frame_upload(FrameCommands *frame, const void *data, uint32_t size, uint32_t reserve, uint32_t alignment) {
    if (reserve > PAGE_BYTES || size > reserve || !alignment) return (Upload){0};
    UploadPage **entry = &frame->pages;
    uint32_t offset = 0;
    while (*entry) {
        offset = ((*entry)->used + alignment - 1) / alignment * alignment;
        if (offset <= PAGE_BYTES - reserve) break;
        entry = &(*entry)->next;
    }
    if (!*entry) {
        UploadPage *page = calloc(1, sizeof(*page));
        if (!page) return (Upload){0};
        page->data = calloc(1, PAGE_BYTES);
        if (!page->data) { free(page); return (Upload){0}; }
        WGPUBufferDescriptor desc = WGPU_BUFFER_DESCRIPTOR_INIT;
        desc.size = PAGE_BYTES;
        desc.usage = WGPUBufferUsage_CopyDst | WGPUBufferUsage_CopySrc | WGPUBufferUsage_Vertex | WGPUBufferUsage_Uniform;
        page->buffer = wgpuDeviceCreateBuffer(lunet_surface_device(frame->surface), &desc);
        if (!page->buffer) { free(page->data); free(page); return (Upload){0}; }
        *entry = page;
        offset = 0;
    }
    UploadPage *page = *entry;
    page->used = offset + reserve;
    if (size) {
        // Commands keep distinct offsets. Clear inter-request padding so cached
        // CPU pages never send previous-frame contents as new uniform data.
        memset(page->data + page->dirty_end, 0, offset - page->dirty_end);
        memcpy(page->data + offset, data, size);
        page->dirty_end = offset + size;
    }
    return (Upload){page->buffer, offset};
}

int lunet_frame_write_buffer(FrameCommands *frame, WGPUBuffer destination, uint32_t offset,
                            const void *data, uint32_t bytes) {
    if (lunet_surface_faulted(frame->surface)) return 0;
    if (!frame->encoder || bytes > PAGE_BYTES) {
        if (!lunet_frame_flush(frame)) return 0;
        wgpuQueueWriteBuffer(lunet_surface_queue(frame->surface), destination, offset, data, bytes);
        frame->upload_bytes += bytes;
        return !lunet_surface_faulted(frame->surface);
    }

    Upload staging = lunet_frame_upload(frame, data, bytes, bytes, 4);
    if (!staging.buffer) return 0;
    // Copies execute at their encoder position. The staging pages use immutable
    // ranges and are uploaded before the queue executes this command buffer.
    lunet_frame_end_pass(frame);
    wgpuCommandEncoderCopyBufferToBuffer(frame->encoder, staging.buffer, staging.offset, destination, offset, bytes);
    return !lunet_surface_faulted(frame->surface);
}

void lunet_frame_stats(FrameCommands *frame, uint32_t *passes, uint32_t *submits, uint64_t *upload_bytes) {
    *passes = frame->passes;
    *submits = frame->submits;
    *upload_bytes = frame->upload_bytes;
}
