// Only called on background MTA threads. Keep Windows SDK interop out of the UI.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <filter.h>
#include <filterr.h>
#include <ntquery.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Storage.h>
#include <winrt/Windows.Storage.Streams.h>
#include <winrt/Windows.Graphics.Imaging.h>
#include <winrt/Windows.Media.Ocr.h>
#include <winrt/Windows.Data.Pdf.h>
#include <string>
#include <algorithm>

using namespace winrt;
using namespace Windows::Storage;
using namespace Windows::Storage::Streams;
using namespace Windows::Graphics::Imaging;
using namespace Windows::Media::Ocr;
using namespace Windows::Data::Pdf;

static std::wstring pdf_text(wchar_t const* path,size_t cap) {
    com_ptr<IFilter> filter;
    if(FAILED(LoadIFilter(path,nullptr,filter.put_void())))return {};
    ULONG attrs=0;
    if(FAILED(filter->Init(IFILTER_INIT_CANON_PARAGRAPHS|IFILTER_INIT_CANON_SPACES|IFILTER_INIT_CANON_HYPHENS,0,nullptr,&attrs)))return {};
    STAT_CHUNK chunk{};
    std::wstring text;
    while(text.size()<cap && SUCCEEDED(filter->GetChunk(&chunk))){
        if(!(chunk.flags&CHUNK_TEXT))continue;
        while(text.size()<cap){
            wchar_t buffer[4096];
            ULONG count=4096;
            auto hr=filter->GetText(&count,buffer);
            if(FAILED(hr)||!count||count>4096)break;
            text.append(buffer,count);
            if(hr==FILTER_S_LAST_TEXT)break;
        }
        text+=L'\n';
    }
    return text;
}
static std::wstring ocr(IRandomAccessStream const& stream){
    auto engine=OcrEngine::TryCreateFromUserProfileLanguages();
    if(!engine)throw hresult_error(E_NOTIMPL);
    stream.Seek(0);
    auto decoder=BitmapDecoder::CreateAsync(stream).get();
    auto bmp=decoder.GetSoftwareBitmapAsync(BitmapPixelFormat::Bgra8,BitmapAlphaMode::Ignore).get();
    auto result=engine.RecognizeAsync(bmp).get();
    std::wstring text;
    for(auto const& line:result.Lines()){text+=line.Text().c_str();text+=L'\n';}
    return text;
}
extern "C" __declspec(dllexport) int __stdcall PrismRead(wchar_t const* pdf,uint8_t const* image,int len,wchar_t* dst,int limit) noexcept {
    try{
        init_apartment(apartment_type::multi_threaded);
        struct cleanup{~cleanup(){uninit_apartment();}} guard;
        std::wstring text;
        int kind=1;
        if(pdf){
            text=pdf_text(pdf,limit);
            if(text.find_first_not_of(L" \r\n\t\f") == std::wstring::npos){
                auto doc=PdfDocument::LoadFromFileAsync(StorageFile::GetFileFromPathAsync(pdf).get()).get();
                if(doc.PageCount()>24)return -3;
                text.clear();kind=2;
                for(uint32_t i=0;i<doc.PageCount();i++){
                    auto page=doc.GetPage(i);
                    InMemoryRandomAccessStream pixels;
                    PdfPageRenderOptions opts;
                    auto size=page.Size();
                    if(size.Width>size.Height)opts.DestinationWidth(2000);else opts.DestinationHeight(2000);
                    page.RenderToStreamAsync(pixels,opts).get();
                    text+=ocr(pixels);
                    page.Close();
                    if(text.size()>=size_t(limit))return -2;
                }
            }
        }else{
            InMemoryRandomAccessStream stream;
            DataWriter writer(stream);
            writer.WriteBytes(array_view<uint8_t const>(image,image+len));
            writer.StoreAsync().get();writer.DetachStream();
            text=ocr(stream);
        }
        if(text.size()>=size_t(limit))return -2;
        std::copy(text.begin(),text.end(),dst);dst[text.size()]=0;
        return kind;
    }catch(...){return -1;}
}

#include <winrt/Windows.Media.Editing.h>
#include <winrt/Windows.Media.MediaProperties.h>
#include <winrt/Windows.Storage.FileProperties.h>

// Decode only the selected instant. No player, audio output or persistent media files.
extern "C" __declspec(dllexport) int __stdcall PrismMediaFrame(wchar_t const* path, int atMs, int audio,
    int64_t* duration, uint32_t* width, uint32_t* height, uint8_t* dst, uint32_t capacity) noexcept {
    try{
        using namespace Windows::Media::Editing;
        init_apartment(apartment_type::multi_threaded);
        struct cleanup{~cleanup(){uninit_apartment();}} guard;
        auto file=StorageFile::GetFileFromPathAsync(path).get();
        if(audio){
            auto track=BackgroundAudioTrack::CreateFromFileAsync(file).get();
            *duration=track.OriginalDuration().count()/10000;
            auto props=track.GetAudioEncodingProperties();
            *width=props.SampleRate();
            *height=props.ChannelCount();
            return 0;
        }
        auto clip=MediaClip::CreateFromFileAsync(file).get();
        *duration=clip.OriginalDuration().count()/10000;
        auto props=clip.GetVideoEncodingProperties();
        *width=props.Width();
        *height=props.Height();
        if(atMs<0)return 0;
        if(!*width||!*height||atMs>=*duration)return -2;
        auto scale=std::min(1.0,1280.0/std::max(*width,*height));
        MediaComposition project;
        project.Clips().Append(clip);
        auto stream=project.GetThumbnailAsync(std::chrono::milliseconds(atMs),
            std::max(1,int(scale * (*width))),std::max(1,int(scale * (*height))),VideoFramePrecision::NearestFrame).get();
        if(stream.Size()==0||stream.Size()>capacity)return -1;
        auto count=uint32_t(stream.Size());
        DataReader reader(stream.GetInputStreamAt(0));
        if(reader.LoadAsync(count).get()!=count)return -1;
        reader.ReadBytes(array_view<uint8_t>(dst,dst+count));
        return int(count);
    }catch(...){return -1;}
}

#include <winrt/Windows.Media.Transcoding.h>

// Convert just the audio stream to speech PCM. Neither the player nor a microphone is opened.
extern "C" __declspec(dllexport) int __stdcall PrismSpeechWave(wchar_t const* path,wchar_t const* target) noexcept {
    try{
        using namespace Windows::Media::MediaProperties;
        using namespace Windows::Media::Transcoding;
        init_apartment(apartment_type::multi_threaded);
        struct cleanup{~cleanup(){uninit_apartment();}} guard;
        auto input=StorageFile::GetFileFromPathAsync(path).get();
        auto output=StorageFile::GetFileFromPathAsync(target).get();
        MediaTranscoder transcoder;
        transcoder.AlwaysReencode(true);
        auto profile=MediaEncodingProfile::CreateWav(AudioEncodingQuality::Low);
        profile.Audio(AudioEncodingProperties::CreatePcm(16000,1,16));
        auto plan=transcoder.PrepareFileTranscodeAsync(input,output,profile).get();
        if(!plan.CanTranscode())return -1;
        plan.TranscodeAsync().get();
        return 0;
    }catch(...){return -1;}
}
