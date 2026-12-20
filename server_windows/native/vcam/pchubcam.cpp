// PC Control Hub Camera - filtro de origen DirectShow (camara virtual) sin dependencias externas.
//
// Lee fotogramas BGRA desde una memoria compartida con nombre que escribe PcControlServer.exe
// y los entrega como una camara de video normal ("PC Control Hub Camera") a cualquier aplicacion
// DirectShow de 64 bits (Chrome, Edge, Zoom, Discord, OBS, Teams clasico, Skype...).
//
// Se registra solo para el usuario actual (HKCU\Software\Classes), no requiere administrador.

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <objbase.h>
#include <dshow.h>
#include <stdint.h>
#include <string.h>

// ---------------------------------------------------------------------------------------------
// GUIDs (definidos localmente para no depender de simbolos opcionales de las librerias)
// ---------------------------------------------------------------------------------------------
// {7A1E5D52-3C8B-4C0B-9E67-5C0A1B6D2F10}
static const GUID kClsidPcHubCam = {0x7a1e5d52, 0x3c8b, 0x4c0b, {0x9e, 0x67, 0x5c, 0x0a, 0x1b, 0x6d, 0x2f, 0x10}};
static const GUID kCategoryVideoInput = {0x860BB310, 0x5D01, 0x11d0, {0xBD, 0x3B, 0x00, 0xA0, 0xC9, 0x11, 0xCE, 0x86}};
static const GUID kPinCategoryCapture = {0xfb6c4281, 0x0353, 0x11d1, {0x90, 0x5f, 0x00, 0x00, 0xc0, 0xcc, 0x16, 0xba}};
static const GUID kPropSetPin = {0x9b00f101, 0x1567, 0x11d1, {0xb3, 0xf1, 0x00, 0xaa, 0x00, 0x37, 0x61, 0xc5}};
static const GUID kMediaTypeVideo = {0x73646976, 0x0000, 0x0010, {0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71}};
static const GUID kSubtypeRGB32 = {0xe436eb7e, 0x524f, 0x11ce, {0x9f, 0x53, 0x00, 0x20, 0xaf, 0x0b, 0xa7, 0x70}};
static const GUID kFormatVideoInfo = {0x05589f80, 0xc356, 0x11ce, {0xbf, 0x01, 0x00, 0xaa, 0x00, 0x55, 0x59, 0x5a}};
static const GUID kClsidMemAllocator = {0x1e651cc0, 0xb199, 0x11d0, {0x82, 0x12, 0x00, 0xc0, 0x4f, 0xc3, 0x2c, 0x45}};
static const GUID kClsidFilterMapper2 = {0xcda42200, 0xbd88, 0x11d0, {0xbd, 0x4e, 0x00, 0xa0, 0xc9, 0x11, 0xce, 0x86}};
static const GUID kGuidNull = {0, 0, 0, {0, 0, 0, 0, 0, 0, 0, 0}};

static const wchar_t kFriendlyName[] = L"PC Control Hub Camera";
static const wchar_t kClsidString[] = L"{7A1E5D52-3C8B-4C0B-9E67-5C0A1B6D2F10}";

// ---------------------------------------------------------------------------------------------
// Memoria compartida (mismo formato que VirtualCameraBridge.cs)
// ---------------------------------------------------------------------------------------------
static const wchar_t kSharedMemName[] = L"Local\\PcControlHubVCam_Mem";
static const int kMaxW = 1920;
static const int kMaxH = 1080;
static const int kHeaderBytes = 256;
static const size_t kBufBytes = (size_t)kMaxW * kMaxH * 4;
static const size_t kSharedTotal = kHeaderBytes + 2 * kBufBytes;
static const LONG kMagic = 0x43484350; // 'PCHC'

struct SharedHeader {
    LONG magic;                  // 0
    LONG version;                // 4
    LONG maxW;                   // 8
    LONG maxH;                   // 12
    volatile LONG activeIndex;   // 16
    volatile LONG frameCounter;  // 20
    volatile LONG width[2];      // 24, 28
    volatile LONG height[2];     // 32, 36
    volatile LONGLONG lastWriteTick; // 40
};

static CRITICAL_SECTION g_cs;
static bool g_csInit = false;
static HMODULE g_hModule = NULL;
static HANDLE g_hMap = NULL;
static BYTE* g_view = NULL;
static volatile LONG g_objCount = 0;
static volatile LONG g_lockCount = 0;

static const int kSizes[][2] = {{1280, 720}, {1920, 1080}, {854, 480}, {640, 480}, {640, 360}};
static const int kNumSizes = 5;
static const REFERENCE_TIME kFrameDuration = 333333; // 30 fps

static BYTE* EnsureSharedView() {
    EnterCriticalSection(&g_cs);
    if (!g_view) {
        SECURITY_DESCRIPTOR sd;
        InitializeSecurityDescriptor(&sd, SECURITY_DESCRIPTOR_REVISION);
        SetSecurityDescriptorDacl(&sd, TRUE, NULL, FALSE);
        SECURITY_ATTRIBUTES sa;
        sa.nLength = sizeof(sa);
        sa.lpSecurityDescriptor = &sd;
        sa.bInheritHandle = FALSE;
        g_hMap = CreateFileMappingW(INVALID_HANDLE_VALUE, &sa, PAGE_READWRITE, (DWORD)((uint64_t)kSharedTotal >> 32),
                                    (DWORD)(kSharedTotal & 0xFFFFFFFF), kSharedMemName);
        if (g_hMap) {
            g_view = (BYTE*)MapViewOfFile(g_hMap, FILE_MAP_ALL_ACCESS, 0, 0, kSharedTotal);
            if (!g_view) {
                CloseHandle(g_hMap);
                g_hMap = NULL;
            }
        }
    }
    BYTE* v = g_view;
    LeaveCriticalSection(&g_cs);
    return v;
}

// ---------------------------------------------------------------------------------------------
// Utilidades de tipos de medio
// ---------------------------------------------------------------------------------------------
static HRESULT BuildMediaType(AM_MEDIA_TYPE* mt, int w, int h, bool topDown) {
    memset(mt, 0, sizeof(*mt));
    VIDEOINFOHEADER* vih = (VIDEOINFOHEADER*)CoTaskMemAlloc(sizeof(VIDEOINFOHEADER));
    if (!vih) return E_OUTOFMEMORY;
    memset(vih, 0, sizeof(*vih));
    vih->rcSource.left = 0;
    vih->rcSource.top = 0;
    vih->rcSource.right = w;
    vih->rcSource.bottom = h;
    vih->rcTarget = vih->rcSource;
    vih->dwBitRate = (DWORD)((int64_t)w * h * 32 * 30);
    vih->AvgTimePerFrame = kFrameDuration;
    vih->bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    vih->bmiHeader.biWidth = w;
    vih->bmiHeader.biHeight = topDown ? -h : h;
    vih->bmiHeader.biPlanes = 1;
    vih->bmiHeader.biBitCount = 32;
    vih->bmiHeader.biCompression = BI_RGB;
    vih->bmiHeader.biSizeImage = (DWORD)(w * h * 4);
    mt->majortype = kMediaTypeVideo;
    mt->subtype = kSubtypeRGB32;
    mt->bFixedSizeSamples = TRUE;
    mt->bTemporalCompression = FALSE;
    mt->lSampleSize = (ULONG)(w * h * 4);
    mt->formattype = kFormatVideoInfo;
    mt->pUnk = NULL;
    mt->cbFormat = sizeof(VIDEOINFOHEADER);
    mt->pbFormat = (BYTE*)vih;
    return S_OK;
}

static void FreeMediaTypeContents(AM_MEDIA_TYPE* mt) {
    if (mt->pbFormat) {
        CoTaskMemFree(mt->pbFormat);
        mt->pbFormat = NULL;
        mt->cbFormat = 0;
    }
    if (mt->pUnk) {
        mt->pUnk->Release();
        mt->pUnk = NULL;
    }
}

static HRESULT CopyMediaType(AM_MEDIA_TYPE* dst, const AM_MEDIA_TYPE* src) {
    *dst = *src;
    dst->pUnk = NULL;
    dst->pbFormat = NULL;
    if (src->cbFormat && src->pbFormat) {
        dst->pbFormat = (BYTE*)CoTaskMemAlloc(src->cbFormat);
        if (!dst->pbFormat) {
            dst->cbFormat = 0;
            return E_OUTOFMEMORY;
        }
        memcpy(dst->pbFormat, src->pbFormat, src->cbFormat);
    }
    return S_OK;
}

static bool ParseMediaType(const AM_MEDIA_TYPE* mt, int* w, int* h, bool* topDown) {
    if (!mt) return false;
    if (!IsEqualGUID(mt->majortype, kMediaTypeVideo)) return false;
    if (!IsEqualGUID(mt->subtype, kSubtypeRGB32)) return false;
    if (!IsEqualGUID(mt->formattype, kFormatVideoInfo)) return false;
    if (!mt->pbFormat || mt->cbFormat < sizeof(VIDEOINFOHEADER)) return false;
    const VIDEOINFOHEADER* vih = (const VIDEOINFOHEADER*)mt->pbFormat;
    if (vih->bmiHeader.biBitCount != 32) return false;
    if (vih->bmiHeader.biCompression != BI_RGB) return false;
    int bw = vih->bmiHeader.biWidth;
    int bh = vih->bmiHeader.biHeight;
    bool td = bh < 0;
    if (td) bh = -bh;
    if (bw < 16 || bw > kMaxW || bh < 16 || bh > kMaxH) return false;
    *w = bw;
    *h = bh;
    *topDown = td;
    return true;
}

// ---------------------------------------------------------------------------------------------
// Composicion del fotograma de salida (escalado "contain" + letterbox, vertical segun destino)
// ---------------------------------------------------------------------------------------------
static int g_xmap[kMaxW + 16];

// src: BGRA con filas de abajo hacia arriba (formato DIB). dst: segun topDown.
static void RenderFrame(BYTE* dst, int dw, int dh, bool dstTopDown, const BYTE* src, int sw, int sh) {
    if (sw == dw && sh == dh && !dstTopDown) {
        memcpy(dst, src, (size_t)dw * dh * 4);
        return;
    }

    int tw, th;
    if ((int64_t)sw * dh >= (int64_t)sh * dw) {
        tw = dw;
        th = (int)((int64_t)sh * dw / sw);
    } else {
        th = dh;
        tw = (int)((int64_t)sw * dh / sh);
    }
    if (tw < 1) tw = 1;
    if (th < 1) th = 1;
    if (tw > dw) tw = dw;
    if (th > dh) th = dh;
    int ox = (dw - tw) / 2;
    int oy = (dh - th) / 2;

    if (tw != dw || th != dh) memset(dst, 0, (size_t)dw * dh * 4);

    for (int x = 0; x < tw; x++) {
        g_xmap[x] = (int)((int64_t)x * sw / tw);
    }

    for (int y = 0; y < th; y++) {
        int srcTop = (int)((int64_t)y * sh / th);       // fila "desde arriba" en origen
        int srcMemRow = sh - 1 - srcTop;                // memoria bottom-up
        const uint32_t* srow = (const uint32_t*)(src + (size_t)srcMemRow * sw * 4);
        int dstTop = oy + y;
        int dstMemRow = dstTopDown ? dstTop : (dh - 1 - dstTop);
        uint32_t* drow = (uint32_t*)(dst + (size_t)dstMemRow * dw * 4) + ox;
        if (tw == sw) {
            memcpy(drow, srow, (size_t)tw * 4);
        } else {
            for (int x = 0; x < tw; x++) drow[x] = srow[g_xmap[x]];
        }
    }
}

// Imagen "sin senal" (BGRA bottom-up 1280x720) generada con GDI una sola vez.
static BYTE* g_placeholder = NULL;
static const int kPhW = 1280;
static const int kPhH = 720;

static BYTE* EnsurePlaceholder() {
    EnterCriticalSection(&g_cs);
    if (!g_placeholder) {
        BITMAPINFO bmi;
        memset(&bmi, 0, sizeof(bmi));
        bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        bmi.bmiHeader.biWidth = kPhW;
        bmi.bmiHeader.biHeight = kPhH; // bottom-up
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = BI_RGB;
        void* bits = NULL;
        HDC hdc = CreateCompatibleDC(NULL);
        HBITMAP hbm = CreateDIBSection(hdc, &bmi, DIB_RGB_COLORS, &bits, NULL, 0);
        if (hdc && hbm && bits) {
            HGDIOBJ old = SelectObject(hdc, hbm);
            // Degradado oscuro
            for (int y = 0; y < kPhH; y++) {
                int v = 14 + (y * 20) / kPhH;
                RECT r = {0, y, kPhW, y + 1};
                HBRUSH br = CreateSolidBrush(RGB(v, v + 4, v + 10));
                FillRect(hdc, &r, br);
                DeleteObject(br);
            }
            SetBkMode(hdc, TRANSPARENT);

            HFONT fTitle = CreateFontW(64, 0, 0, 0, FW_BOLD, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS,
                                       CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, L"Segoe UI");
            HFONT fSub = CreateFontW(34, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS,
                                     CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, L"Segoe UI");
            RECT r1 = {0, 250, kPhW, 340};
            SelectObject(hdc, fTitle);
            SetTextColor(hdc, RGB(0, 229, 255));
            DrawTextW(hdc, L"PC Control Hub", -1, &r1, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            RECT r2 = {0, 350, kPhW, 410};
            SelectObject(hdc, fSub);
            SetTextColor(hdc, RGB(235, 240, 248));
            DrawTextW(hdc, L"C\u00e1mara del celular no conectada", -1, &r2, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            RECT r3 = {0, 415, kPhW, 470};
            SetTextColor(hdc, RGB(150, 165, 185));
            DrawTextW(hdc, L"En la app: Control \u2192 Webcam + Mic \u2192 Iniciar Webcam", -1, &r3,
                      DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            DeleteObject(fTitle);
            DeleteObject(fSub);
            GdiFlush();

            BYTE* copy = (BYTE*)HeapAlloc(GetProcessHeap(), 0, (size_t)kPhW * kPhH * 4);
            if (copy) {
                memcpy(copy, bits, (size_t)kPhW * kPhH * 4);
                for (size_t i = 3; i < (size_t)kPhW * kPhH * 4; i += 4) copy[i] = 0xFF;
                g_placeholder = copy;
            }
            SelectObject(hdc, old);
        }
        if (hbm) DeleteObject(hbm);
        if (hdc) DeleteDC(hdc);
    }
    BYTE* p = g_placeholder;
    LeaveCriticalSection(&g_cs);
    return p;
}

// ---------------------------------------------------------------------------------------------
// Declaraciones
// ---------------------------------------------------------------------------------------------
class CamFilter;

class EnumMediaTypesImpl : public IEnumMediaTypes {
public:
    EnumMediaTypesImpl(int index, bool topDown, const AM_MEDIA_TYPE* preferred) : m_ref(1), m_index(index), m_topDown(topDown) {
        m_hasPreferred = false;
        memset(&m_preferred, 0, sizeof(m_preferred));
        if (preferred && SUCCEEDED(CopyMediaType(&m_preferred, preferred))) m_hasPreferred = true;
        InterlockedIncrement(&g_objCount);
    }
    virtual ~EnumMediaTypesImpl() {
        if (m_hasPreferred) FreeMediaTypeContents(&m_preferred);
        InterlockedDecrement(&g_objCount);
    }
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IEnumMediaTypes)) {
            *ppv = static_cast<IEnumMediaTypes*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = NULL;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&m_ref); }
    STDMETHODIMP_(ULONG) Release() {
        LONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return r;
    }
    STDMETHODIMP Next(ULONG cMediaTypes, AM_MEDIA_TYPE** ppMediaTypes, ULONG* pcFetched) {
        if (!ppMediaTypes) return E_POINTER;
        ULONG fetched = 0;
        int total = kNumSizes + (m_hasPreferred ? 1 : 0);
        while (fetched < cMediaTypes && m_index < total) {
            AM_MEDIA_TYPE* mt = (AM_MEDIA_TYPE*)CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE));
            if (!mt) break;
            HRESULT hr;
            if (m_hasPreferred && m_index == 0) {
                hr = CopyMediaType(mt, &m_preferred);
            } else {
                int si = m_index - (m_hasPreferred ? 1 : 0);
                hr = BuildMediaType(mt, kSizes[si][0], kSizes[si][1], m_topDown);
            }
            if (FAILED(hr)) {
                CoTaskMemFree(mt);
                break;
            }
            ppMediaTypes[fetched++] = mt;
            m_index++;
        }
        if (pcFetched) *pcFetched = fetched;
        return fetched == cMediaTypes ? S_OK : S_FALSE;
    }
    STDMETHODIMP Skip(ULONG c) {
        m_index += (int)c;
        int total = kNumSizes + (m_hasPreferred ? 1 : 0);
        return m_index > total ? S_FALSE : S_OK;
    }
    STDMETHODIMP Reset() {
        m_index = 0;
        return S_OK;
    }
    STDMETHODIMP Clone(IEnumMediaTypes** ppEnum) {
        if (!ppEnum) return E_POINTER;
        EnumMediaTypesImpl* e = new EnumMediaTypesImpl(m_index, m_topDown, m_hasPreferred ? &m_preferred : NULL);
        *ppEnum = e;
        return S_OK;
    }

private:
    LONG m_ref;
    int m_index;
    bool m_topDown;
    bool m_hasPreferred;
    AM_MEDIA_TYPE m_preferred;
};

class CamPin : public IPin, public IAMStreamConfig, public IKsPropertySet {
public:
    explicit CamPin(CamFilter* owner);
    virtual ~CamPin();

    // IUnknown (delegado al filtro)
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv);
    STDMETHODIMP_(ULONG) AddRef();
    STDMETHODIMP_(ULONG) Release();

    // IPin
    STDMETHODIMP Connect(IPin* pReceivePin, const AM_MEDIA_TYPE* pmt);
    STDMETHODIMP ReceiveConnection(IPin*, const AM_MEDIA_TYPE*) { return E_UNEXPECTED; }
    STDMETHODIMP Disconnect();
    STDMETHODIMP ConnectedTo(IPin** ppPin);
    STDMETHODIMP ConnectionMediaType(AM_MEDIA_TYPE* pmt);
    STDMETHODIMP QueryPinInfo(PIN_INFO* pInfo);
    STDMETHODIMP QueryDirection(PIN_DIRECTION* pPinDir);
    STDMETHODIMP QueryId(LPWSTR* Id);
    STDMETHODIMP QueryAccept(const AM_MEDIA_TYPE* pmt);
    STDMETHODIMP EnumMediaTypes(IEnumMediaTypes** ppEnum);
    STDMETHODIMP QueryInternalConnections(IPin**, ULONG*) { return E_NOTIMPL; }
    STDMETHODIMP EndOfStream() { return E_UNEXPECTED; }
    STDMETHODIMP BeginFlush() { return E_UNEXPECTED; }
    STDMETHODIMP EndFlush() { return E_UNEXPECTED; }
    STDMETHODIMP NewSegment(REFERENCE_TIME, REFERENCE_TIME, double) { return E_UNEXPECTED; }

    // IAMStreamConfig
    STDMETHODIMP SetFormat(AM_MEDIA_TYPE* pmt);
    STDMETHODIMP GetFormat(AM_MEDIA_TYPE** ppmt);
    STDMETHODIMP GetNumberOfCapabilities(int* piCount, int* piSize);
    STDMETHODIMP GetStreamCaps(int iIndex, AM_MEDIA_TYPE** ppmt, BYTE* pSCC);

    // IKsPropertySet
    STDMETHODIMP Set(REFGUID, DWORD, LPVOID, DWORD, LPVOID, DWORD) { return E_NOTIMPL; }
    STDMETHODIMP Get(REFGUID guidPropSet, DWORD dwPropID, LPVOID pInstanceData, DWORD cbInstanceData, LPVOID pPropData,
                     DWORD cbPropData, DWORD* pcbReturned);
    STDMETHODIMP QuerySupported(REFGUID guidPropSet, DWORD dwPropID, DWORD* pTypeSupport);

    // Control de flujo
    void Activate();
    void Deactivate();
    bool IsConnected();

private:
    static DWORD WINAPI ThreadProc(LPVOID p);
    void StreamLoop();
    void Compose(BYTE* dst, int w, int h, bool topDown, LONG* lastCounter, bool* wasLive);
    HRESULT DecideAllocator(IPin* receiver, int w, int h);

    CamFilter* m_filter;
    CRITICAL_SECTION m_cs;
    IPin* m_conn;
    IMemInputPin* m_mip;
    IMemAllocator* m_alloc;
    AM_MEDIA_TYPE m_mt;
    bool m_hasMt;
    int m_w, m_h;
    bool m_topDown;
    int m_prefW, m_prefH;
    bool m_prefTopDown;
    HANDLE m_thread;
    HANDLE m_stopEvt;
    bool m_timerRaised;
};

class EnumPinsImpl : public IEnumPins {
public:
    EnumPinsImpl(CamFilter* f, int index);
    virtual ~EnumPinsImpl();
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IEnumPins)) {
            *ppv = static_cast<IEnumPins*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = NULL;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&m_ref); }
    STDMETHODIMP_(ULONG) Release() {
        LONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return r;
    }
    STDMETHODIMP Next(ULONG cPins, IPin** ppPins, ULONG* pcFetched);
    STDMETHODIMP Skip(ULONG c) {
        m_index += (int)c;
        return m_index > 1 ? S_FALSE : S_OK;
    }
    STDMETHODIMP Reset() {
        m_index = 0;
        return S_OK;
    }
    STDMETHODIMP Clone(IEnumPins** ppEnum);

private:
    LONG m_ref;
    CamFilter* m_filter;
    int m_index;
};

class CamFilter : public IBaseFilter {
public:
    CamFilter();
    virtual ~CamFilter();

    STDMETHODIMP QueryInterface(REFIID riid, void** ppv);
    STDMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&m_ref); }
    STDMETHODIMP_(ULONG) Release() {
        LONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return r;
    }

    // IPersist
    STDMETHODIMP GetClassID(CLSID* pClassID) {
        if (!pClassID) return E_POINTER;
        *pClassID = kClsidPcHubCam;
        return S_OK;
    }
    // IMediaFilter
    STDMETHODIMP Stop();
    STDMETHODIMP Pause();
    STDMETHODIMP Run(REFERENCE_TIME tStart);
    STDMETHODIMP GetState(DWORD dwMilliSecsTimeout, FILTER_STATE* State);
    STDMETHODIMP SetSyncSource(IReferenceClock* pClock);
    STDMETHODIMP GetSyncSource(IReferenceClock** pClock);
    // IBaseFilter
    STDMETHODIMP EnumPins(IEnumPins** ppEnum);
    STDMETHODIMP FindPin(LPCWSTR Id, IPin** ppPin);
    STDMETHODIMP QueryFilterInfo(FILTER_INFO* pInfo);
    STDMETHODIMP JoinFilterGraph(IFilterGraph* pGraph, LPCWSTR pName);
    STDMETHODIMP QueryVendorInfo(LPWSTR* pVendorInfo) {
        (void)pVendorInfo;
        return E_NOTIMPL;
    }

    CamPin* Pin() { return m_pin; }
    FILTER_STATE State() { return m_state; }
    REFERENCE_TIME StartTime() { return m_tStart; }
    IReferenceClock* ClockNoAddRef() { return m_clock; }

private:
    LONG m_ref;
    CamPin* m_pin;
    FILTER_STATE m_state;
    REFERENCE_TIME m_tStart;
    IReferenceClock* m_clock;
    IFilterGraph* m_graph;
    WCHAR m_name[128];
    CRITICAL_SECTION m_cs;
};

// ---------------------------------------------------------------------------------------------
// CamFilter
// ---------------------------------------------------------------------------------------------
CamFilter::CamFilter() : m_ref(1), m_state(State_Stopped), m_tStart(0), m_clock(NULL), m_graph(NULL) {
    InitializeCriticalSection(&m_cs);
    m_name[0] = 0;
    m_pin = new CamPin(this);
    InterlockedIncrement(&g_objCount);
}

CamFilter::~CamFilter() {
    if (m_pin) {
        m_pin->Deactivate();
        delete m_pin;
        m_pin = NULL;
    }
    if (m_clock) {
        m_clock->Release();
        m_clock = NULL;
    }
    DeleteCriticalSection(&m_cs);
    InterlockedDecrement(&g_objCount);
}

STDMETHODIMP CamFilter::QueryInterface(REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    *ppv = NULL;
    if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IPersist) || IsEqualIID(riid, IID_IMediaFilter) ||
        IsEqualIID(riid, IID_IBaseFilter)) {
        *ppv = static_cast<IBaseFilter*>(this);
        AddRef();
        return S_OK;
    }
    return E_NOINTERFACE;
}

STDMETHODIMP CamFilter::Stop() {
    bool wasActive;
    EnterCriticalSection(&m_cs);
    wasActive = (m_state != State_Stopped);
    m_state = State_Stopped;
    LeaveCriticalSection(&m_cs);
    if (wasActive) m_pin->Deactivate();
    return S_OK;
}

STDMETHODIMP CamFilter::Pause() {
    bool needActivate = false;
    EnterCriticalSection(&m_cs);
    if (m_state == State_Stopped) needActivate = true;
    m_state = State_Paused;
    LeaveCriticalSection(&m_cs);
    if (needActivate) m_pin->Activate();
    return S_OK;
}

STDMETHODIMP CamFilter::Run(REFERENCE_TIME tStart) {
    bool needActivate = false;
    EnterCriticalSection(&m_cs);
    if (m_state == State_Stopped) needActivate = true;
    m_tStart = tStart;
    m_state = State_Running;
    LeaveCriticalSection(&m_cs);
    if (needActivate) m_pin->Activate();
    return S_OK;
}

STDMETHODIMP CamFilter::GetState(DWORD, FILTER_STATE* State) {
    if (!State) return E_POINTER;
    EnterCriticalSection(&m_cs);
    *State = m_state;
    FILTER_STATE s = m_state;
    LeaveCriticalSection(&m_cs);
    return s == State_Paused ? VFW_S_CANT_CUE : S_OK; // fuente en vivo: no se puede pre-cargar
}

STDMETHODIMP CamFilter::SetSyncSource(IReferenceClock* pClock) {
    EnterCriticalSection(&m_cs);
    if (m_clock) m_clock->Release();
    m_clock = pClock;
    if (m_clock) m_clock->AddRef();
    LeaveCriticalSection(&m_cs);
    return S_OK;
}

STDMETHODIMP CamFilter::GetSyncSource(IReferenceClock** pClock) {
    if (!pClock) return E_POINTER;
    EnterCriticalSection(&m_cs);
    *pClock = m_clock;
    if (m_clock) m_clock->AddRef();
    LeaveCriticalSection(&m_cs);
    return S_OK;
}

STDMETHODIMP CamFilter::EnumPins(IEnumPins** ppEnum) {
    if (!ppEnum) return E_POINTER;
    *ppEnum = new EnumPinsImpl(this, 0);
    return S_OK;
}

STDMETHODIMP CamFilter::FindPin(LPCWSTR Id, IPin** ppPin) {
    if (!ppPin) return E_POINTER;
    if (Id && lstrcmpiW(Id, L"Capture") == 0) {
        *ppPin = static_cast<IPin*>(m_pin);
        (*ppPin)->AddRef();
        return S_OK;
    }
    *ppPin = NULL;
    return VFW_E_NOT_FOUND;
}

STDMETHODIMP CamFilter::QueryFilterInfo(FILTER_INFO* pInfo) {
    if (!pInfo) return E_POINTER;
    EnterCriticalSection(&m_cs);
    lstrcpynW(pInfo->achName, m_name, MAX_FILTER_NAME);
    pInfo->pGraph = m_graph;
    if (m_graph) m_graph->AddRef();
    LeaveCriticalSection(&m_cs);
    return S_OK;
}

STDMETHODIMP CamFilter::JoinFilterGraph(IFilterGraph* pGraph, LPCWSTR pName) {
    EnterCriticalSection(&m_cs);
    m_graph = pGraph; // sin AddRef (convencion DirectShow)
    if (pName) {
        lstrcpynW(m_name, pName, 128);
    } else {
        m_name[0] = 0;
    }
    LeaveCriticalSection(&m_cs);
    return S_OK;
}

// ---------------------------------------------------------------------------------------------
// EnumPinsImpl
// ---------------------------------------------------------------------------------------------
EnumPinsImpl::EnumPinsImpl(CamFilter* f, int index) : m_ref(1), m_filter(f), m_index(index) {
    m_filter->AddRef();
    InterlockedIncrement(&g_objCount);
}

EnumPinsImpl::~EnumPinsImpl() {
    m_filter->Release();
    InterlockedDecrement(&g_objCount);
}

STDMETHODIMP EnumPinsImpl::Next(ULONG cPins, IPin** ppPins, ULONG* pcFetched) {
    if (!ppPins) return E_POINTER;
    ULONG fetched = 0;
    if (cPins > 0 && m_index == 0) {
        ppPins[0] = static_cast<IPin*>(m_filter->Pin());
        ppPins[0]->AddRef();
        m_index = 1;
        fetched = 1;
    }
    if (pcFetched) *pcFetched = fetched;
    return fetched == cPins ? S_OK : S_FALSE;
}

STDMETHODIMP EnumPinsImpl::Clone(IEnumPins** ppEnum) {
    if (!ppEnum) return E_POINTER;
    *ppEnum = new EnumPinsImpl(m_filter, m_index);
    return S_OK;
}

// ---------------------------------------------------------------------------------------------
// CamPin
// ---------------------------------------------------------------------------------------------
CamPin::CamPin(CamFilter* owner)
    : m_filter(owner), m_conn(NULL), m_mip(NULL), m_alloc(NULL), m_hasMt(false), m_w(0), m_h(0), m_topDown(false),
      m_prefW(kSizes[0][0]), m_prefH(kSizes[0][1]), m_prefTopDown(false), m_thread(NULL), m_stopEvt(NULL),
      m_timerRaised(false) {
    InitializeCriticalSection(&m_cs);
    memset(&m_mt, 0, sizeof(m_mt));
    m_stopEvt = CreateEventW(NULL, TRUE, FALSE, NULL);
}

CamPin::~CamPin() {
    Deactivate();
    if (m_mip) m_mip->Release();
    if (m_alloc) m_alloc->Release();
    if (m_conn) m_conn->Release();
    if (m_hasMt) FreeMediaTypeContents(&m_mt);
    if (m_stopEvt) CloseHandle(m_stopEvt);
    DeleteCriticalSection(&m_cs);
}

STDMETHODIMP CamPin::QueryInterface(REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    *ppv = NULL;
    if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IPin)) {
        *ppv = static_cast<IPin*>(this);
    } else if (IsEqualIID(riid, IID_IAMStreamConfig)) {
        *ppv = static_cast<IAMStreamConfig*>(this);
    } else if (IsEqualIID(riid, IID_IKsPropertySet)) {
        *ppv = static_cast<IKsPropertySet*>(this);
    } else {
        return E_NOINTERFACE;
    }
    AddRef();
    return S_OK;
}

STDMETHODIMP_(ULONG) CamPin::AddRef() { return m_filter->AddRef(); }
STDMETHODIMP_(ULONG) CamPin::Release() { return m_filter->Release(); }

bool CamPin::IsConnected() {
    EnterCriticalSection(&m_cs);
    bool c = (m_conn != NULL);
    LeaveCriticalSection(&m_cs);
    return c;
}

HRESULT CamPin::DecideAllocator(IPin* receiver, int w, int h) {
    IMemInputPin* mip = NULL;
    HRESULT hr = receiver->QueryInterface(IID_IMemInputPin, (void**)&mip);
    if (FAILED(hr) || !mip) return hr == S_OK ? E_NOINTERFACE : hr;

    ALLOCATOR_PROPERTIES req;
    memset(&req, 0, sizeof(req));
    req.cBuffers = 2;
    req.cbBuffer = w * h * 4;
    req.cbAlign = 1;
    req.cbPrefix = 0;

    ALLOCATOR_PROPERTIES want;
    memset(&want, 0, sizeof(want));
    if (SUCCEEDED(mip->GetAllocatorRequirements(&want))) {
        if (want.cBuffers > req.cBuffers) req.cBuffers = want.cBuffers;
        if (want.cbAlign > 1) req.cbAlign = want.cbAlign;
        req.cbPrefix = want.cbPrefix;
        if (want.cbBuffer > req.cbBuffer) req.cbBuffer = want.cbBuffer;
    }

    IMemAllocator* alloc = NULL;
    ALLOCATOR_PROPERTIES actual;
    memset(&actual, 0, sizeof(actual));
    bool ok = false;

    if (SUCCEEDED(mip->GetAllocator(&alloc)) && alloc) {
        if (SUCCEEDED(alloc->SetProperties(&req, &actual)) && actual.cbBuffer >= w * h * 4 && actual.cBuffers >= 1) {
            ok = true;
        } else {
            alloc->Release();
            alloc = NULL;
        }
    }
    if (!ok) {
        hr = CoCreateInstance(kClsidMemAllocator, NULL, CLSCTX_INPROC_SERVER, IID_IMemAllocator, (void**)&alloc);
        if (FAILED(hr) || !alloc) {
            mip->Release();
            return FAILED(hr) ? hr : E_FAIL;
        }
        memset(&actual, 0, sizeof(actual));
        hr = alloc->SetProperties(&req, &actual);
        if (FAILED(hr) || actual.cbBuffer < w * h * 4) {
            alloc->Release();
            mip->Release();
            return FAILED(hr) ? hr : E_FAIL;
        }
    }

    hr = mip->NotifyAllocator(alloc, FALSE);
    if (FAILED(hr)) {
        alloc->Release();
        mip->Release();
        return hr;
    }

    EnterCriticalSection(&m_cs);
    if (m_mip) m_mip->Release();
    if (m_alloc) m_alloc->Release();
    m_mip = mip;
    m_alloc = alloc;
    LeaveCriticalSection(&m_cs);
    return S_OK;
}

STDMETHODIMP CamPin::Connect(IPin* pReceivePin, const AM_MEDIA_TYPE* pmt) {
    if (!pReceivePin) return E_POINTER;
    if (m_filter->State() != State_Stopped) return VFW_E_NOT_STOPPED;

    EnterCriticalSection(&m_cs);
    bool already = (m_conn != NULL);
    int prefW = m_prefW, prefH = m_prefH;
    bool prefTd = m_prefTopDown;
    LeaveCriticalSection(&m_cs);
    if (already) return VFW_E_ALREADY_CONNECTED;

    // Lista de candidatos
    struct Cand {
        int w, h;
        bool td;
    };
    Cand cands[kNumSizes * 2 + 4];
    int n = 0;

    int rw, rh;
    bool rtd;
    bool explicitType = pmt && pmt->pbFormat && ParseMediaType(pmt, &rw, &rh, &rtd);
    if (explicitType) {
        cands[n++] = {rw, rh, rtd};
    } else {
        cands[n++] = {prefW, prefH, prefTd};
        for (int i = 0; i < kNumSizes; i++) {
            if (kSizes[i][0] == prefW && kSizes[i][1] == prefH) continue;
            cands[n++] = {kSizes[i][0], kSizes[i][1], prefTd};
        }
    }

    HRESULT last = VFW_E_NO_ACCEPTABLE_TYPES;
    for (int i = 0; i < n; i++) {
        AM_MEDIA_TYPE mt;
        if (FAILED(BuildMediaType(&mt, cands[i].w, cands[i].h, cands[i].td))) continue;

        HRESULT hr = pReceivePin->ReceiveConnection(static_cast<IPin*>(this), &mt);
        if (FAILED(hr)) {
            last = hr;
            FreeMediaTypeContents(&mt);
            continue;
        }

        hr = DecideAllocator(pReceivePin, cands[i].w, cands[i].h);
        if (FAILED(hr)) {
            pReceivePin->Disconnect();
            last = hr;
            FreeMediaTypeContents(&mt);
            continue;
        }

        EnterCriticalSection(&m_cs);
        m_conn = pReceivePin;
        m_conn->AddRef();
        if (m_hasMt) FreeMediaTypeContents(&m_mt);
        m_mt = mt;
        m_hasMt = true;
        m_w = cands[i].w;
        m_h = cands[i].h;
        m_topDown = cands[i].td;
        LeaveCriticalSection(&m_cs);
        return S_OK;
    }
    return last;
}

STDMETHODIMP CamPin::Disconnect() {
    if (m_filter->State() != State_Stopped) return VFW_E_NOT_STOPPED;
    EnterCriticalSection(&m_cs);
    if (!m_conn) {
        LeaveCriticalSection(&m_cs);
        return S_FALSE;
    }
    IPin* c = m_conn;
    m_conn = NULL;
    IMemInputPin* mip = m_mip;
    m_mip = NULL;
    IMemAllocator* alloc = m_alloc;
    m_alloc = NULL;
    if (m_hasMt) {
        FreeMediaTypeContents(&m_mt);
        m_hasMt = false;
    }
    LeaveCriticalSection(&m_cs);
    if (mip) mip->Release();
    if (alloc) alloc->Release();
    c->Release();
    return S_OK;
}

STDMETHODIMP CamPin::ConnectedTo(IPin** ppPin) {
    if (!ppPin) return E_POINTER;
    EnterCriticalSection(&m_cs);
    if (!m_conn) {
        *ppPin = NULL;
        LeaveCriticalSection(&m_cs);
        return VFW_E_NOT_CONNECTED;
    }
    *ppPin = m_conn;
    m_conn->AddRef();
    LeaveCriticalSection(&m_cs);
    return S_OK;
}

STDMETHODIMP CamPin::ConnectionMediaType(AM_MEDIA_TYPE* pmt) {
    if (!pmt) return E_POINTER;
    EnterCriticalSection(&m_cs);
    HRESULT hr;
    if (!m_conn || !m_hasMt) {
        memset(pmt, 0, sizeof(*pmt));
        hr = VFW_E_NOT_CONNECTED;
    } else {
        hr = CopyMediaType(pmt, &m_mt);
    }
    LeaveCriticalSection(&m_cs);
    return hr;
}

STDMETHODIMP CamPin::QueryPinInfo(PIN_INFO* pInfo) {
    if (!pInfo) return E_POINTER;
    pInfo->pFilter = m_filter;
    m_filter->AddRef();
    pInfo->dir = PINDIR_OUTPUT;
    lstrcpynW(pInfo->achName, L"Capture", MAX_PIN_NAME);
    return S_OK;
}

STDMETHODIMP CamPin::QueryDirection(PIN_DIRECTION* pPinDir) {
    if (!pPinDir) return E_POINTER;
    *pPinDir = PINDIR_OUTPUT;
    return S_OK;
}

STDMETHODIMP CamPin::QueryId(LPWSTR* Id) {
    if (!Id) return E_POINTER;
    *Id = (LPWSTR)CoTaskMemAlloc(sizeof(L"Capture"));
    if (!*Id) return E_OUTOFMEMORY;
    memcpy(*Id, L"Capture", sizeof(L"Capture"));
    return S_OK;
}

STDMETHODIMP CamPin::QueryAccept(const AM_MEDIA_TYPE* pmt) {
    int w, h;
    bool td;
    return ParseMediaType(pmt, &w, &h, &td) ? S_OK : S_FALSE;
}

STDMETHODIMP CamPin::EnumMediaTypes(IEnumMediaTypes** ppEnum) {
    if (!ppEnum) return E_POINTER;
    EnterCriticalSection(&m_cs);
    bool td = m_prefTopDown;
    LeaveCriticalSection(&m_cs);
    *ppEnum = new EnumMediaTypesImpl(0, td, NULL);
    return S_OK;
}

STDMETHODIMP CamPin::SetFormat(AM_MEDIA_TYPE* pmt) {
    if (!pmt) return S_OK; // restablecer
    int w, h;
    bool td;
    if (!ParseMediaType(pmt, &w, &h, &td)) return VFW_E_INVALIDMEDIATYPE;
    EnterCriticalSection(&m_cs);
    if (m_conn) {
        bool same = (w == m_w && h == m_h && td == m_topDown);
        LeaveCriticalSection(&m_cs);
        return same ? S_OK : VFW_E_ALREADY_CONNECTED;
    }
    m_prefW = w;
    m_prefH = h;
    m_prefTopDown = td;
    LeaveCriticalSection(&m_cs);
    return S_OK;
}

STDMETHODIMP CamPin::GetFormat(AM_MEDIA_TYPE** ppmt) {
    if (!ppmt) return E_POINTER;
    AM_MEDIA_TYPE* mt = (AM_MEDIA_TYPE*)CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE));
    if (!mt) return E_OUTOFMEMORY;
    EnterCriticalSection(&m_cs);
    int w = m_conn ? m_w : m_prefW;
    int h = m_conn ? m_h : m_prefH;
    bool td = m_conn ? m_topDown : m_prefTopDown;
    LeaveCriticalSection(&m_cs);
    HRESULT hr = BuildMediaType(mt, w, h, td);
    if (FAILED(hr)) {
        CoTaskMemFree(mt);
        return hr;
    }
    *ppmt = mt;
    return S_OK;
}

STDMETHODIMP CamPin::GetNumberOfCapabilities(int* piCount, int* piSize) {
    if (!piCount || !piSize) return E_POINTER;
    *piCount = kNumSizes;
    *piSize = sizeof(VIDEO_STREAM_CONFIG_CAPS);
    return S_OK;
}

STDMETHODIMP CamPin::GetStreamCaps(int iIndex, AM_MEDIA_TYPE** ppmt, BYTE* pSCC) {
    if (!ppmt || !pSCC) return E_POINTER;
    if (iIndex < 0 || iIndex >= kNumSizes) return S_FALSE;
    int w = kSizes[iIndex][0];
    int h = kSizes[iIndex][1];

    AM_MEDIA_TYPE* mt = (AM_MEDIA_TYPE*)CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE));
    if (!mt) return E_OUTOFMEMORY;
    HRESULT hr = BuildMediaType(mt, w, h, false);
    if (FAILED(hr)) {
        CoTaskMemFree(mt);
        return hr;
    }
    *ppmt = mt;

    VIDEO_STREAM_CONFIG_CAPS* caps = (VIDEO_STREAM_CONFIG_CAPS*)pSCC;
    memset(caps, 0, sizeof(*caps));
    caps->guid = kFormatVideoInfo;
    caps->VideoStandard = 0;
    caps->InputSize.cx = w;
    caps->InputSize.cy = h;
    caps->MinCroppingSize = caps->InputSize;
    caps->MaxCroppingSize = caps->InputSize;
    caps->CropGranularityX = 1;
    caps->CropGranularityY = 1;
    caps->CropAlignX = 1;
    caps->CropAlignY = 1;
    caps->MinOutputSize = caps->InputSize;
    caps->MaxOutputSize = caps->InputSize;
    caps->OutputGranularityX = 0;
    caps->OutputGranularityY = 0;
    caps->StretchTapsX = 0;
    caps->StretchTapsY = 0;
    caps->ShrinkTapsX = 0;
    caps->ShrinkTapsY = 0;
    caps->MinFrameInterval = kFrameDuration;
    caps->MaxFrameInterval = kFrameDuration;
    caps->MinBitsPerSecond = (LONG)((int64_t)w * h * 32 * 30);
    caps->MaxBitsPerSecond = caps->MinBitsPerSecond;
    return S_OK;
}

STDMETHODIMP CamPin::Get(REFGUID guidPropSet, DWORD dwPropID, LPVOID, DWORD, LPVOID pPropData, DWORD cbPropData,
                         DWORD* pcbReturned) {
    if (!IsEqualGUID(guidPropSet, kPropSetPin)) return E_PROP_SET_UNSUPPORTED;
    if (dwPropID != 0 /* AMPROPERTY_PIN_CATEGORY */) return E_PROP_ID_UNSUPPORTED;
    if (pcbReturned) *pcbReturned = sizeof(GUID);
    if (!pPropData) return S_OK;
    if (cbPropData < sizeof(GUID)) return E_UNEXPECTED;
    *(GUID*)pPropData = kPinCategoryCapture;
    return S_OK;
}

STDMETHODIMP CamPin::QuerySupported(REFGUID guidPropSet, DWORD dwPropID, DWORD* pTypeSupport) {
    if (!IsEqualGUID(guidPropSet, kPropSetPin)) return E_PROP_SET_UNSUPPORTED;
    if (dwPropID != 0) return E_PROP_ID_UNSUPPORTED;
    if (pTypeSupport) *pTypeSupport = KSPROPERTY_SUPPORT_GET;
    return S_OK;
}

void CamPin::Activate() {
    EnterCriticalSection(&m_cs);
    if (!m_conn || !m_alloc || !m_mip || m_thread) {
        LeaveCriticalSection(&m_cs);
        return;
    }
    IMemAllocator* alloc = m_alloc;
    alloc->AddRef();
    LeaveCriticalSection(&m_cs);

    alloc->Commit();
    alloc->Release();

    ResetEvent(m_stopEvt);
    timeBeginPeriod(1);
    m_timerRaised = true;
    m_thread = CreateThread(NULL, 0, ThreadProc, this, 0, NULL);
    if (!m_thread) {
        timeEndPeriod(1);
        m_timerRaised = false;
    }
}

void CamPin::Deactivate() {
    if (!m_thread) return;
    SetEvent(m_stopEvt);

    EnterCriticalSection(&m_cs);
    IMemAllocator* alloc = m_alloc;
    if (alloc) alloc->AddRef();
    LeaveCriticalSection(&m_cs);
    if (alloc) {
        alloc->Decommit(); // libera GetBuffer bloqueado
        alloc->Release();
    }

    WaitForSingleObject(m_thread, 5000);
    CloseHandle(m_thread);
    m_thread = NULL;
    if (m_timerRaised) {
        timeEndPeriod(1);
        m_timerRaised = false;
    }
}

DWORD WINAPI CamPin::ThreadProc(LPVOID p) {
    static_cast<CamPin*>(p)->StreamLoop();
    return 0;
}

void CamPin::Compose(BYTE* dst, int w, int h, bool topDown, LONG* lastCounter, bool* wasLive) {
    BYTE* view = EnsureSharedView();
    bool live = false;
    if (view) {
        const SharedHeader* sh = (const SharedHeader*)view;
        ULONGLONG now = GetTickCount64();
        if (sh->magic == kMagic && sh->frameCounter != 0 && (LONGLONG)now - sh->lastWriteTick < 1500) {
            int idx = sh->activeIndex & 1;
            int sw = sh->width[idx];
            int shh = sh->height[idx];
            if (sw >= 2 && sw <= kMaxW && shh >= 2 && shh <= kMaxH) {
                const BYTE* src = view + kHeaderBytes + (size_t)idx * kBufBytes;
                RenderFrame(dst, w, h, topDown, src, sw, shh);
                *lastCounter = sh->frameCounter;
                live = true;
            }
        }
    }
    if (!live) {
        BYTE* ph = EnsurePlaceholder();
        if (ph) {
            RenderFrame(dst, w, h, topDown, ph, kPhW, kPhH);
        } else {
            memset(dst, 0, (size_t)w * h * 4);
        }
    }
    *wasLive = live;
}

void CamPin::StreamLoop() {
    EnterCriticalSection(&m_cs);
    IMemInputPin* mip = m_mip;
    IMemAllocator* alloc = m_alloc;
    IPin* conn = m_conn;
    int w = m_w, h = m_h;
    bool td = m_topDown;
    if (mip) mip->AddRef();
    if (alloc) alloc->AddRef();
    if (conn) conn->AddRef();
    LeaveCriticalSection(&m_cs);

    if (!mip || !alloc || !conn) {
        if (mip) mip->Release();
        if (alloc) alloc->Release();
        if (conn) conn->Release();
        return;
    }

    conn->NewSegment(0, 0x7FFFFFFFFFFFFFFFLL, 1.0);

    LONG lastCounter = -1;
    bool first = true;
    ULONGLONG lastDeliver = 0;
    const long need = (long)w * h * 4;

    for (;;) {
        if (WaitForSingleObject(m_stopEvt, 1) == WAIT_OBJECT_0) break;

        // Decidir si hay algo nuevo que entregar
        bool newFrame = false;
        bool liveNow = false;
        BYTE* view = EnsureSharedView();
        if (view) {
            const SharedHeader* sh = (const SharedHeader*)view;
            liveNow = (sh->magic == kMagic && sh->frameCounter != 0 &&
                       (LONGLONG)GetTickCount64() - sh->lastWriteTick < 1500);
            if (liveNow && sh->frameCounter != lastCounter) newFrame = true;
        }
        ULONGLONG nowTick = GetTickCount64();
        ULONGLONG keepAlive = liveNow ? 40 : 100;
        if (!newFrame && (nowTick - lastDeliver) < keepAlive) continue;

        IMediaSample* sample = NULL;
        HRESULT hr = alloc->GetBuffer(&sample, NULL, NULL, 0);
        if (FAILED(hr) || !sample) break;

        BYTE* buf = NULL;
        sample->GetPointer(&buf);
        if (!buf || sample->GetSize() < need) {
            sample->Release();
            break;
        }

        bool wasLive = false;
        Compose(buf, w, h, td, &lastCounter, &wasLive);
        lastDeliver = GetTickCount64();

        sample->SetActualDataLength(need);
        sample->SetSyncPoint(TRUE);
        sample->SetDiscontinuity(first ? TRUE : FALSE);
        first = false;

        IReferenceClock* clock = m_filter->ClockNoAddRef();
        if (clock && m_filter->State() == State_Running) {
            REFERENCE_TIME now = 0;
            if (SUCCEEDED(clock->GetTime(&now))) {
                REFERENCE_TIME t0 = now - m_filter->StartTime();
                if (t0 < 0) t0 = 0;
                REFERENCE_TIME t1 = t0 + kFrameDuration;
                sample->SetTime(&t0, &t1);
            }
        } else {
            sample->SetTime(NULL, NULL);
        }

        hr = mip->Receive(sample);
        sample->Release();
        if (hr != S_OK) break;
    }

    conn->Release();
    alloc->Release();
    mip->Release();
}

// ---------------------------------------------------------------------------------------------
// Fabrica de clases y exportaciones DLL
// ---------------------------------------------------------------------------------------------
class CamFactory : public IClassFactory {
public:
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory)) {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = NULL;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() { return 2; }
    STDMETHODIMP_(ULONG) Release() { return 1; }
    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) {
        if (!ppv) return E_POINTER;
        *ppv = NULL;
        if (outer) return CLASS_E_NOAGGREGATION;
        CamFilter* f = new CamFilter();
        HRESULT hr = f->QueryInterface(riid, ppv);
        f->Release();
        return hr;
    }
    STDMETHODIMP LockServer(BOOL lock) {
        if (lock) {
            InterlockedIncrement(&g_lockCount);
        } else {
            InterlockedDecrement(&g_lockCount);
        }
        return S_OK;
    }
};

static CamFactory g_factory;

BOOL WINAPI DllMain(HINSTANCE hInst, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_hModule = hInst;
        InitializeCriticalSection(&g_cs);
        g_csInit = true;
        DisableThreadLibraryCalls(hInst);
    } else if (reason == DLL_PROCESS_DETACH) {
        if (g_csInit) {
            if (g_view) UnmapViewOfFile(g_view);
            if (g_hMap) CloseHandle(g_hMap);
            if (g_placeholder) HeapFree(GetProcessHeap(), 0, g_placeholder);
            DeleteCriticalSection(&g_cs);
        }
    }
    return TRUE;
}

extern "C" __declspec(dllexport) HRESULT STDAPICALLTYPE DllGetClassObject(REFCLSID rclsid, REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    *ppv = NULL;
    if (!IsEqualCLSID(rclsid, kClsidPcHubCam)) return CLASS_E_CLASSNOTAVAILABLE;
    return g_factory.QueryInterface(riid, ppv);
}

extern "C" __declspec(dllexport) HRESULT STDAPICALLTYPE DllCanUnloadNow() {
    return (g_objCount == 0 && g_lockCount == 0) ? S_OK : S_FALSE;
}

static HRESULT RegisterOrUnregister(bool doRegister) {
    HKEY hkClasses = NULL;
    LONG rc = RegCreateKeyExW(HKEY_CURRENT_USER, L"Software\\Classes", 0, NULL, 0, KEY_ALL_ACCESS, NULL, &hkClasses, NULL);
    if (rc != ERROR_SUCCESS) return HRESULT_FROM_WIN32(rc);

    HRESULT coInit = CoInitialize(NULL);
    RegOverridePredefKey(HKEY_CLASSES_ROOT, hkClasses);

    HRESULT hr = S_OK;
    WCHAR clsidKey[128];
    wsprintfW(clsidKey, L"CLSID\\%s", kClsidString);

    IFilterMapper2* mapper = NULL;
    HRESULT hrMap = CoCreateInstance(kClsidFilterMapper2, NULL, CLSCTX_INPROC_SERVER, IID_IFilterMapper2, (void**)&mapper);

    if (doRegister) {
        WCHAR dllPath[MAX_PATH];
        GetModuleFileNameW(g_hModule, dllPath, MAX_PATH);

        HKEY hk = NULL;
        rc = RegCreateKeyExW(hkClasses, clsidKey, 0, NULL, 0, KEY_ALL_ACCESS, NULL, &hk, NULL);
        if (rc == ERROR_SUCCESS) {
            RegSetValueExW(hk, NULL, 0, REG_SZ, (const BYTE*)kFriendlyName, (DWORD)sizeof(kFriendlyName));
            RegCloseKey(hk);
        } else {
            hr = HRESULT_FROM_WIN32(rc);
        }

        WCHAR inprocKey[160];
        wsprintfW(inprocKey, L"%s\\InprocServer32", clsidKey);
        rc = RegCreateKeyExW(hkClasses, inprocKey, 0, NULL, 0, KEY_ALL_ACCESS, NULL, &hk, NULL);
        if (rc == ERROR_SUCCESS) {
            RegSetValueExW(hk, NULL, 0, REG_SZ, (const BYTE*)dllPath, (DWORD)((lstrlenW(dllPath) + 1) * sizeof(WCHAR)));
            static const wchar_t model[] = L"Both";
            RegSetValueExW(hk, L"ThreadingModel", 0, REG_SZ, (const BYTE*)model, (DWORD)sizeof(model));
            RegCloseKey(hk);
        } else {
            hr = HRESULT_FROM_WIN32(rc);
        }

        if (SUCCEEDED(hr)) {
            if (SUCCEEDED(hrMap) && mapper) {
                REGPINTYPES rpt;
                rpt.clsMajorType = &kMediaTypeVideo;
                rpt.clsMinorType = &kGuidNull;
                REGFILTERPINS rfp;
                memset(&rfp, 0, sizeof(rfp));
                rfp.strName = (LPWSTR)L"Capture";
                rfp.bRendered = FALSE;
                rfp.bOutput = TRUE;
                rfp.bZero = FALSE;
                rfp.bMany = FALSE;
                rfp.clsConnectsToFilter = NULL;
                rfp.strConnectsToPin = NULL;
                rfp.nMediaTypes = 1;
                rfp.lpMediaType = &rpt;
                REGFILTER2 rf2;
                memset(&rf2, 0, sizeof(rf2));
                rf2.dwVersion = 1;
                rf2.dwMerit = MERIT_DO_NOT_USE;
                rf2.cPins = 1;
                rf2.rgPins = &rfp;
                hr = mapper->RegisterFilter(kClsidPcHubCam, kFriendlyName, NULL, &kCategoryVideoInput, kFriendlyName, &rf2);
            } else {
                hr = FAILED(hrMap) ? hrMap : E_FAIL;
            }
        }
    } else {
        if (SUCCEEDED(hrMap) && mapper) {
            mapper->UnregisterFilter(&kCategoryVideoInput, kFriendlyName, kClsidPcHubCam);
        }
        WCHAR inprocKey[160];
        wsprintfW(inprocKey, L"%s\\InprocServer32", clsidKey);
        RegDeleteKeyW(hkClasses, inprocKey);
        RegDeleteKeyW(hkClasses, clsidKey);
    }

    if (mapper) mapper->Release();
    RegOverridePredefKey(HKEY_CLASSES_ROOT, NULL);
    RegCloseKey(hkClasses);
    if (SUCCEEDED(coInit)) CoUninitialize();
    return hr;
}

extern "C" __declspec(dllexport) HRESULT STDAPICALLTYPE DllRegisterServer() { return RegisterOrUnregister(true); }
extern "C" __declspec(dllexport) HRESULT STDAPICALLTYPE DllUnregisterServer() { return RegisterOrUnregister(false); }
