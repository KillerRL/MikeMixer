#include <windows.h>
#include <mmdeviceapi.h>
#include <wrl/client.h>
#include <functiondiscoverykeys_devpkey.h>
#include <string>
#include <cstdio>
using Microsoft::WRL::ComPtr;
const PROPERTYKEY hardware={{0xa8b865dd,0x2e3d,0x4094,{0xad,0x97,0xe5,0x93,0xa7,0x0c,0x75,0xd6}},8};
const PROPERTYKEY wave={{0x233164c8,0x1b2c,0x4c7d,{0xbc,0x68,0xb6,0x71,0x68,0x7a,0x25,0x67}},1};
std::wstring get(IPropertyStore* store,const PROPERTYKEY& key){
    PROPVARIANT v{};
    std::wstring s;
    if(SUCCEEDED(store->GetValue(key,&v)) && v.vt==VT_LPWSTR && v.pwszVal)s=v.pwszVal;
    PropVariantClear(&v);
    return s;
}
// Windows audio policy interface. Only the endpoint name is changed.
struct __declspec(uuid("F8679F50-850A-41CF-9C72-430F290290C8")) Policy : IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetMixFormat()=0;
    virtual HRESULT STDMETHODCALLTYPE GetDeviceFormat()=0;
    virtual HRESULT STDMETHODCALLTYPE ResetDeviceFormat()=0;
    virtual HRESULT STDMETHODCALLTYPE SetDeviceFormat()=0;
    virtual HRESULT STDMETHODCALLTYPE GetProcessingPeriod()=0;
    virtual HRESULT STDMETHODCALLTYPE SetProcessingPeriod()=0;
    virtual HRESULT STDMETHODCALLTYPE GetShareMode()=0;
    virtual HRESULT STDMETHODCALLTYPE SetShareMode()=0;
    virtual HRESULT STDMETHODCALLTYPE GetPropertyValue()=0;
    virtual HRESULT STDMETHODCALLTYPE SetPropertyValue(LPCWSTR,BOOL,const PROPERTYKEY&,PROPVARIANT*)=0;
};
int main(){
    if(FAILED(CoInitializeEx(nullptr,COINIT_MULTITHREADED)))return 1;
    ComPtr<Policy> policy;
    CLSID cls;
    CLSIDFromString(L"{870AF99C-171D-4F9E-AF0D-E63DF40C2BC9}",&cls);
    if(FAILED(CoCreateInstance(cls,nullptr,CLSCTX_ALL,IID_PPV_ARGS(&policy))))return 5;
    ComPtr<IMMDeviceEnumerator> en;
    if(FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&en))))return 2;
    ComPtr<IMMDeviceCollection> devices;
    if(FAILED(en->EnumAudioEndpoints(eAll,DEVICE_STATE_ACTIVE,&devices)))return 3;
    UINT n=0;devices->GetCount(&n);
    const wchar_t* names[]={L"Main",L"Aux",L"B1",L"B2"};
    int count=0;
    for(UINT i=0;i<n;++i){
        ComPtr<IMMDevice> d;ComPtr<IPropertyStore> read;
        if(FAILED(devices->Item(i,&d)) || FAILED(d->OpenPropertyStore(STGM_READ,&read))) continue;
        if(_wcsicmp(get(read.Get(),hardware).c_str(),L"Root\\MikeMixerAudio"))continue;
        auto path=get(read.Get(),wave);
        auto id=path.substr(path.rfind(L'\\')+1);
        if(id.empty()||id.back()<L'0'||id.back()>L'3')continue;
        auto prefix=id.substr(0,id.size()-1);
        bool capture=!_wcsicmp(prefix.c_str(),L"wavein");
        if(!capture && _wcsicmp(prefix.c_str(),L"waveout"))continue;
        std::wstring label=std::wstring(L"MikeMixer ")+names[id.back()-L'0']+(capture?L" Capture":L" Playback");
        auto previous=get(read.Get(),PKEY_Device_FriendlyName);
        if(previous==label || previous==label+L" (MikeMixer Virtual Audio)"){count++;continue;}
        if(previous.find(L"(MikeMixer Virtual Audio)")==std::wstring::npos)continue;
        LPWSTR endpoint=nullptr;
        HRESULT hr=d->GetId(&endpoint);
        PROPVARIANT value{};value.vt=VT_LPWSTR;value.pwszVal=label.data();
        if(SUCCEEDED(hr))hr=policy->SetPropertyValue(endpoint,FALSE,PKEY_Device_DeviceDesc,&value);
        CoTaskMemFree(endpoint);
        wprintf(L"%s %08X\n",label.c_str(),hr);
        if(SUCCEEDED(hr))++count;
    }
    return count==8?0:4;
}
