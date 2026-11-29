#ifndef LUNET_WGPU_SURFACE_H
#define LUNET_WGPU_SURFACE_H

#include <webgpu/wgpu.h>

typedef struct LunetSurface LunetSurface;
LunetSurface *lunet_surface_open(void *native_window);
void lunet_surface_retain(LunetSurface *surface);
int lunet_pop_validation(WGPUDevice device, char *error, size_t capacity);
void lunet_surface_close(LunetSurface *surface);
int lunet_surface_faulted(const LunetSurface *surface);
uint32_t lunet_surface_max_texture_2d(const LunetSurface *surface);
WGPUDevice lunet_surface_device(const LunetSurface *surface);
WGPUQueue lunet_surface_queue(const LunetSurface *surface);
WGPUTextureFormat lunet_surface_format(const LunetSurface *surface);
WGPUTextureView lunet_surface_view(const LunetSurface *surface);
int lunet_surface_begin(LunetSurface *surface, uint32_t width, uint32_t height);
int lunet_surface_end(LunetSurface *surface, int present);

#endif
