#ifndef LUNET_WGPU_SPRITES_H
#define LUNET_WGPU_SPRITES_H
#include "surface.h"
typedef struct SpriteTexture SpriteTexture;
WGPUTextureView lunet_texture_view(const SpriteTexture *texture);
#endif
