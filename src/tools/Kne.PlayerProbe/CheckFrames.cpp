// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

// Optional Windows SDK check for the probe movie. No audio renderer or
// screen capture. Decode via the same OS codec family as the game.
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <cstdio>
#include <cstdlib>

using Microsoft::WRL::ComPtr;

static void check(HRESULT hr)
{
    if (FAILED(hr)) throw hr;
}

static void decode(const wchar_t* path)
{
    ComPtr<IMFAttributes> options;
    check(MFCreateAttributes(&options, 1));
    check(options->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, TRUE));
    ComPtr<IMFSourceReader> reader;
    check(MFCreateSourceReaderFromURL(path, options.Get(), &reader));
    ComPtr<IMFMediaType> type;
    check(MFCreateMediaType(&type));
    check(type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
    check(type->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32));
    constexpr DWORD video = MF_SOURCE_READER_FIRST_VIDEO_STREAM;
    check(reader->SetCurrentMediaType(video, nullptr, type.Get()));
    int frame = 0;
    for (int attempt = 0; attempt < 32; ++attempt)
    {
        ComPtr<IMFSample> sample;
        DWORD flags;
        LONGLONG time;
        check(reader->ReadSample(video, 0, nullptr, &flags, &time, &sample));
        if (flags & MF_SOURCE_READERF_ENDOFSTREAM)
        {
            if (frame == 10) return;
            break;
        }
        if (!sample) continue;
        ComPtr<IMFMediaBuffer> buffer;
        check(sample->ConvertToContiguousBuffer(&buffer));
        BYTE* data;
        DWORD length;
        check(buffer->Lock(&data, nullptr, &length));
        // Some Windows decoders expand studio range to full RGB. Check
        // all channels against one conversion, within JPEG rounding.
        const int center = (45 * 160 + 80) * 4;
        auto matches = [&](bool expand) {
            auto expected = [expand](int channel) { return expand ? MulDiv(channel - 16, 255, 219) : channel; };
            return abs(data[center] - expected(170)) <= 5 && abs(data[center+1] - expected(64)) <= 5 &&
                abs(data[center+2] - max(0, expected(24 * frame))) <= 5;
        };
        bool valid = length >= 160 * 90 * 4 && (matches(false) || matches(true)) &&
            llabs(time - frame * 1000000LL) < 1000;
        if (length >= 160 * 90 * 4)
            std::printf("%d %lld RGB %d %d %d\n", frame, time, data[center+2], data[center+1], data[center]);
        check(buffer->Unlock());
        if (!valid) break;
        ++frame;
    }
    throw E_FAIL;
}

int wmain(int argc, wchar_t** argv)
{
    if (argc != 2 || FAILED(CoInitializeEx(nullptr, COINIT_MULTITHREADED))) return 2;
    int result = 0;
    try
    {
        check(MFStartup(MF_VERSION));
        decode(argv[1]);
    }
    catch (HRESULT error)
    {
        std::fprintf(stderr, "Media Foundation frame verification failed %08lx\n", error);
        result = 1;
    }
    MFShutdown();
    CoUninitialize();
    return result;
}
