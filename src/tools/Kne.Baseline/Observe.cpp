// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#include <windows.h>
#include <d3d11.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <fstream>
#include <mutex>
#include <filesystem>
#include <memory>
#include <string_view>
#include <vector>
#include <DirectXPackedVector.h>

using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;

// Separate D3D11 device and process. Only sample a narrow strip in the requested
// KNE window. In particular, never capture the desktop or store window images.
// Report the active display configuration without altering its HDR settings.
// A single display makes attribution unambiguous in the color experiment.
void displayInfo(std::filesystem::path const& folder) {
    UINT32 paths{}, modes{};
    if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS,&paths,&modes)) return;
    std::vector<DISPLAYCONFIG_PATH_INFO> p(paths);
    std::vector<DISPLAYCONFIG_MODE_INFO> m(modes);
    if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS,&paths,p.data(),&modes,m.data(),nullptr)) return;
    std::ofstream out(folder/L"displays.csv");
    out << "advancedColor,whitePer1000\n";
    for (UINT32 i=0;i<paths;++i) {
        auto& t = p[i].targetInfo;
        DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO color{};
        color.header = {DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO,sizeof(color),t.adapterId,t.id};
        DISPLAYCONFIG_SDR_WHITE_LEVEL white{};
        white.header = {DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL,sizeof(white),t.adapterId,t.id};
        if (!DisplayConfigGetDeviceInfo(&color.header) && !DisplayConfigGetDeviceInfo(&white.header))
            out << color.advancedColorEnabled << ',' << white.SDRWhiteLevel << '\n';
    }
}

struct Reader {
    bool stamp = false;
    bool track = false;
    bool dialogue = false;
    bool linear = false;
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID3D11Texture2D> staging;
    std::mutex gate;
    std::ofstream out;
    bool rgb = false;
    void read(Direct3D11CaptureFramePool const& frames) {
        std::scoped_lock lock(gate);
        auto frame = frames.TryGetNextFrame();
        if (!frame) return;
        auto access = frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
        com_ptr<ID3D11Texture2D> texture;
        check_hresult(access->GetInterface(__uuidof(ID3D11Texture2D), texture.put_void()));
        auto size = frame.ContentSize();
        UINT x = size.Width / 4, y = size.Height / 4;
        if (x < 8 || y < 8) return;
        D3D11_BOX src{x,y,0,x+1,y+8,1};
        // A-full animates glyphs in the lower panel. Sample that region
        // separately from the low-overhead clock run. Never save pixels.
        if (dialogue) {
            x = size.Width / 16;
            y = size.Height * 3 / 5;
            UINT width = size.Width - x, height = size.Height - y;
            src = {x,y,0,x+(width < 640 ? width : 640),y+(height < 400 ? height : 400),1};
        }
        // Position control reads just the centre row of the probe window.
        // Store only the leading edge and width, never the captured row.
        if (track) {
            if (size.Width < 1280) return;
            x = (size.Width-1280)/2;
            y = size.Height/2;
            src = {x,y,0,x+1280,y+1,1};
        }
        context->CopySubresourceRegion(staging.get(),0,0,0,0,texture.get(),0,&src);
        // Read the counter and the original eight colour samples from
        // the very same frame. Use a single map and keep no window image.
        if (stamp) {
            if (size.Width < 24) std::exit(8);
            x = size.Width / 2 - 12;
            y = size.Height / 2;
            D3D11_BOX stripe{x,y,0,x+24,y+1,1};
            context->CopySubresourceRegion(staging.get(),0,0,8,0,texture.get(),0,&stripe);
        }
        D3D11_MAPPED_SUBRESOURCE data{};
        check_hresult(context->Map(staging.get(),0,D3D11_MAP_READ,0,&data));
        if (track) {
            auto pixels = static_cast<unsigned char*>(data.pData);
            int first = -1, count = 0;
            for (int i=0;i<1280;++i) {
                if (pixels[4*i+2] < 180) continue;
                if (first < 0) first = i;
                ++count;
            }
            context->Unmap(staging.get(),0);
            out << frame.SystemRelativeTime().count() << ',' << first << ',' << count << '\n';
            return;
        }
        if (linear) {
            // Keep scRGB values above 1.0, which an 8-bit capture would clip.
            auto values = static_cast<DirectX::PackedVector::HALF*>(data.pData);
            out << frame.SystemRelativeTime().count();
            for (int c=0;c<3;c++) out << ',' << DirectX::PackedVector::XMConvertHalfToFloat(values[c]);
            out << '\n';
            context->Unmap(staging.get(),0);
            return;
        }
        // Ignore zero-difference compositor repeats. The animated scanlines change
        // brightness over time, including on an otherwise stationary scene.
        unsigned hash = 2166136261u;
        auto pixels = static_cast<unsigned char*>(data.pData);
        if (dialogue) {
            for (UINT row=0; row<src.bottom-src.top; ++row) {
                auto words = reinterpret_cast<const unsigned*>(pixels + row*data.RowPitch);
                for (UINT col=0; col<src.right-src.left; ++col)
                    hash = (hash ^ (words[col] & 0xFFFFFFu))*16777619u;
            }
            context->Unmap(staging.get(),0);
            out << frame.SystemRelativeTime().count() << ',' << hash << '\n';
            return;
        }
        for (int i=0;i<8;i++) for (int c=0;c<3;c++)
            hash = (hash ^ pixels[i*data.RowPitch+c])*16777619u;
        // The window probe compares solid clears across APIs. Preserve the
        // original three-column motion trace unless explicitly asked for RGB.
        unsigned code = 0;
        if (stamp) {
            for (int i=0; i<24; ++i)
                if (pixels[8*data.RowPitch+4*i+2] >= 128) code |= 1u << i;
        }
        int red = pixels[2], green = pixels[1], blue = pixels[0];
        context->Unmap(staging.get(),0);
        out << frame.SystemRelativeTime().count() << ',' << hash << ',' << red;
        if (stamp) out << ',' << ((code >> 16) == 0xA5 ? (code & 65535) : 0);
        if (rgb) out << ',' << green << ',' << blue;
        out << '\n';
    }
};

// Older Windows SDKs can still build the default observer.
template<class Session> bool requestEveryUpdate(Session const& session) {
    if constexpr (requires { session.MinUpdateInterval(); }) {
        session.MinUpdateInterval(std::chrono::milliseconds(0));
        return session.MinUpdateInterval().count() == 0;
    }
    return false;
}

int wmain(int argc, wchar_t** argv) try {
    bool rgb = argc == 5 && std::wstring_view(argv[4]) == L"--rgb";
    bool linear = argc == 5 && std::wstring_view(argv[4]) == L"--linear";
    bool track = argc == 5 && std::wstring_view(argv[4]) == L"--track";
    bool stamp = argc == 5 && std::wstring_view(argv[4]) == L"--stamp";
    bool dialogue = argc == 5 && std::wstring_view(argv[4]) == L"--dialogue";
    if (argc != 4 && !stamp && !rgb && !linear && !track && !dialogue) return 2;
    auto hwnd = reinterpret_cast<HWND>(_wcstoui64(argv[1],nullptr,10));
    DWORD owner = 0;
    GetWindowThreadProcessId(hwnd,&owner);
    if (!owner || owner != wcstoul(argv[2],nullptr,10)) return 3;
    init_apartment();
    auto folder = std::filesystem::path(argv[3]);
    auto r = std::make_shared<Reader>();
    r->out.open(folder/L"display.csv");
    r->stamp = stamp;
    r->track = track;
    r->dialogue = dialogue;
    r->rgb = rgb;
    r->linear = linear;
    if (linear) displayInfo(folder);
    if (dialogue) r->out << "time100ns,hash\n";
    else if (track) r->out << "time100ns,x,width\n";
    else if (stamp) r->out << "time100ns,hash,red,frame\n";
    else if (linear) r->out << "time100ns,r,g,b\n";
    else r->out << (rgb ? "time100ns,hash,red,green,blue\n" : "time100ns,hash,red\n");
    check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
        nullptr,0,D3D11_SDK_VERSION,r->device.put(),nullptr,r->context.put()));
    D3D11_TEXTURE2D_DESC desc{track ? 1280u : stamp ? 24u : 1u,track ? 1u : stamp ? 9u : 8u,1,1,linear ? DXGI_FORMAT_R16G16B16A16_FLOAT : DXGI_FORMAT_B8G8R8A8_UNORM,{1,0},D3D11_USAGE_STAGING,0,D3D11_CPU_ACCESS_READ,0};
    if (dialogue) { desc.Width = 640; desc.Height = 400; }
    check_hresult(r->device->CreateTexture2D(&desc,nullptr,r->staging.put()));
    com_ptr<::IInspectable> wrapped;
    check_hresult(CreateDirect3D11DeviceFromDXGIDevice(r->device.as<IDXGIDevice>().get(),wrapped.put()));
    auto interop = get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
    GraphicsCaptureItem item{nullptr};
    check_hresult(interop->CreateForWindow(hwnd,guid_of<GraphicsCaptureItem>(),put_abi(item)));
    auto pool = Direct3D11CaptureFramePool::CreateFreeThreaded(wrapped.as<IDirect3DDevice>(),
        linear ? DirectXPixelFormat::R16G16B16A16Float : DirectXPixelFormat::B8G8R8A8UIntNormalized,3,item.Size());
    auto token = pool.FrameArrived([r](auto const& sender,auto const&) {
        try { r->read(sender); } catch (...) { std::exit(5); }
    });
    auto session = pool.CreateCaptureSession(item);
    session.IsCursorCaptureEnabled(false);
    // The default WGC interval can coalesce adjacent Vulkan presents.
    // Opt in for paired measurements only. Never silently mix the modes.
    if (GetEnvironmentVariableW(L"KNE_WGC_ALL", nullptr, 0)) {
        if (!requestEveryUpdate(session)) return 7;
        std::ofstream(folder/L"interval.txt") << "0";
    }
    session.StartCapture();
    std::ofstream(folder/L"observer.ready") << GetCurrentProcessId();
    while (IsWindow(hwnd) && !std::filesystem::exists(folder/L"observer.stop")) Sleep(50);
    pool.FrameArrived(token);
    session.Close();
    pool.Close();
    std::scoped_lock lock(r->gate);
    r->out.flush();
    return 0;
} catch (hresult_error const& ex) { return ex.code().value; }
