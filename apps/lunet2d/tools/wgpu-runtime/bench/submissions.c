#define _POSIX_C_SOURCE 200809L
#include <webgpu/wgpu.h>
#include <inttypes.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <time.h>
typedef struct { float x,y,u,v; uint32_t rgba; } Vertex;
typedef struct { float x,y,z,u,v; uint32_t rgba; } MeshVertex;
typedef struct LunetSurface LunetSurface;
typedef struct SpriteTexture SpriteTexture;
typedef struct SpriteRenderer SpriteRenderer;
typedef struct MeshRenderer MeshRenderer;
typedef struct Mesh Mesh;
typedef struct Depth Depth;
extern LunetSurface *lunet_surface_open(void *);
extern WGPUDevice lunet_surface_device(const LunetSurface *);
extern void lunet_surface_close(LunetSurface *);
extern SpriteRenderer *lunet_sprites_open(LunetSurface*,uint32_t);
extern void lunet_sprites_close(SpriteRenderer*);
extern SpriteTexture *lunet_texture_open(SpriteRenderer*,uint32_t,uint32_t,const uint8_t*);
extern void lunet_texture_close(SpriteTexture*);
extern int lunet_texture_read(SpriteRenderer*,SpriteTexture*,uint8_t*,size_t);
extern int lunet_sprites_draw(SpriteRenderer*,SpriteTexture*,SpriteTexture*,const Vertex*,uint32_t,int,int,int,void*,const float*,uint32_t,uint32_t,uint32_t,uint32_t,uint32_t);
extern MeshRenderer *lunet_mesh_renderer_open(LunetSurface*);
extern void lunet_mesh_renderer_close(MeshRenderer*);
extern Mesh *lunet_mesh_open(MeshRenderer*,const MeshVertex*,uint32_t,const uint32_t*,uint32_t);
extern void lunet_mesh_close(Mesh*);
extern Depth *lunet_depth_open(MeshRenderer*,uint32_t,uint32_t);
extern void lunet_depth_close(Depth*);
extern int lunet_mesh_draw(MeshRenderer*,Mesh*,Depth*,SpriteTexture*,SpriteTexture*,const float*,int,int,int,int,int,uint32_t,uint32_t,uint32_t,uint32_t);
#if BATCHED
extern void lunet_commands_begin(LunetSurface *);
extern int lunet_commands_end(LunetSurface *,int);
extern void lunet_commands_stats(LunetSurface*,uint32_t*,uint32_t*,uint64_t*);
extern int lunet_depth_clear(MeshRenderer *, Depth *, SpriteTexture *, float);
#else
extern int lunet_depth_clear(MeshRenderer *, Depth *, float);
#endif
static double ms(void) {
    struct timespec t; clock_gettime(CLOCK_MONOTONIC,&t); return t.tv_sec*1000.0+t.tv_nsec*1e-6;
}
#define CHECK(x) do { if (!(x)) { fprintf(stderr,"failed line %d\n",__LINE__); return 1; } } while(0)
int main(void) {
    enum { W=192, H=128, COUNT=160, WARM=12, ITER=60 };
    LunetSurface *ctx=lunet_surface_open(NULL); CHECK(ctx);
    SpriteRenderer *sprites=lunet_sprites_open(ctx,128); CHECK(sprites);
    MeshRenderer *meshes=lunet_mesh_renderer_open(ctx); CHECK(meshes);
    const uint8_t white[]={255,255,255,255};
    SpriteTexture *src=lunet_texture_open(sprites,1,1,white), *target=lunet_texture_open(sprites,W,H,NULL); CHECK(src&&target);
    Depth *depth=lunet_depth_open(meshes,W,H); CHECK(depth);
    const MeshVertex triangle[]={{-.08f,-.07f,0,0,0,0xffa04080},{.08f,-.07f,0,1,0,0xff40a0c0},{0,.09f,0,0,1,0xfff08050}};
    const uint32_t indices[]={0,1,2};
    Mesh *mesh=lunet_mesh_open(meshes,triangle,3,indices,3); CHECK(mesh);
    const Vertex clear[]={{-1,1,0,0,0xff120e21},{1,1,1,0,0xff120e21},{1,-1,1,1,0xff120e21},{-1,-1,0,1,0xff120e21}};
    double cpu=0, full=0;
    for (int f=0;f<WARM+ITER;f++) {
        double start=ms();
#if BATCHED
        lunet_commands_begin(ctx);
#endif
        CHECK(lunet_sprites_draw(sprites,target,src,clear,1,2,0,0,NULL,NULL,0,0,0,W,H));
#if BATCHED
        CHECK(lunet_depth_clear(meshes,depth,target,1));
#else
        CHECK(lunet_depth_clear(meshes,depth,1));
#endif
        for (int i=0;i<COUNT;i++) {
            float x=(i%16)*0.12f-0.9f, y=(i/16)*0.15f-0.76f;
            float mat[20]={1,0,0,0,0,1,0,0,0,0,1,0,x,y,0.4f,1,-1};
            CHECK(lunet_mesh_draw(meshes,mesh,depth,target,src,mat,2,0,0,0,3,0,0,W,H));
        }
        for (int i=0;i<COUNT;i++) {
            float x=(i%16)*0.12f-.94f,y=(i/16)*.15f-.74f;
            Vertex q[]={{x,y,0,0,0xffb0d020},{x+.03f,y,1,0,0xffb0d020},
                {x+.03f,y-.018f,1,1,0xffb0d020},{x,y-.018f,0,1,0xffb0d020}};
            CHECK(lunet_sprites_draw(sprites,target,src,q,1,2,0,0,NULL,NULL,0,0,0,W,H));
        }
#if BATCHED
        CHECK(lunet_commands_end(ctx,1));
#endif
        double ready=ms();
        wgpuDevicePoll(lunet_surface_device(ctx),1,NULL);
        if (f>=WARM) {cpu+=ready-start;full+=ms()-start;}
    }
    uint8_t pixels[W*H*4];
    CHECK(lunet_texture_read(sprites,target,pixels,sizeof(pixels)));
    uint64_t checksum=UINT64_C(14695981039346656037);
    for(size_t i=0;i<sizeof(pixels);i++) checksum=(checksum^pixels[i])*UINT64_C(1099511628211);
    printf("cpu_ms=%.3f waited_ms=%.3f pixel_fnv=%016" PRIx64,cpu/ITER,full/ITER,checksum);
#if BATCHED
    uint32_t passes,submits; uint64_t bytes;
    lunet_commands_stats(ctx,&passes,&submits,&bytes);
    printf(" passes=%u submits=%u upload_bytes=%" PRIu64,passes,submits,bytes);
#else
    printf(" passes=%d submits=%d",2*COUNT+2,2*COUNT+2);
#endif
    puts("");
    lunet_depth_close(depth); lunet_mesh_close(mesh); lunet_texture_close(target); lunet_texture_close(src);
    lunet_mesh_renderer_close(meshes); lunet_sprites_close(sprites); lunet_surface_close(ctx);
}
