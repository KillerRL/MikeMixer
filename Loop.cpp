#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <wrl.h>
#include <avrt.h>
using namespace Microsoft::WRL;
struct Handler : RuntimeClass<RuntimeClassFlags<ClassicCom>,IActivateAudioInterfaceCompletionHandler,FtmBase> {
 HANDLE ready=CreateEvent(nullptr,FALSE,FALSE,nullptr);
 HRESULT result=E_FAIL;
 ComPtr<IAudioClient> client;
 ~Handler(){CloseHandle(ready);}
 STDMETHOD(ActivateCompleted)(IActivateAudioInterfaceAsyncOperation* op) override {
  ComPtr<IUnknown> obj;
  HRESULT hr=op->GetActivateResult(&result,&obj);
  if(FAILED(hr)) result=hr;
  else if(SUCCEEDED(result)) result=obj.As(&client);
  SetEvent(ready);
  return S_OK;
 }
};
struct Event {
 HANDLE h=CreateEvent(nullptr,FALSE,FALSE,nullptr);
 ~Event(){ CloseHandle(h); }
};
#define CHECK(call) if(auto hr=(call); FAILED(hr)) return hr
using Push=void(*)(const float*,int);
static HRESULT run(DWORD pid,HANDLE stop,Push push,int ms){
 AUDIOCLIENT_ACTIVATION_PARAMS params{};
 params.ActivationType=AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
 params.ProcessLoopbackParams={pid,PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE};
 PROPVARIANT pv{};
 pv.vt=VT_BLOB;
 pv.blob={sizeof(params),reinterpret_cast<BYTE*>(&params)};
 auto done=Make<Handler>();
 ComPtr<IActivateAudioInterfaceAsyncOperation> op;
 CHECK(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,__uuidof(IAudioClient),&pv,done.Get(),&op));
 if(WaitForSingleObject(done->ready,5000)!=WAIT_OBJECT_0) return E_PENDING;
 CHECK(done->result);
 Event data;
 auto c=done->client;
 WAVEFORMATEX fmt={WAVE_FORMAT_IEEE_FLOAT,2,48000,384000,8,32,0};
 CHECK(c->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK|AUDCLNT_STREAMFLAGS_EVENTCALLBACK|AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,ms*10000LL,0,&fmt,nullptr));
 ComPtr<IAudioCaptureClient> in;
 CHECK(c->GetService(IID_PPV_ARGS(&in)));
 CHECK(c->SetEventHandle(data.h));
 CHECK(c->Start());
 push(nullptr,0);
 HANDLE events[]={stop,data.h};
 while(WaitForMultipleObjects(2,events,FALSE,INFINITE)==WAIT_OBJECT_0+1){
  UINT32 n;
  for(;;){
   CHECK(in->GetNextPacketSize(&n));
   if(!n)break;
   BYTE* bytes; DWORD flags;
   CHECK(in->GetBuffer(&bytes,&n,&flags,nullptr,nullptr));
   push(flags&AUDCLNT_BUFFERFLAGS_SILENT?nullptr:reinterpret_cast<float*>(bytes),n*2);
   CHECK(in->ReleaseBuffer(n));
  }
 }
 return c->Stop();
}
extern "C" __declspec(dllexport) HRESULT CaptureApp(DWORD pid,HANDLE stop,Push push,int ms){
 CHECK(CoInitializeEx(nullptr,COINIT_MULTITHREADED));
 DWORD index=0;
 auto task=AvSetMmThreadCharacteristicsW(L"Audio",&index);
 auto hr=run(pid,stop,push,ms);
 if(task)AvRevertMmThreadCharacteristics(task);
 CoUninitialize();
 return hr;
}

// USBIP-Audio uses 24 bits in 32-bit slots. Physical stereo endpoints use
// packed PCM16. Only the render side is exclusive; capture stays shared.
using Pull = void (*)(INT32*, int);
static HRESULT renderExclusive(LPCWSTR id, HANDLE stop, Pull pull, bool pcm16) {
 ComPtr<IMMDeviceEnumerator> en;
 CHECK(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&en)));
 ComPtr<IMMDevice> d;
 CHECK(en->GetDevice(id,&d));
 ComPtr<IAudioClient> c;
 CHECK(d->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,(void**)&c));
 WAVEFORMATEXTENSIBLE fmt{};
 fmt.Format={WAVE_FORMAT_EXTENSIBLE,2,48000,384000,8,32,22};
 fmt.Samples.wValidBitsPerSample=24;
 fmt.dwChannelMask=3;
 fmt.SubFormat={1,0,0x10,{0x80,0,0,0xaa,0,0x38,0x9b,0x71}};
 constexpr REFERENCE_TIME period=30000; // 3 ms
 WAVEFORMATEX stereo={WAVE_FORMAT_PCM,2,48000,192000,4,16,0};
 auto format=pcm16 ? &stereo : &fmt.Format;
 Event data;
 CHECK(c->Initialize(AUDCLNT_SHAREMODE_EXCLUSIVE,AUDCLNT_STREAMFLAGS_EVENTCALLBACK,
     period,period,format,nullptr));
 CHECK(c->SetEventHandle(data.h));
 UINT32 frames;
 CHECK(c->GetBufferSize(&frames));
 if(frames!=144)return E_UNEXPECTED;
 ComPtr<IAudioRenderClient> out;
 CHECK(c->GetService(IID_PPV_ARGS(&out)));
 BYTE* buf;
 CHECK(out->GetBuffer(frames,&buf));
 ZeroMemory(buf,frames*format->nBlockAlign);
 CHECK(out->ReleaseBuffer(frames,0));
 CHECK(c->Start());
 // Some A2DP drivers pause during negotiation after the first callbacks.
 // Prime with silence before admitting live samples to the queue.
 const auto until=GetTickCount64()+(pcm16 ? 170 : 0);
 bool ready=false;
 HANDLE events[]={stop,data.h};
 for(;;){
  DWORD result=WaitForMultipleObjects(2,events,FALSE,2000);
  if(result==WAIT_OBJECT_0)break;
  if(result!=WAIT_OBJECT_0+1)return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
  CHECK(out->GetBuffer(frames,&buf));
  if(!ready && pcm16 && GetTickCount64()<until){
   CHECK(out->ReleaseBuffer(frames,AUDCLNT_BUFFERFLAGS_SILENT));
   continue;
  }
  if(!ready){ pull(nullptr,0); ready=true; }
  if(pcm16){
   INT32 samples[288];
   pull(samples,frames*2);
   auto dest=reinterpret_cast<INT16*>(buf);
   for(UINT32 i=0;i<frames*2;i++)dest[i]=static_cast<INT16>(samples[i]>>16);
  }else pull(reinterpret_cast<INT32*>(buf),frames*2);
  CHECK(out->ReleaseBuffer(frames,0));
 }
 return c->Stop();
}
extern "C" __declspec(dllexport) HRESULT RenderExclusive(LPCWSTR id,HANDLE stop,Pull pull,BOOL pcm16){
 CHECK(CoInitializeEx(nullptr,COINIT_MULTITHREADED));
 DWORD index=0;
 auto task=AvSetMmThreadCharacteristicsW(L"Pro Audio",&index);
 auto hr=renderExclusive(id,stop,pull,pcm16!=FALSE);
 if(task)AvRevertMmThreadCharacteristics(task);
 CoUninitialize();
 return hr;
}
