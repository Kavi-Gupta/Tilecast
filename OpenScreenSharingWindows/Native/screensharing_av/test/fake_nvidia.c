// A stand-in for the NVIDIA driver, so the NVDEC path can be tested without an NVIDIA GPU. Device
// memory is host memory, and every decoded frame holds a known pattern instead of the picture.
// FAKE_NV selects a failure: no444 (a GPU before Turing), decodefail or copyfail (a reset driver).
#include <windows.h>
#include <stdio.h>
#include <ffnvcodec/dynlink_cuda.h>
#include <ffnvcodec/dynlink_cuviddec.h>
#include <ffnvcodec/dynlink_nvcuvid.h>
static int mode(const char*m){char b[64]="";GetEnvironmentVariableA("FAKE_NV",b,64);return !strcmp(b,m);}
#define X __declspec(dllexport)
#ifdef CUDA
static int ctxs;
X int cuCtxCreate_v2(CUcontext*c,unsigned f,CUdevice d){ctxs++;*c=(CUcontext)(size_t)ctxs;return 0;}
X int cuDeviceGet(CUdevice*d,int i){*d=0;return 0;}
X int cuDeviceGetAttribute(int*v,int a,CUdevice d){*v=256;return 0;}
X int cuMemAlloc_v2(CUdeviceptr*p,size_t n){*p=(CUdeviceptr)calloc(1,n);return 0;}
X int cuMemFree_v2(CUdeviceptr p){free((void*)p);return 0;}
static int cp(const CUDA_MEMCPY2D*c){
 const char*s=c->srcMemoryType==CU_MEMORYTYPE_HOST?c->srcHost:(char*)c->srcDevice; char*d=c->dstMemoryType==CU_MEMORYTYPE_HOST?c->dstHost:(char*)c->dstDevice;
 if(mode("copyfail")&&c->dstMemoryType==CU_MEMORYTYPE_HOST)return 999;
 for(size_t y=0;y<c->Height;y++)memcpy(d+(y+c->dstY)*c->dstPitch,s+(y+c->srcY)*c->srcPitch,c->WidthInBytes);return 0;}
X int cuMemcpy2D_v2(const CUDA_MEMCPY2D*c){return cp(c);}
X int cuMemcpy2DAsync_v2(const CUDA_MEMCPY2D*c,CUstream s){return cp(c);}
X int cuGetErrorName(int e,const char**s){*s="E";return 0;}
X int cuGetErrorString(int e,const char**s){*s="e";return 0;}
X int zero(void){return 0;}
#else
typedef struct{int w,h,wide,maps;}D;
X int cuvidGetDecoderCaps(CUVIDDECODECAPS*c){int f=c->eChromaFormat==cudaVideoChromaFormat_444;c->bIsSupported=!(f&&mode("no444"));c->nMaxWidth=c->nMaxHeight=8192;c->nMinWidth=c->nMinHeight=144;c->nMaxMBCount=262144;return 0;}
X int cuvidCreateDecoder(CUvideodecoder*o,CUVIDDECODECREATEINFO*i){D*d=calloc(1,sizeof*d);d->w=i->ulTargetWidth;d->h=i->ulTargetHeight;d->wide=i->OutputFormat==cudaVideoSurfaceFormat_YUV444_16Bit;*o=d;return 0;}
X int cuvidDestroyDecoder(CUvideodecoder d){free(d);return 0;}
X int cuvidDecodePicture(CUvideodecoder d,CUVIDPICPARAMS*p){return mode("decodefail")?999:0;}
X int cuvidMapVideoFrame64(CUvideodecoder v,int i,unsigned long long*p,unsigned*pitch,CUVIDPROCPARAMS*pp){D*d=v;int bp=d->wide?2:1;*pitch=(d->w*bp+511)&~511;char*m=malloc((size_t)*pitch*d->h*3);
 for(int k=0;k<3;k++)for(int y=0;y<d->h;y++)for(int x=0;x<d->w;x++){int q=(k*50+x+y*3);char*r=m+(size_t)*pitch*(k*d->h+y);if(d->wide)((unsigned short*)r)[x]=(q&1023)<<6;else r[x]=q;}
 *p=(size_t)m;return 0;}
X int cuvidUnmapVideoFrame64(CUvideodecoder d,unsigned long long p){free((void*)(size_t)p);return 0;}
X int zero(void){return 0;}
#endif
