#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0A00
#define NTDDI_VERSION 0x0A00000C
#include <windows.h>
#include <shobjidl.h>
#include <d3d11.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <mmsystem.h>
#include <aviriff.h>
#include <vector>
#include <algorithm>
#include <string>
#include <cmath>
#include <memory>
#include <thread>
#include <mutex>
#include <avrt.h>
#include <dwmapi.h>

using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;
constexpr int HZ=48000;
using Pixels = std::vector<uint32_t>;
using Progress = void (__stdcall *)(int width, int height, int frames, int peak, int fps, int changes);

static int64_t now100ns() {
    LARGE_INTEGER t,f;
    QueryPerformanceCounter(&t); QueryPerformanceFrequency(&f);
    return int64_t(double(t.QuadPart)*1e7/f.QuadPart);
}
static void fail(const wchar_t* msg) { throw hresult_error(E_FAIL,msg); }

// A single, unseekable AVI pipe keeps PCM and BGRA interleaved even for long
// periods of silence. FFmpeg never needs to open a second pipe or a temp file.
struct Avi {
    HANDLE pipe;
    int fps;
    void write(const void* ptr, DWORD count) {
        while(count) {
            DWORD n=0;
            if(!WriteFile(pipe,ptr,count,&n,nullptr) || !n) fail(L"FFmpeg a fermé le flux vidéo.");
            count-=n; ptr=static_cast<const BYTE*>(ptr)+n;
        }
    }
    template<class T> void put(const T& data) { write(&data,sizeof(data)); }
    void chunk(DWORD id,DWORD size) { put(id); put(size); }
    void header(int w,int h) {
        const DWORD bytes=w*h*4;
        AVIMAINHEADER main{};
        main.fcc=FCC('avih'); main.cb=sizeof(main)-8;
        main.dwMicroSecPerFrame=1000000/fps; main.dwFlags=AVIF_ISINTERLEAVED;
        main.dwStreams=2; main.dwWidth=w; main.dwHeight=h;
        AVISTREAMHEADER v{},a{};
        v.fcc=a.fcc=FCC('strh'); v.cb=a.cb=sizeof(v)-8;
        v.fccType=FCC('vids'); v.fccHandler=FCC('DIB ');
        v.dwScale=1; v.dwRate=fps; v.dwSuggestedBufferSize=bytes;
        v.rcFrame.right=short(w); v.rcFrame.bottom=short(h);
        a.fccType=FCC('auds'); a.dwScale=a.dwSampleSize=4; a.dwRate=HZ*4;
        a.dwSuggestedBufferSize=HZ/fps*4;
        BITMAPINFOHEADER bmp{sizeof(bmp),w,-h,1,32,BI_RGB,bytes};
        PCMWAVEFORMAT pcm{{WAVE_FORMAT_PCM,2,HZ,HZ*4,4},16};
        constexpr DWORD vl=4+sizeof(v)+8+sizeof(bmp), al=4+sizeof(a)+8+sizeof(pcm);
        chunk(FCC('RIFF'),0xffffffff); put(FCC('AVI '));
        chunk(FCC('LIST'),4+sizeof(main)+8+vl+8+al); put(FCC('hdrl')); put(main);
        chunk(FCC('LIST'),vl); put(FCC('strl')); put(v); chunk(FCC('strf'),sizeof(bmp)); put(bmp);
        chunk(FCC('LIST'),al); put(FCC('strl')); put(a); chunk(FCC('strf'),sizeof(pcm)); put(pcm);
        chunk(FCC('LIST'),0xffffffff); put(FCC('movi'));
    }
    void frame(const Pixels& image, const uint32_t* pcm) {
        chunk(FCC('00db'),DWORD(image.size()*4)); write(image.data(),DWORD(image.size()*4));
        chunk(FCC('01wb'),HZ/fps*4); write(pcm,HZ/fps*4);
    }
};

struct Activation : implements<Activation,IActivateAudioInterfaceCompletionHandler> {
    handle ready{CreateEventW(nullptr,TRUE,FALSE,nullptr)};
    HRESULT result=E_PENDING;
    com_ptr<IUnknown> object;
    HRESULT __stdcall ActivateCompleted(IActivateAudioInterfaceAsyncOperation* op) noexcept override {
        HRESULT hr=op->GetActivateResult(&result,object.put());
        if(FAILED(hr)) result=hr;
        SetEvent(ready.get());
        return S_OK;
    }
};
struct Audio {
    handle packet{CreateEventW(nullptr,FALSE,FALSE,nullptr)};
    com_ptr<IAudioClient> client;
    com_ptr<IAudioCaptureClient> capture;
    std::vector<uint32_t> samples=std::vector<uint32_t>(HZ*5);
    int64_t start=0, cursor=0, next=-1;
    std::mutex guard;
    std::thread worker;
    handle finish{CreateEventW(nullptr,TRUE,FALSE,nullptr)};
    std::exception_ptr failure;
    Audio(DWORD pid) {
        AUDIOCLIENT_ACTIVATION_PARAMS ap{};
        ap.ActivationType=AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
        ap.ProcessLoopbackParams={pid,PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE};
        PROPVARIANT var{};
        var.vt=VT_BLOB; var.blob={sizeof(ap),reinterpret_cast<BYTE*>(&ap)};
        auto cb=make_self<Activation>();
        com_ptr<IActivateAudioInterfaceAsyncOperation> op;
        check_hresult(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,
            __uuidof(IAudioClient),&var,cb.get(),op.put()));
        if(WaitForSingleObject(cb->ready.get(),5000)!=WAIT_OBJECT_0) fail(L"Le service audio Windows ne répond pas.");
        check_hresult(cb->result);
        client=cb->object.as<IAudioClient>();
        WAVEFORMATEX fmt{WAVE_FORMAT_PCM,2,HZ,HZ*4,4,16,0};
        check_hresult(client->Initialize(AUDCLNT_SHAREMODE_SHARED,
            AUDCLNT_STREAMFLAGS_LOOPBACK|AUDCLNT_STREAMFLAGS_EVENTCALLBACK|AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,
            0,0,&fmt,nullptr));
        check_hresult(client->SetEventHandle(packet.get()));
        check_hresult(client->GetService(__uuidof(IAudioCaptureClient),capture.put_void()));
    }
    void begin(HANDLE paused) {
        start=now100ns();
        check_hresult(client->Start());
        // Never block the audio endpoint on a GPU readback or a full FFmpeg pipe.
        worker=std::thread([this,paused] {
            DWORD task=0;
            HANDLE priority=AvSetMmThreadCharacteristicsW(L"Audio",&task);
            HRESULT initialized=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
            try {
                check_hresult(initialized);
                HANDLE waits[]={finish.get(),packet.get()};
                while(WaitForMultipleObjects(2,waits,FALSE,10)!=WAIT_OBJECT_0) {
                    std::lock_guard lock(guard);
                    drain(WaitForSingleObject(paused,0)==WAIT_OBJECT_0);
                }
            } catch(...) {
                std::lock_guard lock(guard); failure=std::current_exception();
            }
            if(SUCCEEDED(initialized)) CoUninitialize();
            if(priority) AvRevertMmThreadCharacteristics(priority);
        });
    }
    ~Audio() {
        SetEvent(finish.get());
        if(worker.joinable()) worker.join();
        client->Stop();
    }
    void drain(bool discard) {
        for(;;) {
            UINT32 n=0; DWORD flags=0; UINT64 qpc=0; BYTE* data=nullptr;
            HRESULT hr=capture->GetBuffer(&data,&n,&flags,nullptr,&qpc);
            if(hr==AUDCLNT_S_BUFFER_EMPTY) break;
            check_hresult(hr);
            // WASAPI positions are in units of 100 ns. Ignore small scheduling
            // jitter, but leave a real gap when playback has been suspended.
            int64_t index=(int64_t(qpc)-start)*HZ/10000000;
            const auto elapsed=(now100ns()-start)*HZ/10000000;
            if((flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)||!qpc||std::abs(index-elapsed)>HZ)
                index=elapsed-n;
            if(next>=0 && std::abs(index-next)<HZ/100) index=next;
            if(!discard && !(flags&AUDCLNT_BUFFERFLAGS_SILENT) && data) {
                for(UINT32 i=0;i<n;++i) {
                    const auto pos=index+i;
                    if(pos>=cursor && pos-cursor<int64_t(samples.size()))
                        samples[pos%samples.size()]=reinterpret_cast<uint32_t*>(data)[i];
                }
            }
            next=index+n;
            check_hresult(capture->ReleaseBuffer(n));
        }
    }
    void skipTo(int64_t timestamp) {
        std::lock_guard lock(guard);
        std::fill(samples.begin(),samples.end(),0);
        cursor=(timestamp-start)*HZ/10000000;
        next=-1;
    }
    int take(uint32_t* block,int count) {
        std::lock_guard lock(guard);
        if(failure) std::rethrow_exception(failure);
        int peak=0;
        for(int i=0;i<count;++i) {
            auto& value=samples[cursor++%samples.size()]; block[i]=value;
            peak=std::max({peak,std::abs(int(short(value))),std::abs(int(short(value>>16)))});
            value=0;
        }
        return peak;
    }
};

struct Source {
    int width=0,height=0;
    Pixels pixels;
    // Sample the central image, ignoring changes in the window decoration.
    uint64_t signature(const Pixels& image) const {
        uint64_t hash=14695981039346656037ull;
        for(int y=height/32;y<height;y+=std::max(1,height/32))
            for(int x=width/64;x<width;x+=std::max(1,width/64))
                hash=(hash^(image[size_t(y)*width+x]&0xffffff))*1099511628211ull;
        return hash;
    }
    virtual void flush() {}
    virtual bool grab()=0;
    virtual ~Source()=default;
};
// Some Windows sessions do not expose the per-user graphics capture service.
// In that case request the window's own rendered contents, never the desktop.
struct PrintedWindow : Source {
    HWND hwnd;
    HDC dc=nullptr;
    HBITMAP bitmap=nullptr;
    HGDIOBJ original=nullptr;
    void* bits=nullptr;
    explicit PrintedWindow(HWND h):hwnd(h) {
        RECT r{};
        check_bool(GetClientRect(hwnd,&r));
        width=(r.right+1)&~1; height=(r.bottom+1)&~1;
        if(width<2||height<2) fail(L"Restaure la fenêtre à enregistrer.");
        pixels.resize(size_t(width)*height);
        BITMAPINFO bi{};
        bi.bmiHeader={sizeof(BITMAPINFOHEADER),width,-height,1,32,BI_RGB};
        dc=CreateCompatibleDC(nullptr);
        if(!dc) fail(L"Création du contexte vidéo impossible.");
        bitmap=CreateDIBSection(dc,&bi,DIB_RGB_COLORS,&bits,nullptr,0);
        if(!bitmap) { DeleteDC(dc); fail(L"Création de l’image impossible."); }
        original=SelectObject(dc,bitmap);
    }
    ~PrintedWindow() override {
        SelectObject(dc,original); DeleteObject(bitmap); DeleteDC(dc);
    }
    bool grab() override {
        if(IsHungAppWindow(hwnd)) fail(L"L’application sélectionnée ne répond plus.");
        if(!PrintWindow(hwnd,dc,PW_RENDERFULLCONTENT|PW_CLIENTONLY)) fail(L"Cette fenêtre refuse la capture.");
        GdiFlush();
        memcpy(pixels.data(),bits,pixels.size()*4);
        return true;
    }
};
struct Video : Source {
    HWND target;
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID3D11Texture2D> staging;
    IDirect3DDevice bridge{nullptr};
    GraphicsCaptureItem item{nullptr};
    Direct3D11CaptureFramePool pool{nullptr};
    GraphicsCaptureSession session{nullptr};
    winrt::Windows::Graphics::SizeInt32 size{};
    static constexpr auto format=DirectXPixelFormat::B8G8R8A8UIntNormalized;
    Video(HWND hwnd):target(hwnd) {
        if(!GraphicsCaptureSession::IsSupported()) fail(L"La capture de fenêtre est indisponible sur ce PC.");
        auto factory=get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
        check_hresult(factory->CreateForWindow(hwnd,guid_of<GraphicsCaptureItem>(),put_abi(item)));
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,device.put(),nullptr,context.put()));
        com_ptr<::IInspectable> obj;
        check_hresult(CreateDirect3D11DeviceFromDXGIDevice(device.as<IDXGIDevice>().get(),obj.put()));
        bridge=obj.as<IDirect3DDevice>();
        size=item.Size();
        if(size.Width<2||size.Height<2) fail(L"Restaure la fenêtre à enregistrer.");
        pool=Direct3D11CaptureFramePool::CreateFreeThreaded(bridge,format,3,size);
        session=pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled(false);
        if(auto timing=session.try_as<IGraphicsCaptureSession5>()) {
            try { timing.MinUpdateInterval(std::chrono::milliseconds(1)); } catch(hresult_error const&) {}
        }
        session.StartCapture();
    }
    ~Video() { try { session.Close(); pool.Close(); } catch(...) {} }
    void flush() override {
        for(int i=0;i<3;++i) {
            auto old=pool.TryGetNextFrame();
            if(!old) break;
            old.Close();
        }
    }
    bool grab() override {
        auto frame=pool.TryGetNextFrame();
        if(!frame) return false;
        for(int i=0;i<2;++i) {
            auto newer=pool.TryGetNextFrame();
            if(!newer) break;
            frame=std::move(newer);
        }
        auto actual=frame.ContentSize();
        if(actual.Width<2||actual.Height<2) return false;
        if(actual.Width!=size.Width||actual.Height!=size.Height) {
            frame.Close(); staging=nullptr; size=actual;
            pool.Recreate(bridge,format,3,size);
            return false;
        }
        auto access=frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
        com_ptr<ID3D11Texture2D> tex;
        check_hresult(access->GetInterface(__uuidof(ID3D11Texture2D),tex.put_void()));
        // WGC normally uses DWM's visible bounds rather than GetWindowRect.
        // Match the actual texture before calculating the client origin.
        RECT client{},bounds{},outer{}; POINT origin{};
        if(!GetClientRect(target,&client)||!ClientToScreen(target,&origin)||!GetWindowRect(target,&outer)) return false;
        int sw=client.right,sh=client.bottom;
        if(sw<2||sh<2||sw>actual.Width||sh>actual.Height) return false;
        auto distance=[&](RECT r){return std::abs(r.right-r.left-actual.Width)+std::abs(r.bottom-r.top-actual.Height);};
        if(FAILED(DwmGetWindowAttribute(target,DWMWA_EXTENDED_FRAME_BOUNDS,&bounds,sizeof(bounds))) ||
           distance(outer)<distance(bounds)) bounds=outer;
        const int left=std::clamp<int>(origin.x-bounds.left,0,actual.Width-sw);
        const int top=std::clamp<int>(origin.y-bounds.top,0,actual.Height-sh);
        if(!staging) {
            D3D11_TEXTURE2D_DESC d{}; tex->GetDesc(&d);
            d.Usage=D3D11_USAGE_STAGING; d.BindFlags=d.MiscFlags=0; d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
            check_hresult(device->CreateTexture2D(&d,nullptr,staging.put()));
            if(!width) { width=(sw+1)&~1; height=(sh+1)&~1; pixels.resize(size_t(width)*height); }
            std::fill(pixels.begin(),pixels.end(),0);
        }
        context->CopyResource(staging.get(),tex.get());
        D3D11_MAPPED_SUBRESOURCE map{};
        check_hresult(context->Map(staging.get(),0,D3D11_MAP_READ,0,&map));
        // Keep the original video size if the source is resized mid-recording.
        double scale=std::min(double(width)/sw,double(height)/sh);
        int w=std::max(1,int(sw*scale+.5)),h=std::max(1,int(sh*scale+.5));
        if(((sw+1)&~1)==width && ((sh+1)&~1)==height) {w=sw; h=sh;}
        for(int y=0;y<h;++y) {
            int row=(sh-h==1||sh==h)?y:y*sh/h;
            auto in=(uint32_t*)((BYTE*)map.pData+size_t(row+top)*map.RowPitch)+left;
            auto out=pixels.data()+size_t(y+(height-h)/2)*width+(width-w)/2;
            if(sw==w||sw==w+1) memcpy(out,in,w*4);
            else for(int x=0;x<w;++x) out[x]=in[x*sw/w];
        }
        context->Unmap(staging.get(),0);
        return true;
    }
};

static bool valid(HWND hwnd,DWORD pid) {
    DWORD current=0; GetWindowThreadProcessId(hwnd,&current);
    return current==pid && IsWindow(hwnd);
}
// A high-resolution timer avoids quantising 60 Hz frame deadlines to the
// system's default timer tick. Scope the DPI change to the recording thread.
struct PixelScope {
    DPI_AWARENESS_CONTEXT old=SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    ~PixelScope(){ if(old) SetThreadDpiAwarenessContext(old); }
};
struct FrameClock {
    handle timer{CreateWaitableTimerExW(nullptr,nullptr,CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,TIMER_ALL_ACCESS)};
    void waitUntil(int64_t target,HANDLE stop) {
        LARGE_INTEGER due{}; due.QuadPart=now100ns()-target;
        if(due.QuadPart>=0) return;
        if(timer && SetWaitableTimer(timer.get(),&due,0,nullptr,nullptr,FALSE)) {
            HANDLE waits[]={stop,timer.get()};
            WaitForMultipleObjects(2,waits,FALSE,INFINITE);
        } else WaitForSingleObject(stop,DWORD((9999-due.QuadPart)/10000));
    }
};
static int detectRate(Source& video,FrameClock& clock,HANDLE stop,HWND hwnd,DWORD pid) {
    // Measure visible changes, not the monitor refresh rate. Prefer a game-
    // friendly 60 when a static menu or an overloaded capture gives no answer.
    auto hash=video.signature(video.pixels);
    int64_t start=now100ns(),first=0,last=0;
    int changes=0,probes=0;
    while(now100ns()-start<10000000) {
        if(WaitForSingleObject(stop,0)==WAIT_OBJECT_0||!valid(hwnd,pid)||IsIconic(hwnd)) return 60;
        auto began=now100ns();
        if(video.grab()) {
            auto next=video.signature(video.pixels);
            if(hash!=next) {
                last=now100ns();
                if(!changes) first=last;
                ++changes; hash=next;
            }
        }
        ++probes;
        clock.waitUntil(began+45000,stop);
    }
    if(changes<20||last-first<8000000||probes<45) return 60;
    double measured=double(changes-1)*10000000/(last-first);
    if(measured>=100) return 120;
    if(measured>=47 && measured<=51.5 && probes>=95) return 50;
    if(probes*2>=changes*3) {
        if(measured>=27 && measured<=32) return 30;
        if(measured>=24.6 && measured<=26) return 25;
        if(measured>=22 && measured<24.6) return 24;
    }
    return 60;
}
// Use a single pending frame: a slow window must not delay the audio clock,
// and a busy encoder must never build up an unbounded queue of old frames.
struct FramePump {
    Source& source;
    Pixels current,pending;
    std::mutex guard;
    bool fresh=false;
    std::exception_ptr failure;
    handle finish{CreateEventW(nullptr,TRUE,FALSE,nullptr)};
    std::thread worker;
    FramePump(Source& video,int fps,HANDLE paused):source(video),current(video.pixels),pending(video.pixels.size()) {
        worker=std::thread([this,fps,paused]{
            PixelScope dpi;
            FrameClock clock;
            HRESULT initialized=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
            try {
                check_hresult(initialized);
                bool suspended=false;
                auto due=now100ns();
                while(WaitForSingleObject(finish.get(),0)!=WAIT_OBJECT_0) {
                    if(WaitForSingleObject(paused,0)==WAIT_OBJECT_0) {
                        suspended=true;
                        WaitForSingleObject(finish.get(),5);
                        continue;
                    }
                    if(suspended) {
                        source.flush();
                        suspended=false;
                        due=now100ns();
                    }
                    if(!source.grab()) {
                        clock.waitUntil(now100ns()+15000,finish.get());
                        continue;
                    }
                    if(WaitForSingleObject(paused,0)!=WAIT_OBJECT_0) {
                        std::lock_guard lock(guard);
                        pending.swap(source.pixels);
                        fresh=true;
                    }
                    due+=10000000/fps;
                    due=std::max(due,now100ns());
                    clock.waitUntil(due,finish.get());
                }
            } catch(...) {
                std::lock_guard lock(guard); failure=std::current_exception();
            }
            if(SUCCEEDED(initialized)) CoUninitialize();
        });
    }
    ~FramePump(){SetEvent(finish.get());worker.join();}
    void discard(){ std::lock_guard lock(guard); fresh=false; }
    bool advance() {
        std::lock_guard lock(guard);
        if(failure) std::rethrow_exception(failure);
        if(!fresh) return false;
        current.swap(pending); fresh=false;
        return true;
    }
};
extern "C" __declspec(dllexport) int __stdcall Record(HWND hwnd,DWORD pid,HANDLE pipe,HANDLE stop,
        HANDLE paused,int requested,Progress progress,wchar_t* error,int capacity) {
    const wchar_t* stage=L"Initialisation";
    try {
        PixelScope dpi;
        FrameClock clock;
        if(requested!=0 && requested!=30 && requested!=60 && requested!=120) fail(L"Cadence non prise en charge.");
        init_apartment(apartment_type::multi_threaded);
        struct Uninit { ~Uninit(){uninit_apartment();} } uninit;
        if(!valid(hwnd,pid)) fail(L"La fenêtre a été fermée.");
        if(IsIconic(hwnd)) fail(L"Restaure la fenêtre avant d’enregistrer.");
        stage=L"Audio de l’application";
        Audio audio(pid);
        stage=L"Capture Windows";
        std::unique_ptr<Source> source;
        try { source=std::make_unique<Video>(hwnd); }
        catch(const hresult_error& e) {
            if(e.code()!=HRESULT_FROM_WIN32(ERROR_SERVICE_DOES_NOT_EXIST) &&
               e.code()!=HRESULT_FROM_WIN32(ERROR_SERVICE_DISABLED)) throw;
            source=std::make_unique<PrintedWindow>(hwnd);
        }
        Source& video=*source;
        auto deadline=GetTickCount64()+5000;
        while(!video.grab()) {
            if(WaitForSingleObject(stop,8)==WAIT_OBJECT_0) return 1;
            if(GetTickCount64()>deadline||!valid(hwnd,pid)) fail(L"Aucune image reçue. Vérifie la fenêtre choisie.");
        }
        int fps=requested?requested:detectRate(video,clock,stop,hwnd,pid);
        if(WaitForSingleObject(stop,0)==WAIT_OBJECT_0) return 1;
        if(!valid(hwnd,pid)||IsIconic(hwnd)) fail(L"Restaure la fenêtre à enregistrer.");
        Avi avi{pipe,fps}; avi.header(video.width,video.height);
        stage=L"Enregistrement";
        FramePump pump(video,fps,paused);
        audio.begin(paused);
        int frames=0,peak=0,segmentFrames=0;
        int64_t epoch=audio.start;
        std::vector<uint32_t> block(HZ/fps);
        int changes=0,observed=-1;
        uint64_t previous=0;
        auto report=[&] {progress(video.width,video.height,frames,peak,fps,observed); peak=0;};
        report();
        for(;;) {
            if(frames && WaitForSingleObject(paused,0)==WAIT_OBJECT_0) {
                // Leave the AVI input open but emit neither stream. Rebase the
                // wall clock and the audio read cursor together on resume.
                pump.discard();
                while(WaitForSingleObject(paused,0)==WAIT_OBJECT_0) {
                    if(WaitForSingleObject(stop,10)==WAIT_OBJECT_0) return 0;
                    if(!valid(hwnd,pid)) return 2;
                    if(IsIconic(hwnd)) return 3;
                }
                if(WaitForSingleObject(stop,0)==WAIT_OBJECT_0) return 0;
                auto limit=now100ns()+1500000;
                while(!pump.advance() && now100ns()<limit) {
                    if(WaitForSingleObject(stop,2)==WAIT_OBJECT_0) return 0;
                }
                epoch=now100ns(); audio.skipTo(epoch); segmentFrames=0; peak=0;
            } else if(frames) pump.advance();
            const auto end=epoch+int64_t(++segmentFrames)*10000000/fps;
            // Allow time for the last PCM packet that overlaps this frame.
            clock.waitUntil(end+200000,stop);
            if(frames && WaitForSingleObject(stop,0)==WAIT_OBJECT_0) return 0;
            if(frames && WaitForSingleObject(paused,0)==WAIT_OBJECT_0) continue;
            auto hash=video.signature(pump.current);
            if(previous!=hash) ++changes;
            previous=hash;
            peak=std::max(peak,audio.take(block.data(),HZ/fps));
            avi.frame(pump.current,block.data());
            ++frames;
            if(frames%fps==0) {observed=changes;changes=0;}
            if(frames%std::max(1,fps/10)==0 || frames%fps==0) report();
            if(WaitForSingleObject(stop,0)==WAIT_OBJECT_0) return 0;
            if(!valid(hwnd,pid)) return 2;
            if(IsIconic(hwnd)) return 3;
            if(now100ns()-end>20000000) fail(L"Encodage trop lent. Réduis la taille de la fenêtre.");
        }
    } catch(hresult_error const& e) {
        swprintf_s(error,capacity,L"%s — %s (0x%08X)",stage,e.message().c_str(),unsigned(e.code().value));
    } catch(...) { swprintf_s(error,capacity,L"%s — erreur inattendue.",stage); }
    return -1;
}

extern "C" __declspec(dllexport) bool __stdcall PickFolder(HWND parent,const wchar_t* initial,wchar_t* output,int size) {
    com_ptr<IFileOpenDialog> dialog;
    if(FAILED(CoCreateInstance(CLSID_FileOpenDialog,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(dialog.put())))) return false;
    dialog->SetOptions(FOS_PICKFOLDERS|FOS_FORCEFILESYSTEM|FOS_PATHMUSTEXIST);
    dialog->SetTitle(L"Enregistrer les vidéos dans…");
    com_ptr<IShellItem> dir;
    if(SUCCEEDED(SHCreateItemFromParsingName(initial,nullptr,IID_PPV_ARGS(dir.put())))) dialog->SetFolder(dir.get());
    if(FAILED(dialog->Show(parent))) return false;
    com_ptr<IShellItem> chosen;
    PWSTR path=nullptr;
    if(FAILED(dialog->GetResult(chosen.put()))||FAILED(chosen->GetDisplayName(SIGDN_FILESYSPATH,&path))) return false;
    bool ok=wcsncpy_s(output,size,path,_TRUNCATE)==0;
    CoTaskMemFree(path);
    return ok;
}

