#ifndef LUNET_WGPU_SPRITES_H
#define LUNET_WGPU_SPRITES_H
#include "surface.h"
typedef struct SpriteTexture SpriteTexture;
enum { LUNET_RENDER_FORMAT_SLOTS = 4 };
int lunet_target_slot(const SpriteTexture *texture);
WGPUTextureFormat lunet_target_format(LunetSurface *surface, int slot);
WGPUTextureView lunet_depth_view(void *handle);
WGPUBindGroup lunet_texture_group(SpriteTexture *texture, WGPUDevice device, WGPUBindGroupLayout layout, WGPUBuffer uniforms,
                                    WGPUSampler sampler, uint32_t slot, const WGPUBindGroupEntry *entries);
WGPUTextureView lunet_texture_view(const SpriteTexture *texture);
#endif
