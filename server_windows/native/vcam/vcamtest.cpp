// Banco de pruebas: enumera la camara virtual, construye un grafo DirectShow real
// (Camara -> Video Renderer) y lo ejecuta unos segundos.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <dshow.h>
#include <stdio.h>

static const GUID kCategoryVideoInput = {0x860BB310, 0x5D01, 0x11d0, {0xBD, 0x3B, 0x00, 0xA0, 0xC9, 0x11, 0xCE, 0x86}};
static const GUID kClsidSysDevEnum = {0x62BE5D10, 0x60EB, 0x11d0, {0xBD, 0x3B, 0x00, 0xA0, 0xC9, 0x11, 0xCE, 0x86}};
static const GUID kClsidFilterGraph = {0xe436ebb3, 0x524f, 0x11ce, {0x9f, 0x53, 0x00, 0x20, 0xaf, 0x0b, 0xa7, 0x70}};

int main(int argc, char** argv) {
    int seconds = argc > 1 ? atoi(argv[1]) : 4;
    CoInitialize(NULL);

    ICreateDevEnum* devEnum = NULL;
    HRESULT hr = CoCreateInstance(kClsidSysDevEnum, NULL, CLSCTX_INPROC_SERVER, IID_ICreateDevEnum, (void**)&devEnum);
    printf("ICreateDevEnum: 0x%08lx\n", hr);
    IEnumMoniker* enumMon = NULL;
    hr = devEnum->CreateClassEnumerator(kCategoryVideoInput, &enumMon, 0);
    printf("CreateClassEnumerator: 0x%08lx\n", hr);

    IBaseFilter* camFilter = NULL;
    if (hr == S_OK) {
        IMoniker* mon = NULL;
        while (enumMon->Next(1, &mon, NULL) == S_OK) {
            IPropertyBag* bag = NULL;
            if (SUCCEEDED(mon->BindToStorage(0, 0, IID_IPropertyBag, (void**)&bag))) {
                VARIANT v;
                VariantInit(&v);
                if (SUCCEEDED(bag->Read(L"FriendlyName", &v, 0))) {
                    printf("Dispositivo de video: %ls\n", v.bstrVal);
                    if (wcsstr(v.bstrVal, L"PC Control Hub") && !camFilter) {
                        HRESULT h2 = mon->BindToObject(0, 0, IID_IBaseFilter, (void**)&camFilter);
                        printf("BindToObject: 0x%08lx\n", h2);
                    }
                }
                VariantClear(&v);
                bag->Release();
            }
            mon->Release();
        }
    }
    if (!camFilter) {
        printf("FALLO: la camara virtual no aparece\n");
        return 2;
    }

    IGraphBuilder* graph = NULL;
    CoCreateInstance(kClsidFilterGraph, NULL, CLSCTX_INPROC_SERVER, IID_IGraphBuilder, (void**)&graph);
    hr = graph->AddFilter(camFilter, L"PC Control Hub Camera");
    printf("AddFilter: 0x%08lx\n", hr);

    IPin* outPin = NULL;
    hr = camFilter->FindPin(L"Capture", &outPin);
    printf("FindPin: 0x%08lx\n", hr);

    // Categoria del pin (IKsPropertySet)
    IKsPropertySet* ks = NULL;
    if (SUCCEEDED(outPin->QueryInterface(IID_IKsPropertySet, (void**)&ks))) {
        GUID cat;
        DWORD ret = 0;
        HRESULT hk = ks->Get(AMPROPSETID_Pin, AMPROPERTY_PIN_CATEGORY, NULL, 0, &cat, sizeof(cat), &ret);
        printf("Pin category: 0x%08lx capture=%d\n", hk, IsEqualGUID(cat, PIN_CATEGORY_CAPTURE) ? 1 : 0);
        ks->Release();
    }

    IAMStreamConfig* cfg = NULL;
    if (SUCCEEDED(outPin->QueryInterface(IID_IAMStreamConfig, (void**)&cfg))) {
        int count = 0, size = 0;
        cfg->GetNumberOfCapabilities(&count, &size);
        printf("StreamConfig: %d formatos\n", count);
        for (int i = 0; i < count; i++) {
            AM_MEDIA_TYPE* mt = NULL;
            BYTE caps[256];
            if (SUCCEEDED(cfg->GetStreamCaps(i, &mt, caps))) {
                VIDEOINFOHEADER* v = (VIDEOINFOHEADER*)mt->pbFormat;
                printf("  [%d] %ldx%ld\n", i, v->bmiHeader.biWidth, v->bmiHeader.biHeight);
                CoTaskMemFree(mt->pbFormat);
                CoTaskMemFree(mt);
            }
        }
        cfg->Release();
    }

    hr = graph->Render(outPin);
    printf("Render: 0x%08lx\n", hr);

    IVideoWindow* vw = NULL;
    if (SUCCEEDED(graph->QueryInterface(IID_IVideoWindow, (void**)&vw))) {
        vw->put_Caption((BSTR)L"Prueba PC Control Hub Camera");
        vw->put_Left(40);
        vw->put_Top(40);
        vw->put_Width(960);
        vw->put_Height(540);
    }

    IMediaControl* ctl = NULL;
    graph->QueryInterface(IID_IMediaControl, (void**)&ctl);
    hr = ctl->Run();
    printf("Run: 0x%08lx\n", hr);
    OAFilterState st;
    hr = ctl->GetState(2000, &st);
    printf("GetState: 0x%08lx state=%d\n", hr, (int)st);

    // Bombear mensajes mientras corre
    DWORD end = GetTickCount() + seconds * 1000;
    while (GetTickCount() < end) {
        MSG m;
        while (PeekMessage(&m, NULL, 0, 0, PM_REMOVE)) {
            TranslateMessage(&m);
            DispatchMessage(&m);
        }
        Sleep(20);
        if (GetTickCount() == end - 1000) printf("... corriendo\n");
    }

    hr = ctl->Stop();
    printf("Stop: 0x%08lx\n", hr);
    if (vw) {
        vw->put_Visible(0);
        vw->Release();
    }
    ctl->Release();
    outPin->Release();
    graph->RemoveFilter(camFilter);
    camFilter->Release();
    graph->Release();
    printf("OK fin\n");
    CoUninitialize();
    return 0;
}
