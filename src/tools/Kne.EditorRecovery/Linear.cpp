// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#include <windows.h>
#include <d3d11.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <vector>
#include <DirectXPackedVector.h>
#include <dwmapi.h>
#include <cmath>

using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;

// Only the client of the calling test process is copied to host memory.
// Multiple active display paths require matching the window to its output.
static float whiteLevel() {
    UINT32 paths{}, modes{};
    check_win32(GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS,&paths,&modes));
    std::vector<DISPLAYCONFIG_PATH_INFO> p(paths);
    std::vector<DISPLAYCONFIG_MODE_INFO> m(modes);
    check_win32(QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS,&paths,p.data(),&modes,m.data(),nullptr));
    if (paths!=1) throw hresult_error(E_NOTIMPL);
    auto& t = p.front().targetInfo;
    DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO color{};
    color.header = {DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO,sizeof(color),t.adapterId,t.id};
    check_win32(DisplayConfigGetDeviceInfo(&color.header));
    if (!color.advancedColorEnabled) return 1;
    DISPLAYCONFIG_SDR_WHITE_LEVEL white{};
    white.header = {DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL,sizeof(white),t.adapterId,t.id};
    check_win32(DisplayConfigGetDeviceInfo(&white.header));
    if (white.SDRWhiteLevel<1000) throw hresult_error(E_UNEXPECTED);
    return white.SDRWhiteLevel/1000.f;
}

// Normalize both outputs by the same measured SDR white. Compare RGB in
// encoded byte units so the tolerance is the same as for the Skia target.
static BYTE srgb(USHORT half,float white) {
    float x=DirectX::PackedVector::XMConvertHalfToFloat(half)/white;
    if (!std::isfinite(x)) throw hresult_error(E_UNEXPECTED);
    if (x<=0) return 0;
    if (x>=1) return 255;
    return static_cast<BYTE>(std::lround(255*(x<=0.0031308f ? 12.92f*x : 1.055f*std::pow(x,1/2.4f)-0.055f)));
}

extern "C" __declspec(dllexport) HRESULT CaptureClient(HWND hwnd,int width,int height,BYTE* pixels,float* white) noexcept try {
    DWORD pid{};
    GetWindowThreadProcessId(hwnd,&pid);
    if (pid!=GetCurrentProcessId() || GetForegroundWindow()!=hwnd) return E_ACCESSDENIED;
    init_apartment();
    struct Apartment { ~Apartment(){ uninit_apartment(); } } apartment;
    *white=whiteLevel();
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> context;
    check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
        nullptr,0,D3D11_SDK_VERSION,device.put(),nullptr,context.put()));
    com_ptr<::IInspectable> wrapped;
    check_hresult(CreateDirect3D11DeviceFromDXGIDevice(device.as<IDXGIDevice>().get(),wrapped.put()));
    auto interop = get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
    GraphicsCaptureItem item{nullptr};
    check_hresult(interop->CreateForWindow(hwnd,guid_of<GraphicsCaptureItem>(),put_abi(item)));
    auto pool=Direct3D11CaptureFramePool::CreateFreeThreaded(wrapped.as<IDirect3DDevice>(),
        DirectXPixelFormat::R16G16B16A16Float,2,item.Size());
    auto session=pool.CreateCaptureSession(item);
    session.IsCursorCaptureEnabled(false);
    session.StartCapture();
    Direct3D11CaptureFrame frame{nullptr};
    for (int i=0;i<500 && !frame;i++) { Sleep(5); frame=pool.TryGetNextFrame(); }
    if (!frame) return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
    auto size=frame.ContentSize();
    RECT r{},c{};
    POINT pt{};
    check_hresult(DwmGetWindowAttribute(hwnd,DWMWA_EXTENDED_FRAME_BOUNDS,&r,sizeof(r)));
    if (r.right-r.left!=size.Width || r.bottom-r.top!=size.Height) check_bool(GetWindowRect(hwnd,&r));
    check_bool(GetClientRect(hwnd,&c));
    check_bool(ClientToScreen(hwnd,&pt));
    if (GetForegroundWindow()!=hwnd || c.right!=width || c.bottom!=height ||
        r.right-r.left!=size.Width || r.bottom-r.top!=size.Height ||
        pt.x<r.left || pt.y<r.top || pt.x+width>r.right || pt.y+height>r.bottom) return E_BOUNDS;
    auto access=frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
    com_ptr<ID3D11Texture2D> texture,staging;
    check_hresult(access->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));
    D3D11_TEXTURE2D_DESC desc{UINT(width),UINT(height),1,1,DXGI_FORMAT_R16G16B16A16_FLOAT,
        {1,0},D3D11_USAGE_STAGING,0,D3D11_CPU_ACCESS_READ,0};
    check_hresult(device->CreateTexture2D(&desc,nullptr,staging.put()));
    UINT x=pt.x-r.left,y=pt.y-r.top;
    D3D11_BOX box{x,y,0,x+width,y+height,1};
    context->CopySubresourceRegion(staging.get(),0,0,0,0,texture.get(),0,&box);
    D3D11_MAPPED_SUBRESOURCE map{};
    check_hresult(context->Map(staging.get(),0,D3D11_MAP_READ,0,&map));
    frame.Close();
    session.Close();
    pool.Close();
    for (int row=0;row<height;row++) {
        auto src=reinterpret_cast<USHORT*>(static_cast<BYTE*>(map.pData)+row*map.RowPitch);
        for (int col=0;col<width;col++,src+=4,pixels+=4) {
            pixels[0]=srgb(src[2],*white);
            pixels[1]=srgb(src[1],*white);
            pixels[2]=srgb(src[0],*white);
            pixels[3]=255;
        }
    }
    context->Unmap(staging.get(),0);
    return S_OK;
} catch (...) { return to_hresult(); }
