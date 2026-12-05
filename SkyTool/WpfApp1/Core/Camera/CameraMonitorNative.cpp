// Current-window transport prototype. WGC supplies the game's presented image;
// two independent D3D11 devices exchange a GPU-only shared NT texture using
// nonblocking keyed mutexes. No game hooks, CPU pixel readback or simulation.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <d3d11_1.h>
#include <dxgi1_2.h>
#include <d3dcompiler.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <atomic>
#include <mutex>
#include <memory>
#include <algorithm>

using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;
using ::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess;

struct MonitorStats {
    unsigned size,width,height,closed;
    unsigned long long received,shared,presented,dropped,opens,rebuilds,lastFrame;
    HRESULT error; unsigned reserved;
    LUID adapter;
};
static_assert(sizeof(MonitorStats)==88,"monitor stats ABI");

struct MonitorSession:std::enable_shared_from_this<MonitorSession> {
    std::atomic<bool> stopped{false},closed{false};
    std::mutex gate;
    HWND source{},host{};DWORD pid{};HANDLE sharedHandle{};
    com_ptr<ID3D11Device> producer,consumer;
    com_ptr<ID3D11DeviceContext> produceContext,consumeContext;
    com_ptr<ID3D11Texture2D> sharedTexture,openedTexture;
    com_ptr<IDXGIKeyedMutex> writeMutex,readMutex;
    com_ptr<ID3D11ShaderResourceView> shaderView;
    com_ptr<IDXGISwapChain1> swapchain;
    com_ptr<ID3D11RenderTargetView> renderView;
    com_ptr<ID3D11VertexShader> vertexShader;
    com_ptr<ID3D11PixelShader> pixelShader;
    com_ptr<ID3D11SamplerState> sampler;
    com_ptr<IDXGIAdapter> adapter;
    IDirect3DDevice captureDevice{nullptr};
    GraphicsCaptureItem item{nullptr};
    Direct3D11CaptureFramePool pool{nullptr};
    GraphicsCaptureSession capture{nullptr};
    event_token arrived{},ended{};
    MonitorStats stats{sizeof(MonitorStats)};
    bool pending{};unsigned viewWidth{},viewHeight{};
    winrt::Windows::Graphics::SizeInt32 poolSize{};
    unsigned long long lastAccepted{};

    ~MonitorSession(){if(sharedHandle)CloseHandle(sharedHandle);}
    static void Device(IDXGIAdapter* gpu,com_ptr<ID3D11Device>& device,com_ptr<ID3D11DeviceContext>& context){
        D3D_FEATURE_LEVEL level;
        check_hresult(D3D11CreateDevice(gpu,gpu?D3D_DRIVER_TYPE_UNKNOWN:D3D_DRIVER_TYPE_HARDWARE,nullptr,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,device.put(),&level,context.put()));
    }
    void Start(HWND window,DWORD expectedPid){
        source=window;pid=expectedPid;DWORD actual=0;GetWindowThreadProcessId(source,&actual);
        if(!IsWindow(source)||actual!=pid)throw hresult_invalid_argument();
        if(!GraphicsCaptureSession::IsSupported())throw hresult_error(E_NOTIMPL,L"Windows capture is unavailable");
        Device(nullptr,producer,produceContext);
        check_hresult(producer.as<IDXGIDevice>()->GetAdapter(adapter.put()));
        DXGI_ADAPTER_DESC desc{};check_hresult(adapter->GetDesc(&desc));stats.adapter=desc.AdapterLuid;
        Device(adapter.get(),consumer,consumeContext);
        com_ptr<IInspectable> inspectable;check_hresult(CreateDirect3D11DeviceFromDXGIDevice(producer.as<IDXGIDevice>().get(),inspectable.put()));
        captureDevice=inspectable.as<IDirect3DDevice>();
        auto interop=get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
        check_hresult(interop->CreateForWindow(source,guid_of<GraphicsCaptureItem>(),put_abi(item)));
        poolSize=item.Size();if(poolSize.Width<1||poolSize.Height<1)throw hresult_invalid_argument();
        pool=Direct3D11CaptureFramePool::CreateFreeThreaded(captureDevice,DirectXPixelFormat::B8G8R8A8UIntNormalized,3,poolSize);
        capture=pool.CreateCaptureSession(item);
        try{capture.IsCursorCaptureEnabled(false);}catch(hresult_error const&){}
        auto weak=weak_from_this();
        arrived=pool.FrameArrived([weak](auto const& frames,auto const&){if(auto self=weak.lock())self->Frame(frames);});
        ended=item.Closed([weak](auto const&,auto const&){if(auto self=weak.lock())self->closed=true;});
        capture.StartCapture();
    }
    void Stop(){
        stopped=true;
        if(pool&&arrived.value)pool.FrameArrived(arrived);
        if(item&&ended.value)item.Closed(ended);
        if(capture){capture.Close();capture=nullptr;}if(pool){pool.Close();pool=nullptr;}
        std::lock_guard<std::mutex> lock(gate);
        host=nullptr;swapchain=nullptr;renderView=nullptr;
    }
    void Attach(HWND window){
        std::lock_guard<std::mutex> lock(gate);
        if(host==window)return;
        consumeContext->OMSetRenderTargets(0,nullptr,nullptr);
        renderView=nullptr;swapchain=nullptr;host=window;viewWidth=viewHeight=0;
    }
    void Shared(unsigned width,unsigned height){
        shaderView=nullptr;readMutex=nullptr;writeMutex=nullptr;openedTexture=nullptr;sharedTexture=nullptr;
        if(sharedHandle){CloseHandle(sharedHandle);sharedHandle=nullptr;}pending=false;
        D3D11_TEXTURE2D_DESC td{};td.Width=width;td.Height=height;td.MipLevels=td.ArraySize=1;
        td.Format=DXGI_FORMAT_B8G8R8A8_UNORM;td.SampleDesc.Count=1;td.Usage=D3D11_USAGE_DEFAULT;
        td.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;
        td.MiscFlags=D3D11_RESOURCE_MISC_SHARED_NTHANDLE|D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX;
        check_hresult(producer->CreateTexture2D(&td,nullptr,sharedTexture.put()));writeMutex=sharedTexture.as<IDXGIKeyedMutex>();
        check_hresult(sharedTexture.as<IDXGIResource1>()->CreateSharedHandle(nullptr,DXGI_SHARED_RESOURCE_READ|DXGI_SHARED_RESOURCE_WRITE,nullptr,&sharedHandle));
        check_hresult(consumer.as<ID3D11Device1>()->OpenSharedResource1(sharedHandle,__uuidof(ID3D11Texture2D),openedTexture.put_void()));
        readMutex=openedTexture.as<IDXGIKeyedMutex>();check_hresult(consumer->CreateShaderResourceView(openedTexture.get(),nullptr,shaderView.put()));
        stats.width=width;stats.height=height;stats.opens++;stats.rebuilds++;
    }
    void Shaders(){
        if(vertexShader)return;
        const char* sourceCode="Texture2D image:register(t0);SamplerState sampleState:register(s0);"
            "struct V{float4 p:SV_POSITION;float2 uv:TEXCOORD0;};"
            "V vs(uint id:SV_VertexID){V v;v.uv=float2((id<<1)&2,id&2);v.p=float4(v.uv*float2(2,-2)+float2(-1,1),0,1);return v;}"
            "float4 ps(V v):SV_TARGET{return float4(image.Sample(sampleState,v.uv).rgb,1);}";
        com_ptr<ID3DBlob> vs,ps,error;
        check_hresult(D3DCompile(sourceCode,strlen(sourceCode),nullptr,nullptr,nullptr,"vs","vs_4_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,vs.put(),error.put()));
        error=nullptr;check_hresult(D3DCompile(sourceCode,strlen(sourceCode),nullptr,nullptr,nullptr,"ps","ps_4_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,ps.put(),error.put()));
        check_hresult(consumer->CreateVertexShader(vs->GetBufferPointer(),vs->GetBufferSize(),nullptr,vertexShader.put()));
        check_hresult(consumer->CreatePixelShader(ps->GetBufferPointer(),ps->GetBufferSize(),nullptr,pixelShader.put()));
        D3D11_SAMPLER_DESC sd{};sd.Filter=D3D11_FILTER_MIN_MAG_MIP_LINEAR;sd.AddressU=sd.AddressV=sd.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;sd.MaxLOD=D3D11_FLOAT32_MAX;
        check_hresult(consumer->CreateSamplerState(&sd,sampler.put()));
    }
    void Draw(){
        if(!host||!IsWindow(host)||!IsWindowVisible(host))return;
        RECT r{};GetClientRect(host,&r);unsigned w=r.right-r.left,h=r.bottom-r.top;if(!w||!h)return;
        Shaders();
        if(!swapchain){
            com_ptr<IDXGIFactory2> factory;check_hresult(adapter->GetParent(__uuidof(IDXGIFactory2),factory.put_void()));
            DXGI_SWAP_CHAIN_DESC1 desc{};desc.Width=w;desc.Height=h;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
            desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.BufferCount=2;desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
            check_hresult(factory->CreateSwapChainForHwnd(consumer.get(),host,&desc,nullptr,nullptr,swapchain.put()));
            factory->MakeWindowAssociation(host,DXGI_MWA_NO_ALT_ENTER);viewWidth=w;viewHeight=h;
        }else if(w!=viewWidth||h!=viewHeight){
            consumeContext->OMSetRenderTargets(0,nullptr,nullptr);renderView=nullptr;
            check_hresult(swapchain->ResizeBuffers(0,w,h,DXGI_FORMAT_UNKNOWN,0));viewWidth=w;viewHeight=h;
        }
        if(!renderView){com_ptr<ID3D11Texture2D> back;check_hresult(swapchain->GetBuffer(0,__uuidof(ID3D11Texture2D),back.put_void()));check_hresult(consumer->CreateRenderTargetView(back.get(),nullptr,renderView.put()));}
        float black[4]={0.02f,0.025f,0.035f,1};consumeContext->ClearRenderTargetView(renderView.get(),black);
        float scale=std::min(float(w)/stats.width,float(h)/stats.height);
        D3D11_VIEWPORT viewport{(w-stats.width*scale)/2,(h-stats.height*scale)/2,stats.width*scale,stats.height*scale,0,1};
        auto target=renderView.get();consumeContext->OMSetRenderTargets(1,&target,nullptr);consumeContext->RSSetViewports(1,&viewport);
        consumeContext->IASetInputLayout(nullptr);consumeContext->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        consumeContext->VSSetShader(vertexShader.get(),nullptr,0);consumeContext->PSSetShader(pixelShader.get(),nullptr,0);
        auto texture=shaderView.get();auto sample=sampler.get();consumeContext->PSSetShaderResources(0,1,&texture);consumeContext->PSSetSamplers(0,1,&sample);
        consumeContext->Draw(3,0);
        ID3D11ShaderResourceView* none=nullptr;consumeContext->PSSetShaderResources(0,1,&none);
        HRESULT hr=swapchain->Present(0,DXGI_PRESENT_DO_NOT_WAIT);
        if(hr==DXGI_ERROR_WAS_STILL_DRAWING){stats.dropped++;return;}check_hresult(hr);if(hr==S_OK)stats.presented++;
    }
    void Consume(){
        if(!pending)return;HRESULT hr=readMutex->AcquireSync(1,0);if(hr==WAIT_TIMEOUT){stats.dropped++;return;}if(hr!=S_OK)throw hresult_error(FAILED(hr)?hr:E_FAIL);
        pending=false;
        try{Draw();consumeContext->Flush();check_hresult(readMutex->ReleaseSync(0));}catch(...){consumeContext->Flush();readMutex->ReleaseSync(0);throw;}
    }
    void Frame(Direct3D11CaptureFramePool const& frames)noexcept{
        if(stopped)return;
        try{
            auto frame=frames.TryGetNextFrame();if(!frame)return;
            std::unique_lock<std::mutex> lock(gate,std::try_to_lock);if(!lock.owns_lock())return;
            if(stopped||FAILED(stats.error))return;stats.received++;
            DWORD actual=0;GetWindowThreadProcessId(source,&actual);if(actual!=pid||!IsWindow(source)){closed=true;return;}
            Consume();unsigned long long now=GetTickCount64();
            if(now-lastAccepted<33){stats.dropped++;return;}lastAccepted=now;
            auto size=frame.ContentSize();if(size.Width<1||size.Height<1||size.Width>8192||size.Height>8192)return;
            com_ptr<ID3D11Texture2D> texture;check_hresult(frame.Surface().as<IDirect3DDxgiInterfaceAccess>()->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));
            D3D11_TEXTURE2D_DESC td{};texture->GetDesc(&td);
            unsigned width=std::min((unsigned)size.Width,td.Width),height=std::min((unsigned)size.Height,td.Height);
            if(!sharedTexture||width!=stats.width||height!=stats.height)Shared(width,height);
            if(!pending){
                HRESULT hr=writeMutex->AcquireSync(0,0);
                if(hr==WAIT_TIMEOUT)stats.dropped++;
                else {if(hr!=S_OK)throw hresult_error(FAILED(hr)?hr:E_FAIL);D3D11_BOX box{0,0,0,width,height,1};produceContext->CopySubresourceRegion(sharedTexture.get(),0,0,0,0,texture.get(),0,&box);produceContext->Flush();
                    check_hresult(writeMutex->ReleaseSync(1));pending=true;stats.shared++;stats.lastFrame=now;}
            }else stats.dropped++;
            Consume();frame.Close();
            if(size.Width!=poolSize.Width||size.Height!=poolSize.Height){pool.Recreate(captureDevice,DirectXPixelFormat::B8G8R8A8UIntNormalized,3,size);poolSize=size;}
        }catch(hresult_error const& e){std::lock_guard<std::mutex> lock(gate);stats.error=e.code();}
        catch(...){std::lock_guard<std::mutex> lock(gate);stats.error=E_FAIL;}
    }
};

using MonitorHandle=std::shared_ptr<MonitorSession>;
struct Apartment {HRESULT result=RoInitialize(RO_INIT_MULTITHREADED);~Apartment(){if(SUCCEEDED(result))RoUninitialize();}};
extern "C" __declspec(dllexport) HRESULT __stdcall SkyMonitorCreate(HWND source,DWORD pid,void** output)noexcept{
    if(!output)return E_POINTER;*output=nullptr;
    try{Apartment apartment;if(FAILED(apartment.result)&&apartment.result!=RPC_E_CHANGED_MODE)return apartment.result;
        auto monitor=std::make_shared<MonitorSession>();try{monitor->Start(source,pid);}catch(...){monitor->Stop();throw;}
        *output=new MonitorHandle(monitor);return S_OK;
    }catch(hresult_error const& e){return e.code();}catch(...){return E_FAIL;}
}
extern "C" __declspec(dllexport) HRESULT __stdcall SkyMonitorAttach(void* handle,HWND host)noexcept{
    try{if(!handle)return E_POINTER;(*static_cast<MonitorHandle*>(handle))->Attach(host);return S_OK;}catch(hresult_error const& e){return e.code();}catch(...){return E_FAIL;}
}
extern "C" __declspec(dllexport) HRESULT __stdcall SkyMonitorRead(void* handle,MonitorStats* stats)noexcept{
    if(!handle||!stats||stats->size!=sizeof(MonitorStats))return E_INVALIDARG;
    auto monitor=*static_cast<MonitorHandle*>(handle);std::lock_guard<std::mutex> lock(monitor->gate);*stats=monitor->stats;stats->closed=monitor->closed?1:0;return S_OK;
}
extern "C" __declspec(dllexport) HRESULT __stdcall SkyMonitorClose(void* handle)noexcept{
    try{if(!handle)return S_OK;auto p=static_cast<MonitorHandle*>(handle);(*p)->Stop();delete p;return S_OK;}catch(hresult_error const& e){return e.code();}catch(...){return E_FAIL;}
}
