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

using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;

// Separate D3D11 device and process. Only sample a narrow strip in the requested
// KNE window. In particular, never capture the desktop or store window images.
struct Reader {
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
        context->CopySubresourceRegion(staging.get(),0,0,0,0,texture.get(),0,&src);
        D3D11_MAPPED_SUBRESOURCE data{};
        check_hresult(context->Map(staging.get(),0,D3D11_MAP_READ,0,&data));
        // Ignore zero-difference compositor repeats. The animated scanlines change
        // brightness over time, including on an otherwise stationary scene.
        unsigned hash = 2166136261u;
        auto pixels = static_cast<unsigned char*>(data.pData);
        for (int i=0;i<8;i++) for (int c=0;c<3;c++)
            hash = (hash ^ pixels[i*data.RowPitch+c])*16777619u;
        // The window probe compares solid clears across APIs. Preserve the
        // original three-column motion trace unless explicitly asked for RGB.
        int red = pixels[2], green = pixels[1], blue = pixels[0];
        context->Unmap(staging.get(),0);
        out << frame.SystemRelativeTime().count() << ',' << hash << ',' << red;
        if (rgb) out << ',' << green << ',' << blue;
        out << '\n';
    }
};

int wmain(int argc, wchar_t** argv) try {
    bool rgb = argc == 5 && std::wstring_view(argv[4]) == L"--rgb";
    if (argc != 4 && !rgb) return 2;
    auto hwnd = reinterpret_cast<HWND>(_wcstoui64(argv[1],nullptr,10));
    DWORD owner = 0;
    GetWindowThreadProcessId(hwnd,&owner);
    if (!owner || owner != wcstoul(argv[2],nullptr,10)) return 3;
    init_apartment();
    auto folder = std::filesystem::path(argv[3]);
    auto r = std::make_shared<Reader>();
    r->out.open(folder/L"display.csv");
    r->rgb = rgb;
    r->out << (rgb ? "time100ns,hash,red,green,blue\n" : "time100ns,hash,red\n");
    check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
        nullptr,0,D3D11_SDK_VERSION,r->device.put(),nullptr,r->context.put()));
    D3D11_TEXTURE2D_DESC desc{1,8,1,1,DXGI_FORMAT_B8G8R8A8_UNORM,{1,0},D3D11_USAGE_STAGING,0,D3D11_CPU_ACCESS_READ,0};
    check_hresult(r->device->CreateTexture2D(&desc,nullptr,r->staging.put()));
    com_ptr<::IInspectable> wrapped;
    check_hresult(CreateDirect3D11DeviceFromDXGIDevice(r->device.as<IDXGIDevice>().get(),wrapped.put()));
    auto interop = get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
    GraphicsCaptureItem item{nullptr};
    check_hresult(interop->CreateForWindow(hwnd,guid_of<GraphicsCaptureItem>(),put_abi(item)));
    auto pool = Direct3D11CaptureFramePool::CreateFreeThreaded(wrapped.as<IDirect3DDevice>(),
        DirectXPixelFormat::B8G8R8A8UIntNormalized,3,item.Size());
    auto token = pool.FrameArrived([r](auto const& sender,auto const&) {
        try { r->read(sender); } catch (...) { std::exit(5); }
    });
    auto session = pool.CreateCaptureSession(item);
    session.IsCursorCaptureEnabled(false);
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
